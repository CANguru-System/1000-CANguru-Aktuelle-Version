using System;
using System.Collections.Generic;
using Clipper2Lib;

namespace DxfSegmenter.Core.Trassen
{
    /// <summary>
    /// Result of the roadbed detection (<see cref="TrassenErkennung"/>).
    /// </summary>
    /// <remarks>
    /// German terms used throughout the code: "Trasse" = roadbed (the plywood
    /// strip the track is mounted on), "Kette" = chain of edge lines,
    /// "Stück" = short band piece, "Fläche" = merged roadbed area.
    /// </remarks>
    public sealed class TrassenNetz
    {
        /// <summary>Detected or configured roadbed width (mm).</summary>
        public double Breite { get; set; }

        /// <summary>Connected roadbed edge lines.</summary>
        public List<TrassenKette> Ketten { get; } = new();

        /// <summary>Height markers read from the DXF.</summary>
        public List<HoehenMarke> Marken { get; } = new();

        /// <summary>Short band pieces, the building blocks of the merged areas.</summary>
        public List<TrassenStueck> Stuecke { get; } = new();

        /// <summary>Merged roadbed areas, one per height level / connected region.</summary>
        public List<TrassenFlaeche> Flaechen { get; } = new();

        /// <summary>Messages for the user (unassigned lines, suspicious heights, ...).</summary>
        public List<string> Hinweise { get; } = new();
    }

    /// <summary>
    /// One connected roadbed edge line ("chain") and the lines derived from it.
    /// </summary>
    /// <remarks>
    /// <see cref="Rand"/>, <see cref="Gegenrand"/> and <see cref="Mittellinie"/>
    /// have the same number of points: point i of the edge corresponds to
    /// point i of both offset lines. The parameter u used by all methods is
    /// the arc length along <see cref="Rand"/>.
    /// </remarks>
    public sealed class TrassenKette
    {
        public int Id { get; init; }

        /// <summary>The edge line itself; for closed chains the last point equals the first.</summary>
        public PathD Rand { get; init; } = new();

        public bool Geschlossen { get; init; }

        /// <summary>True if most of the chain is drawn dotted (hidden track).</summary>
        public bool Gepunktet { get; init; }

        /// <summary>Side of the roadbed: +1 = left of the edge, -1 = right, 0 = unknown.</summary>
        public int Seite { get; set; }

        /// <summary>The edge offset by the full roadbed width (the opposite edge).</summary>
        public PathD Gegenrand { get; set; } = new();

        /// <summary>The edge offset by half the roadbed width (the track centre line).</summary>
        public PathD Mittellinie { get; set; } = new();

        /// <summary>Cumulative arc length at every point of <see cref="Rand"/>.</summary>
        public double[] Laenge { get; init; } = Array.Empty<double>();

        public double Gesamtlaenge => Laenge.Length > 0 ? Laenge[^1] : 0.0;

        /// <summary>Height samples (u, height in mm), sorted by u.</summary>
        public List<(double U, double Hoehe)> Hoehenprofil { get; } = new();

        // ---------------------------------------------------------
        // LOCATE A POSITION ON THE CHAIN
        // ---------------------------------------------------------

        /// <summary>Segment index and fraction (0..1) for arc length u (binary search).</summary>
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

        /// <summary>Interpolated point on any of the index-aligned lines (edge, offset, centre).</summary>
        public static PointD PointAt(PathD path, (int Index, double Frac) loc) =>
            Geo.Lerp(path[loc.Index], path[loc.Index + 1], loc.Frac);

        /// <summary>Unit tangent of the edge line at arc length u.</summary>
        public PointD TangentAt(double u)
        {
            var loc = Locate(u);
            return Rand[loc.Index + 1].Sub(Rand[loc.Index]).Unit();
        }

        /// <summary>Section of one of the index-aligned lines between arc lengths u0 and u1.</summary>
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
        // HEIGHT AT POSITION u (NaN = unknown)
        // ---------------------------------------------------------

        /// <summary>
        /// Linearly interpolated height at arc length u. Open chains keep the
        /// first/last value beyond the samples; closed chains interpolate
        /// across the start point.
        /// </summary>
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

                // Interpolate across the start of the closed chain.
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

    /// <summary>A height marker from the DXF (numeric text plus "T" symbol).</summary>
    public sealed class HoehenMarke
    {
        /// <summary>Anchor point of the marker (tip of the "T" stem, or the text position).</summary>
        public PointD Position { get; init; }

        /// <summary>Height in mm.</summary>
        public double Hoehe { get; init; }

        /// <summary>True if the marker could be assigned to a track.</summary>
        public bool Zugeordnet { get; set; }
    }

    /// <summary>
    /// A short piece (about 100 mm) of one roadbed band. Pieces are the units
    /// that are merged into areas, which allows height-aware merging.
    /// </summary>
    public sealed class TrassenStueck
    {
        public int Id { get; init; }

        /// <summary>Chain this piece belongs to.</summary>
        public int KetteId { get; init; }

        /// <summary>Position of the piece along its chain.</summary>
        public int Index { get; init; }

        /// <summary>Band outline (edge section + reversed opposite edge), counter-clockwise.</summary>
        public PathD Polygon { get; init; } = new();

        /// <summary>Centre line section of this piece.</summary>
        public PathD Mitte { get; init; } = new();

        public RectD Box { get; init; }

        public double HoeheMin { get; init; } = double.NaN;

        public double HoeheMax { get; init; } = double.NaN;

        /// <summary>Area the piece was assigned to (-1 = not yet assigned).</summary>
        public int FlaecheId { get; set; } = -1;
    }

    /// <summary>A continuous centre line section inside one area.</summary>
    public sealed class TrassenMittellinie
    {
        public PathD Punkte { get; init; } = new();

        /// <summary>True if the line forms a complete loop (e.g. an oval).</summary>
        public bool Geschlossen { get; init; }
    }

    /// <summary>A merged roadbed area on one height level.</summary>
    public sealed class TrassenFlaeche
    {
        public int Id { get; init; }

        /// <summary>Separate parts, each an outer contour plus holes.</summary>
        public List<PathsD> Teile { get; } = new();

        /// <summary>Centre lines running through this area; cuts are placed perpendicular to them.</summary>
        public List<TrassenMittellinie> Mittellinien { get; } = new();

        public double HoeheMin { get; set; } = double.NaN;

        public double HoeheMax { get; set; } = double.NaN;
    }
}
