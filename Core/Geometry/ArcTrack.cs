using System.Drawing;

namespace DxfSegmenter.Core.Geometry
{
    public class ArcTrack : TrackGeometry
    {
        public PointF Center { get; set; }

        public double Radius { get; set; }

        public double StartAngle { get; set; }

        public double EndAngle { get; set; }

        // äußere Begrenzung
        public double OuterRadius { get; set; }

        // innere Begrenzung
        public double InnerRadius { get; set; }

        public override double Length
        {
            get
            {
                double sweep =
                    EndAngle - StartAngle;

                if (sweep < 0)
                    sweep += 360.0;

                return Radius *
                       sweep *
                       Math.PI / 180.0;
            }
        }

        public double SweepAngle
        {
            get
            {
                double result =
                    EndAngle - StartAngle;

                if (result < 0)
                    result += 360.0;

                return result;
            }
        }

        public override string ToString()
        {
            return
                $"ArcTrack R={Radius:F1} A={SweepAngle:F1}";
        }
    }
}
