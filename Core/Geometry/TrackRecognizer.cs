using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using IxMilia.Dxf.Entities;

namespace DxfSegmenter.Core.Geometry
{
    /// <summary>
    /// Einstellungen für die Erkennung gerader Gleisstücke.
    /// Sämtliche Längenangaben beziehen sich auf die DXF-Einheit,
    /// bei WinTrack normalerweise Millimeter.
    /// </summary>
    public sealed class StraightTrackRecognizerSettings
    {
        /// <summary>
        /// Maximale Richtungsabweichung der beiden Außenlinien.
        /// </summary>
        public double ParallelAngleToleranceDegrees { get; set; } = 1.0;

        /// <summary>
        /// Maximale Abweichung einer Abschlusslinie von 90 Grad
        /// gegenüber den beiden Außenlinien.
        /// </summary>
        public double PerpendicularAngleToleranceDegrees { get; set; } = 3.0;

        /// <summary>
        /// Maximale zulässige Abweichung der Längen
        /// der beiden Außenlinien.
        /// </summary>
        public double MaximumLengthDifference { get; set; } = 1.0;

        /// <summary>
        /// Minimale Länge eines erkennbaren geraden Gleisstücks.
        /// </summary>
        public double MinimumTrackLength { get; set; } = 5.0;

        /// <summary>
        /// Kleinster erlaubter Abstand der Außenlinien.
        /// </summary>
        public double MinimumTrackWidth { get; set; } = 2.0;

        /// <summary>
        /// Größter erlaubter Abstand der Außenlinien.
        /// Der Wert sollte später anhand der verwendeten Spurweite
        /// genauer eingestellt werden.
        /// </summary>
        public double MaximumTrackWidth { get; set; } = 100.0;

        /// <summary>
        /// Zulässiger Abstand zwischen den Endpunkten der Außenlinien
        /// und den Endpunkten der Abschlusslinien.
        /// </summary>
        public double EndpointTolerance { get; set; } = 0.5;

        /// <summary>
        /// Minimale Überdeckung der beiden parallelen Außenlinien.
        /// 0,95 bedeutet mindestens 95 Prozent.
        /// </summary>
        public double MinimumOverlapRatio { get; set; } = 0.95;

        /// <summary>
        /// Gibt an, ob zwei Abschlusslinien zwingend vorhanden
        /// sein müssen.
        /// </summary>
        public bool RequireBothEndCaps { get; set; } = true;

        /// <summary>
        /// Nur Linien auf demselben WinTrack-Layer miteinander
        /// vergleichen.
        /// </summary>
        public bool RequireSameLayer { get; set; } = true;
    }

    /// <summary>
    /// Erkennt einfache gerade Gleisstücke aus DXF-Linien.
    ///
    /// Ein gerades Gleisstück wird als Rechteck interpretiert:
    /// zwei parallele Außenlinien und zwei senkrechte Abschlusslinien.
    /// </summary>
    public sealed class TrackRecognizer
    {
        private readonly StraightTrackRecognizerSettings _settings;

        public TrackRecognizer(
            StraightTrackRecognizerSettings? settings = null)
        {
            _settings = settings
                ?? new StraightTrackRecognizerSettings();
        }

        /// <summary>
        /// Erkennt gerade Gleisstücke.
        /// </summary>
        public List<StraightTrack> RecognizeStraightTracks(
            IEnumerable<DxfLine> sourceLines)
        {
            if (sourceLines == null)
                return new List<StraightTrack>();

            var lines = sourceLines
                .Select((line, index) => new LineInfo(index, line))
                .Where(info =>
                    info.Length >= _settings.MinimumTrackLength)
                .ToList();

            var result = new List<StraightTrack>();
            var recognizedPairs = new HashSet<LinePairKey>();

            for (int firstIndex = 0;
                 firstIndex < lines.Count - 1;
                 firstIndex++)
            {
                var first = lines[firstIndex];

                for (int secondIndex = firstIndex + 1;
                     secondIndex < lines.Count;
                     secondIndex++)
                {
                    var second = lines[secondIndex];

                    if (_settings.RequireSameLayer &&
                        !string.Equals(
                            first.Layer,
                            second.Layer,
                            StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (!AreParallel(first, second))
                        continue;

                    if (Math.Abs(first.Length - second.Length) >
                        _settings.MaximumLengthDifference)
                    {
                        continue;
                    }

                    double width = DistanceBetweenParallelLines(
                        first,
                        second);

                    if (width < _settings.MinimumTrackWidth ||
                        width > _settings.MaximumTrackWidth)
                    {
                        continue;
                    }

                    if (!HaveSufficientOverlap(first, second))
                        continue;

                    OrientLinesEqually(
                        first,
                        second,
                        out Vec2 firstStart,
                        out Vec2 firstEnd,
                        out Vec2 secondStart,
                        out Vec2 secondEnd);

                    var startCap = FindEndCap(
                        lines,
                        first,
                        second,
                        firstStart,
                        secondStart);

                    var endCap = FindEndCap(
                        lines,
                        first,
                        second,
                        firstEnd,
                        secondEnd);

                    if (_settings.RequireBothEndCaps &&
                        (startCap == null || endCap == null))
                    {
                        continue;
                    }

                    if (!_settings.RequireBothEndCaps &&
                        startCap == null &&
                        endCap == null)
                    {
                        continue;
                    }

                    var pairKey = new LinePairKey(
                        first.Index,
                        second.Index);

                    if (!recognizedPairs.Add(pairKey))
                        continue;

                    var centerStart = Midpoint(
                        firstStart,
                        secondStart);

                    var centerEnd = Midpoint(
                        firstEnd,
                        secondEnd);

                    var track = new StraightTrack
                    {
                        Id = result.Count + 1,

                        Start = centerStart.ToPointF(),
                        End = centerEnd.ToPointF(),

                        LeftStart = firstStart.ToPointF(),
                        LeftEnd = firstEnd.ToPointF(),

                        RightStart = secondStart.ToPointF(),
                        RightEnd = secondEnd.ToPointF(),

                        TrackWidth = width
                    };

                    result.Add(track);
                }
            }

            return RemoveDuplicateTracks(result);
        }

        // ---------------------------------------------------------
        // PARALLELITÄT
        // ---------------------------------------------------------
        private bool AreParallel(
            LineInfo first,
            LineInfo second)
        {
            double angle = AngleBetweenDegrees(
                first.Direction,
                second.Direction);

            angle = Math.Min(angle, 180.0 - angle);

            return angle <=
                   _settings.ParallelAngleToleranceDegrees;
        }

        // ---------------------------------------------------------
        // ABSTAND ZWEIER PARALLELER LINIEN
        // ---------------------------------------------------------
        private static double DistanceBetweenParallelLines(
            LineInfo first,
            LineInfo second)
        {
            Vec2 relative =
                second.Start - first.Start;

            return Math.Abs(
                Cross(relative, first.Direction));
        }

        // ---------------------------------------------------------
        // ÜBERDECKUNG DER BEIDEN AUSSENLINIEN
        // ---------------------------------------------------------
        private bool HaveSufficientOverlap(
            LineInfo first,
            LineInfo second)
        {
            Vec2 direction = first.Direction;

            double firstStartProjection =
                Dot(first.Start, direction);

            double firstEndProjection =
                Dot(first.End, direction);

            double secondStartProjection =
                Dot(second.Start, direction);

            double secondEndProjection =
                Dot(second.End, direction);

            double firstMin = Math.Min(
                firstStartProjection,
                firstEndProjection);

            double firstMax = Math.Max(
                firstStartProjection,
                firstEndProjection);

            double secondMin = Math.Min(
                secondStartProjection,
                secondEndProjection);

            double secondMax = Math.Max(
                secondStartProjection,
                secondEndProjection);

            double overlap =
                Math.Min(firstMax, secondMax) -
                Math.Max(firstMin, secondMin);

            if (overlap <= 0.0)
                return false;

            double referenceLength =
                Math.Min(first.Length, second.Length);

            if (referenceLength <= 0.0)
                return false;

            double overlapRatio =
                overlap / referenceLength;

            return overlapRatio >=
                   _settings.MinimumOverlapRatio;
        }

        // ---------------------------------------------------------
        // BEIDE AUSSENLINIEN IN DIESELBE RICHTUNG BRINGEN
        // ---------------------------------------------------------
        private static void OrientLinesEqually(
            LineInfo first,
            LineInfo second,
            out Vec2 firstStart,
            out Vec2 firstEnd,
            out Vec2 secondStart,
            out Vec2 secondEnd)
        {
            firstStart = first.Start;
            firstEnd = first.End;

            double normalOrder =
                Distance(first.Start, second.Start) +
                Distance(first.End, second.End);

            double reversedOrder =
                Distance(first.Start, second.End) +
                Distance(first.End, second.Start);

            if (normalOrder <= reversedOrder)
            {
                secondStart = second.Start;
                secondEnd = second.End;
            }
            else
            {
                secondStart = second.End;
                secondEnd = second.Start;
            }
        }

        // ---------------------------------------------------------
        // ABSCHLUSSLINIE SUCHEN
        // ---------------------------------------------------------
        private LineInfo? FindEndCap(
            IReadOnlyList<LineInfo> allLines,
            LineInfo firstSide,
            LineInfo secondSide,
            Vec2 expectedFirstPoint,
            Vec2 expectedSecondPoint)
        {
            foreach (var candidate in allLines)
            {
                if (candidate.Index == firstSide.Index ||
                    candidate.Index == secondSide.Index)
                {
                    continue;
                }

                if (_settings.RequireSameLayer &&
                    !string.Equals(
                        firstSide.Layer,
                        candidate.Layer,
                        StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!IsPerpendicular(
                        firstSide.Direction,
                        candidate.Direction))
                {
                    continue;
                }

                bool normalOrder =
                    Distance(
                        candidate.Start,
                        expectedFirstPoint) <=
                    _settings.EndpointTolerance &&
                    Distance(
                        candidate.End,
                        expectedSecondPoint) <=
                    _settings.EndpointTolerance;

                bool reversedOrder =
                    Distance(
                        candidate.End,
                        expectedFirstPoint) <=
                    _settings.EndpointTolerance &&
                    Distance(
                        candidate.Start,
                        expectedSecondPoint) <=
                    _settings.EndpointTolerance;

                if (normalOrder || reversedOrder)
                    return candidate;
            }

            return null;
        }

        private bool IsPerpendicular(
            Vec2 firstDirection,
            Vec2 secondDirection)
        {
            double angle = AngleBetweenDegrees(
                firstDirection,
                secondDirection);

            double difference =
                Math.Abs(90.0 - angle);

            return difference <=
                   _settings.PerpendicularAngleToleranceDegrees;
        }

        // ---------------------------------------------------------
        // DOPPELTE ERKENNUNGEN ENTFERNEN
        // ---------------------------------------------------------
        private List<StraightTrack> RemoveDuplicateTracks(
            List<StraightTrack> tracks)
        {
            var result = new List<StraightTrack>();

            foreach (var candidate in tracks)
            {
                bool duplicate = result.Any(existing =>
                    SameTrack(existing, candidate));

                if (!duplicate)
                {
                    candidate.Id = result.Count + 1;
                    result.Add(candidate);
                }
            }

            return result;
        }

        private bool SameTrack(
            StraightTrack first,
            StraightTrack second)
        {
            var firstStart = Vec2.From(first.Start);
            var firstEnd = Vec2.From(first.End);

            var secondStart = Vec2.From(second.Start);
            var secondEnd = Vec2.From(second.End);

            bool sameDirection =
                Distance(firstStart, secondStart) <=
                _settings.EndpointTolerance &&
                Distance(firstEnd, secondEnd) <=
                _settings.EndpointTolerance;

            bool oppositeDirection =
                Distance(firstStart, secondEnd) <=
                _settings.EndpointTolerance &&
                Distance(firstEnd, secondStart) <=
                _settings.EndpointTolerance;

            return sameDirection || oppositeDirection;
        }

        // ---------------------------------------------------------
        // MATHEMATISCHE HILFSMETHODEN
        // ---------------------------------------------------------
        private static Vec2 Midpoint(
            Vec2 first,
            Vec2 second)
        {
            return new Vec2(
                (first.X + second.X) / 2.0,
                (first.Y + second.Y) / 2.0);
        }

        private static double Distance(
            Vec2 first,
            Vec2 second)
        {
            double dx = first.X - second.X;
            double dy = first.Y - second.Y;

            return Math.Sqrt(
                dx * dx + dy * dy);
        }

        private static double Dot(
            Vec2 first,
            Vec2 second)
        {
            return first.X * second.X +
                   first.Y * second.Y;
        }

        private static double Cross(
            Vec2 first,
            Vec2 second)
        {
            return first.X * second.Y -
                   first.Y * second.X;
        }

        private static double AngleBetweenDegrees(
            Vec2 first,
            Vec2 second)
        {
            double denominator =
                first.Length * second.Length;

            if (denominator <= 1e-12)
                return 0.0;

            double cosine =
                Dot(first, second) / denominator;

            cosine = Math.Max(
                -1.0,
                Math.Min(1.0, cosine));

            return Math.Acos(cosine) *
                   180.0 / Math.PI;
        }

        // ---------------------------------------------------------
        // INTERNE GEOMETRIEKLASSEN
        // ---------------------------------------------------------
        private sealed class LineInfo
        {
            public int Index { get; }

            public DxfLine Source { get; }

            public Vec2 Start { get; }

            public Vec2 End { get; }

            public Vec2 Direction { get; }

            public double Length { get; }

            public string Layer { get; }

            public LineInfo(
                int index,
                DxfLine source)
            {
                Index = index;
                Source = source;

                Start = new Vec2(
                    source.P1.X,
                    source.P1.Y);

                End = new Vec2(
                    source.P2.X,
                    source.P2.Y);

                Vec2 vector = End - Start;

                Length = vector.Length;

                Direction = Length > 1e-12
                    ? vector / Length
                    : new Vec2(0.0, 0.0);

                Layer = source.Layer ?? string.Empty;
            }
        }

        private readonly struct LinePairKey :
            IEquatable<LinePairKey>
        {
            private readonly int _first;
            private readonly int _second;

            public LinePairKey(
                int first,
                int second)
            {
                _first = Math.Min(first, second);
                _second = Math.Max(first, second);
            }

            public bool Equals(LinePairKey other)
            {
                return _first == other._first &&
                       _second == other._second;
            }

            public override bool Equals(object? obj)
            {
                return obj is LinePairKey other &&
                       Equals(other);
            }

            public override int GetHashCode()
            {
                return HashCode.Combine(
                    _first,
                    _second);
            }
        }

        private readonly struct Vec2
        {
            public double X { get; }

            public double Y { get; }

            public double Length =>
                Math.Sqrt(X * X + Y * Y);

            public Vec2(
                double x,
                double y)
            {
                X = x;
                Y = y;
            }

            public PointF ToPointF()
            {
                return new PointF(
                    (float)X,
                    (float)Y);
            }

            public static Vec2 From(PointF point)
            {
                return new Vec2(
                    point.X,
                    point.Y);
            }

            public static Vec2 operator +(
                Vec2 first,
                Vec2 second)
            {
                return new Vec2(
                    first.X + second.X,
                    first.Y + second.Y);
            }

            public static Vec2 operator -(
                Vec2 first,
                Vec2 second)
            {
                return new Vec2(
                    first.X - second.X,
                    first.Y - second.Y);
            }

            public static Vec2 operator /(
                Vec2 value,
                double divisor)
            {
                return new Vec2(
                    value.X / divisor,
                    value.Y / divisor);
            }
        }
    }
}