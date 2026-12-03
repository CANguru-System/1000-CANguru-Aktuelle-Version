using System;
using System.Collections.Generic;
using Clipper2Lib;

namespace DxfSegmenter.Core.Export
{
    /// <summary>
    /// Simple single-stroke font for digits (plus "-" and "M" for foam rubber pieces).
    /// </summary>
    /// <remarks>
    /// Laser software often does not import DXF TEXT entities reliably, so
    /// the segment numbers are written as open polylines in a seven-segment
    /// style for engraving. Character cell: width 0.6, height 1.0,
    /// advance 0.9 (multiplied by the text height).
    /// </remarks>
    public static class Strichschrift
    {
        private const double Breite = 0.6;
        private const double Vorschub = 0.9;

        private static readonly Dictionary<char, double[][]> Zeichen = new()
        {
            ['0'] = new[] { new double[] { 0, 0, 0.6, 0, 0.6, 1, 0, 1, 0, 0 } },
            ['1'] = new[] { new double[] { 0.15, 0.8, 0.35, 1, 0.35, 0 } },
            ['2'] = new[] { new double[] { 0, 1, 0.6, 1, 0.6, 0.5, 0, 0.5, 0, 0, 0.6, 0 } },
            ['3'] = new[] { new double[] { 0, 1, 0.6, 1, 0.6, 0, 0, 0 }, new double[] { 0.1, 0.5, 0.6, 0.5 } },
            ['4'] = new[] { new double[] { 0, 1, 0, 0.5, 0.6, 0.5 }, new double[] { 0.6, 1, 0.6, 0 } },
            ['5'] = new[] { new double[] { 0.6, 1, 0, 1, 0, 0.5, 0.6, 0.5, 0.6, 0, 0, 0 } },
            ['6'] = new[] { new double[] { 0.6, 1, 0, 1, 0, 0, 0.6, 0, 0.6, 0.5, 0, 0.5 } },
            ['7'] = new[] { new double[] { 0, 1, 0.6, 1, 0.6, 0 } },
            ['8'] = new[] { new double[] { 0, 0, 0.6, 0, 0.6, 1, 0, 1, 0, 0 }, new double[] { 0, 0.5, 0.6, 0.5 } },
            ['9'] = new[] { new double[] { 0.6, 0.5, 0, 0.5, 0, 1, 0.6, 1, 0.6, 0, 0, 0 } },
            ['-'] = new[] { new double[] { 0.1, 0.5, 0.5, 0.5 } },
            ['M'] = new[] { new double[] { 0, 0, 0, 1, 0.3, 0.5, 0.6, 1, 0.6, 0 } },
        };

        public static double TextBreite(string text, double hoehe) =>
            text.Length == 0 ? 0 : ((text.Length - 1) * Vorschub + Breite) * hoehe;

        /// <summary>Polylines for the text, centred on <paramref name="mitte"/> and rotated by <paramref name="winkelGrad"/>.</summary>
        public static List<PathD> Erzeuge(string text, PointD mitte, double hoehe, double winkelGrad = 0.0)
        {
            var result = new List<PathD>();
            double breite = TextBreite(text, hoehe);
            double rad = Geo.DegToRad(winkelGrad);

            for (int i = 0; i < text.Length; i++)
            {
                if (!Zeichen.TryGetValue(text[i], out var striche))
                    continue;

                double x0 = i * Vorschub * hoehe - breite / 2.0;

                foreach (var strich in striche)
                {
                    var path = new PathD();
                    for (int k = 0; k + 1 < strich.Length; k += 2)
                    {
                        var p = new PointD(x0 + strich[k] * hoehe, (strich[k + 1] - 0.5) * hoehe);
                        path.Add(p.Rotate(rad).Add(mitte));
                    }
                    result.Add(path);
                }
            }

            return result;
        }
    }
}
