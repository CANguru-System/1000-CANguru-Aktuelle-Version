using System;
using System.Collections.Generic;
using Clipper2Lib;

namespace DxfSegmenter.Core.Trassen
{
    // ---------------------------------------------------------
    // ERGEBNIS DER TRASSENERKENNUNG
    // ---------------------------------------------------------
    public sealed class TrassenNetz
    {
        // Ermittelte oder vorgegebene Trassenbreite (mm).
        public double Breite { get; set; }

        public List<TrassenKette> Ketten { get; } = new();

        public List<HoehenMarke> Marken { get; } = new();

        public List<TrassenStueck> Stuecke { get; } = new();

        public List<TrassenFlaeche> Flaechen { get; } = new();

        // Hinweise für den Benutzer (nicht zuordenbare Linien usw.).
        public List<string> Hinweise { get; } = new();
    }

    // ---------------------------------------------------------
    // EINE ZUSAMMENHÄNGENDE TRASSENRANDLINIE
    //
    // Rand, Gegenrand und Mittellinie haben dieselbe Punktzahl;
    // Punkt i des Randes entspricht Punkt i der Versatzlinien.
    // Parameter u ist die Bogenlänge entlang des Randes.
    // ---------------------------------------------------------
    public sealed class TrassenKette
    {
        public int Id { get; init; }

        // Bei geschlossenen Ketten ist der letzte Punkt gleich dem ersten.
        public PathD Rand { get; init; } = new();

        public bool Geschlossen { get; init; }

        public bool Gepunktet { get; init; }

        // +1: Trasse liegt links vom Rand, -1: rechts, 0: unbekannt.
        public int Seite { get; set; }

        public PathD Gegenrand { get; set; } = new();

        public PathD Mittellinie { get; set; } = new();

        public double[] Laenge { get; init; } = Array.Empty<double>();

        public double Gesamtlaenge => Laenge.Length > 0 ? Laenge[^1] : 0.0;

        // Höhenstützstellen (u, Höhe), nach u sortiert.
        public List<(double U, double Hoehe)> Hoehenprofil { get; } = new();

        // ---------------------------------------------------------
        // POSITION AUF DER KETTE SUCHEN
        // ---------------------------------------------------------
        public (int Index, double Frac) Locate(double u)
        {
            int n = Laenge.Length;
            if (n < 2)
                return (0, 0.0);

            if (u <= 0)
                return (0, 0.0);

            if (u >= Laenge[^1])
                return (n - 2, 1.0);

            int lo = 0, hi = n - 2;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                if (Laenge[mid] <= u)
                    lo = mid;
                else
                    hi = mid - 1;
            }

            double seg = Laenge[lo + 1] - Laenge[lo];
            return (lo, seg > 1e-12 ? (u - Laenge[lo]) / seg : 0.0);
        }

        public static PointD PointAt(PathD path, (int Index, double Frac) loc) =>
            Geo.Lerp(path[loc.Index], path[loc.Index + 1], loc.Frac);

        public PointD TangentAt(double u)
        {
            var loc = Locate(u);
            return Rand[loc.Index + 1].Sub(Rand[loc.Index]).Unit();
        }

        // Teilstück einer Linie zwischen u0 und u1.
        public PathD SubPath(PathD path, double u0, double u1)
        {
            var a = Locate(u0);
            var b = Locate(u1);
            var result = new PathD { PointAt(path, a) };

            for (int v = a.Index + 1; v <= b.Index; v++)
            {
                if (Laenge[v] > u0 + 1e-9 && Laenge[v] < u1 - 1e-9)
                    result.Add(path[v]);
            }

            result.Add(PointAt(path, b));
            return result;
        }

        // ---------------------------------------------------------
        // HÖHE AN STELLE u (NaN = unbekannt)
        // ---------------------------------------------------------
        public double HoeheBei(double u)
        {
            var profil = Hoehenprofil;

            if (profil.Count == 0)
                return double.NaN;

            if (profil.Count == 1)
                return profil[0].Hoehe;

            if (u <= profil[0].U || u >= profil[^1].U)
            {
                if (!Geschlossen)
                    return u <= profil[0].U ? profil[0].Hoehe : profil[^1].Hoehe;

                // Über den Anfang der geschlossenen Kette interpolieren.
                double span = Gesamtlaenge - profil[^1].U + profil[0].U;
                double pos = u >= profil[^1].U ? u - profil[^1].U : u + Gesamtlaenge - profil[^1].U;
                double t = span > 1e-9 ? pos / span : 0.0;
                return profil[^1].Hoehe + (profil[0].Hoehe - profil[^1].Hoehe) * t;
            }

            for (int i = 0; i < profil.Count - 1; i++)
            {
                if (u >= profil[i].U && u <= profil[i + 1].U)
                {
                    double span = profil[i + 1].U - profil[i].U;
                    double t = span > 1e-9 ? (u - profil[i].U) / span : 0.0;
                    return profil[i].Hoehe + (profil[i + 1].Hoehe - profil[i].Hoehe) * t;
                }
            }

            return profil[^1].Hoehe;
        }
    }

    // ---------------------------------------------------------
    // HÖHENMARKE AUS DEM DXF
    // ---------------------------------------------------------
    public sealed class HoehenMarke
    {
        public PointD Position { get; init; }

        public double Hoehe { get; init; }

        public bool Zugeordnet { get; set; }
    }

    // ---------------------------------------------------------
    // KURZES STÜCK EINES TRASSENBANDES (Baustein der Vereinigung)
    // ---------------------------------------------------------
    public sealed class TrassenStueck
    {
        public int Id { get; init; }

        public int KetteId { get; init; }

        public int Index { get; init; }

        public PathD Polygon { get; init; } = new();

        public PathD Mitte { get; init; } = new();

        public RectD Box { get; init; }

        public double HoeheMin { get; init; } = double.NaN;

        public double HoeheMax { get; init; } = double.NaN;

        public int FlaecheId { get; set; } = -1;
    }

    // ---------------------------------------------------------
    // MITTELLINIE INNERHALB EINER FLÄCHE
    // ---------------------------------------------------------
    public sealed class TrassenMittellinie
    {
        public PathD Punkte { get; init; } = new();

        public bool Geschlossen { get; init; }
    }

    // ---------------------------------------------------------
    // ZUSAMMENHÄNGENDE TRASSENFLÄCHE AUF EINER HÖHENLAGE
    // ---------------------------------------------------------
    public sealed class TrassenFlaeche
    {
        public int Id { get; init; }

        // Einzelteile: jeweils Außenkontur + Löcher.
        public List<PathsD> Teile { get; } = new();

        public List<TrassenMittellinie> Mittellinien { get; } = new();

        public double HoeheMin { get; set; } = double.NaN;

        public double HoeheMax { get; set; } = double.NaN;
    }
}
