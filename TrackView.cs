using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using Clipper2Lib;
using DxfSegmenter.Core;
using DxfSegmenter.Core.Segmentierung;
using DxfSegmenter.Core.Trassen;
using DxfSegmenter.Rendering;
using DxfSegmenter.Utils;
using IxMilia.Dxf.Entities;

namespace DxfSegmenter
{
    /// <summary>
    /// Track plan view ("Gleisplan" tab).
    /// </summary>
    /// <remarks>
    /// Shows the raw DXF geometry (roadbed edges red, dotted where hidden;
    /// height markers blue), the detected roadbed area, and the segments at
    /// their installed position. Clicking a segment selects it; the
    /// selection is mirrored in the tile view via <see cref="SegmentGewaehlt"/>.
    /// </remarks>
    public class TrackView : ZoomPanView
    {
        private TrackModel? _model;
        private TrassenNetz? _netz;
        private List<Segment> _segmente = new();
        private List<Segment> _moosgummi = new();

        public event EventHandler<Segment?>? SegmentGewaehlt;

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public TrackModel? Model => _model;

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public SegmenterSettings Settings { get; set; } = new();

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Segment? AusgewaehltesSegment { get; private set; }

        [DefaultValue(true)]
        public bool ShowTrassenflaeche { get; set; } = true;

        [DefaultValue(true)]
        public bool ShowSegmente { get; set; } = true;

        [DefaultValue(false)]
        public bool ShowMittellinien { get; set; } = false;

        [DefaultValue(true)]
        public bool ShowHoehen { get; set; } = true;

        [DefaultValue(true)]
        public bool ShowMoosgummi { get; set; } = true;

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
        public Color RawLineColor { get; set; } = Color.FromArgb(120, 120, 120);

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
        public Color TrassenLineColor { get; set; } = Color.FromArgb(200, 40, 40);

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
        public Color HoehenColor { get; set; } = Color.FromArgb(30, 60, 200);

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
        public Color TrassenFillColor { get; set; } = Color.FromArgb(90, 120, 200, 120);

        // ---------------------------------------------------------
        // SET MODEL AND RESULTS
        // ---------------------------------------------------------
        public void SetModel(TrackModel? model)
        {
            _model = model;
            _netz = null;
            _segmente = new List<Segment>();
            _moosgummi = new List<Segment>();
            AusgewaehltesSegment = null;
            FitToWindow();
        }

        public void SetErgebnis(TrassenNetz? netz, List<Segment>? segmente)
        {
            _netz = netz;
            _segmente = segmente ?? new List<Segment>();

            if (AusgewaehltesSegment != null && !_segmente.Contains(AusgewaehltesSegment))
                AusgewaehltesSegment = null;

            Invalidate();
        }

        /// <summary>Foam rubber pieces drawn as outlines over the roadbed (see <see cref="ShowMoosgummi"/>).</summary>
        public void SetMoosgummi(List<Segment>? moosgummi)
        {
            _moosgummi = moosgummi ?? new List<Segment>();
            Invalidate();
        }

        public void Waehle(Segment? segment)
        {
            AusgewaehltesSegment = segment;
            Invalidate();
        }

        protected override bool TryGetWorldBounds(out RectD bounds)
        {
            bounds = new RectD(0, 0, 0, 0);

            if (_model == null || !_model.TryGetBounds(out double minX, out double minY, out double maxX, out double maxY))
                return false;

            bounds = new RectD(minX, minY, maxX, maxY);
            return true;
        }

        // ---------------------------------------------------------
        // PAINTING
        //
        // Order: roadbed area or segments first (filled), then the
        // raw geometry on top, then overlays and labels.
        // ---------------------------------------------------------
        protected override bool HatInhalt => _model != null;

        protected override void ZeichneLeer(Graphics graphics) =>
            graphics.DrawString("Keine DXF-Datei geladen.", Font, Brushes.Gray, new PointF(10, 10));

        protected override void ZeichneInhalt(Graphics graphics)
        {
            if (ShowTrassenflaeche && _netz != null && (_segmente.Count == 0 || !ShowSegmente))
                DrawTrassenflaeche(graphics);

            if (ShowSegmente && _segmente.Count > 0)
                DrawSegmente(graphics);

            DrawRawGeometry(graphics);

            if (ShowMoosgummi && _moosgummi.Count > 0)
                DrawMoosgummi(graphics);

            if (ShowMittellinien && _netz != null)
                DrawMittellinien(graphics);

            if (ShowHoehen && _netz != null)
                DrawHoehenmarken(graphics);

            if (ShowSegmente && _segmente.Count > 0)
                DrawSegmentNummern(graphics);
        }

        protected override void ZeichneEinblendungen(Graphics graphics) =>
            DrawViewerInformation(graphics);

        private Pen PenFor(DxfEntity entity, Pen raw, Pen trasse, Pen dotted, Pen hoehe)
        {
            int color = _model!.ColorOf(entity);

            if (color == Settings.TrassenFarbe)
                return TrackModel.IsDotted(entity) ? dotted : trasse;

            if (color == Settings.HoehenFarbe)
                return hoehe;

            return raw;
        }

        // ---------------------------------------------------------
        // RAW DXF GEOMETRY
        // ---------------------------------------------------------
        private void DrawRawGeometry(Graphics graphics)
        {
            using var raw = new Pen(RawLineColor, 1.0f);
            using var trasse = new Pen(TrassenLineColor, 1.3f);
            using var dotted = new Pen(TrassenLineColor, 1.3f) { DashStyle = DashStyle.Dot };
            using var hoehe = new Pen(HoehenColor, 1.0f);

            foreach (var line in _model!.Lines)
            {
                graphics.DrawLine(
                    PenFor(line, raw, trasse, dotted, hoehe),
                    WorldToScreen(line.P1.X, line.P1.Y),
                    WorldToScreen(line.P2.X, line.P2.Y));
            }

            foreach (var arc in _model.Arcs)
            {
                var points = DxfGeometry.TessellateArc(arc, 0.5 / Math.Max(ViewScale, 1e-6))
                    .Select(WorldToScreen)
                    .ToArray();

                if (points.Length > 1)
                    graphics.DrawLines(PenFor(arc, raw, trasse, dotted, hoehe), points);
            }

            foreach (var polyline in _model.Polylines)
            {
                var points = DxfGeometry.PolylinePoints(polyline)
                    .Select(WorldToScreen)
                    .ToArray();

                if (points.Length > 1)
                    graphics.DrawLines(PenFor(polyline, raw, trasse, dotted, hoehe), points);
            }

            if (ShowHoehen)
            {
                using var brush = new SolidBrush(HoehenColor);
                foreach (var text in _model.Texts.Where(t => _model.ColorOf(t) == Settings.HoehenFarbe))
                {
                    var p = WorldToScreen(text.Location.X, text.Location.Y);
                    graphics.DrawString(text.Value, Font, brush, p.X, p.Y - Font.Height);
                }
            }
        }

        // ---------------------------------------------------------
        // ROADBED AREA AND SEGMENTS
        // ---------------------------------------------------------
        private void DrawTrassenflaeche(Graphics graphics)
        {
            using var brush = new SolidBrush(TrassenFillColor);
            using var pen = new Pen(Color.FromArgb(40, 120, 40), 1.5f);

            foreach (var flaeche in _netz!.Flaechen)
            {
                foreach (var teil in flaeche.Teile)
                {
                    using var gp = CreatePath(teil);
                    graphics.FillPath(brush, gp);
                    graphics.DrawPath(pen, gp);
                }
            }
        }

        private void DrawSegmente(Graphics graphics)
        {
            using var pen = new Pen(Color.FromArgb(60, 60, 60), 1.2f);
            using var auswahlPen = new Pen(Color.Black, 3.0f);
            using var zuGrossBrush = new HatchBrush(HatchStyle.BackwardDiagonal, Color.Red, Color.FromArgb(120, 255, 200, 200));

            foreach (var seg in _segmente)
            {
                using var gp = CreatePath(seg.Form);
                using var brush = new SolidBrush(seg.IstVerbinder ? SegmentColors.Verbinder : SegmentColors.Fill(seg.Nummer, 150));

                graphics.FillPath(seg.ZuGross ? zuGrossBrush : brush, gp);
                graphics.DrawPath(ReferenceEquals(seg, AusgewaehltesSegment) ? auswahlPen : pen, gp);
            }
        }

        // Foam rubber pieces: dashed dark outline over the roadbed, so that
        // their joints can be compared with the roadbed joints.
        private void DrawMoosgummi(Graphics graphics)
        {
            using var pen = new Pen(Color.FromArgb(30, 30, 30), 1.2f) { DashStyle = DashStyle.Dash };
            using var brush = new SolidBrush(Color.FromArgb(45, 40, 40, 40));

            foreach (var seg in _moosgummi)
            {
                using var gp = CreatePath(seg.Form);
                graphics.FillPath(brush, gp);
                graphics.DrawPath(pen, gp);
            }
        }

        private void DrawSegmentNummern(Graphics graphics)
        {
            using var font = new Font(Font, FontStyle.Bold);

            foreach (var seg in _segmente.Where(s => !s.IstVerbinder))
            {
                var p = WorldToScreen(seg.Beschriftung);
                string text = seg.Bezeichnung;
                var size = graphics.MeasureString(text, font);
                graphics.DrawString(text, font, Brushes.Black, p.X - size.Width / 2, p.Y - size.Height / 2);
            }
        }

        private void DrawMittellinien(Graphics graphics)
        {
            using var pen = new Pen(Color.Blue, 1.0f) { DashStyle = DashStyle.Dash };

            foreach (var flaeche in _netz!.Flaechen)
            {
                foreach (var linie in flaeche.Mittellinien.Where(m => m.Punkte.Count > 1))
                    graphics.DrawLines(pen, linie.Punkte.Select(WorldToScreen).ToArray());
            }

            // Highlight edge lines whose roadbed side could not be determined.
            using var fehlerPen = new Pen(Color.Magenta, 3.0f);
            foreach (var kette in _netz.Ketten.Where(k => k.Seite == 0 && k.Rand.Count > 1))
                graphics.DrawLines(fehlerPen, kette.Rand.Select(WorldToScreen).ToArray());
        }

        private void DrawHoehenmarken(Graphics graphics)
        {
            foreach (var marke in _netz!.Marken)
            {
                var p = WorldToScreen(marke.Position);
                graphics.FillEllipse(marke.Zugeordnet ? Brushes.SeaGreen : Brushes.Red, p.X - 3, p.Y - 3, 6, 6);
            }
        }

        private void DrawViewerInformation(Graphics graphics)
        {
            string information =
                $"Linien: {_model!.Lines.Count}   Bögen: {_model.Arcs.Count}";

            if (_netz != null)
            {
                information +=
                    $"   Trassenbreite: {_netz.Breite:F1} mm   Flächen: {_netz.Flaechen.Count}";
            }

            if (_segmente.Count > 0)
            {
                int verbinder = _segmente.Count(x => x.IstVerbinder);
                information += $"   Segmente: {_segmente.Count - verbinder}   Verbinder: {verbinder}";
            }

            if (_moosgummi.Count > 0)
                information += $"   Moosgummi: {_moosgummi.Count}";

            if (AusgewaehltesSegment is { } s)
            {
                information += s.IstVerbinder
                    ? $"   |  Verbinder {s.Nummer}"
                    : $"   |  Segment {s.Nummer}: {s.Flaeche / 100.0:F0} cm²";
                if (!double.IsNaN(s.HoeheMin))
                    information += $", Höhe {s.HoeheMin:F0}–{s.HoeheMax:F0} mm";
                information += s.IstPlatziert ? $", Kachel {s.Kachel + 1}" : ", nicht platziert";
            }

            if (LupeAktiv)
                information += "   |  Lupe: Umschalt+Mausrad ändert die Vergrößerung";

            DrawInfoText(graphics, information);
        }

        // ---------------------------------------------------------
        // SELECTION BY CLICK
        // ---------------------------------------------------------
        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);

            if (e.Button != MouseButtons.Left || !ShowSegmente)
                return;

            var world = ScreenToWorld(e.Location);
            var treffer = _segmente.LastOrDefault(s => Geo.Inside(s.Form, world));

            AusgewaehltesSegment = treffer;
            Invalidate();
            SegmentGewaehlt?.Invoke(this, treffer);
        }
    }
}
