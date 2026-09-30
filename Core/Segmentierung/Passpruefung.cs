using System;
using System.Collections.Generic;
using System.Linq;
using Clipper2Lib;

namespace DxfSegmenter.Core.Segmentierung
{
    /// <summary>
    /// Fit tests: does a part (possibly rotated) fit into a rectangle?
    /// </summary>
    /// <remarks>
    /// <see cref="Passt(PathsD, double, double, out double)"/> tries all
    /// angles in 1° steps plus the edge directions of the convex hull and is
    /// used where any orientation is acceptable.
    /// <see cref="PasstAusgerichtet"/> is the stricter test used by the
    /// segmentation.
    /// </remarks>
    public static class Passpruefung
    {
        /// <summary>
        /// True if the part fits into breite × hoehe in some orientation;
        /// <paramref name="winkel"/> receives the rotation with the most slack.
        /// Only the outer contour is considered.
        /// </summary>
        public static bool Passt(PathsD teil, double breite, double hoehe, out double winkel)
        {
            winkel = 0.0;

            if (teil.Count == 0 || teil[0].Count < 3)
                return false;

            var huelle = Geo.ConvexHull(teil[0]);
            if (huelle.Count < 3)
                return false;

            var winkelListe = new List<double>();
            for (int w = 0; w < 180; w++)
                winkelListe.Add(w);

            for (int i = 0; i < huelle.Count; i++)
            {
                PointD d = huelle[(i + 1) % huelle.Count].Sub(huelle[i]);
                double kante = Math.Atan2(d.y, d.x) * 180.0 / Math.PI;
                winkelListe.Add(-kante);
                winkelListe.Add(90.0 - kante);
            }

            double besterSpielraum = double.NegativeInfinity;

            foreach (double w in winkelListe)
            {
                double rad = Geo.DegToRad(w);
                double c = Math.Cos(rad), s = Math.Sin(rad);
                double minX = double.MaxValue, maxX = double.MinValue;
                double minY = double.MaxValue, maxY = double.MinValue;

                foreach (var p in huelle)
                {
                    double x = p.x * c - p.y * s;
                    double y = p.x * s + p.y * c;
                    minX = Math.Min(minX, x);
                    maxX = Math.Max(maxX, x);
                    minY = Math.Min(minY, y);
                    maxY = Math.Max(maxY, y);
                }

                double spielraum = Math.Min(breite - (maxX - minX), hoehe - (maxY - minY));

                if (spielraum > besterSpielraum)
                {
                    besterSpielraum = spielraum;
                    winkel = w;
                }
            }

            winkel = ((winkel % 360.0) + 360.0) % 360.0;
            return besterSpielraum >= 0.0;
        }

        public static bool Passt(PathsD teil, double breite, double hoehe) =>
            Passt(teil, breite, hoehe, out _);

        /// <summary>
        /// Strict test used by the segmentation: the part must fit in its
        /// natural orientation (minimum-area bounding rectangle).
        /// </summary>
        /// <remarks>
        /// Overlong parts that only fit diagonally would occupy a whole tile
        /// each and pack badly. <paramref name="maxLaenge"/> (if &gt; 0) further
        /// limits the long side. <paramref name="winkel"/> receives the rotation
        /// that aligns the long side with the x axis.
        /// </remarks>
        public static bool PasstAusgerichtet(PathsD teil, double breite, double hoehe, double maxLaenge, out double winkel)
        {
            winkel = 0.0;

            if (teil.Count == 0 || teil[0].Count < 3)
                return false;

            var huelle = Geo.ConvexHull(teil[0]);
            if (huelle.Count < 3)
                return false;

            double besteFlaeche = double.MaxValue;
            double lang = 0, kurz = 0;

            for (int i = 0; i < huelle.Count; i++)
            {
                PointD d = huelle[(i + 1) % huelle.Count].Sub(huelle[i]);
                double w = -Math.Atan2(d.y, d.x) * 180.0 / Math.PI;
                var (bx, by) = Ausdehnung(huelle, w);

                if (bx * by < besteFlaeche)
                {
                    besteFlaeche = bx * by;
                    winkel = bx >= by ? w : w + 90.0;
                    lang = Math.Max(bx, by);
                    kurz = Math.Min(bx, by);
                }
            }

            winkel = ((winkel % 360.0) + 360.0) % 360.0;

            double grossSeite = Math.Max(breite, hoehe);
            double kleinSeite = Math.Min(breite, hoehe);

            if (maxLaenge > 0)
                grossSeite = Math.Min(grossSeite, maxLaenge);

            return lang <= grossSeite && kurz <= kleinSeite;
        }

        /// <summary>
        /// Size of a part in its natural orientation (minimum-area bounding
        /// rectangle): long side and short side in mm. Used in user messages.
        /// </summary>
        public static (double Lang, double Kurz) Abmessungen(PathsD teil)
        {
            if (teil.Count == 0 || teil[0].Count < 3)
                return (0, 0);

            var huelle = Geo.ConvexHull(teil[0]);
            if (huelle.Count < 3)
                return (0, 0);

            double besteFlaeche = double.MaxValue, lang = 0, kurz = 0;

            for (int i = 0; i < huelle.Count; i++)
            {
                PointD d = huelle[(i + 1) % huelle.Count].Sub(huelle[i]);
                var (bx, by) = Ausdehnung(huelle, -Math.Atan2(d.y, d.x) * 180.0 / Math.PI);

                if (bx * by < besteFlaeche)
                {
                    besteFlaeche = bx * by;
                    lang = Math.Max(bx, by);
                    kurz = Math.Min(bx, by);
                }
            }

            return (lang, kurz);
        }

        private static (double, double) Ausdehnung(PathD punkte, double winkelGrad)
        {
            double rad = Geo.DegToRad(winkelGrad);
            double c = Math.Cos(rad), s = Math.Sin(rad);
            double minX = double.MaxValue, maxX = double.MinValue;
            double minY = double.MaxValue, maxY = double.MinValue;

            foreach (var p in punkte)
            {
                double x = p.x * c - p.y * s;
                double y = p.x * s + p.y * c;
                minX = Math.Min(minX, x);
                maxX = Math.Max(maxX, x);
                minY = Math.Min(minY, y);
                maxY = Math.Max(maxY, y);
            }

            return (maxX - minX, maxY - minY);
        }
    }
}
