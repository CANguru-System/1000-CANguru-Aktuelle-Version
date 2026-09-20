namespace DxfSegmenter.Core.Geometry
{
    public abstract class TrackGeometry
    {
        public int Id { get; set; }

        public double TrackWidth { get; set; }

        public abstract double Length { get; }
    }
}