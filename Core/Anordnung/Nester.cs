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
    // ---------------------------------------------------------
    // SEGMENTE AUF KACHELN VERTEILEN (NESTING)
    //
    // Jede Kachel wird als Belegungsraster geführt. Ein Teil wird
    // um den halben Teileabstand plus eine halbe Rasterdiagonale
    // vergrößert gerastert; überlappen sich die Raster nicht,
    // überlappen sich auch die Teile sicher nicht.
    //
    // Platzierung: für jede Drehung die unterste, dann linkeste
    // freie Position (Bottom-Left); gewählt wird die Drehung mit
    // der niedrigsten Oberkante. Neue Kacheln werden nur angelegt,
    // wenn das Teil auf keine vorhandene passt.
    // ---------------------------------------------------------
    public static class Nester
    {
        // Rasterweite (mm). Die Segmentierung lässt je Richtung zwei
        // Rasterzellen Reserve, damit jedes Teil sicher platzierbar ist.
        public const double Raster = 2.0;
        private const double WinkelSchritt = 15.0;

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
                        // Selbst auf einer leeren Kachel kein Platz.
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
        // EIN SEGMENT IN EINER DREHLAGE ALS RASTER
        // ---------------------------------------------------------
        private sealed class Variante
        {
            public double Winkel;

            // Rasterursprung (min. Ecke der vergrößerten Form) relativ
            // zum Schwerpunkt, sowie die echte Ausdehnung.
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
        // BELEGUNGSRASTER EINER KACHEL (Bitmaske je Zeile)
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

            // Erstes belegtes Bit in [a, b] oder -1.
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

            public (int Gx, int Gy, double Oben, double Rechts)? Suche(Variante v, double rand)
            {
                // Zulässiger Bereich, damit die echte Form im Nutzbereich liegt.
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

            // 0 = frei, sonst Mindestverschiebung nach rechts.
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
