using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using Clipper2Lib;
using IxMilia.Dxf.Entities;

namespace DxfSegmenter.Core.Trassen
{
    /// <summary>
    /// Roadbed detection: turns the raw roadbed edge lines of a WinTrack
    /// export into merged roadbed areas with centre lines and heights.
    /// </summary>
    /// <remarks>
    /// WinTrack draws every roadbed as two edge lines (colour 16) that are
    /// one roadbed width apart. Processing steps:
    /// <list type="number">
    /// <item>Join the edge lines into chains.</item>
    /// <item>Determine the roadbed width as the most frequent distance between parallel edges.</item>
    /// <item>For every chain, determine on which side the roadbed lies.</item>
    /// <item>Assign the height markers and interpolate heights across the track network.</item>
    /// <item>Split the bands into short pieces and merge them into areas,
    /// respecting heights; close small gaps.</item>
    /// </list>
    /// Turnouts and crossings need no special handling: their bands simply
    /// overlap and the union produces the correct outline.
    /// </remarks>
    public static class TrassenErkennung
    {
        // Endpoints closer than this (mm) are treated as the same node.
        private const double KnotenToleranz = 0.2;

        // Chains are split where the direction changes by more than this.
        private const double EckWinkelGrad = 20.0;

        // Length of the band pieces used for height-aware merging (mm).
        private const double StueckLaenge = 100.0;

        // Height markers further away from any track are ignored (mm).
        private const double MaxMarkenAbstand = 150.0;

        // Overlaps with less height difference than this are reported as suspicious (mm).
        private const double KnappeHoehe = 50.0;

        /// <summary>Runs the complete detection on a loaded model.</summary>
        public static TrassenNetz Erkenne(TrackModel model, SegmenterSettings settings)
        {
            var netz = new TrassenNetz();

            var trassenKanten = SammleKanten(model, settings.TrassenFarbe);
            var gleisKanten = SammleKanten(model, settings.GleisFarbe);

            if (trassenKanten.Count == 0)
            {
                netz.Hinweise.Add(
                    $"Keine Trassenlinien mit Farbe {settings.TrassenFarbe} gefunden.");
                return netz;
            }

            netz.Ketten.AddRange(BaueKetten(trassenKanten));

            var trassenGrid = new SegmentGrid(KettenSegmente(netz.Ketten));
            var gleisGrid = new SegmentGrid(
                gleisKanten.Select(k => (k.A, k.B, -1)).ToList());

            netz.Breite = settings.TrassenBreite > 0
                ? settings.TrassenBreite
                : SchaetzeBreite(netz.Ketten, trassenGrid);

            if (netz.Breite <= 0)
            {
                netz.Hinweise.Add("Trassenbreite konnte nicht ermittelt werden.");
                return netz;
            }

            Debug.WriteLine($"Trassenbreite: {netz.Breite:F1} mm, Ketten: {netz.Ketten.Count}");

            foreach (var kette in netz.Ketten)
            {
                kette.Seite = BestimmeSeite(kette, netz.Breite, trassenGrid, gleisGrid);

                if (kette.Seite == 0)
                {
                    if (kette.Gesamtlaenge > 20)
                    {
                        netz.Hinweise.Add(
                            $"Randlinie {kette.Id} ({kette.Gesamtlaenge:F0} mm) " +
                            "konnte keiner Trassenseite zugeordnet werden.");
                    }
                    continue;
                }

                kette.Gegenrand = Versatz(kette.Rand, kette.Geschlossen, kette.Seite * netz.Breite);
                kette.Mittellinie = Versatz(kette.Rand, kette.Geschlossen, kette.Seite * netz.Breite / 2.0);
            }

            netz.Marken.AddRange(LeseHoehenmarken(model, settings));
            OrdneHoehenZu(netz);

            BaueStuecke(netz);
            BildeFlaechen(netz, settings);

            return netz;
        }

        // ---------------------------------------------------------
        // 1. COLLECT ALL EDGES OF ONE COLOUR
        //
        // Lines, arcs (tessellated) and polylines of the given colour
        // become a flat list of short straight edges.
        // ---------------------------------------------------------
        private readonly record struct Kante(PointD A, PointD B, bool Gepunktet);

        private static List<Kante> SammleKanten(TrackModel model, int farbe)
        {
            var kanten = new List<Kante>();

            void Add(PointD a, PointD b, bool dotted)
            {
                if (Geo.Dist(a, b) > 1e-6)
                    kanten.Add(new Kante(a, b, dotted));
            }

            foreach (var line in model.Lines.Where(l => model.ColorOf(l) == farbe))
            {
                Add(new PointD(line.P1.X, line.P1.Y),
                    new PointD(line.P2.X, line.P2.Y),
                    TrackModel.IsDotted(line));
            }

            foreach (var arc in model.Arcs.Where(a => model.ColorOf(a) == farbe))
            {
                var pts = DxfGeometry.TessellateArc(arc);
                for (int i = 1; i < pts.Count; i++)
                    Add(pts[i - 1], pts[i], TrackModel.IsDotted(arc));
            }

            foreach (var poly in model.Polylines.Where(p => model.ColorOf(p) == farbe))
            {
                var pts = DxfGeometry.PolylinePoints(poly);
                for (int i = 1; i < pts.Count; i++)
                    Add(pts[i - 1], pts[i], TrackModel.IsDotted(poly));
            }

            return kanten;
        }

        // ---------------------------------------------------------
        // 1b. JOIN EDGES INTO CHAINS
        //
        // Chains end at branch points and at sharp corners, because a
        // genuine roadbed edge is a smooth offset curve of the track.
        // ---------------------------------------------------------
        private static List<TrassenKette> BaueKetten(List<Kante> kanten)
        {
            var knoten = new List<PointD>();
            var raster = new Dictionary<(long, long), List<int>>();

            // Returns the node index for p, merging points within KnotenToleranz.
            int KnotenVon(PointD p)
            {
                long cx = (long)Math.Floor(p.x / KnotenToleranz);
                long cy = (long)Math.Floor(p.y / KnotenToleranz);

                for (long dx = -1; dx <= 1; dx++)
                {
                    for (long dy = -1; dy <= 1; dy++)
                    {
                        if (!raster.TryGetValue((cx + dx, cy + dy), out var list))
                            continue;

                        foreach (int k in list)
                        {
                            if (Geo.Dist(knoten[k], p) <= KnotenToleranz)
                                return k;
                        }
                    }
                }

                knoten.Add(p);
                if (!raster.TryGetValue((cx, cy), out var cell))
                {
                    cell = new List<int>();
                    raster[(cx, cy)] = cell;
                }
                cell.Add(knoten.Count - 1);
                return knoten.Count - 1;
            }

            // Build an undirected graph; duplicate and zero-length edges are dropped.
            var nachbarn = new List<List<int>>();
            var kantenPunktiert = new Dictionary<(int, int), bool>();

            foreach (var kante in kanten)
            {
                int a = KnotenVon(kante.A);
                int b = KnotenVon(kante.B);

                while (nachbarn.Count < knoten.Count)
                    nachbarn.Add(new List<int>());

                if (a == b)
                    continue;

                var key = (Math.Min(a, b), Math.Max(a, b));
                if (kantenPunktiert.ContainsKey(key))
                    continue;

                kantenPunktiert[key] = kante.Gepunktet;
                nachbarn[a].Add(b);
                nachbarn[b].Add(a);
            }

            var besucht = new HashSet<(int, int)>();
            var roh = new List<(List<int> Knoten, bool Geschlossen)>();

            bool Besuche(int a, int b) => besucht.Add((Math.Min(a, b), Math.Max(a, b)));

            // Open chains: start at end points and branch points (degree != 2).
            for (int start = 0; start < knoten.Count; start++)
            {
                if (nachbarn[start].Count == 2 || nachbarn[start].Count == 0)
                    continue;

                foreach (int erster in nachbarn[start])
                {
                    if (!Besuche(start, erster))
                        continue;

                    var kette = new List<int> { start, erster };
                    int prev = start, cur = erster;

                    while (nachbarn[cur].Count == 2)
                    {
                        int next = nachbarn[cur][0] == prev ? nachbarn[cur][1] : nachbarn[cur][0];
                        if (!Besuche(cur, next))
                            break;

                        kette.Add(next);
                        prev = cur;
                        cur = next;
                    }

                    roh.Add((kette, false));
                }
            }

            // Whatever is left consists of closed rings (all nodes of degree 2).
            for (int start = 0; start < knoten.Count; start++)
            {
                if (nachbarn[start].Count != 2)
                    continue;

                int erster = nachbarn[start][0];
                if (!Besuche(start, erster))
                    continue;

                var kette = new List<int> { start, erster };
                int prev = start, cur = erster;

                while (true)
                {
                    int next = nachbarn[cur][0] == prev ? nachbarn[cur][1] : nachbarn[cur][0];
                    if (!Besuche(cur, next))
                        break;

                    if (next == start)
                        break;

                    kette.Add(next);
                    prev = cur;
                    cur = next;
                }

                roh.Add((kette, true));
            }

            // Split at corners and convert into TrassenKette objects. A chain
            // counts as dotted (hidden) if most of its edges are dotted.
            var ergebnis = new List<TrassenKette>();

            foreach (var (kettenKnoten, geschlossen) in roh)
            {
                int punktiert = 0;
                int n = kettenKnoten.Count;
                int kantenZahl = geschlossen ? n : n - 1;

                for (int i = 0; i < kantenZahl; i++)
                {
                    int a = kettenKnoten[i];
                    int b = kettenKnoten[(i + 1) % n];
                    if (kantenPunktiert.TryGetValue((Math.Min(a, b), Math.Max(a, b)), out bool p) && p)
                        punktiert++;
                }

                bool gepunktet = punktiert * 2 > kantenZahl;
                var punkte = kettenKnoten.Select(k => knoten[k]).ToList();

                foreach (var (teil, teilGeschlossen) in TeileAnKnicken(punkte, geschlossen))
                {
                    var kette = ErzeugeKette(ergebnis.Count, teil, teilGeschlossen, gepunktet);
                    if (kette != null && kette.Gesamtlaenge >= 3.0)
                        ergebnis.Add(kette);
                }
            }

            return ergebnis;
        }

        // Splits a point list at sharp corners. A closed ring without corners
        // stays closed; otherwise it is opened at the first corner.
        private static List<(List<PointD>, bool)> TeileAnKnicken(List<PointD> punkte, bool geschlossen)
        {
            // Remove duplicate consecutive points.
            var pts = new List<PointD>();
            foreach (var p in punkte)
            {
                if (pts.Count == 0 || Geo.Dist(pts[^1], p) > 0.01)
                    pts.Add(p);
            }

            if (geschlossen && pts.Count > 1 && Geo.Dist(pts[0], pts[^1]) <= 0.01)
                pts.RemoveAt(pts.Count - 1);

            int n = pts.Count;
            var result = new List<(List<PointD>, bool)>();

            if (n < 2)
                return result;

            double grenze = Math.Cos(Geo.DegToRad(EckWinkelGrad));

            bool IstKnick(int i)
            {
                PointD a = pts[(i - 1 + n) % n];
                PointD b = pts[i];
                PointD c = pts[(i + 1) % n];
                return b.Sub(a).Unit().Dot(c.Sub(b).Unit()) < grenze;
            }

            if (geschlossen && n >= 3)
            {
                var knicke = Enumerable.Range(0, n).Where(IstKnick).ToList();

                if (knicke.Count == 0)
                {
                    result.Add((pts, true));
                    return result;
                }

                // Start at the first corner and walk once around the ring.
                int s0 = knicke[0];
                var ring = Enumerable.Range(0, n + 1).Select(i => pts[(s0 + i) % n]).ToList();
                var knickSet = new HashSet<int>(knicke.Select(k => (k - s0 + n) % n));
                SplitOffen(ring, knickSet, result);
                return result;
            }

            var innen = new HashSet<int>(Enumerable.Range(1, Math.Max(0, n - 2)).Where(IstKnick));
            SplitOffen(pts, innen, result);
            return result;
        }

        // Splits an open point list at the given corner indices.
        private static void SplitOffen(List<PointD> pts, HashSet<int> knicke, List<(List<PointD>, bool)> result)
        {
            var aktuell = new List<PointD> { pts[0] };

            for (int i = 1; i < pts.Count; i++)
            {
                aktuell.Add(pts[i]);

                if (knicke.Contains(i) && i < pts.Count - 1)
                {
                    result.Add((aktuell, false));
                    aktuell = new List<PointD> { pts[i] };
                }
            }

            if (aktuell.Count >= 2)
                result.Add((aktuell, false));
        }

        // Creates a chain and precomputes its cumulative arc lengths.
        private static TrassenKette? ErzeugeKette(int id, List<PointD> pts, bool geschlossen, bool gepunktet)
        {
            var rand = new PathD(pts);
            if (geschlossen)
                rand.Add(pts[0]);

            if (rand.Count < 2)
                return null;

            var laenge = new double[rand.Count];
            for (int i = 1; i < rand.Count; i++)
                laenge[i] = laenge[i - 1] + Geo.Dist(rand[i - 1], rand[i]);

            return new TrassenKette
            {
                Id = id,
                Rand = rand,
                Geschlossen = geschlossen,
                Gepunktet = gepunktet,
                Laenge = laenge
            };
        }

        // All edges of all chains, tagged with the chain id (for the spatial grid).
        private static List<(PointD, PointD, int)> KettenSegmente(List<TrassenKette> ketten)
        {
            var segs = new List<(PointD, PointD, int)>();
            foreach (var k in ketten)
            {
                for (int i = 1; i < k.Rand.Count; i++)
                    segs.Add((k.Rand[i - 1], k.Rand[i], k.Id));
            }
            return segs;
        }

        // ---------------------------------------------------------
        // 2. ESTIMATE THE ROADBED WIDTH
        //
        // Rays are cast perpendicular from every edge; hits on
        // parallel edges are collected in a 0.5 mm histogram weighted
        // by edge length. The most frequent distance wins and is
        // refined by averaging all samples within ±1 mm.
        // ---------------------------------------------------------
        private static double SchaetzeBreite(List<TrassenKette> ketten, SegmentGrid grid)
        {
            var histogramm = new Dictionary<int, double>();
            var proben = new List<(double D, double W)>();

            foreach (var k in ketten)
            {
                for (int i = 1; i < k.Rand.Count; i++)
                {
                    PointD a = k.Rand[i - 1];
                    PointD b = k.Rand[i];
                    double len = Geo.Dist(a, b);
                    if (len < 2.0)
                        continue;

                    PointD t = b.Sub(a).Unit();
                    PointD n = t.Perp();
                    PointD m = Geo.Lerp(a, b, 0.5);

                    foreach (int sgn in new[] { 1, -1 })
                    {
                        foreach (var (d, idx) in grid.RayHits(m, n.Mul(sgn), 300.0))
                        {
                            if (d < 20.0)
                                continue;

                            var (sa, sb, _) = grid.Segments[idx];
                            if (Math.Abs(sb.Sub(sa).Unit().Cross(t)) > 0.03)
                                continue;

                            int key = (int)Math.Round(d * 2.0);
                            histogramm[key] = histogramm.GetValueOrDefault(key) + len;
                            proben.Add((d, len));
                        }
                    }
                }
            }

            if (histogramm.Count == 0)
                return 0.0;

            double modus = histogramm.MaxBy(kv => kv.Value).Key / 2.0;

            double summe = 0, gewicht = 0;
            foreach (var (d, w) in proben)
            {
                if (Math.Abs(d - modus) <= 1.0)
                {
                    summe += d * w;
                    gewicht += w;
                }
            }

            return Math.Round(gewicht > 0 ? summe / gewicht : modus, 1);
        }

        // ---------------------------------------------------------
        // 3. DETERMINE THE ROADBED SIDE
        //
        // Sampled every 10 mm along the chain. On the correct side
        // there is a parallel opposite edge exactly one width away
        // (2 votes), and the track itself is closer (1 vote).
        // Returns +1 (left), -1 (right) or 0 (undecided).
        // ---------------------------------------------------------
        private static int BestimmeSeite(TrassenKette kette, double breite, SegmentGrid trassen, SegmentGrid gleis)
        {
            double links = 0, rechts = 0;
            double L = kette.Gesamtlaenge;
            int proben = Math.Max(3, (int)(L / 10.0));

            for (int i = 0; i < proben; i++)
            {
                double u = L * (i + 0.5) / proben;
                var loc = kette.Locate(u);
                PointD p = TrassenKette.PointAt(kette.Rand, loc);
                PointD t = kette.TangentAt(u);
                PointD n = t.Perp();

                foreach (int sgn in new[] { 1, -1 })
                {
                    bool partner = trassen
                        .RayHits(p, n.Mul(sgn), breite + 2.0)
                        .Any(hit =>
                        {
                            if (Math.Abs(hit.T - breite) > 1.5)
                                return false;

                            var (a, b, _) = trassen.Segments[hit.Index];
                            return Math.Abs(b.Sub(a).Unit().Cross(t)) < 0.05;
                        });

                    if (partner)
                    {
                        if (sgn > 0) links += 2;
                        else rechts += 2;
                    }
                }

                double gl = ErsterTreffer(gleis, p, n, breite);
                double gr = ErsterTreffer(gleis, p, n.Mul(-1), breite);

                if (gl < gr) links += 1;
                else if (gr < gl) rechts += 1;
            }

            if (Math.Abs(links - rechts) < 0.5)
                return 0;

            return links > rechts ? 1 : -1;
        }

        // Distance to the nearest hit along the ray (ignoring hits closer than 0.5 mm).
        private static double ErsterTreffer(SegmentGrid grid, PointD p, PointD dir, double maxDist)
        {
            double best = double.PositiveInfinity;
            foreach (var (t, _) in grid.RayHits(p, dir, maxDist))
            {
                if (t > 0.5 && t < best)
                    best = t;
            }
            return best;
        }

        // ---------------------------------------------------------
        // OFFSET LINE (point i corresponds to point i of the edge)
        //
        // Each vertex is moved along the bisector of its adjacent
        // edge normals; the miter factor keeps the offset distance
        // correct in bends (clamped for very sharp corners).
        // ---------------------------------------------------------
        private static PathD Versatz(PathD rand, bool geschlossen, double abstand)
        {
            int n = rand.Count;
            int m = geschlossen ? n - 1 : n;
            var result = new PathD(n);

            for (int i = 0; i < m; i++)
            {
                PointD? vor = null, nach = null;

                if (i > 0) vor = rand[i].Sub(rand[i - 1]).Unit();
                else if (geschlossen) vor = rand[0].Sub(rand[m - 1]).Unit();

                if (i < n - 1) nach = rand[i + 1].Sub(rand[i]).Unit();

                PointD normale;
                double faktor = 1.0;

                if (vor.HasValue && nach.HasValue)
                {
                    PointD n1 = vor.Value.Perp();
                    PointD n2 = nach.Value.Perp();
                    normale = n1.Add(n2).Unit();
                    double c = normale.Dot(n1);
                    faktor = 1.0 / Math.Max(0.5, c);
                }
                else
                {
                    normale = (vor ?? nach!.Value).Perp();
                }

                result.Add(rand[i].Add(normale.Mul(abstand * faktor)));
            }

            if (geschlossen)
                result.Add(result[0]);

            return result;
        }

        // ---------------------------------------------------------
        // 4. READ THE HEIGHT MARKERS
        //
        // A WinTrack marker is a text with the height plus a "T"
        // drawn from three lines. The tip of the stem is used as the
        // marker position; without the symbol the text position is
        // used instead.
        // ---------------------------------------------------------
        private static List<HoehenMarke> LeseHoehenmarken(TrackModel model, SegmenterSettings settings)
        {
            var marken = new List<HoehenMarke>();
            var linien = model.Lines
                .Where(l => model.ColorOf(l) == settings.HoehenFarbe)
                .Select(l => (A: new PointD(l.P1.X, l.P1.Y), B: new PointD(l.P2.X, l.P2.Y)))
                .ToList();

            foreach (var text in model.Texts.Where(t => model.ColorOf(t) == settings.HoehenFarbe))
            {
                string wert = (text.Value ?? string.Empty).Trim().Replace(',', '.');
                if (!double.TryParse(wert, NumberStyles.Float, CultureInfo.InvariantCulture, out double hoehe))
                    continue;

                var ort = new PointD(text.Location.X, text.Location.Y);
                PointD position = ort;

                // Find the junction of the "T" near the text.
                PointD? knoten = null;
                double best = 12.0;
                foreach (var (a, b) in linien)
                {
                    foreach (var p in new[] { a, b })
                    {
                        double d = Geo.Dist(p, ort);
                        if (d < best)
                        {
                            best = d;
                            knoten = p;
                        }
                    }
                }

                if (knoten.HasValue)
                {
                    var richtungen = new List<PointD>();
                    foreach (var (a, b) in linien)
                    {
                        if (Geo.Dist(a, knoten.Value) < 0.1) richtungen.Add(b.Sub(a));
                        else if (Geo.Dist(b, knoten.Value) < 0.1) richtungen.Add(a.Sub(b));
                    }

                    // The stem is the direction without an opposite counterpart
                    // (the two halves of the cross bar point in opposite directions).
                    var stiel = richtungen.FirstOrDefault(d =>
                        !richtungen.Any(o => d.Unit().Dot(o.Unit()) < -0.95));

                    position = richtungen.Count > 0 && stiel.Len() > 0
                        ? knoten.Value.Add(stiel)
                        : knoten.Value;
                }

                marken.Add(new HoehenMarke { Position = position, Hoehe = hoehe });
            }

            return marken;
        }

        // ---------------------------------------------------------
        // 4b. PROJECT A POINT ONTO A CHAIN'S CENTRE LINE
        //
        // Returns the distance and the corresponding arc length u
        // (measured along the edge, since the lines are index-aligned).
        // ---------------------------------------------------------
        private static (double Dist, double U) ProjiziereAufMitte(TrassenKette k, PointD p)
        {
            double best = double.PositiveInfinity, bestU = 0;
            var mitte = k.Mittellinie;

            for (int i = 1; i < mitte.Count; i++)
            {
                double d = Geo.DistToSegment(p, mitte[i - 1], mitte[i], out double t);
                if (d < best)
                {
                    best = d;
                    bestU = k.Laenge[i - 1] + t * (k.Laenge[i] - k.Laenge[i - 1]);
                }
            }

            return (best, bestU);
        }

        // ---------------------------------------------------------
        // 4c. INTERPOLATE HEIGHTS ACROSS THE TRACK NETWORK
        //
        // Nodes placed every 50 mm along all centre lines form a
        // graph. Edges connect: neighbouring nodes on the same line,
        // the coinciding centre lines derived from both edges of one
        // roadbed, and tangential connections (turnouts). Height
        // markers are fixed values; the remaining nodes are
        // interpolated harmonically, which along a plain track is a
        // linear ramp. Crossing tracks (bridges) are not connected
        // because their directions differ.
        // ---------------------------------------------------------
        private sealed class HoehenKnoten
        {
            public TrassenKette Kette = null!;
            public double U;
            public PointD P;
            public PointD T;
            public bool Fest;
            public double H = double.NaN;
            public List<(int Nachbar, double Gewicht)> Kanten = new();
        }

        private static void OrdneHoehenZu(TrassenNetz netz)
        {
            var aktive = netz.Ketten.Where(k => k.Seite != 0 && k.Mittellinie.Count > 1).ToList();
            var fest = aktive.ToDictionary(k => k, _ => new List<(double U, double H)>());

            // Assign each marker to the nearest centre line.
            foreach (var marke in netz.Marken)
            {
                var abstaende = aktive
                    .Select(k => (Kette: k, Proj: ProjiziereAufMitte(k, marke.Position)))
                    .ToList();

                if (abstaende.Count == 0)
                    continue;

                double dmin = abstaende.Min(a => a.Proj.Dist);
                if (dmin > MaxMarkenAbstand)
                    continue;

                // The second edge of the same roadbed (same centre line) gets the height too.
                foreach (var (kette, proj) in abstaende.Where(a => a.Proj.Dist <= dmin + 3.0))
                    fest[kette].Add((proj.U, marke.Hoehe));

                marke.Zugeordnet = true;
            }

            int ohne = netz.Marken.Count(m => !m.Zugeordnet);
            if (ohne > 0)
                netz.Hinweise.Add($"{ohne} Höhenmarke(n) konnten keiner Trasse zugeordnet werden.");

            if (fest.Values.All(l => l.Count == 0))
                return;

            // Create the nodes: regular samples plus one node per marker.
            const double Abstand = 50.0;
            var knoten = new List<HoehenKnoten>();
            var kettenKnoten = new Dictionary<TrassenKette, List<int>>();

            foreach (var k in aktive)
            {
                double L = k.Gesamtlaenge;
                var us = new List<(double U, double H, bool Fest)>();

                int n = Math.Max(1, (int)Math.Ceiling(L / Abstand));
                for (int i = 0; i <= n; i++)
                {
                    if (i == n && k.Geschlossen)
                        break;
                    us.Add((L * i / n, double.NaN, false));
                }

                foreach (var (u, h) in fest[k])
                    us.Add((u, h, true));

                us = us.OrderBy(x => x.U).ThenByDescending(x => x.Fest).ToList();

                var liste = new List<int>();
                foreach (var (u, h, istFest) in us)
                {
                    // Free nodes too close to a fixed node are dropped; coinciding
                    // fixed nodes are averaged.
                    if (liste.Count > 0 && u - knoten[liste[^1]].U < 1.0)
                    {
                        var letzter = knoten[liste[^1]];
                        if (istFest && letzter.Fest)
                            letzter.H = (letzter.H + h) / 2.0;
                        else if (istFest)
                        {
                            letzter.Fest = true;
                            letzter.H = h;
                        }
                        continue;
                    }

                    var loc = k.Locate(u);
                    knoten.Add(new HoehenKnoten
                    {
                        Kette = k,
                        U = u,
                        P = TrassenKette.PointAt(k.Mittellinie, loc),
                        T = k.Mittellinie[loc.Index + 1].Sub(k.Mittellinie[loc.Index]).Unit(),
                        Fest = istFest,
                        H = istFest ? h : double.NaN
                    });
                    liste.Add(knoten.Count - 1);
                }

                kettenKnoten[k] = liste;
            }

            void Verbinde(int a, int b, double gewicht)
            {
                knoten[a].Kanten.Add((b, gewicht));
                knoten[b].Kanten.Add((a, gewicht));
            }

            // Edges along each line, weighted by inverse distance.
            foreach (var (k, liste) in kettenKnoten)
            {
                for (int i = 1; i < liste.Count; i++)
                    Verbinde(liste[i - 1], liste[i], 1.0 / Math.Max(1.0, knoten[liste[i]].U - knoten[liste[i - 1]].U));

                if (k.Geschlossen && liste.Count > 2)
                {
                    double du = k.Gesamtlaenge - knoten[liste[^1]].U + knoten[liste[0]].U;
                    Verbinde(liste[^1], liste[0], 1.0 / Math.Max(1.0, du));
                }
            }

            // Spatial grid of the nodes for neighbourhood queries.
            const double Zelle = 25.0;
            var raster = new Dictionary<(int, int), List<int>>();
            for (int i = 0; i < knoten.Count; i++)
            {
                var key = ((int)Math.Floor(knoten[i].P.x / Zelle), (int)Math.Floor(knoten[i].P.y / Zelle));
                if (!raster.TryGetValue(key, out var list))
                    raster[key] = list = new List<int>();
                list.Add(i);
            }

            IEnumerable<int> Nahe(PointD p, double r)
            {
                int x0 = (int)Math.Floor((p.x - r) / Zelle), x1 = (int)Math.Floor((p.x + r) / Zelle);
                int y0 = (int)Math.Floor((p.y - r) / Zelle), y1 = (int)Math.Floor((p.y + r) / Zelle);
                for (int x = x0; x <= x1; x++)
                    for (int y = y0; y <= y1; y++)
                        if (raster.TryGetValue((x, y), out var list))
                            foreach (int j in list)
                                if (Geo.Dist(knoten[j].P, p) <= r)
                                    yield return j;
            }

            // Coinciding centre lines (within 3 mm, parallel) and tangential
            // connections of chain ends (turnouts, within half a roadbed width).
            for (int i = 0; i < knoten.Count; i++)
            {
                var a = knoten[i];
                bool istEnde = !a.Kette.Geschlossen &&
                               (a.U < 1e-6 || a.U > a.Kette.Gesamtlaenge - 1e-6);

                double radius = istEnde ? netz.Breite / 2.0 : 3.0;
                int bester = -1;
                double besterAbstand = double.MaxValue;

                foreach (int j in Nahe(a.P, Math.Max(radius, Abstand / 2.0 + 3.0)))
                {
                    var b = knoten[j];
                    if (ReferenceEquals(b.Kette, a.Kette) || Math.Abs(a.T.Cross(b.T)) > (istEnde ? 0.3 : 0.1))
                        continue;

                    // Lateral distance only; nodes on parallel lines are staggered.
                    double quer = Math.Abs(b.P.Sub(a.P).Cross(a.T));
                    if (quer > radius)
                        continue;

                    double d = Geo.Dist(a.P, b.P);
                    if (!istEnde && d <= Abstand / 2.0 + 3.0)
                    {
                        Verbinde(i, j, 1.0 / Math.Max(1.0, d));
                    }
                    else if (istEnde && d < besterAbstand)
                    {
                        besterAbstand = d;
                        bester = j;
                    }
                }

                if (bester >= 0)
                    Verbinde(i, bester, 1.0 / Math.Max(1.0, besterAbstand));
            }

            // Initial values by breadth-first search from the fixed nodes, then
            // successive over-relaxation (SOR, omega = 1.8) until converged.
            // Components without any marker keep NaN (height unknown).
            var queue = new Queue<int>(Enumerable.Range(0, knoten.Count).Where(i => knoten[i].Fest));
            while (queue.Count > 0)
            {
                int i = queue.Dequeue();
                foreach (var (j, _) in knoten[i].Kanten)
                {
                    if (double.IsNaN(knoten[j].H))
                    {
                        knoten[j].H = knoten[i].H;
                        queue.Enqueue(j);
                    }
                }
            }

            for (int iteration = 0; iteration < 5000; iteration++)
            {
                double maxAenderung = 0;

                foreach (var kn in knoten)
                {
                    if (kn.Fest || double.IsNaN(kn.H))
                        continue;

                    double summe = 0, gewicht = 0;
                    foreach (var (j, w) in kn.Kanten)
                    {
                        summe += w * knoten[j].H;
                        gewicht += w;
                    }

                    double neu = kn.H + 1.8 * (summe / gewicht - kn.H);
                    maxAenderung = Math.Max(maxAenderung, Math.Abs(neu - kn.H));
                    kn.H = neu;
                }

                if (maxAenderung < 0.001)
                    break;
            }

            foreach (var (k, liste) in kettenKnoten)
            {
                k.Hoehenprofil.Clear();
                foreach (int i in liste)
                {
                    if (!double.IsNaN(knoten[i].H))
                        k.Hoehenprofil.Add((knoten[i].U, knoten[i].H));
                }
            }
        }

        // ---------------------------------------------------------
        // 5. SPLIT THE BANDS INTO SHORT PIECES
        //
        // Each piece is the polygon between an edge section and the
        // matching section of the opposite edge. Consecutive pieces
        // share their end points exactly, so the union joins them
        // seamlessly.
        // ---------------------------------------------------------
        private static void BaueStuecke(TrassenNetz netz)
        {
            foreach (var k in netz.Ketten.Where(k => k.Seite != 0))
            {
                double L = k.Gesamtlaenge;
                int anzahl = Math.Max(1, (int)Math.Round(L / StueckLaenge));

                for (int j = 0; j < anzahl; j++)
                {
                    double u0 = L * j / anzahl;
                    double u1 = L * (j + 1) / anzahl;

                    var rand = k.SubPath(k.Rand, u0, u1);
                    var gegen = k.SubPath(k.Gegenrand, u0, u1);

                    var polygon = new PathD(rand);
                    for (int i = gegen.Count - 1; i >= 0; i--)
                        polygon.Add(gegen[i]);

                    if (!Clipper.IsPositive(polygon))
                        polygon.Reverse();

                    var hoehen = new[] { u0, (u0 + u1) / 2.0, u1 }
                        .Select(k.HoeheBei)
                        .Where(h => !double.IsNaN(h))
                        .ToList();

                    netz.Stuecke.Add(new TrassenStueck
                    {
                        Id = netz.Stuecke.Count,
                        KetteId = k.Id,
                        Index = j,
                        Polygon = polygon,
                        Mitte = k.SubPath(k.Mittellinie, u0, u1),
                        Box = Clipper.GetBounds(polygon),
                        HoeheMin = hoehen.Count > 0 ? hoehen.Min() : double.NaN,
                        HoeheMax = hoehen.Count > 0 ? hoehen.Max() : double.NaN
                    });
                }
            }
        }

        // ---------------------------------------------------------
        // 5b. MERGE PIECES INTO AREAS, RESPECTING HEIGHTS
        //
        // Touching or overlapping pieces belong together if their
        // heights match ("merge" edge), otherwise they conflict
        // ("conflict" edge). An area grows from a seed piece and
        // never accepts a piece that conflicts with a piece already
        // in the area. Bridges and ramps above other tracks are thus
        // never fused into one board. Each area is then unioned and
        // small gaps are closed by a morphological closing
        // (offset outwards, then inwards by half the gap width).
        // ---------------------------------------------------------
        private static void BildeFlaechen(TrassenNetz netz, SegmenterSettings settings)
        {
            var stuecke = netz.Stuecke;
            int n = stuecke.Count;
            if (n == 0)
                return;

            double luecke = settings.LueckenSchliessen ? Math.Max(0.0, settings.MaxLuecke) : 0.0;
            double aufweitung = Math.Max(luecke / 2.0, 0.05) + 0.01;

            // Pieces grown by half the gap, so that pieces up to the gap width
            // apart count as touching.
            var aufgeweitet = stuecke
                .Select(s => Clipper.InflatePaths(
                    new PathsD { s.Polygon }, aufweitung, JoinType.Miter, EndType.Polygon, 2.0, Geo.Precision))
                .ToArray();

            var verbinden = Enumerable.Range(0, n).Select(_ => new List<int>()).ToArray();
            var konflikt = Enumerable.Range(0, n).Select(_ => new List<int>()).ToArray();

            // Sweep over pieces sorted by x to find overlapping pairs quickly.
            var reihenfolge = Enumerable.Range(0, n).OrderBy(i => stuecke[i].Box.left).ToArray();
            var knapp = new List<(PointD Ort, double Diff)>();

            for (int ii = 0; ii < n; ii++)
            {
                int i = reihenfolge[ii];
                var bi = stuecke[i].Box;

                for (int jj = ii + 1; jj < n; jj++)
                {
                    int j = reihenfolge[jj];
                    var bj = stuecke[j].Box;

                    if (bj.left > bi.right + 2 * aufweitung)
                        break;

                    if (bj.top > bi.bottom + 2 * aufweitung || bi.top > bj.bottom + 2 * aufweitung)
                        continue;

                    var schnitt = Clipper.Intersect(aufgeweitet[i], aufgeweitet[j], FillRule.NonZero, Geo.Precision);
                    if (Math.Abs(Clipper.Area(schnitt)) < 0.01)
                        continue;

                    if (HoehenPassen(stuecke[i], stuecke[j], settings))
                    {
                        verbinden[i].Add(j);
                        verbinden[j].Add(i);
                    }
                    else
                    {
                        konflikt[i].Add(j);
                        konflikt[j].Add(i);

                        double diff = Math.Max(
                            stuecke[i].HoeheMin - stuecke[j].HoeheMax,
                            stuecke[j].HoeheMin - stuecke[i].HoeheMax);

                        if (diff < KnappeHoehe)
                            knapp.Add((Clipper.GetBounds(schnitt).MidPoint(), diff));
                    }
                }
            }

            // Report stacked roadbeds with suspiciously little height difference
            // (at most five locations, at least 300 mm apart).
            var gemeldet = new List<PointD>();
            foreach (var (ort, diff) in knapp.OrderBy(k => k.Diff))
            {
                if (gemeldet.Any(g => Geo.Dist(g, ort) < 300.0))
                    continue;

                gemeldet.Add(ort);
                if (gemeldet.Count <= 5)
                {
                    netz.Hinweise.Add(
                        $"Trassen überlappen bei nur {diff:F0} mm Höhenunterschied " +
                        $"(bei X={ort.x:F0}, Y={ort.y:F0}) – bitte Höhenangaben prüfen.");
                }
            }

            // Grow the areas (breadth-first), starting with the lowest pieces.
            var start = Enumerable.Range(0, n)
                .OrderBy(i => double.IsNaN(stuecke[i].HoeheMin) ? double.MaxValue : stuecke[i].HoeheMin)
                .ThenBy(i => i);

            int flaechen = 0;
            foreach (int seed in start)
            {
                if (stuecke[seed].FlaecheId >= 0)
                    continue;

                int fid = flaechen++;
                stuecke[seed].FlaecheId = fid;
                var queue = new Queue<int>();
                queue.Enqueue(seed);

                while (queue.Count > 0)
                {
                    int x = queue.Dequeue();
                    foreach (int y in verbinden[x])
                    {
                        if (stuecke[y].FlaecheId >= 0)
                            continue;

                        if (konflikt[y].Any(c => stuecke[c].FlaecheId == fid))
                            continue;

                        stuecke[y].FlaecheId = fid;
                        queue.Enqueue(y);
                    }
                }
            }

            for (int fid = 0; fid < flaechen; fid++)
            {
                var mitglieder = stuecke.Where(s => s.FlaecheId == fid).ToList();
                var flaeche = new TrassenFlaeche { Id = fid };

                var polys = new PathsD(mitglieder.Select(s => s.Polygon));
                var vereinigt = Geo.Flatten(Geo.BooleanParts(ClipType.Union, polys, new PathsD()));

                if (luecke > 0)
                {
                    vereinigt = Clipper.InflatePaths(
                        vereinigt, luecke / 2.0, JoinType.Round, EndType.Polygon, 2.0, Geo.Precision, 0.05);
                    vereinigt = Clipper.InflatePaths(
                        vereinigt, -luecke / 2.0, JoinType.Round, EndType.Polygon, 2.0, Geo.Precision, 0.05);
                }

                foreach (var teil in Geo.BooleanParts(ClipType.Union, vereinigt, new PathsD()))
                {
                    if (Geo.Area(teil) >= 10.0)
                        flaeche.Teile.Add(teil);
                }

                var hoehen = mitglieder
                    .SelectMany(s => new[] { s.HoeheMin, s.HoeheMax })
                    .Where(h => !double.IsNaN(h))
                    .ToList();

                if (hoehen.Count > 0)
                {
                    flaeche.HoeheMin = hoehen.Min();
                    flaeche.HoeheMax = hoehen.Max();
                }

                flaeche.Mittellinien.AddRange(MittellinienDerFlaeche(netz, fid));
                netz.Flaechen.Add(flaeche);
            }

            // Drop areas that consisted of tiny fragments only.
            netz.Flaechen.RemoveAll(f => f.Teile.Count == 0);
        }

        // Two pieces are compatible if heights are ignored, unknown, or their
        // height ranges overlap within the tolerance.
        private static bool HoehenPassen(TrassenStueck a, TrassenStueck b, SegmenterSettings settings)
        {
            if (!settings.HoehenBeruecksichtigen)
                return true;

            if (double.IsNaN(a.HoeheMin) || double.IsNaN(b.HoeheMin))
                return true;

            double tol = settings.HoehenToleranz;
            return a.HoeheMin - tol <= b.HoeheMax && b.HoeheMin - tol <= a.HoeheMax;
        }

        // Centre lines inside one area: maximal runs of consecutive pieces of
        // the same chain that belong to the area.
        private static IEnumerable<TrassenMittellinie> MittellinienDerFlaeche(TrassenNetz netz, int fid)
        {
            foreach (var gruppe in netz.Stuecke.GroupBy(s => s.KetteId))
            {
                var kette = netz.Ketten.First(k => k.Id == gruppe.Key);
                var liste = gruppe.OrderBy(s => s.Index).ToList();

                if (liste.All(s => s.FlaecheId == fid))
                {
                    yield return new TrassenMittellinie
                    {
                        Punkte = Verkette(liste),
                        Geschlossen = kette.Geschlossen
                    };
                    continue;
                }

                // For closed chains start at the first change of area so that a
                // run is not split at the arbitrary start of the chain.
                int start = 0;
                if (kette.Geschlossen)
                {
                    start = Enumerable.Range(0, liste.Count)
                        .First(i => liste[i].FlaecheId != liste[(i - 1 + liste.Count) % liste.Count].FlaecheId);
                }

                var lauf = new List<TrassenStueck>();
                for (int i = 0; i < liste.Count; i++)
                {
                    var s = liste[(start + i) % liste.Count];
                    if (s.FlaecheId == fid)
                    {
                        lauf.Add(s);
                        continue;
                    }

                    if (lauf.Count > 0)
                        yield return new TrassenMittellinie { Punkte = Verkette(lauf) };

                    lauf = new List<TrassenStueck>();
                }

                if (lauf.Count > 0)
                    yield return new TrassenMittellinie { Punkte = Verkette(lauf) };
            }
        }

        // Concatenates the centre line sections of consecutive pieces.
        private static PathD Verkette(List<TrassenStueck> stuecke)
        {
            var result = new PathD();
            foreach (var s in stuecke)
            {
                foreach (var p in s.Mitte)
                {
                    if (result.Count == 0 || Geo.Dist(result[^1], p) > 1e-6)
                        result.Add(p);
                }
            }
            return result;
        }
    }
}
