using System;
using System.Collections.Generic;
using System.Linq;
using Clipper2Lib;
using DxfSegmenter.Core.Trassen;

namespace DxfSegmenter.Core.Segmentierung
{
    /// <summary>
    /// Double-dovetail ("butterfly") connectors at the joints between roadbed pieces.
    /// </summary>
    /// <remarks>
    /// Where two roadbed pieces meet, both receive one half of a dovetail
    /// shaped pocket. A separately cut, symmetric connector piece (narrow in
    /// the joint, wide at the ends) fills both halves and locks the pieces
    /// together, so they can neither be pulled apart nor twisted.
    /// <code>
    ///   end  +--+           +--+  end
    ///        |   \         /   |
    ///        |    \_______/    |   &lt;- waist lies in the joint
    ///        |    /       \    |
    ///        |   /         \   |
    ///        +--+           +--+
    /// </code>
    /// Joints are found geometrically: two parts whose outlines touch along a
    /// line. Overlapping parts (a bridge above another track) get no
    /// connector. One connector is placed per track centre line crossing the
    /// joint; if it does not fit there, it is moved along the joint.
    /// </remarks>
    public static class Verbinder
    {
        // Anything wider than this is an overlap, not a joint (mm).
        private const double MaxFugenBreite = 1.0;

        // Parts are grown by this amount (mm) so that the 0.02 mm cut gap
        // becomes a thin, detectable overlap.
        private const double Aufweitung = 0.05;

        // Step (mm) when searching for a free position along a joint.
        private const double Suchschritt = 2.5;

        /// <summary>
        /// Adds connectors to all joints: returns the roadbed pieces with their
        /// pockets cut out, followed by the new connector pieces. Joints
        /// without room for a connector are reported in <paramref name="hinweise"/>.
        /// Returns the input unchanged if connectors are disabled.
        /// </summary>
        public static List<Segment> Erzeuge(
            List<Segment> segmente,
            TrassenNetz netz,
            SegmenterSettings settings,
            List<string> hinweise)
        {
            if (!settings.VerbinderErzeugen)
                return segmente;

            int n = segmente.Count;
            var aufgeweitet = segmente
                .Select(s => Clipper.InflatePaths(s.Form, Aufweitung, JoinType.Miter, EndType.Polygon, 2.0, Geo.Precision))
                .ToList();
            var boxen = aufgeweitet.Select(Clipper.GetBounds).ToList();

            var taschen = new List<PathD>();
            var taschenJeTeil = Enumerable.Range(0, n).Select(_ => new PathsD()).ToArray();
            var verbinder = new List<Segment>();
            var ohneVerbinder = new List<(int A, int B)>();

            for (int i = 0; i < n; i++)
            {
                for (int j = i + 1; j < n; j++)
                {
                    if (!boxen[i].Intersects(boxen[j]))
                        continue;

                    var schnitt = Clipper.Intersect(aufgeweitet[i], aufgeweitet[j], FillRule.NonZero, Geo.Precision);
                    if (Math.Abs(Clipper.Area(schnitt)) < 0.01)
                        continue;

                    PathsD? vereinigt = null;

                    foreach (var fuge in Geo.BooleanParts(ClipType.Union, schnitt, new PathsD()))
                    {
                        var (mitte, richtung, laenge, breite) = Hauptachse(fuge[0]);

                        // Overlap (bridge, different height) or a mere corner contact.
                        if (breite > MaxFugenBreite ||
                            laenge < settings.VerbinderBreiteEnde + 2.0 * settings.VerbinderMindeststeg)
                        {
                            continue;
                        }

                        vereinigt ??= Clipper.Union(aufgeweitet[i], aufgeweitet[j], FillRule.NonZero);

                        PointD j0 = mitte.Sub(richtung.Mul(laenge / 2.0));
                        PointD j1 = mitte.Add(richtung.Mul(laenge / 2.0));
                        PointD quer = richtung.Perp();

                        var orte = Gleiskreuzungen(netz, segmente[i], segmente[j], j0, j1, settings.VerbinderBreiteEnde);
                        if (orte.Count == 0)
                            orte.Add(mitte);

                        bool fugeVersorgt = false;

                        foreach (var ort in orte)
                        {
                            var tasche = SucheLage(ort, richtung, quer, mitte, laenge, vereinigt, taschen, settings);
                            if (tasche == null)
                                continue;

                            taschen.Add(tasche);
                            taschenJeTeil[i].Add(tasche);
                            taschenJeTeil[j].Add(tasche);
                            verbinder.Add(NeuerVerbinder(tasche, quer, segmente[i], settings));
                            fugeVersorgt = true;
                        }

                        if (!fugeVersorgt && laenge >= netz.Breite * 0.5)
                        {
                            int a = Math.Min(segmente[i].Nummer, segmente[j].Nummer);
                            int b = Math.Max(segmente[i].Nummer, segmente[j].Nummer);
                            if (!ohneVerbinder.Contains((a, b)))
                                ohneVerbinder.Add((a, b));
                        }
                    }
                }
            }

            // Cut the pockets out of the roadbed pieces.
            var ergebnis = new List<Segment>(n + verbinder.Count);
            for (int i = 0; i < n; i++)
            {
                if (taschenJeTeil[i].Count == 0)
                {
                    ergebnis.Add(segmente[i]);
                    continue;
                }

                var teile = Geo.BooleanParts(ClipType.Difference, segmente[i].Form, taschenJeTeil[i]);
                var form = teile.OrderByDescending(Geo.Area).First();

                if (teile.Count > 1)
                {
                    hinweise.Add(
                        $"Segment {segmente[i].Nummer}: Verbinder-Aussparungen trennen ein Reststück ab.");
                }

                ergebnis.Add(segmente[i].MitForm(form));
            }

            for (int k = 0; k < verbinder.Count; k++)
                verbinder[k].Nummer = k + 1;

            ergebnis.AddRange(verbinder);

            // Name every joint without a connector by its two segment numbers.
            if (ohneVerbinder.Count > 0)
            {
                var paare = ohneVerbinder
                    .OrderBy(p => p.A).ThenBy(p => p.B)
                    .Select(p => $"{p.A}/{p.B}");

                hinweise.Add(
                    $"An {ohneVerbinder.Count} Stoßstelle(n) war kein Platz für einen Verbinder, " +
                    $"zwischen den Segmenten {string.Join(", ", paare)}. " +
                    "Abhilfe: Mindeststeg oder Verbindergröße verkleinern, oder die Teile beim Einbau " +
                    "mit einer Lasche verbinden.");
            }

            return ergebnis;
        }

        /// <summary>
        /// Pocket outline: centred on <paramref name="mitte"/> (in the joint),
        /// long axis along <paramref name="quer"/> (across the joint).
        /// </summary>
        public static PathD Schwalbe(PointD mitte, PointD quer, SegmenterSettings s)
        {
            PointD entlang = quer.Perp();
            double hl = s.VerbinderLaenge / 2.0;
            double we = s.VerbinderBreiteEnde / 2.0;
            double wt = s.VerbinderBreiteTaille / 2.0;

            PointD P(double a, double b) => mitte.Add(quer.Mul(a)).Add(entlang.Mul(b));

            var form = new PathD
            {
                P(-hl, -we),
                P(0, -wt),
                P(hl, -we),
                P(hl, we),
                P(0, wt),
                P(-hl, we)
            };

            if (!Clipper.IsPositive(form))
                form.Reverse();

            return form;
        }

        private static Segment NeuerVerbinder(PathD tasche, PointD quer, Segment nachbar, SegmenterSettings s)
        {
            var form = Clipper.InflatePaths(
                new PathsD { tasche }, -s.VerbinderSpiel / 2.0, JoinType.Miter, EndType.Polygon, 10.0, Geo.Precision);

            return new Segment
            {
                Art = SegmentArt.Verbinder,
                FlaecheId = nachbar.FlaecheId,
                Form = form,
                Schwerpunkt = Geo.Centroid(form),
                Flaeche = Geo.Area(form),
                PassWinkel = -Math.Atan2(quer.y, quer.x) * 180.0 / Math.PI,
                HoeheMin = nachbar.HoeheMin,
                HoeheMax = nachbar.HoeheMax
            };
        }

        // ---------------------------------------------------------
        // FIND A VALID POSITION ALONG THE JOINT
        //
        // Starts at the preferred point and alternates outwards in
        // steps of Suchschritt: 0, +2.5, -2.5, +5, -5, ...
        // ---------------------------------------------------------
        private static PathD? SucheLage(
            PointD start, PointD richtung, PointD quer, PointD fugenMitte, double fugenLaenge,
            PathsD vereinigt, List<PathD> taschen, SegmenterSettings s)
        {
            double grenze = fugenLaenge / 2.0 - s.VerbinderBreiteEnde / 2.0;
            double basis = start.Sub(fugenMitte).Dot(richtung);

            for (int k = 0; k * Suchschritt <= fugenLaenge; k++)
            {
                double versatz = (k % 2 == 0 ? 1 : -1) * ((k + 1) / 2) * Suchschritt;
                double lage = basis + versatz;

                if (Math.Abs(lage) > grenze)
                    continue;

                var tasche = Schwalbe(fugenMitte.Add(richtung.Mul(lage)), quer, s);
                if (Gueltig(tasche, vereinigt, taschen, s))
                    return tasche;
            }

            return null;
        }

        // Valid if the minimum web of wood remains all around and the pocket
        // keeps that distance from all other pockets.
        private static bool Gueltig(PathD tasche, PathsD vereinigt, List<PathD> taschen, SegmenterSettings s)
        {
            var mitSteg = Clipper.InflatePaths(
                new PathsD { tasche }, s.VerbinderMindeststeg, JoinType.Round, EndType.Polygon, 2.0, Geo.Precision, 0.1);

            var aussen = Clipper.Difference(mitSteg, vereinigt, FillRule.NonZero, Geo.Precision);
            if (Math.Abs(Clipper.Area(aussen)) > 0.5)
                return false;

            var box = Clipper.GetBounds(mitSteg);
            foreach (var andere in taschen)
            {
                if (!box.Intersects(Clipper.GetBounds(andere)))
                    continue;

                var schnitt = Clipper.Intersect(mitSteg, new PathsD { andere }, FillRule.NonZero, Geo.Precision);
                if (Math.Abs(Clipper.Area(schnitt)) > 0.01)
                    return false;
            }

            return true;
        }

        // ---------------------------------------------------------
        // WHERE DO TRACK CENTRE LINES CROSS THE JOINT?
        //
        // Crossings closer together than mindestAbstand are merged
        // (both edges of a roadbed produce the same centre line).
        // ---------------------------------------------------------
        private static List<PointD> Gleiskreuzungen(
            TrassenNetz netz, Segment a, Segment b, PointD j0, PointD j1, double mindestAbstand)
        {
            var orte = new List<PointD>();
            PointD d = j1.Sub(j0);
            double len = d.Len();
            PointD dir = d.Unit();

            var linien = netz.Flaechen
                .Where(f => f.Id == a.FlaecheId || f.Id == b.FlaecheId)
                .SelectMany(f => f.Mittellinien);

            foreach (var linie in linien)
            {
                var pts = linie.Punkte;
                for (int k = 1; k < pts.Count; k++)
                {
                    PointD p = pts[k - 1];
                    PointD seg = pts[k].Sub(p);
                    double segLen = seg.Len();
                    if (segLen < 1e-9)
                        continue;

                    double t = Geo.RaySegment(j0, dir, p, pts[k]);
                    if (double.IsNaN(t) || t < -1.0 || t > len + 1.0)
                        continue;

                    PointD ort = j0.Add(dir.Mul(t));
                    if (!orte.Any(o => Geo.Dist(o, ort) < mindestAbstand))
                        orte.Add(ort);
                }
            }

            return orte;
        }

        // ---------------------------------------------------------
        // PRINCIPAL AXIS OF A THIN POLYGON (minimum-width rectangle)
        //
        // Used to turn the thin overlap sliver of two touching parts
        // into a joint line: centre, direction, length and width.
        // ---------------------------------------------------------
        private static (PointD Mitte, PointD Richtung, double Laenge, double Breite) Hauptachse(PathD polygon)
        {
            var huelle = Geo.ConvexHull(polygon);
            if (huelle.Count < 2)
                return (new PointD(0, 0), new PointD(1, 0), 0, double.MaxValue);

            double besteBreite = double.MaxValue;
            (PointD, PointD, double, double) best = default;

            for (int i = 0; i < huelle.Count; i++)
            {
                PointD e = huelle[(i + 1) % huelle.Count].Sub(huelle[i]).Unit();
                if (e.Len() < 1e-9)
                    continue;

                PointD q = e.Perp();
                double minE = double.MaxValue, maxE = double.MinValue, minQ = double.MaxValue, maxQ = double.MinValue;

                foreach (var p in huelle)
                {
                    double pe = p.Dot(e), pq = p.Dot(q);
                    minE = Math.Min(minE, pe);
                    maxE = Math.Max(maxE, pe);
                    minQ = Math.Min(minQ, pq);
                    maxQ = Math.Max(maxQ, pq);
                }

                if (maxQ - minQ < besteBreite)
                {
                    besteBreite = maxQ - minQ;
                    PointD mitte = e.Mul((minE + maxE) / 2.0).Add(q.Mul((minQ + maxQ) / 2.0));
                    best = (mitte, e, maxE - minE, maxQ - minQ);
                }
            }

            return best;
        }
    }
}
