using Clipper2Lib;

namespace DxfSegmenter.Core.Segmentierung
{
    // ---------------------------------------------------------
    // EIN ZUSCHNITTTEIL DER TRASSE
    //
    // Form liegt in Anlagenkoordinaten. Die Lage auf einer Kachel
    // ergibt sich aus: q = Drehung(Winkel) * (p - Schwerpunkt) + Position
    // ---------------------------------------------------------
    public enum SegmentArt
    {
        Trasse,

        // Schwalbenschwanz-Doppelverbinder zwischen zwei Trassenteilen.
        Verbinder
    }

    public sealed class Segment
    {
        public int Nummer { get; set; }

        public SegmentArt Art { get; init; } = SegmentArt.Trasse;

        public bool IstVerbinder => Art == SegmentArt.Verbinder;

        public int FlaecheId { get; init; }

        // Außenkontur + ggf. Löcher, Anlagenkoordinaten.
        public PathsD Form { get; init; } = new();

        public PointD Schwerpunkt { get; init; }

        public double Flaeche { get; init; }

        // Winkel, bei dem das Teil sicher in den Nutzbereich passt.
        public double PassWinkel { get; init; }

        // Das Teil passt in keiner Drehung auf eine Kachel.
        public bool ZuGross { get; init; }

        public double HoeheMin { get; init; } = double.NaN;

        public double HoeheMax { get; init; } = double.NaN;

        // Punkt mit größtem Randabstand für die Nummer (Anlagenkoordinaten).
        private PointD? _beschriftung;

        public PointD Beschriftung => _beschriftung ??= Geo.LabelPoint(Form, out _);

        // ---------------------------------------------------------
        // PLATZIERUNG AUF EINER KACHEL
        // ---------------------------------------------------------
        public int Kachel { get; set; } = -1;

        public double Winkel { get; set; }

        public PointD Position { get; set; }

        public bool IstPlatziert => Kachel >= 0;

        // Kopie mit geänderter Form (z. B. nach dem Einfräsen der
        // Verbinder-Aussparungen); Schwerpunkt und Fläche werden neu
        // berechnet.
        public Segment MitForm(PathsD form) =>
            new Segment
            {
                Nummer = Nummer,
                Art = Art,
                FlaecheId = FlaecheId,
                Form = form,
                Schwerpunkt = Geo.Centroid(form),
                Flaeche = Geo.Area(form),
                PassWinkel = PassWinkel,
                ZuGross = ZuGross,
                HoeheMin = HoeheMin,
                HoeheMax = HoeheMax
            };

        public PathsD FormAufKachel() =>
            Geo.Transform(Form, Schwerpunkt, Winkel, Position);

        public PointD AufKachel(PointD p) =>
            Geo.Transform(p, Schwerpunkt, Winkel, Position);
    }
}
