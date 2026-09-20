using System.Drawing;

namespace DxfSegmenter.Core.Geometry
{
    public class StraightTrack : TrackGeometry
    {
        // Mittellinie
        public PointF Start { get; set; }

        public PointF End { get; set; }

        // ermittelte Begrenzungen
        public PointF LeftStart { get; set; }

        public PointF LeftEnd { get; set; }

        public PointF RightStart { get; set; }

        public PointF RightEnd { get; set; }

        public override double Length
        {
            get
            {
                double dx = End.X - Start.X;
                double dy = End.Y - Start.Y;

                return Math.Sqrt(dx * dx + dy * dy);
            }
        }

        public PointF Center
        {
            get
            {
                return new PointF(
                    (Start.X + End.X) / 2f,
                    (Start.Y + End.Y) / 2f);
            }
        }

        public override string ToString()
        {
            return
                $"StraightTrack L={Length:F1}";
        }
    }
}