using System.Drawing;

namespace DxfSegmenter.Utils
{
    public static class SegmentColors
    {
        // Light, easily distinguishable fill colours for the views.
        private static readonly Color[] displayPalette =
        {
            Color.FromArgb(141, 211, 199),
            Color.FromArgb(255, 237, 111),
            Color.FromArgb(190, 186, 218),
            Color.FromArgb(251, 128, 114),
            Color.FromArgb(128, 177, 211),
            Color.FromArgb(253, 180, 98),
            Color.FromArgb(179, 222, 105),
            Color.FromArgb(252, 205, 229),
            Color.FromArgb(188, 128, 189),
            Color.FromArgb(204, 235, 197),
            Color.FromArgb(217, 217, 217),
            Color.FromArgb(255, 255, 179)
        };

        /// <summary>Fill colour of the dovetail connectors (wood brown).</summary>
        public static Color Verbinder { get; } = Color.FromArgb(220, 160, 110, 60);

        public static Color Fill(int index, int alpha = 170)
        {
            var c = displayPalette[((index % displayPalette.Length) + displayPalette.Length) % displayPalette.Length];
            return Color.FromArgb(alpha, c);
        }
    }
}
