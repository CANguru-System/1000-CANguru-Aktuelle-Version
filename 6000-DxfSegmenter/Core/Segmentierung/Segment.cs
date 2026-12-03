using Clipper2Lib;

namespace DxfSegmenter.Core.Segmentierung
{
    /// <summary>Kind of a cut part.</summary>
    public enum SegmentArt
    {
        /// <summary>A piece of roadbed.</summary>
        Trasse,

        /// <summary>A double-dovetail connector joining two roadbed pieces.</summary>
        Verbinder,

        /// <summary>A piece of the foam rubber strip laid between roadbed and track.</summary>
        Moosgummi
    }

    /// <summary>
    /// One part to be laser cut: a roadbed piece or a connector.
    /// </summary>
    /// <remarks>
    /// <see cref="Form"/> is stored in layout (world) coordinates. The
    /// placement on a tile is given by
    /// q = Rotate(<see cref="Winkel"/>) * (p - <see cref="Schwerpunkt"/>) + <see cref="Position"/>,
    /// i.e. <see cref="Position"/> is where the centroid ends up on the tile.
    /// </remarks>
    public sealed class Segment
    {
        /// <summary>Running number; engraved on roadbed pieces and shown in the views.</summary>
        public int Nummer { get; set; }

        public SegmentArt Art { get; init; } = SegmentArt.Trasse;

        public bool IstVerbinder => Art == SegmentArt.Verbinder;

        public bool IstMoosgummi => Art == SegmentArt.Moosgummi;

        /// <summary>Prefix of the label, e.g. "M" for foam rubber pieces.</summary>
        public string Praefix { get; init; } = "";

        /// <summary>Label shown in the views and engraved on the part, e.g. "12" or "M12".</summary>
        public string Bezeichnung => Praefix + Nummer;

        /// <summary>
        /// Open guide lines to engrave on the part (layout coordinates), e.g.
        /// the edges of the foam rubber strip on a roadbed piece.
        /// </summary>
        public PathsD Hilfslinien { get; set; } = new();

        /// <summary>Id of the roadbed area this part was cut from.</summary>
        public int FlaecheId { get; init; }

        /// <summary>Outer contour plus optional holes, in layout coordinates.</summary>
        public PathsD Form { get; init; } = new();

        /// <summary>Area centroid of <see cref="Form"/>; pivot for rotation on the tile.</summary>
        public PointD Schwerpunkt { get; init; }

        /// <summary>Area in mm².</summary>
        public double Flaeche { get; init; }

        /// <summary>Rotation (degrees) at which the part fits the usable tile area in its natural orientation.</summary>
        public double PassWinkel { get; init; }

        /// <summary>True if the part fits a tile in no orientation (it will not be placed).</summary>
        public bool ZuGross { get; init; }

        /// <summary>
        /// For parts that are too large: typical width of the board measured
        /// across the track (mm), 0 if unknown. Larger than the tile means
        /// that cutting across the track can never help.
        /// </summary>
        public double QuerBreite { get; init; }

        public double HoeheMin { get; init; } = double.NaN;

        public double HoeheMax { get; init; } = double.NaN;

        // Cached label position (point with the largest distance to the boundary).
        private PointD? _beschriftung;

        /// <summary>Position of the number label in layout coordinates (computed once).</summary>
        public PointD Beschriftung => _beschriftung ??= Geo.LabelPoint(Form, out _);

        // ---------------------------------------------------------
        // PLACEMENT ON A TILE
        // ---------------------------------------------------------

        /// <summary>Index of the tile the part is placed on; -1 = not placed.</summary>
        public int Kachel { get; set; } = -1;

        /// <summary>Rotation on the tile in degrees (counter-clockwise).</summary>
        public double Winkel { get; set; }

        /// <summary>Position of the centroid on the tile (tile origin = lower-left corner).</summary>
        public PointD Position { get; set; }

        public bool IstPlatziert => Kachel >= 0;

        /// <summary>
        /// Copy with a modified shape (e.g. after cutting the connector
        /// pockets); centroid and area are recomputed, the placement is reset.
        /// </summary>
        public Segment MitForm(PathsD form) =>
            new Segment
            {
                Nummer = Nummer,
                Art = Art,
                Praefix = Praefix,
                Hilfslinien = Hilfslinien,
                FlaecheId = FlaecheId,
                Form = form,
                Schwerpunkt = Geo.Centroid(form),
                Flaeche = Geo.Area(form),
                PassWinkel = PassWinkel,
                ZuGross = ZuGross,
                QuerBreite = QuerBreite,
                HoeheMin = HoeheMin,
                HoeheMax = HoeheMax
            };

        /// <summary>Copy of this part as another kind of part (e.g. foam rubber), keeping shape and number.</summary>
        public Segment Als(SegmentArt art, string praefix) =>
            new Segment
            {
                Nummer = Nummer,
                Art = art,
                Praefix = praefix,
                FlaecheId = FlaecheId,
                Form = Form,
                Schwerpunkt = Schwerpunkt,
                Flaeche = Flaeche,
                PassWinkel = PassWinkel,
                ZuGross = ZuGross,
                QuerBreite = QuerBreite,
                HoeheMin = HoeheMin,
                HoeheMax = HoeheMax
            };

        /// <summary>The guide lines transformed into tile coordinates.</summary>
        public PathsD HilfslinienAufKachel() =>
            Geo.Transform(Hilfslinien, Schwerpunkt, Winkel, Position);

        /// <summary>The shape transformed into tile coordinates.</summary>
        public PathsD FormAufKachel() =>
            Geo.Transform(Form, Schwerpunkt, Winkel, Position);

        /// <summary>Transforms a layout point into tile coordinates.</summary>
        public PointD AufKachel(PointD p) =>
            Geo.Transform(p, Schwerpunkt, Winkel, Position);
    }
}
