using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Clipper2Lib;
using DxfSegmenter.Core.Trassen;

namespace DxfSegmenter.Core.Segmentierung
{
    // ---------------------------------------------------------
    // TRASSENFLÄCHEN IN KACHELGERECHTE SEGMENTE ZERLEGEN
    //
    // Geschnitten wird immer quer zur Gleismittellinie. Von einem
    // Ende der Fläche aus wird der Schnitt so weit nach innen
    // geschoben, wie das abgetrennte Stück (bei beliebiger Drehung)
    // noch in den Nutzbereich einer Kachel passt. Schnitte, die die
    // Fläche nicht trennen (z. B. mitten in einer Weiche), oder
    // die schmale Reststücke erzeugen, werden übersprungen.
    // ---------------------------------------------------------
    public static class TrassenSegmentierer
    {
        private const double StationsAbstand = 5.0;
        private const int GrobSchritt = 4;
        private const double Schnittbreite = 0.02;

        private sealed class Station
        {
            public PointD P;
            public PointD T;
            public int Linie;
            public int Index;
        }

        private sealed class Linie
        {
            public List<Station> Stationen = new();
            public bool Geschlossen;
        }

        private sealed class Arbeitsteil
        {
            public PathsD Form = new();
            public List<Station> Stationen = new();
            public RectD Box;
        }

        private sealed class Kontext
        {
            public double NutzBreite, NutzHoehe, MaxLaenge, Diagonale, Reichweite, MinRest, MaxStegVerlust;
            public List<Linie> Linien = new();
            public Trassen.SegmentGrid LinienRaster = null!;

            public bool Passt(PathsD form, out double winkel) =>
                Passpruefung.PasstAusgerichtet(form, NutzBreite, NutzHoehe, MaxLaenge, out winkel);
        }

        private enum Ergebnis { Ok, NichtGetrennt, Ungueltig, ZuGross, Splitter }

        private sealed class Schnitt
        {
            public Ergebnis Status;
            public PathD Rechteck = new();
            public double Flaeche;
        }

        // ---------------------------------------------------------
        // EINSTIEG
        // ---------------------------------------------------------
        public static List<Segment> Segmentiere(
            TrassenNetz netz,
            SegmenterSettings settings,
            List<string> hinweise,
            IProgress<string>? progress = null,
            CancellationToken ct = default)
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
                MaxStegVerlust = 0.05 * w * w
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
                        segmente.Add(NeuesSegment(teil.Form, flaeche, 0.0, true));
                        hinweise.Add(
                            $"Ein Teil von Fläche {flaeche.Id + 1} ließ sich nicht " +
                            "kachelgerecht zerlegen und ist zu groß.");
                        continue;
                    }

                    // Kleinere Teile zuerst bearbeiten; das abgetrennte
                    // Stück erhält damit die nächste Nummer.
                    foreach (var r in rest.OrderByDescending(r => Geo.Area(r.Form)))
                        stapel.Push(r);
                }

                progress?.Report($"Fläche {fNr}: {segmente.Count} Segmente");
            }

            for (int i = 0; i < segmente.Count; i++)
                segmente[i].Nummer = i + 1;

            return segmente;
        }

        private static Segment NeuesSegment(PathsD form, TrassenFlaeche flaeche, double passWinkel, bool zuGross) =>
            new Segment
            {
                FlaecheId = flaeche.Id,
                Form = form,
                Schwerpunkt = Geo.Centroid(form),
                Flaeche = Geo.Area(form),
                PassWinkel = passWinkel,
                ZuGross = zuGross,
                HoeheMin = flaeche.HoeheMin,
                HoeheMax = flaeche.HoeheMax
            };

        private static bool Enthaelt(RectD box, PathsD form, PointD p) =>
            p.x >= box.left && p.x <= box.right &&
            p.y >= box.top && p.y <= box.bottom &&
            Geo.Inside(form, p);

        // ---------------------------------------------------------
        // MITTELLINIEN IN GLEICHMÄSSIGE STATIONEN UMRECHNEN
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
        // EINEN SCHNITT AUSFÜHREN
        // ---------------------------------------------------------
        private static List<Arbeitsteil>? Teile(Arbeitsteil teil, Kontext ctx, ref PointD? letzterSchnitt)
        {
            var enden = FindeEnden(teil, ctx);

            // Bevorzugt dort weitermachen, wo zuletzt geschnitten wurde,
            // damit die Nummern dem Gleisverlauf folgen.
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

                // Geschlossene Linie: Lauf über den Anfang hinweg verbinden.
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
                    // Ein echtes Ende liegt am Rand des Teils.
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

            // Doppelte Enden (beide Randlinien derselben Trasse) entfernen.
            var eindeutig = new List<(List<Station>, int)>();
            foreach (var e in enden)
            {
                if (!eindeutig.Any(o => Geo.Dist(o.Item1[0].P, e.Item1[0].P) < 5.0))
                    eindeutig.Add(e);
            }

            return eindeutig;
        }

        // ---------------------------------------------------------
        // VON EINEM ENDE AUS DEN WEITESTEN GÜLTIGEN SCHNITT SUCHEN
        //
        // Gerechnet wird auf einem lokalen Ausschnitt um das Ende;
        // ein passendes Stück kann nicht darüber hinausreichen.
        // ---------------------------------------------------------
        private static Schnitt? ScanneEnde(Arbeitsteil teil, List<Station> run, int richtung, Kontext ctx, out PointD ort)
        {
            ort = run[0].P;
            PointD start = run[0].P;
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

            // Zwischen letztem gültigen und erstem zu großen Schnitt
            // in Einzelschritten verfeinern.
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

            // Liegt der Punkt hinter dem Schnitt noch im selben Stück,
            // hat der Schnitt die Fläche nicht getrennt.
            PointD dahinter = st.P.Add(st.T.Mul(richtung * 3.0));
            if (!Geo.Inside(lokal, dahinter) || Geo.Inside(stueck, dahinter))
                return new Schnitt { Status = Ergebnis.NichtGetrennt };

            if (BeruehrtRand(Clipper.GetBounds(stueck), box) ||
                !ctx.Passt(stueck, out _))
            {
                return new Schnitt { Status = Ergebnis.ZuGross };
            }

            // Keine kleinen Reststücke und keine dünnen Stege erzeugen.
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
        // SCHNITT KREUZT EIN ANDERES GLEIS SCHRÄG?
        //
        // Parallele Nachbargleise (Bahnhof) dürfen mitgeschnitten
        // werden; schräg einmündende Gleise ergäben spitze Keile.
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
        // DÜNNE STEGE ERKENNEN (morphologisches Öffnen)
        //
        // Stege schmaler als 2 * StegRadius verschwinden beim
        // Verkleinern und kehren beim Vergrößern nicht zurück.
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
        // SCHNITT AUF DAS GANZE TEIL ANWENDEN
        // ---------------------------------------------------------
        private static List<Arbeitsteil> Anwenden(Arbeitsteil teil, PathD rechteck)
        {
            var formen = Geo.BooleanParts(ClipType.Difference, teil.Form, new PathsD { rechteck })
                .Where(f => Geo.Area(f) >= 1.0)
                .OrderBy(Geo.Area)
                .ToList();

            var ergebnis = formen
                .Select(f => new Arbeitsteil { Form = f, Box = Clipper.GetBounds(f) })
                .ToList();

            if (ergebnis.Count == 0)
                return ergebnis;

            // Stationen verteilen: kleine Teile prüfen, der Rest
            // gehört zum größten Teil.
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
        // RING ÖFFNEN (z. B. Oval): an einer möglichst geraden Stelle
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
        // NOTLÖSUNG: in der Mitte teilen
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
