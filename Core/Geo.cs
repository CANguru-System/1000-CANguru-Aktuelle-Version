using System;
using System.Collections.Generic;
using System.Linq;
using Clipper2Lib;

namespace DxfSegmenter.Core
{
    // ---------------------------------------------------------
    // VEKTOR- UND POLYGONHILFEN
    //
    // Alle Berechnungen arbeiten mit Clipper2-PointD in
    // DXF-Einheiten (Millimeter). Ein "Teil" (PathsD) besteht
    // aus einer Außenkontur und optional weiteren Lochkonturen.
    // ---------------------------------------------------------
    public static class Geo
    {
        // Rundungsgenauigkeit (Nachkommastellen) für Clipper2.
        public const int Precision = 3;

        public static PointD Add(this PointD a, PointD b) => new(a.x + b.x, a.y + b.y);

        public static PointD Sub(this PointD a, PointD b) => new(a.x - b.x, a.y - b.y);

        public static PointD Mul(this PointD a, double f) => new(a.x * f, a.y * f);

        public static double Dot(this PointD a, PointD b) => a.x * b.x + a.y * b.y;

        public static double Cross(this PointD a, PointD b) => a.x * b.y - a.y * b.x;

        public static double Len(this PointD a) => Math.Sqrt(a.x * a.x + a.y * a.y);

        public static double Dist(PointD a, PointD b) => a.Sub(b).Len();

        public static PointD Unit(this PointD a)
        {
            double len = a.Len();
            return len < 1e-12 ? new PointD(0, 0) : new PointD(a.x / len, a.y / len);
        }

        // Linke Normale (90 Grad gegen den Uhrzeigersinn).
        public static PointD Perp(this PointD a) => new(-a.y, a.x);

        public static PointD Lerp(PointD a, PointD b, double t) =>
            new(a.x + (b.x - a.x) * t, a.y + (b.y - a.y) * t);

        public static PointD Rotate(this PointD p, double angleRad)
        {
            double c = Math.Cos(angleRad);
            double s = Math.Sin(angleRad);
            return new PointD(p.x * c - p.y * s, p.x * s + p.y * c);
        }

        public static double DegToRad(double deg) => deg * Math.PI / 180.0;

        // ---------------------------------------------------------
        // PUNKT IN POLYGON (Gerade-Ungerade-Regel über alle Konturen)
        // ---------------------------------------------------------
        public static bool Inside(PathD path, PointD p)
        {
            bool inside = false;
            int n = path.Count;

            for (int i = 0, j = n - 1; i < n; j = i++)
            {
                PointD a = path[i];
                PointD b = path[j];

                if ((a.y > p.y) != (b.y > p.y) &&
                    p.x < (b.x - a.x) * (p.y - a.y) / (b.y - a.y) + a.x)
                {
                    inside = !inside;
                }
            }

            return inside;
        }

        public static bool Inside(PathsD part, PointD p)
        {
            bool inside = false;

            foreach (var path in part)
            {
                if (Inside(path, p))
                    inside = !inside;
            }

            return inside;
        }

        // ---------------------------------------------------------
        // STRAHL GEGEN KONTUREN
        //
        // Liefert den kleinsten Abstand t > minT, an dem der Strahl
        // origin + t * dir (dir normiert) eine Kante schneidet.
        // ---------------------------------------------------------
        public static double RayExit(PathsD part, PointD origin, PointD dir, double maxDist, double minT = 1e-6)
        {
            double best = double.PositiveInfinity;

            foreach (var path in part)
            {
                int n = path.Count;
                for (int i = 0, j = n - 1; i < n; j = i++)
                {
                    double t = RaySegment(origin, dir, path[j], path[i]);
                    if (t > minT && t < best)
                        best = t;
                }
            }

            return best <= maxDist ? best : double.PositiveInfinity;
        }

        public static double RaySegment(PointD origin, PointD dir, PointD a, PointD b)
        {
            PointD s = b.Sub(a);
            double denom = dir.Cross(s);

            if (Math.Abs(denom) < 1e-12)
                return double.NaN;

            PointD ao = a.Sub(origin);
            double t = ao.Cross(s) / denom;
            double u = ao.Cross(dir) / denom;

            if (u < 0.0 || u > 1.0)
                return double.NaN;

            return t;
        }

        // ---------------------------------------------------------
        // ABSTAND PUNKT - STRECKE
        // ---------------------------------------------------------
        public static double DistToSegment(PointD p, PointD a, PointD b, out double t)
        {
            PointD ab = b.Sub(a);
            double len2 = ab.Dot(ab);

            t = len2 < 1e-12 ? 0.0 : Math.Clamp(p.Sub(a).Dot(ab) / len2, 0.0, 1.0);

            return Dist(p, Lerp(a, b, t));
        }

        public static double DistToBoundary(PathsD part, PointD p)
        {
            double best = double.PositiveInfinity;

            foreach (var path in part)
            {
                int n = path.Count;
                for (int i = 0, j = n - 1; i < n; j = i++)
                    best = Math.Min(best, DistToSegment(p, path[j], path[i], out _));
            }

            return best;
        }

        // ---------------------------------------------------------
        // KONVEXE HÜLLE (Monotone Chain)
        // ---------------------------------------------------------
        public static PathD ConvexHull(IEnumerable<PointD> points)
        {
            var pts = points
                .OrderBy(p => p.x)
                .ThenBy(p => p.y)
                .ToList();

            if (pts.Count < 3)
                return new PathD(pts);

            var hull = new PointD[pts.Count * 2];
            int k = 0;

            for (int i = 0; i < pts.Count; i++)
            {
                while (k >= 2 && hull[k - 1].Sub(hull[k - 2]).Cross(pts[i].Sub(hull[k - 2])) <= 0)
                    k--;
                hull[k++] = pts[i];
            }

            for (int i = pts.Count - 2, lower = k + 1; i >= 0; i--)
            {
                while (k >= lower && hull[k - 1].Sub(hull[k - 2]).Cross(pts[i].Sub(hull[k - 2])) <= 0)
                    k--;
                hull[k++] = pts[i];
            }

            return new PathD(hull.Take(k - 1));
        }

        // ---------------------------------------------------------
        // TRANSFORMATION: um pivot drehen und nach target verschieben
        // ---------------------------------------------------------
        public static PathsD Transform(PathsD part, PointD pivot, double angleDeg, PointD target)
        {
            double rad = DegToRad(angleDeg);
            var result = new PathsD(part.Count);

            foreach (var path in part)
            {
                var p2 = new PathD(path.Count);
                foreach (var p in path)
                    p2.Add(p.Sub(pivot).Rotate(rad).Add(target));
                result.Add(p2);
            }

            return result;
        }

        public static PointD Transform(PointD p, PointD pivot, double angleDeg, PointD target) =>
            p.Sub(pivot).Rotate(DegToRad(angleDeg)).Add(target);

        // ---------------------------------------------------------
        // FLÄCHENSCHWERPUNKT EINES TEILS (inkl. Löcher)
        // ---------------------------------------------------------
        public static PointD Centroid(PathsD part)
        {
            double a = 0, cx = 0, cy = 0;

            foreach (var path in part)
            {
                int n = path.Count;
                for (int i = 0, j = n - 1; i < n; j = i++)
                {
                    double f = path[j].x * path[i].y - path[i].x * path[j].y;
                    a += f;
                    cx += (path[j].x + path[i].x) * f;
                    cy += (path[j].y + path[i].y) * f;
                }
            }

            if (Math.Abs(a) < 1e-9)
            {
                var b = Clipper.GetBounds(part);
                return b.MidPoint();
            }

            return new PointD(cx / (3.0 * a), cy / (3.0 * a));
        }

        // ---------------------------------------------------------
        // DÜNNES RECHTECK ENTLANG EINER STRECKE (für Schnitte)
        // ---------------------------------------------------------
        public static PathD ThinRect(PointD a, PointD b, double width)
        {
            PointD n = b.Sub(a).Unit().Perp().Mul(width / 2.0);

            return new PathD
            {
                a.Sub(n),
                b.Sub(n),
                b.Add(n),
                a.Add(n)
            };
        }

        public static PathD RectPath(double left, double bottom, double right, double top) =>
            new PathD
            {
                new PointD(left, bottom),
                new PointD(right, bottom),
                new PointD(right, top),
                new PointD(left, top)
            };

        // ---------------------------------------------------------
        // POLYTREE IN EINZELTEILE (Außenkontur + Löcher) ZERLEGEN
        // ---------------------------------------------------------
        public static List<PathsD> SplitParts(PolyTreeD tree)
        {
            var parts = new List<PathsD>();
            CollectParts(tree, parts);
            return parts;
        }

        private static void CollectParts(PolyPathD node, List<PathsD> parts)
        {
            for (int i = 0; i < node.Count; i++)
            {
                var outer = node[i];
                var part = new PathsD { outer.Polygon! };

                for (int j = 0; j < outer.Count; j++)
                {
                    var hole = outer[j];
                    part.Add(hole.Polygon!);

                    // Inseln innerhalb eines Loches sind eigene Teile.
                    CollectParts(hole, parts);
                }

                parts.Add(part);
            }
        }

        public static List<PathsD> BooleanParts(ClipType type, PathsD subject, PathsD clip)
        {
            var tree = new PolyTreeD();
            Clipper.BooleanOp(type, subject, clip, tree, FillRule.NonZero, Precision);
            return SplitParts(tree);
        }

        public static PathsD Flatten(IEnumerable<PathsD> parts)
        {
            var result = new PathsD();
            foreach (var part in parts)
                result.AddRange(part);
            return result;
        }

        public static double Area(PathsD part) => Math.Abs(Clipper.Area(part));

        public static int HoleCount(PathsD part) => Math.Max(0, part.Count - 1);

        // ---------------------------------------------------------
        // PUNKT MIT GRÖSSTEM ABSTAND ZUM RAND (für Beschriftungen)
        // ---------------------------------------------------------
        public static PointD LabelPoint(PathsD part, out double clearance)
        {
            var bounds = Clipper.GetBounds(part);
            PointD best = Centroid(part);
            clearance = Inside(part, best) ? DistToBoundary(part, best) : 0.0;

            double step = Math.Max(bounds.Width, bounds.Height) / 24.0;
            if (step <= 0)
                return best;

            // Grobes Raster, danach zweimal lokal verfeinern.
            for (int pass = 0; pass < 3; pass++)
            {
                PointD center = best;
                double range = pass == 0 ? Math.Max(bounds.Width, bounds.Height) : step * 2;
                double x0 = pass == 0 ? bounds.left : center.x - range / 2;
                double y0 = pass == 0 ? bounds.top : center.y - range / 2;
                double x1 = pass == 0 ? bounds.right : center.x + range / 2;
                double y1 = pass == 0 ? bounds.bottom : center.y + range / 2;

                for (double x = x0 + step / 2; x < x1; x += step)
                {
                    for (double y = Math.Min(y0, y1) + step / 2; y < Math.Max(y0, y1); y += step)
                    {
                        var p = new PointD(x, y);
                        if (!Inside(part, p))
                            continue;

                        double d = DistToBoundary(part, p);
                        if (d > clearance)
                        {
                            clearance = d;
                            best = p;
                        }
                    }
                }

                step /= 6.0;
            }

            return best;
        }
    }
}
