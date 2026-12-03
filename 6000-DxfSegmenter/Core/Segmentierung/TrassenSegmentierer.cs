using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Clipper2Lib;
using DxfSegmenter.Core.Trassen;

namespace DxfSegmenter.Core.Segmentierung
{
    /// <summary>
    /// Cuts the roadbed areas into pieces that fit onto a tile.
    /// </summary>
    /// <remarks>
    /// Cuts are always made perpendicular to a track centre line. Starting
    /// from an end of an area, the cut is pushed inwards as far as the
    /// separated piece still fits the usable tile area in its natural
    /// orientation. Cuts that do not separate the area (e.g. in the middle of
    /// a turnout), that would cross another track at an angle, or that would
    /// leave small remnants or thin webs are skipped. Rings (e.g. an oval) are
    /// opened first at a straight spot.
    /// </remarks>
    public static class TrassenSegmentierer
    {
        // Spacing of the candidate cut positions along the centre lines (mm).
        private const double StationsAbstand = 5.0;

        // Coarse scan uses every n-th station, then refines in single steps.
        private const int GrobSchritt = 4;

        // Width of the thin rectangle subtracted to perform a cut (mm).
        private const double Schnittbreite = 0.02;

        // A candidate cut position on a centre line.
        private sealed class Station
        {
            public PointD P;   // point on the centre line
            public PointD T;   // unit tangent (track direction)
            public int Linie;  // index of the centre line
            public int Index;  // position along that line
        }

        // A centre line resampled into stations.
        private sealed class Linie
        {
            public List<Station> Stationen = new();
            public bool Geschlossen;
        }

        // A part still waiting to be cut, with the stations that lie inside it.
        private sealed class Arbeitsteil
        {
            public PathsD Form = new();
            public List<Station> Stationen = new();
            public RectD Box;
        }

        // Parameters and lookup structures shared during one run.
        private sealed class Kontext
        {
            public double NutzBreite, NutzHoehe, MaxLaenge, Diagonale, Reichweite, MinRest, MaxStegVerlust, Breite;
            public List<Linie> Linien = new();
            public Trassen.SegmentGrid LinienRaster = null!;

            // Zones in which no cut may be placed (e.g. around the roadbed
            // joints when cutting the foam rubber); null = none.
            public PathsD? Sperrzonen;

            public bool Passt(PathsD form, out double winkel) =>
                Passpruefung.PasstAusgerichtet(form, NutzBreite, NutzHoehe, MaxLaenge, out winkel);
        }

        // Outcome of a trial cut: Ok = usable; NichtGetrennt = did not separate
        // the part; Ungueltig = geometrically impossible; ZuGross = separated
        // piece too large; Splitter = would create a remnant or thin web.
        private enum Ergebnis { Ok, NichtGetrennt, Ungueltig, ZuGross, Splitter }

        private sealed class Schnitt
        {
            public Ergebnis Status;
            public PathD Rechteck = new();  // thin rectangle that performs the cut
            public double Flaeche;          // area of the separated piece
        }

        // ---------------------------------------------------------
        // ENTRY POINT
        // ---------------------------------------------------------

        /// <summary>
        /// Segments all areas of the network. Segments are numbered in the
        /// order they are cut, which follows the track. Parts that cannot be
        /// cut small enough are returned with <see cref="Segment.ZuGross"/> set
        /// and reported in <paramref name="hinweise"/>. No cut is placed with
        /// its centre inside <paramref name="sperrzonen"/> (if given).
        /// </summary>
        public static List<Segment> Segmentiere(
            TrassenNetz netz,
            SegmenterSettings settings,
            List<string> hinweise,
            IProgress<string>? progress = null,
            CancellationToken ct = default,
            PathsD? sperrzonen = null)
        {
            var segmente = new List<Segment>();

            double b = settings.NutzBreite - 2.0 * Anordnung.Nester.Raster;
            double h = settings.NutzHoehe - 2.0 * Anordnung.Nester.Raster;
            double w = Math.Max(netz.Breite, 10.0);

            var ctx = new Kontext
            {
                NutzBreite = b,
                NutzHoehe = h,
                MaxLaenge = settings.MaxSegmentLaenge,
                Diagonale = Math.Sqrt(b * b + h * h),
                Reichweite = 4.0 * w,
                MinRest = 0.8 * w * w,
                MaxStegVerlust = 0.05 * w * w,
                Breite = w,
                Sperrzonen = sperrzonen is { Count: > 0 } ? sperrzonen : null
            };

            int fNr = 0;
            foreach (var flaeche in netz.Flaechen)
            {
                ct.ThrowIfCancellationRequested();
                progress?.Report($"Segmentiere Fläche {++fNr}/{netz.Flaechen.Count} …");

                ctx.Linien = BaueLinien(flaeche.Mittellinien);
                var alleStationen = ctx.Linien.SelectMany(l => l.Stationen).ToList();

                ctx.LinienRaster = new Trassen.SegmentGrid(
                    flaeche.Mittellinien
                        .SelectMany(m => m.Punkte.Zip(m.Punkte.Skip(1), (a, b) => (a, b, 0)))
                        .ToList());

                var stapel = new Stack<Arbeitsteil>();
                foreach (var teil in flaeche.Teile.AsEnumerable().Reverse())
                {
                    var box = Clipper.GetBounds(teil);
                    stapel.Push(new Arbeitsteil
                    {
                        Form = teil,
                        Box = box,
                        Stationen = alleStationen.Where(s => Enthaelt(box, teil, s.P)).ToList()
                    });
                }

                PointD? letzterSchnitt = null;
                int ersterDieserFlaeche = segmente.Count;

                while (stapel.Count > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    var teil = stapel.Pop();

                    if (ctx.Passt(teil.Form, out double passWinkel))
                    {
                        segmente.Add(NeuesSegment(teil.Form, flaeche, passWinkel, false));
                        continue;
                    }

                    var rest = Teile(teil, ctx, ref letzterSchnitt);

                    if (rest == null)
                    {
                        // Reported after numbering (see below) so the message
                        // can name the segment.
                        segmente.Add(NeuesSegment(teil.Form, flaeche, 0.0, true, QuerBreite(teil)));
                        continue;
                    }

                    // Process smaller parts first (stack = LIFO); the piece just
                    // cut off therefore gets the next number.
                    foreach (var r in rest.OrderByDescending(r => Geo.Area(r.Form)))
                        stapel.Push(r);
                }

                FasseZusammen(segmente, ersterDieserFlaeche, flaeche, ctx);
                GleicheAus(segmente, ersterDieserFlaeche, flaeche, ctx, alleStationen);

                progress?.Report($"Fläche {fNr}: {segmente.Count} Segmente");
            }

            for (int i = 0; i < segmente.Count; i++)
                segmente[i].Nummer = i + 1;

            MeldeZuGrosseTeile(segmente, settings, hinweise);

            return segmente;
        }

        // ---------------------------------------------------------
        // MERGE SHORT LEFTOVER PIECES WITH A NEIGHBOUR
        //
        // Cutting greedily from the ends leaves short remainders
        // where two cut sequences meet. Starting with the smallest
        // piece, every piece is joined with an adjacent piece of the
        // same area if the union still fits a tile and stays compact;
        // this removes unnecessary joints. Of several candidates the smallest
        // union wins, so that short pieces are absorbed first.
        // ---------------------------------------------------------

        // Pieces up to this length (fraction of the shorter tile side) are merge candidates.
        private const double KurzAnteil = 0.6;

        // Minimum share of its enclosing rectangle a merged piece must fill.
        private const double MinFuellgrad = 0.5;

        // Gap used to close the kerf between two adjacent pieces (mm).
        private const double FugenSchluss = 0.05;

        private static void FasseZusammen(List<Segment> segmente, int ab, TrassenFlaeche flaeche, Kontext ctx)
        {
            double kurzGrenze = KurzAnteil * Math.Min(ctx.NutzBreite, ctx.NutzHoehe);

            bool geaendert = true;
            while (geaendert)
            {
                geaendert = false;

                var kandidaten = Enumerable.Range(ab, segmente.Count - ab)
                    .Where(i => !segmente[i].ZuGross && Passpruefung.Abmessungen(segmente[i].Form).Lang <= kurzGrenze)
                    .OrderBy(i => segmente[i].Flaeche)
                    .ToList();

                foreach (int i in kandidaten)
                {
                    var a = segmente[i];
                    var aGross = Clipper.InflatePaths(a.Form, FugenSchluss, JoinType.Miter, EndType.Polygon, 20.0, Geo.Precision);
                    var aBox = Clipper.GetBounds(aGross);

                    int bestJ = -1;
                    PathsD? bestForm = null;
                    double bestWinkel = 0, bestFlaeche = double.MaxValue;

                    for (int j = ab; j < segmente.Count; j++)
                    {
                        var b = segmente[j];
                        if (j == i || b.ZuGross || b.Flaeche + a.Flaeche >= bestFlaeche)
                            continue;

                        var bBox = Clipper.GetBounds(b.Form);
                        if (bBox.left > aBox.right || bBox.right < aBox.left || bBox.top > aBox.bottom || bBox.bottom < aBox.top)
                            continue;

                        var bGross = Clipper.InflatePaths(b.Form, FugenSchluss, JoinType.Miter, EndType.Polygon, 20.0, Geo.Precision);

                        // Adjacent = the grown pieces overlap along the joint.
                        if (Geo.Area(Clipper.Intersect(aGross, bGross, FillRule.NonZero, Geo.Precision)) < 1.0)
                            continue;

                        var vereint = Clipper.InflatePaths(
                            Clipper.Union(aGross, bGross, FillRule.NonZero, Geo.Precision),
                            -FugenSchluss, JoinType.Miter, EndType.Polygon, 20.0, Geo.Precision);

                        if (Geo.BooleanParts(ClipType.Union, vereint, new PathsD()).Count != 1 ||
                            !ctx.Passt(vereint, out double winkel))
                            continue;

                        // Bulky shapes (e.g. an L of two tracks) nest badly and
                        // can cost a whole tile; keep such pieces separate.
                        var (lang, kurz) = Passpruefung.Abmessungen(vereint);
                        if (Geo.Area(vereint) < MinFuellgrad * lang * kurz)
                            continue;

                        bestJ = j;
                        bestForm = vereint;
                        bestWinkel = winkel;
                        bestFlaeche = a.Flaeche + b.Flaeche;
                    }

                    if (bestForm == null)
                        continue;

                    // The merged piece takes the earlier position so that the
                    // numbering still follows the track.
                    int bleibt = Math.Min(i, bestJ), weg = Math.Max(i, bestJ);
                    segmente[bleibt] = NeuesSegment(bestForm, flaeche, bestWinkel, false);
                    segmente.RemoveAt(weg);
                    geaendert = true;
                    break;
                }
            }
        }

        // ---------------------------------------------------------
        // REBALANCE SLIVERS THAT COULD NOT BE MERGED
        //
        // A sliver (shorter than SplitterAnteil * roadbed width) whose
        // union with every neighbour is too large for a tile stays
        // after FasseZusammen. It leaves no room for a connector and
        // is fiddly to handle. Here the sliver and one neighbour are
        // joined and cut again perpendicular to the track at the spot
        // that makes the smaller of the two new pieces as large as
        // possible. The number of pieces stays the same.
        // ---------------------------------------------------------

        // Pieces shorter than this multiple of the roadbed width count as slivers.
        private const double SplitterAnteil = 2.0;

        // A rebalanced split must make the smaller piece at least this much larger.
        private const double MinGewinn = 1.5;

        private static void GleicheAus(
            List<Segment> segmente, int ab, TrassenFlaeche flaeche, Kontext ctx, List<Station> alleStationen)
        {
            double splitterGrenze = SplitterAnteil * ctx.Breite;

            // Each successful step removes one sliver; the bound only guards against loops.
            for (int runde = 0; runde < segmente.Count; runde++)
            {
                var splitter = Enumerable.Range(ab, segmente.Count - ab)
                    .Where(i => !segmente[i].ZuGross && Passpruefung.Abmessungen(segmente[i].Form).Lang < splitterGrenze)
                    .OrderBy(i => segmente[i].Flaeche)
                    .ToList();

                bool geaendert = false;
                foreach (int i in splitter)
                {
                    if (VersucheAusgleich(segmente, ab, i, flaeche, ctx, alleStationen))
                    {
                        geaendert = true;
                        break;
                    }
                }

                if (!geaendert)
                    return;
            }
        }

        private static bool VersucheAusgleich(
            List<Segment> segmente, int ab, int i, TrassenFlaeche flaeche, Kontext ctx, List<Station> alleStationen)
        {
            var a = segmente[i];
            var aGross = Clipper.InflatePaths(a.Form, FugenSchluss, JoinType.Miter, EndType.Polygon, 20.0, Geo.Precision);
            var aBox = Clipper.GetBounds(aGross);
            var aMitte = Geo.Centroid(a.Form);

            PathsD? bestA = null, bestB = null;
            double bestWinkelA = 0, bestWinkelB = 0;
            double bestMin = Math.Max(ctx.MinRest, MinGewinn * a.Flaeche);
            int bestJ = -1;

            for (int j = ab; j < segmente.Count; j++)
            {
                var b = segmente[j];
                if (j == i || b.ZuGross)
                    continue;

                var bBox = Clipper.GetBounds(b.Form);
                if (bBox.left > aBox.right || bBox.right < aBox.left || bBox.top > aBox.bottom || bBox.bottom < aBox.top)
                    continue;

                var bGross = Clipper.InflatePaths(b.Form, FugenSchluss, JoinType.Miter, EndType.Polygon, 20.0, Geo.Precision);
                if (Geo.Area(Clipper.Intersect(aGross, bGross, FillRule.NonZero, Geo.Precision)) < 1.0)
                    continue;

                var vereint = Clipper.InflatePaths(
                    Clipper.Union(aGross, bGross, FillRule.NonZero, Geo.Precision),
                    -FugenSchluss, JoinType.Miter, EndType.Polygon, 20.0, Geo.Precision);
                if (Geo.BooleanParts(ClipType.Union, vereint, new PathsD()).Count != 1)
                    continue;

                var box = Clipper.GetBounds(vereint);
                foreach (var st in alleStationen.Where(s => s.Index % 2 == 0 && Enthaelt(box, vereint, s.P)))
                {
                    if (ctx.Sperrzonen != null && Geo.Inside(ctx.Sperrzonen, st.P))
                        continue;

                    PointD n = st.T.Perp();
                    double d1 = Geo.RayExit(vereint, st.P, n, ctx.Reichweite);
                    double d2 = Geo.RayExit(vereint, st.P, n.Mul(-1), ctx.Reichweite);
                    if (double.IsInfinity(d1) || double.IsInfinity(d2) || KreuztSchraeg(st, n, d1, d2, ctx))
                        continue;

                    var rechteck = Geo.ThinRect(st.P.Sub(n.Mul(d2 + 1.0)), st.P.Add(n.Mul(d1 + 1.0)), Schnittbreite);
                    var teile = Geo.BooleanParts(ClipType.Difference, vereint, new PathsD { rechteck })
                        .Where(t => Geo.Area(t) >= 1.0)
                        .ToList();
                    if (teile.Count != 2)
                        continue;

                    double kleiner = Math.Min(Geo.Area(teile[0]), Geo.Area(teile[1]));
                    if (kleiner <= bestMin)
                        continue;

                    if (HatSteg(teile[0], ctx) || HatSteg(teile[1], ctx) ||
                        !ctx.Passt(teile[0], out double w0) || !ctx.Passt(teile[1], out double w1))
                        continue;

                    // The piece nearer the old sliver keeps its place in the numbering.
                    bool tausch = Geo.Dist(Geo.Centroid(teile[1]), aMitte) < Geo.Dist(Geo.Centroid(teile[0]), aMitte);
                    bestA = tausch ? teile[1] : teile[0];
                    bestB = tausch ? teile[0] : teile[1];
                    bestWinkelA = tausch ? w1 : w0;
                    bestWinkelB = tausch ? w0 : w1;
                    bestMin = kleiner;
                    bestJ = j;
                }
            }

            if (bestJ < 0)
                return false;

            segmente[i] = NeuesSegment(bestA!, flaeche, bestWinkelA, false);
            segmente[bestJ] = NeuesSegment(bestB!, flaeche, bestWinkelB, false);
            return true;
        }

        // ---------------------------------------------------------
        // MESSAGE FOR PARTS THAT FIT NO TILE
        //
        // Names every such segment by number and size so the user can
        // find it in the track plan (where it is drawn hatched red).
        // ---------------------------------------------------------
        private static void MeldeZuGrosseTeile(List<Segment> segmente, SegmenterSettings settings, List<string> hinweise)
        {
            var zuGross = segmente.Where(s => s.ZuGross).ToList();
            if (zuGross.Count == 0)
                return;

            // At most 50 entries so the message box stays readable.
            const int MaxEintraege = 50;
            var liste = zuGross.Take(MaxEintraege).Select(s =>
            {
                var (lang, kurz) = Passpruefung.Abmessungen(s.Form);
                return $"Nr. {s.Nummer} ({lang:F0} × {kurz:F0} mm)";
            }).ToList();

            if (zuGross.Count > MaxEintraege)
                liste.Add($"… und {zuGross.Count - MaxEintraege} weitere");

            // Wide boards usually come from merged parallel tracks: cuts are
            // only made across the track, never lengthwise between tracks.
            double kachelKurz = Math.Min(settings.NutzBreite, settings.NutzHoehe);
            bool breit = settings.LueckenSchliessen && zuGross.Any(s => s.QuerBreite > kachelKurz);

            hinweise.Add(
                $"{zuGross.Count} Segment(e) ließen sich nicht kachelgerecht zerlegen und passen auf keine Kachel " +
                $"(Nutzbereich {settings.NutzBreite:F0} × {settings.NutzHoehe:F0} mm): " +
                string.Join(", ", liste) + ". " +
                "Im Gleisplan sind sie rot schraffiert. " +
                (breit
                    ? "Einige Teile sind breiter als die Kachel – meist ein Bahnhofsbereich, in dem mehrere " +
                      "parallele Gleise zu einem Brett zusammengefasst wurden. Abhilfe: In den Einstellungen " +
                      "„Lücken zwischen Trassen schließen“ ausschalten, dann bleibt jedes Gleis ein eigenes Brett."
                    : "Abhilfe: größeren Bauraum oder kleineren Randabstand einstellen oder die Trasse an " +
                      "dieser Stelle im Gleisplan ändern."));
        }

        // Median width of the part measured across the track at its stations
        // (distance between the two boundary crossings of the cut line).
        private static double QuerBreite(Arbeitsteil teil)
        {
            var breiten = new List<double>();
            int schritt = Math.Max(1, teil.Stationen.Count / 40);

            for (int i = 0; i < teil.Stationen.Count; i += schritt)
            {
                var st = teil.Stationen[i];
                PointD n = st.T.Perp();
                double d1 = Geo.RayExit(teil.Form, st.P, n, 1e6);
                double d2 = Geo.RayExit(teil.Form, st.P, n.Mul(-1), 1e6);

                if (!double.IsInfinity(d1) && !double.IsInfinity(d2))
                    breiten.Add(d1 + d2);
            }

            if (breiten.Count == 0)
                return 0.0;

            breiten.Sort();
            return breiten[breiten.Count / 2];
        }

        private static Segment NeuesSegment(PathsD form, TrassenFlaeche flaeche, double passWinkel, bool zuGross, double querBreite = 0.0) =>
            new Segment
            {
                FlaecheId = flaeche.Id,
                Form = form,
                Schwerpunkt = Geo.Centroid(form),
                Flaeche = Geo.Area(form),
                PassWinkel = passWinkel,
                ZuGross = zuGross,
                QuerBreite = querBreite,
                HoeheMin = flaeche.HoeheMin,
                HoeheMax = flaeche.HoeheMax
            };

        private static bool Enthaelt(RectD box, PathsD form, PointD p) =>
            p.x >= box.left && p.x <= box.right &&
            p.y >= box.top && p.y <= box.bottom &&
            Geo.Inside(form, p);

        // ---------------------------------------------------------
        // RESAMPLE THE CENTRE LINES INTO EVENLY SPACED STATIONS
        // ---------------------------------------------------------
        private static List<Linie> BaueLinien(List<TrassenMittellinie> mittellinien)
        {
            var linien = new List<Linie>();

            foreach (var m in mittellinien)
            {
                var pts = m.Punkte;
                if (pts.Count < 2)
                    continue;

                var linie = new Linie { Geschlossen = m.Geschlossen };
                double gesamt = 0;
                for (int i = 1; i < pts.Count; i++)
                    gesamt += Geo.Dist(pts[i - 1], pts[i]);

                double ende = m.Geschlossen ? gesamt - StationsAbstand / 2 : gesamt;
                int seg = 0;
                double segStart = 0;

                for (double u = 0; u <= ende; u += StationsAbstand)
                {
                    while (seg < pts.Count - 2 && segStart + Geo.Dist(pts[seg], pts[seg + 1]) < u)
                    {
                        segStart += Geo.Dist(pts[seg], pts[seg + 1]);
                        seg++;
                    }

                    double len = Geo.Dist(pts[seg], pts[seg + 1]);
                    double t = len > 1e-9 ? Math.Clamp((u - segStart) / len, 0, 1) : 0;

                    linie.Stationen.Add(new Station
                    {
                        P = Geo.Lerp(pts[seg], pts[seg + 1], t),
                        T = pts[seg + 1].Sub(pts[seg]).Unit(),
                        Linie = linien.Count,
                        Index = linie.Stationen.Count
                    });
                }

                if (linie.Stationen.Count >= 2)
                    linien.Add(linie);
            }

            return linien;
        }

        // ---------------------------------------------------------
        // PERFORM ONE CUT
        //
        // Tries all ends of the part and takes the largest piece that
        // fits. Falls back to opening a ring or halving the part;
        // returns null if nothing works.
        // ---------------------------------------------------------
        private static List<Arbeitsteil>? Teile(Arbeitsteil teil, Kontext ctx, ref PointD? letzterSchnitt)
        {
            var enden = FindeEnden(teil, ctx);

            // Prefer to continue where the last cut was made so that the
            // numbering follows the track.
            if (letzterSchnitt.HasValue)
            {
                var ls = letzterSchnitt.Value;
                enden = enden.OrderBy(e => Geo.Dist(e.Run[0].P, ls)).ToList();
            }

            Schnitt? bester = null;
            PointD besterOrt = default;

            foreach (var ende in enden)
            {
                var s = ScanneEnde(teil, ende.Run, ende.Richtung, ctx, out PointD ort);
                if (s == null)
                    continue;

                bool nahAmLetzten = letzterSchnitt.HasValue &&
                                    Geo.Dist(ende.Run[0].P, letzterSchnitt.Value) < 3.0 * ctx.Reichweite / 4.0;

                if (bester == null || s.Flaeche > bester.Flaeche)
                {
                    bester = s;
                    besterOrt = ort;
                }

                if (nahAmLetzten)
                    break;
            }

            if (bester != null)
            {
                letzterSchnitt = besterOrt;
                return Anwenden(teil, bester.Rechteck);
            }

            letzterSchnitt = null;

            if (Geo.HoleCount(teil.Form) > 0)
            {
                var geoeffnet = Oeffne(teil, ctx);
                if (geoeffnet != null)
                    return geoeffnet;
            }

            return Halbiere(teil, ctx);
        }

        private static List<(List<Station> Run, int Richtung)> FindeEnden(Arbeitsteil teil, Kontext ctx)
        {
            var enden = new List<(List<Station>, int)>();

            foreach (var gruppe in teil.Stationen.GroupBy(s => s.Linie))
            {
                var linie = ctx.Linien[gruppe.Key];
                var idx = gruppe.OrderBy(s => s.Index).ToList();

                var runs = new List<List<Station>>();
                foreach (var s in idx)
                {
                    if (runs.Count > 0 && runs[^1][^1].Index == s.Index - 1)
                        runs[^1].Add(s);
                    else
                        runs.Add(new List<Station> { s });
                }

                // Closed line: join the run across the start of the line.
                if (linie.Geschlossen && runs.Count > 1 &&
                    runs[0][0].Index == 0 &&
                    runs[^1][^1].Index == linie.Stationen.Count - 1)
                {
                    runs[^1].AddRange(runs[0]);
                    runs.RemoveAt(0);
                }

                if (linie.Geschlossen && runs.Count == 1 && runs[0].Count == linie.Stationen.Count)
                    continue;

                foreach (var run in runs.Where(r => r.Count >= 2))
                {
                    // A genuine end lies at the boundary of the part: a point
                    // 8 mm beyond it is outside. Ends inside the part (a
                    // diverging track starting in a turnout) are ignored.
                    var a = run[0];
                    if (!Geo.Inside(teil.Form, a.P.Sub(a.T.Mul(8.0))))
                        enden.Add((run, 1));

                    var z = run[^1];
                    if (!Geo.Inside(teil.Form, z.P.Add(z.T.Mul(8.0))))
                    {
                        var rev = new List<Station>(run);
                        rev.Reverse();
                        enden.Add((rev, -1));
                    }
                }
            }

            // Remove duplicate ends (both edges of one roadbed yield the same centre line).
            var eindeutig = new List<(List<Station>, int)>();
            foreach (var e in enden)
            {
                if (!eindeutig.Any(o => Geo.Dist(o.Item1[0].P, e.Item1[0].P) < 5.0))
                    eindeutig.Add(e);
            }

            return eindeutig;
        }

        // ---------------------------------------------------------
        // FROM ONE END, FIND THE FURTHEST VALID CUT
        //
        // Works on a local window around the end (tile diagonal plus
        // a margin): a piece that fits a tile cannot extend beyond
        // it, and small polygons keep the boolean operations fast.
        // ---------------------------------------------------------
        private static Schnitt? ScanneEnde(Arbeitsteil teil, List<Station> run, int richtung, Kontext ctx, out PointD ort)
        {
            ort = run[0].P;

            // The end station may lie exactly on an earlier cut, i.e. in the
            // kerf outside the part; step slightly inwards so that the piece
            // containing the start can be identified.
            PointD start = run[0].P;
            for (double schritt = 0.5; schritt <= 3.0 && !Geo.Inside(teil.Form, start); schritt += 0.5)
                start = run[0].P.Add(run[0].T.Mul(richtung * schritt));
            double halb = ctx.Diagonale + 10.0;

            var box = new RectD(start.x - halb, start.y - halb, start.x + halb, start.y + halb);
            var lokal = Clipper.Intersect(
                teil.Form,
                new PathsD { Geo.RectPath(box.left, box.top, box.right, box.bottom) },
                FillRule.NonZero,
                Geo.Precision);

            Schnitt? bester = null;
            int gutK = -1, schlechtK = -1;
            int maxK = Math.Min(run.Count - 1, (int)((ctx.Diagonale + 10.0) / StationsAbstand));

            for (int k = GrobSchritt; k <= maxK; k += GrobSchritt)
            {
                var s = Versuche(lokal, run, k, richtung, start, box, ctx);
                if (s.Status == Ergebnis.Ok)
                {
                    bester = s;
                    gutK = k;
                }
                else if (s.Status == Ergebnis.ZuGross)
                {
                    schlechtK = k;
                    break;
                }
            }

            // Refine in single steps between the last valid and the first
            // too-large cut of the coarse scan.
            int von = gutK < 0 ? 1 : gutK + 1;
            int bis = schlechtK > 0 ? schlechtK - 1 : Math.Min(maxK, gutK + GrobSchritt - 1);

            if (gutK < 0 && schlechtK < 0)
                bis = -1;

            for (int k = von; k <= bis; k++)
            {
                var s = Versuche(lokal, run, k, richtung, start, box, ctx);
                if (s.Status == Ergebnis.Ok)
                {
                    bester = s;
                    gutK = k;
                }
                else if (s.Status == Ergebnis.ZuGross)
                {
                    break;
                }
            }

            if (bester != null)
                ort = run[gutK].P;

            return bester;
        }

        private static Schnitt Versuche(
            PathsD lokal, List<Station> run, int k, int richtung, PointD start, RectD box, Kontext ctx)
        {
            var st = run[k];

            if (ctx.Sperrzonen != null && Geo.Inside(ctx.Sperrzonen, st.P))
                return new Schnitt { Status = Ergebnis.Ungueltig };

            PointD n = st.T.Perp();

            double d1 = Geo.RayExit(lokal, st.P, n, ctx.Reichweite);
            double d2 = Geo.RayExit(lokal, st.P, n.Mul(-1), ctx.Reichweite);

            if (double.IsInfinity(d1) || double.IsInfinity(d2))
                return new Schnitt { Status = Ergebnis.Ungueltig };

            if (KreuztSchraeg(st, n, d1, d2, ctx))
                return new Schnitt { Status = Ergebnis.Ungueltig };

            var rechteck = Geo.ThinRect(
                st.P.Sub(n.Mul(d2 + 1.0)),
                st.P.Add(n.Mul(d1 + 1.0)),
                Schnittbreite);

            var teile = Geo.BooleanParts(ClipType.Difference, lokal, new PathsD { rechteck });
            var stueck = teile.FirstOrDefault(t => Geo.Inside(t, start));

            if (stueck == null)
                return new Schnitt { Status = Ergebnis.Ungueltig };

            // If the point just beyond the cut is still in the same piece,
            // the cut did not separate the area.
            PointD dahinter = st.P.Add(st.T.Mul(richtung * 3.0));
            if (!Geo.Inside(lokal, dahinter) || Geo.Inside(stueck, dahinter))
                return new Schnitt { Status = Ergebnis.NichtGetrennt };

            if (BeruehrtRand(Clipper.GetBounds(stueck), box) ||
                !ctx.Passt(stueck, out _))
            {
                return new Schnitt { Status = Ergebnis.ZuGross };
            }

            // Do not create small remnants or thin webs. Parts touching the
            // window border are incomplete and therefore large enough.
            foreach (var t in teile)
            {
                if (ReferenceEquals(t, stueck) || BeruehrtRand(Clipper.GetBounds(t), box))
                    continue;

                if (Geo.Area(t) < ctx.MinRest || HatSteg(t, ctx))
                    return new Schnitt { Status = Ergebnis.Splitter };
            }

            if (Geo.Area(stueck) < ctx.MinRest || HatSteg(stueck, ctx))
                return new Schnitt { Status = Ergebnis.Splitter };

            return new Schnitt
            {
                Status = Ergebnis.Ok,
                Rechteck = rechteck,
                Flaeche = Geo.Area(stueck)
            };
        }

        // ---------------------------------------------------------
        // DOES THE CUT CROSS ANOTHER TRACK AT AN ANGLE?
        //
        // Parallel neighbouring tracks (station) may be cut along;
        // tracks joining at an angle would produce sharp wedges.
        // ---------------------------------------------------------
        private static bool KreuztSchraeg(Station st, PointD n, double d1, double d2, Kontext ctx)
        {
            const double MaxSinus = 0.42; // etwa 25 Grad

            PointD a = st.P.Sub(n.Mul(d2 + 1.0));
            double laenge = d1 + d2 + 2.0;

            foreach (var (t, idx) in ctx.LinienRaster.RayHits(a, n, laenge))
            {
                var (p, q, _) = ctx.LinienRaster.Segments[idx];
                if (Math.Abs(q.Sub(p).Unit().Dot(n)) > MaxSinus)
                    return true;
            }

            return false;
        }

        // ---------------------------------------------------------
        // DETECT THIN WEBS (morphological opening)
        //
        // Webs narrower than 2 * StegRadius vanish when the shape is
        // shrunk and do not come back when it is grown again; the
        // lost area reveals them.
        // ---------------------------------------------------------
        private const double StegRadius = 3.0;

        private static bool HatSteg(PathsD form, Kontext ctx)
        {
            var klein = Clipper.InflatePaths(form, -StegRadius, JoinType.Miter, EndType.Polygon, 20.0, Geo.Precision);
            var offen = Clipper.InflatePaths(klein, StegRadius, JoinType.Miter, EndType.Polygon, 20.0, Geo.Precision);

            return Geo.Area(form) - Math.Abs(Clipper.Area(offen)) > ctx.MaxStegVerlust;
        }

        private static bool BeruehrtRand(RectD b, RectD box) =>
            b.left <= box.left + 0.5 || b.right >= box.right - 0.5 ||
            b.top <= box.top + 0.5 || b.bottom >= box.bottom - 0.5;

        // ---------------------------------------------------------
        // APPLY A CUT TO THE WHOLE PART
        // ---------------------------------------------------------
        private static List<Arbeitsteil> Anwenden(Arbeitsteil teil, PathD rechteck)
        {
            var formen = Geo.BooleanParts(ClipType.Difference, teil.Form, new PathsD { rechteck })
                .SelectMany(TrenneStege)
                .Where(f => Geo.Area(f) >= 1.0)
                .OrderBy(Geo.Area)
                .ToList();

            var ergebnis = formen
                .Select(f => new Arbeitsteil { Form = f, Box = Clipper.GetBounds(f) })
                .ToList();

            if (ergebnis.Count == 0)
                return ergebnis;

            // Distribute the stations: test the small parts only, everything
            // else belongs to the largest part (saves point-in-polygon tests
            // against the big remainder).
            foreach (var s in teil.Stationen)
            {
                bool zugeordnet = false;
                for (int i = 0; i < ergebnis.Count - 1 && !zugeordnet; i++)
                {
                    if (Enthaelt(ergebnis[i].Box, ergebnis[i].Form, s.P))
                    {
                        ergebnis[i].Stationen.Add(s);
                        zugeordnet = true;
                    }
                }

                if (!zugeordnet)
                    ergebnis[^1].Stationen.Add(s);
            }

            return ergebnis;
        }

        // ---------------------------------------------------------
        // REMOVE THIN WEBS THAT HOLD PIECES TOGETHER
        //
        // A cut placed right next to the end of a neighbouring area
        // can leave a web only a few tenths of a millimetre wide
        // that still joins two otherwise separate tracks. Such a web
        // cannot be cut and would glue unrelated tracks into one
        // segment. If shrinking the part by StegRadius splits it,
        // the web is dropped and the pieces are returned separately;
        // otherwise the part is returned unchanged.
        // ---------------------------------------------------------
        private static IEnumerable<PathsD> TrenneStege(PathsD form)
        {
            var klein = Clipper.InflatePaths(form, -StegRadius, JoinType.Miter, EndType.Polygon, 20.0, Geo.Precision);
            if (Geo.BooleanParts(ClipType.Union, klein, new PathsD()).Count <= 1)
                return new[] { form };

            var zurueck = Clipper.InflatePaths(klein, StegRadius + 0.5, JoinType.Miter, EndType.Polygon, 20.0, Geo.Precision);
            var teile = Geo.BooleanParts(ClipType.Intersection, form, zurueck);

            return teile.Count > 1 ? teile : new[] { form };
        }

        private static List<Arbeitsteil>? SchneideBei(Arbeitsteil teil, Station st, Kontext ctx)
        {
            PointD n = st.T.Perp();
            double d1 = Geo.RayExit(teil.Form, st.P, n, ctx.Reichweite);
            double d2 = Geo.RayExit(teil.Form, st.P, n.Mul(-1), ctx.Reichweite);

            if (double.IsInfinity(d1) || double.IsInfinity(d2))
                return null;

            var rechteck = Geo.ThinRect(
                st.P.Sub(n.Mul(d2 + 1.0)),
                st.P.Add(n.Mul(d1 + 1.0)),
                Schnittbreite);

            return Anwenden(teil, rechteck);
        }

        // ---------------------------------------------------------
        // OPEN A RING (e.g. an oval) at the straightest possible spot
        // ---------------------------------------------------------
        private static List<Arbeitsteil>? Oeffne(Arbeitsteil teil, Kontext ctx)
        {
            int loecher = Geo.HoleCount(teil.Form);

            foreach (var st in NachGeradheit(teil, ctx).Take(40))
            {
                var r = SchneideBei(teil, st, ctx);
                if (r == null)
                    continue;

                if (r.Count > 1 || r.Sum(t => Geo.HoleCount(t.Form)) < loecher)
                    return r;
            }

            return null;
        }

        private static IEnumerable<Station> NachGeradheit(Arbeitsteil teil, Kontext ctx)
        {
            double Kruemmung(Station s)
            {
                var st = ctx.Linien[s.Linie].Stationen;
                var a = st[Math.Max(0, s.Index - 10)];
                var b = st[Math.Min(st.Count - 1, s.Index + 10)];
                return 1.0 - a.T.Dot(b.T);
            }

            return teil.Stationen
                .Where(s => s.Index % 4 == 0)
                .OrderBy(Kruemmung)
                .ThenBy(s => s.Index);
        }

        // ---------------------------------------------------------
        // FALLBACK: split the part near its centre
        // ---------------------------------------------------------
        private static List<Arbeitsteil>? Halbiere(Arbeitsteil teil, Kontext ctx)
        {
            PointD mitte = Geo.Centroid(teil.Form);

            foreach (var st in teil.Stationen
                         .Where(s => s.Index % 2 == 0)
                         .OrderBy(s => Geo.Dist(s.P, mitte))
                         .Take(80))
            {
                var r = SchneideBei(teil, st, ctx);
                if (r != null && r.Count > 1 && r.All(t => Geo.Area(t.Form) >= ctx.MinRest))
                    return r;
            }

            return null;
        }
    }
}
