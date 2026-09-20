namespace DxfSegmenter.Core.Geometry
{
    public class TrackLayout
    {
        public List<TrackGeometry> Tracks { get; }
            = new();

        public IEnumerable<StraightTrack> Straights =>
            Tracks.OfType<StraightTrack>();

        public IEnumerable<ArcTrack> Arcs =>
            Tracks.OfType<ArcTrack>();
    }
}