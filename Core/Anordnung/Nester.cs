using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Clipper2Lib;
using DxfSegmenter.Core.Segmentierung;

namespace DxfSegmenter.Core.Anordnung
{
    /// <summary>
    /// Distributes the segments onto as few tiles as possible (nesting).
    /// </summary>
    /// <remarks>
    /// Every tile is kept as an occupancy bitmap. A part is rasterised after
    /// being grown by half the part spacing plus half a raster cell
    /// diagonal: if the rasters do not overlap, the real parts are
    /// guaranteed to keep the required spacing.
    /// <para>
    /// Placement: for every rotation the lowest, then leftmost free position
    /// is searched (bottom-left strategy); the rotation with the lowest top
    /// edge wins. Parts are processed largest first, so the small
    /// connectors end up filling the gaps. A new tile is only created if a
    /// part fits on none of the existing tiles.
    /// </para>
    /// </remarks>
    public static class Nester
    {
        /// <summary>
        /// Raster cell size (mm). The segmentation keeps two cells of reserve
        /// in each direction so that every part can definitely be placed.
        /// </summary>
        public const double Raster = 2.0;
        private const double WinkelSchritt = 15.0;

        /// <summary>
        /// Places all segments (except those marked too large) on tiles and
        /// sets their tile index, rotation and position. Returns the number of
        /// tiles used. Any previous placement is discarded.
        /// </summary>
        public static int Anordnen(
            List<Segment> segmente,
            SegmenterSettings settings,
            IProgress<string>? progress = null,
            CancellationToken ct = default)
        {
            double breite = settings.KachelBreite;
            double hoehe = settings.KachelHoehe;
            double rand = settings.Randabstand;
            double aufweitung = settings.Teileabstand / 2.0 + Raster * 0.7072;

            var kacheln = new List<Belegung>();

            foreach (var seg in segmente)
                seg.Kachel = -1;

            var reihenfolge = segmente
                .Where(s => !s.ZuGross)
                .OrderByDescending(s => s.Flaeche)
                .ToList();

            int nr = 0;
            foreach (var seg in reihenfolge)
            {
                ct.ThrowIfCancellationRequested();
                progress?.Report($"Ordne Segment {++nr}/{reihenfolge.Count} an …");

                var varianten = Winkel(seg)
                    .Select(w => Variante.Erzeuge(seg, w, aufweitung))
                    .ToList();

                bool platziert = false;

                for (int k = 0; k <= kacheln.Count && !platziert; k++)
                {
                    if (k == kacheln.Count)
                        kacheln.Add(new Belegung(breite, hoehe));

                    var belegung = kacheln[k];
                    var treffer = new (int Gx, int Gy, double Oben, double Rechts)?[varianten.Count];

                    Parallel.For(0, varianten.Count, i =>
                    {
                        treffer[i] = belegung.Suche(varianten[i], rand);
                    });

                    int beste = -1;
                    for (int i = 0; i < treffer.Length; i++)
                    {
                        if (treffer[i] == null)
                            continue;

                        if (beste < 0 ||
                            treffer[i]!.Value.Oben < treffer[beste]!.Value.Oben - 1e-6 ||
                            (Math.Abs(treffer[i]!.Value.Oben - treffer[beste]!.Value.Oben) < 1e-6 &&
                             treffer[i]!.Value.Rechts < treffer[beste]!.Value.Rechts))
                        {
                            beste = i;
                        }
                    }

                    if (beste < 0)
                    {
                        // No room even on an empty tile: leave the part unplaced.
                        if (belegung.IstLeer)
                        {
                            kacheln.RemoveAt(k);
                            break;
                        }
                        continue;
                    }

                    var v = varianten[beste];
                    var (gx, gy, _, _) = treffer[beste]!.Value;

                    belegung.Belege(v, gx, gy);

                    seg.Kachel = k;
                    seg.Winkel = v.Winkel;
                    seg.Position = new PointD(gx * Raster - v.AnkerX, gy * Raster - v.AnkerY);
                    platziert = true;
                }
            }

            return kacheln.Count;
        }

        // Candidate rotations: the natural orientation in 90° steps first,
        // then every 15°, without duplicates.
        private static IEnumerable<double> Winkel(Segment seg)
        {
            var liste = new List<double>();

            void Add(double w)
            {
                w = ((w % 360.0) + 360.0) % 360.0;
                if (!liste.Any(x => Math.Abs(x - w) < 0.5 || Math.Abs(x - w) > 359.5))
                    liste.Add(w);
            }

            for (int i = 0; i < 4; i++)
                Add(seg.PassWinkel + 90.0 * i);

            for (double w = 0; w < 360.0; w += WinkelSchritt)
                Add(w);

            return liste;
        }

        // ---------------------------------------------------------
        // ONE SEGMENT IN ONE ROTATION, RASTERISED
        //
        // Each raster row stores the occupied column spans; a cell is
        // occupied if its centre lies inside the grown shape.
        // ---------------------------------------------------------
        private sealed class Variante
        {
            public double Winkel;

            // Raster origin (minimum corner of the grown shape) relative to
            // the centroid, and the real (not grown) extent.
            public double AnkerX, AnkerY;
            public double MinX, MinY, MaxX, MaxY;

            public int Zeilen;
            public List<(int X0, int X1)>[] Spannen = Array.Empty<List<(int, int)>>();

            public static Variante Erzeuge(Segment seg, double winkel, double aufweitung)
            {
                var gedreht = Geo.Transform(seg.Form, seg.Schwerpunkt, winkel, new PointD(0, 0));
                var echt = Clipper.GetBounds(gedreht);

                var gross = Clipper.InflatePaths(
                    gedreht, aufweitung, JoinType.Round, EndType.Polygon, 2.0, Geo.Precision, 0.1);
                var gb = Clipper.GetBounds(gross);

                var v = new Variante
                {
                    Winkel = winkel,
                    AnkerX = gb.left,
                    AnkerY = gb.top,
                    MinX = echt.left,
                    MinY = echt.top,
                    MaxX = echt.right,
                    MaxY = echt.bottom,
                    Zeilen = Math.Max(1, (int)Math.Ceiling(gb.Height / Raster))
                };

                v.Spannen = new List<(int, int)>[v.Zeilen];

                for (int j = 0; j < v.Zeilen; j++)
                {
                    double y = v.AnkerY + (j + 0.5) * Raster;
                    var xs = new List<double>();

                    foreach (var path in gross)
                    {
                        int n = path.Count;
                        for (int a = 0, b = n - 1; a < n; b = a++)
                        {
                            PointD p = path[a], q = path[b];
                            if ((p.y > y) != (q.y > y))
                                xs.Add(p.x + (y - p.y) * (q.x - p.x) / (q.y - p.y));
                        }
                    }

                    xs.Sort();
                    var spannen = new List<(int, int)>();

                    for (int i = 0; i + 1 < xs.Count; i += 2)
                    {
                        int x0 = (int)Math.Ceiling((xs[i] - v.AnkerX) / Raster - 0.5);
                        int x1 = (int)Math.Floor((xs[i + 1] - v.AnkerX) / Raster - 0.5);
                        if (x1 >= x0)
                            spannen.Add((x0, x1));
                    }

                    v.Spannen[j] = spannen;
                }

                return v;
            }
        }

        // ---------------------------------------------------------
        // OCCUPANCY RASTER OF ONE TILE (bit mask per row)
        //
        // Collision tests work on 64-bit words; on a collision the
        // search jumps right past the occupied run instead of moving
        // one cell at a time.
        // ---------------------------------------------------------
        private sealed class Belegung
        {
            private readonly double _breite, _hoehe;
            private readonly int _spalten, _zeilen, _worte;
            private readonly ulong[] _bits;

            public bool IstLeer { get; private set; } = true;

            public Belegung(double breite, double hoehe)
            {
                _breite = breite;
                _hoehe = hoehe;
                _spalten = (int)Math.Ceiling(breite / Raster);
                _zeilen = (int)Math.Ceiling(hoehe / Raster);
                _worte = (_spalten + 63) / 64;
                _bits = new ulong[_zeilen * _worte];
            }

            // First occupied bit in [a, b], or -1.
            private int ErstesBelegtes(int zeile, int a, int b)
            {
                int basis = zeile * _worte;
                for (int w = a >> 6; w <= b >> 6; w++)
                {
                    ulong maske = ulong.MaxValue;
                    if (w == a >> 6) maske &= ulong.MaxValue << (a & 63);
                    if (w == b >> 6) maske &= ulong.MaxValue >> (63 - (b & 63));

                    ulong treffer = _bits[basis + w] & maske;
                    if (treffer != 0)
                        return (w << 6) + BitOperations.TrailingZeroCount(treffer);
                }
                return -1;
            }

            // First free bit at or after column ab (or the row width).
            private int ErstesFreies(int zeile, int ab)
            {
                int basis = zeile * _worte;
                for (int x = ab; x < _spalten; x++)
                {
                    if ((_bits[basis + (x >> 6)] & (1UL << (x & 63))) == 0)
                        return x;
                }
                return _spalten;
            }

            // Bottom-left search: lowest row first, then leftmost column.
            // Returns the grid position plus the resulting top and right edge.
            public (int Gx, int Gy, double Oben, double Rechts)? Suche(Variante v, double rand)
            {
                // Allowed grid range so that the real shape stays inside the usable area.
                int gxMin = (int)Math.Ceiling((rand - v.MinX + v.AnkerX) / Raster - 1e-9);
                int gxMax = (int)Math.Floor((_breite - rand - v.MaxX + v.AnkerX) / Raster + 1e-9);
                int gyMin = (int)Math.Ceiling((rand - v.MinY + v.AnkerY) / Raster - 1e-9);
                int gyMax = (int)Math.Floor((_hoehe - rand - v.MaxY + v.AnkerY) / Raster + 1e-9);

                for (int gy = gyMin; gy <= gyMax; gy++)
                {
                    int gx = gxMin;
                    while (gx <= gxMax)
                    {
                        int sprung = Kollision(v, gx, gy);
                        if (sprung == 0)
                        {
                            return (gx, gy,
                                gy * Raster - v.AnkerY + v.MaxY,
                                gx * Raster - v.AnkerX + v.MaxX);
                        }
                        gx += sprung;
                    }
                }

                return null;
            }

            // 0 = free, otherwise the minimum shift to the right.
            private int Kollision(Variante v, int gx, int gy)
            {
                for (int j = 0; j < v.Zeilen; j++)
                {
                    int zeile = gy + j;
                    if (zeile < 0 || zeile >= _zeilen)
                        continue;

                    foreach (var (x0, x1) in v.Spannen[j])
                    {
                        int aRoh = gx + x0;
                        int a = Math.Max(0, aRoh);
                        int b = Math.Min(_spalten - 1, gx + x1);
                        if (a > b)
                            continue;

                        int c = ErstesBelegtes(zeile, a, b);
                        if (c >= 0)
                            return Math.Max(1, ErstesFreies(zeile, c) - aRoh);
                    }
                }

                return 0;
            }

            // Marks the cells of a placed part as occupied.
            public void Belege(Variante v, int gx, int gy)
            {
                for (int j = 0; j < v.Zeilen; j++)
                {
                    int zeile = gy + j;
                    if (zeile < 0 || zeile >= _zeilen)
                        continue;

                    foreach (var (x0, x1) in v.Spannen[j])
                    {
                        int a = Math.Max(0, gx + x0);
                        int b = Math.Min(_spalten - 1, gx + x1);
                        for (int x = a; x <= b; x++)
                            _bits[zeile * _worte + (x >> 6)] |= 1UL << (x & 63);
                    }
                }

                IstLeer = false;
            }
        }
    }
}
