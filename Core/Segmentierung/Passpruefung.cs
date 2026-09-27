using System;
using System.Collections.Generic;
using System.Linq;
using Clipper2Lib;

namespace DxfSegmenter.Core.Segmentierung
{
    // ---------------------------------------------------------
    // PASST EIN TEIL (GEDREHT) IN EIN RECHTECK?
    //
    // Geprüft werden alle Winkel in 1-Grad-Schritten sowie die
    // Kantenrichtungen der konvexen Hülle.
    // ---------------------------------------------------------
    public static class Passpruefung
    {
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

        // ---------------------------------------------------------
        // STRENGE PRÜFUNG FÜR DIE SEGMENTIERUNG
        //
        // Das Teil muss in seiner natürlichen Ausrichtung (kleinstes
        // umschließendes Rechteck) in das Rechteck passen. Diagonal
        // eingepasste, überlange Teile würden eine ganze Kachel
        // belegen und lassen sich schlecht zusammen anordnen.
        // ---------------------------------------------------------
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
