using System;
using System.Collections.Generic;
using Clipper2Lib;

namespace DxfSegmenter.Core.Trassen
{
    /// <summary>
    /// Uniform spatial grid over line segments.
    /// </summary>
    /// <remarks>
    /// Speeds up ray casts and neighbourhood queries against the thousands of
    /// short line pieces a WinTrack export consists of. Not thread-safe: the
    /// de-duplication stamp is shared state.
    /// </remarks>
    internal sealed class SegmentGrid
    {
        private readonly double _cell;
        private readonly Dictionary<(int, int), List<int>> _cells = new();

        // Per-segment stamp so that a segment spanning several cells is
        // reported only once per query.
        private readonly int[] _stamps;
        private int _stamp;

        /// <summary>The indexed segments; Owner is a caller-defined id (e.g. the chain id).</summary>
        public List<(PointD A, PointD B, int Owner)> Segments { get; }

        public SegmentGrid(List<(PointD A, PointD B, int Owner)> segments, double cellSize = 25.0)
        {
            _cell = cellSize;
            Segments = segments;
            _stamps = new int[segments.Count];

            // Register every segment in all cells its bounding box touches.
            for (int i = 0; i < segments.Count; i++)
            {
                var (a, b, _) = segments[i];
                ForEachCell(
                    Math.Min(a.x, b.x), Math.Min(a.y, b.y),
                    Math.Max(a.x, b.x), Math.Max(a.y, b.y),
                    key =>
                    {
                        if (!_cells.TryGetValue(key, out var list))
                        {
                            list = new List<int>();
                            _cells[key] = list;
                        }
                        list.Add(i);
                    });
            }
        }

        private void ForEachCell(double minX, double minY, double maxX, double maxY, Action<(int, int)> action)
        {
            int x0 = (int)Math.Floor(minX / _cell);
            int y0 = (int)Math.Floor(minY / _cell);
            int x1 = (int)Math.Floor(maxX / _cell);
            int y1 = (int)Math.Floor(maxY / _cell);

            for (int x = x0; x <= x1; x++)
                for (int y = y0; y <= y1; y++)
                    action((x, y));
        }

        /// <summary>Indices of all segments whose cells intersect the given box (candidates, not exact hits).</summary>
        public List<int> Query(double minX, double minY, double maxX, double maxY)
        {
            var result = new List<int>();
            _stamp++;

            ForEachCell(minX, minY, maxX, maxY, key =>
            {
                if (!_cells.TryGetValue(key, out var list))
                    return;

                foreach (int i in list)
                {
                    if (_stamps[i] == _stamp)
                        continue;

                    _stamps[i] = _stamp;
                    result.Add(i);
                }
            });

            return result;
        }

        /// <summary>All hits of the ray origin + t * dir with 0 &lt; t &lt;= maxDist (unsorted).</summary>
        public List<(double T, int Index)> RayHits(PointD origin, PointD dir, double maxDist)
        {
            PointD end = origin.Add(dir.Mul(maxDist));
            var hits = new List<(double, int)>();

            foreach (int i in Query(
                         Math.Min(origin.x, end.x), Math.Min(origin.y, end.y),
                         Math.Max(origin.x, end.x), Math.Max(origin.y, end.y)))
            {
                var (a, b, _) = Segments[i];
                double t = Geo.RaySegment(origin, dir, a, b);

                if (!double.IsNaN(t) && t > 0.0 && t <= maxDist)
                    hits.Add((t, i));
            }

            return hits;
        }
    }
}
