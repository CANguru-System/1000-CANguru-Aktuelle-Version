using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using Clipper2Lib;
using DxfSegmenter.Core.Segmentierung;

namespace DxfSegmenter.Core.Export
{
    /// <summary>
    /// Assembly plan as a printable PDF (one A4 landscape or portrait page).
    /// </summary>
    /// <remarks>
    /// The plan is scaled to fit the page and drawn as vector graphics: the
    /// original track plan in light grey, the roadbed pieces filled in
    /// alternating colours with their number and tile ("K3"), and the
    /// connectors in brown. A header line names the file, the counts and the
    /// approximate scale. The PDF is written directly (PDF 1.4, standard
    /// font Helvetica, compressed content stream) without any library.
    /// </remarks>
    public static class PdfExport
    {
        // A4 in points (1 pt = 1/72 inch).
        private const double A4Lang = 841.89, A4Kurz = 595.28;
        private const double Rand = 28.0;        // page margin
        private const double KopfHoehe = 34.0;   // space for the header lines
        private const double MmProPunkt = 25.4 / 72.0;

        // Fill colours of the pieces (light, so that the numbers stay readable).
        private static readonly (double R, double G, double B)[] Farben =
        {
            (0.73, 0.83, 0.94), (0.96, 0.85, 0.66), (0.78, 0.91, 0.76), (0.93, 0.77, 0.80),
            (0.84, 0.79, 0.93), (0.95, 0.93, 0.68), (0.72, 0.90, 0.90), (0.90, 0.82, 0.74)
        };

        /// <summary>
        /// Writes the assembly plan of all segments to <paramref name="pfad"/>.
        /// For the foam rubber plan the roadbed pieces can be passed as
        /// <paramref name="unterlage"/>; they are drawn as light outlines.
        /// </summary>
        public static void ExportiereMontageplan(
            TrackModel model,
            IReadOnlyList<Segment> segmente,
            string pfad,
            IReadOnlyList<Segment>? unterlage = null)
        {
            unterlage ??= Array.Empty<Segment>();
            bool moosgummi = segmente.Any(x => x.IstMoosgummi);

            var box = Clipper.GetBounds(new PathsD(segmente.Concat(unterlage).SelectMany(s => s.Form)));
            if (box.Width <= 0 || box.Height <= 0)
                throw new InvalidOperationException("Keine Segmente zum Exportieren vorhanden.");

            // Orientation that matches the plan.
            bool quer = box.Width >= box.Height;
            double seiteB = quer ? A4Lang : A4Kurz;
            double seiteH = quer ? A4Kurz : A4Lang;

            double nutzB = seiteB - 2 * Rand;
            double nutzH = seiteH - 2 * Rand - KopfHoehe;
            double massstab = Math.Min(nutzB / box.Width, nutzH / box.Height); // pt per mm

            double ox = Rand + (nutzB - box.Width * massstab) / 2.0;
            double oy = Rand + (nutzH - box.Height * massstab) / 2.0;
            (double X, double Y) P(double x, double y) => (ox + (x - box.left) * massstab, oy + (y - box.top) * massstab);

            var s = new StringBuilder();

            // --- Original track plan (light grey, thin) ---
            s.Append("0.75 G 0.3 w 1 J 1 j\n");
            foreach (var l in model.Lines)
            {
                Bewege(s, P(l.P1.X, l.P1.Y));
                Linie(s, P(l.P2.X, l.P2.Y));
                s.Append("S\n");
            }
            foreach (var pts in model.Arcs.Select(a => DxfGeometry.TessellateArc(a, 0.5))
                         .Concat(model.Polylines.Select(DxfGeometry.PolylinePoints)))
            {
                if (pts.Count < 2)
                    continue;
                Bewege(s, P(pts[0].x, pts[0].y));
                foreach (var p in pts.Skip(1))
                    Linie(s, P(p.x, p.y));
                s.Append("S\n");
            }

            // --- Underlying roadbed pieces (foam rubber plan only) ---
            if (unterlage.Count > 0)
            {
                s.Append("0.97 0.94 0.88 rg 0.6 0.45 0.3 RG 0.4 w\n");
                foreach (var seg in unterlage.Where(x => !x.IstVerbinder))
                {
                    Pfade(s, seg.Form, P);
                    s.Append("B*\n");
                }
            }

            // --- Pieces: filled, dark outline ---
            s.Append("0.2 G 0.6 w\n");
            var farbe = Faerbe(segmente.Where(x => !x.IstVerbinder).ToList());
            foreach (var seg in segmente.Where(x => !x.IstVerbinder))
            {
                var f = Farben[farbe[seg]];
                s.Append($"{Z(f.R)} {Z(f.G)} {Z(f.B)} rg\n");
                Pfade(s, seg.Form, P);
                s.Append("B*\n");
            }

            // --- Connectors (brown) ---
            s.Append("0.55 0.27 0.07 rg 0.35 0.17 0.04 RG 0.3 w\n");
            foreach (var seg in segmente.Where(x => x.IstVerbinder))
            {
                Pfade(s, seg.Form, P);
                s.Append("B*\n");
            }

            // --- Guide lines for the foam rubber (green, thin) ---
            s.Append("0.1 0.55 0.1 RG 0.35 w\n");
            foreach (var linie in segmente.SelectMany(x => x.Hilfslinien).Where(l => l.Count > 1))
            {
                Bewege(s, P(linie[0].x, linie[0].y));
                foreach (var q in linie.Skip(1))
                    Linie(s, P(q.x, q.y));
                s.Append("S\n");
            }

            // --- Numbers and tiles ---
            var kachelNr = KachelNummern(segmente);
            s.Append("0 g\n");
            foreach (var seg in segmente.Where(x => !x.IstVerbinder))
            {
                PointD ort = Geo.LabelPoint(seg.Form, out double frei);
                var (x, y) = P(ort.x, ort.y);

                // Text height from the free space inside the piece, 4–11 pt.
                double groesse = Math.Clamp(frei * massstab * 1.1, 4.0, 11.0);
                string nummer = seg.Bezeichnung;
                string kachel = kachelNr.TryGetValue(seg.Kachel, out int k) ? $"K{k}" : "–";

                Text(s, nummer, x, y + 0.05 * groesse, groesse, fett: true);
                Text(s, kachel, x, y - 0.7 * groesse, groesse * 0.65, fett: false);
            }

            // --- Header ---
            int teile = segmente.Count(x => !x.IstVerbinder);
            int verbinder = segmente.Count - teile;
            double verhaeltnis = 1.0 / (massstab * MmProPunkt);
            string datum = DateTime.Now.ToString("dd.MM.yyyy", CultureInfo.GetCultureInfo("de-DE"));
            string kopf1 = (moosgummi ? "Montageplan Moosgummi  " : "Montageplan  ") + Path.GetFileName(model.FileName);
            string kopf2 = moosgummi
                ? $"{teile} Moosgummiteile auf {kachelNr.Count} Kachel(n)   Maßstab ca. 1:{verhaeltnis:F0}   " +
                  $"M-Nummer = Moosgummiteil, K = Moosgummi-Kachel, hell = Holztrasse   {datum}"
                : $"{teile} Trassenteile, {verbinder} Verbinder, {kachelNr.Count} Kachel(n)   " +
                  $"Maßstab ca. 1:{verhaeltnis:F0}   Zahl = Segmentnummer, K = Kachel   {datum}";
            double kopfY = seiteH - Rand - 12;
            TextLinks(s, kopf1, Rand, kopfY, 13, fett: true);
            TextLinks(s, kopf2, Rand, kopfY - 15, 8.5, fett: false);

            SchreibePdf(pfad, seiteB, seiteH, s.ToString());
        }

        // Greedy colouring: every piece gets the first colour not used by a
        // piece it touches (the kerf between neighbours is only 0.02 mm).
        private static Dictionary<Segment, int> Faerbe(List<Segment> teile)
        {
            var farbe = new Dictionary<Segment, int>();
            var gross = teile.ToDictionary(t => t, t =>
                Clipper.InflatePaths(t.Form, 0.5, JoinType.Miter, EndType.Polygon, 20.0, Geo.Precision));
            var boxen = gross.ToDictionary(g => g.Key, g => Clipper.GetBounds(g.Value));

            foreach (var t in teile)
            {
                var b = boxen[t];
                var belegt = new HashSet<int>();

                foreach (var (n, f) in farbe)
                {
                    var c = boxen[n];
                    if (c.left > b.right || c.right < b.left || c.top > b.bottom || c.bottom < b.top)
                        continue;

                    if (Geo.Area(Clipper.Intersect(gross[t], gross[n], FillRule.NonZero, Geo.Precision)) > 0.0)
                        belegt.Add(f);
                }

                // Start at the colour given by the number so the plan stays colourful.
                int start = (t.Nummer - 1) % Farben.Length;
                farbe[t] = Enumerable.Range(0, Farben.Length)
                    .Select(i => (start + i) % Farben.Length)
                    .FirstOrDefault(i => !belegt.Contains(i), start);
            }

            return farbe;
        }

        // Tile numbers as in the tile export: used tiles in ascending order, counted from 1.
        private static Dictionary<int, int> KachelNummern(IReadOnlyList<Segment> segmente) =>
            segmente.Where(s => s.IstPlatziert)
                .Select(s => s.Kachel)
                .Distinct()
                .OrderBy(k => k)
                .Select((k, i) => (k, i + 1))
                .ToDictionary(t => t.k, t => t.Item2);

        // ---------------------------------------------------------
        // CONTENT STREAM HELPERS
        // ---------------------------------------------------------
        private static string Z(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

        private static void Bewege(StringBuilder s, (double X, double Y) p) => s.Append($"{Z(p.X)} {Z(p.Y)} m\n");

        private static void Linie(StringBuilder s, (double X, double Y) p) => s.Append($"{Z(p.X)} {Z(p.Y)} l\n");

        private static void Pfade(StringBuilder s, PathsD form, Func<double, double, (double X, double Y)> p)
        {
            foreach (var pfad in form.Where(x => x.Count > 2))
            {
                Bewege(s, p(pfad[0].x, pfad[0].y));
                foreach (var q in pfad.Skip(1))
                    Linie(s, p(q.x, q.y));
                s.Append("h\n");
            }
        }

        // Centred text (Helvetica digit width = 0.556 em; good enough for short labels).
        private static void Text(StringBuilder s, string text, double x, double y, double groesse, bool fett)
        {
            double breite = TextBreite(text) * groesse;
            TextLinks(s, text, x - breite / 2.0, y, groesse, fett);
        }

        private static void TextLinks(StringBuilder s, string text, double x, double y, double groesse, bool fett)
        {
            s.Append($"BT /{(fett ? "F2" : "F1")} {Z(groesse)} Tf {Z(x)} {Z(y)} Td (");
            foreach (char c in text)
            {
                if (c == '(' || c == ')' || c == '\\')
                    s.Append('\\');
                s.Append(c);
            }
            s.Append(") Tj ET\n");
        }

        private static double TextBreite(string text) =>
            text.Sum(c => char.IsDigit(c) ? 0.556 : c == 'K' ? 0.667 : c == 'M' ? 0.833 : 0.5);

        // ---------------------------------------------------------
        // PDF FILE STRUCTURE
        // ---------------------------------------------------------
        private static void SchreibePdf(string pfad, double breite, double hoehe, string inhalt)
        {
            // WinAnsi (cp1252) covers German umlauts, "ß", "–" and "×".
            var ansi = CodePagesEncodingProvider.Instance.GetEncoding(1252) ?? Encoding.Latin1;
            byte[] roh = ansi.GetBytes(inhalt);

            byte[] gepackt;
            using (var ms = new MemoryStream())
            {
                using (var z = new ZLibStream(ms, CompressionLevel.Optimal, leaveOpen: true))
                    z.Write(roh, 0, roh.Length);
                gepackt = ms.ToArray();
            }

            var objekte = new List<byte[]>
            {
                ansi.GetBytes("<< /Type /Catalog /Pages 2 0 R >>"),
                ansi.GetBytes("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
                ansi.GetBytes($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {Z(breite)} {Z(hoehe)}] " +
                              "/Resources << /Font << /F1 4 0 R /F2 5 0 R >> >> /Contents 6 0 R >>"),
                ansi.GetBytes("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>"),
                ansi.GetBytes("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>"),
                Verbinde(ansi.GetBytes($"<< /Length {gepackt.Length} /Filter /FlateDecode >>\nstream\n"),
                         gepackt,
                         ansi.GetBytes("\nendstream")),
                ansi.GetBytes($"<< /Producer (DXF Segmenter) /Title (Montageplan) " +
                              $"/CreationDate (D:{DateTime.Now:yyyyMMddHHmmss}) >>")
            };

            using var datei = new FileStream(pfad, FileMode.Create, FileAccess.Write);
            var offsets = new List<long>();

            void Schreibe(string t) { var b = ansi.GetBytes(t); datei.Write(b, 0, b.Length); }

            Schreibe("%PDF-1.4\n");
            datei.Write(new byte[] { (byte)'%', 0xE2, 0xE3, 0xCF, 0xD3, (byte)'\n' });

            for (int i = 0; i < objekte.Count; i++)
            {
                offsets.Add(datei.Position);
                Schreibe($"{i + 1} 0 obj\n");
                datei.Write(objekte[i], 0, objekte[i].Length);
                Schreibe("\nendobj\n");
            }

            long xref = datei.Position;
            Schreibe($"xref\n0 {objekte.Count + 1}\n0000000000 65535 f \n");
            foreach (long o in offsets)
                Schreibe($"{o:0000000000} 00000 n \n");
            Schreibe($"trailer\n<< /Size {objekte.Count + 1} /Root 1 0 R /Info {objekte.Count} 0 R >>\n" +
                     $"startxref\n{xref}\n%%EOF\n");
        }

        private static byte[] Verbinde(params byte[][] teile) => teile.SelectMany(t => t).ToArray();
    }
}
