using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using DxfSegmenter.Core;
using DxfSegmenter.Core.Geometry;
using IxMilia.Dxf.Entities;

namespace DxfSegmenter
{
    public class TrackView : Control
    {
        private const float ViewMargin = 30.0f;
        private const double MinimumWorldSize = 0.001;

        private TrackModel _model;

        private double _scale = 1.0;
        private double _offsetX;
        private double _offsetY;

        private bool _viewIsInitialized;

        private bool _isPanning;
        private Point _lastMousePosition;
        private List<StraightTrack> _straightTracks = new();
        private HashSet<int> _highlightedStraightTrackIds = new();
        // Nur für Kompatibilität mit dem bisher verwendeten MainForm-Code.
        // Die eigentliche Darstellung verwendet direkt das TrackModel.
        private List<List<PointF>> _legacyLines = new();

        [DesignerSerializationVisibility(
            DesignerSerializationVisibility.Hidden)]
        public TileManager TileManager { get; set; }

        [DesignerSerializationVisibility(
            DesignerSerializationVisibility.Hidden)]
        public TrackModel Model
        {
            get => _model;

            private set
            {
                _model = value;
                _viewIsInitialized = false;
            }
        }

        [DefaultValue(true)]
        public bool ShowRawLines { get; set; } = true;

        [DefaultValue(true)]
        public bool ShowRawArcs { get; set; } = true;

        [DefaultValue(true)]
        public bool ShowPolylines { get; set; } = true;

        [DefaultValue(false)]
        public bool ShowLegacyLines { get; set; } = false;

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
        public Color RawLineColor { get; set; } =
            Color.FromArgb(45, 45, 45);

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
        public Color RawArcColor { get; set; } =
            Color.FromArgb(30, 90, 210);

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
        public Color PolylineColor { get; set; } =
            Color.FromArgb(210, 45, 45);

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
        public Color LegacyLineColor { get; set; } =
            Color.FromArgb(180, 0, 180);

        // Farben für erkannte Trassen (links/rechts)
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
        public Color TrasseLeftColor { get; set; } =
            Color.FromArgb(0, 160, 0);

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
        public Color TrasseRightColor { get; set; } =
            Color.FromArgb(160, 0, 0);

        public TrackView()
        {
            SetStyle(
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.UserPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw |
                ControlStyles.Selectable,
                true);

            DoubleBuffered = true;
            BackColor = Color.White;
            TabStop = true;
        }

        // ---------------------------------------------------------
        // MODELL ÜBERNEHMEN
        // ---------------------------------------------------------
        public void SetModel(TrackModel model)
        {
            Model = model;
            FitToWindow();
        }

        // ---------------------------------------------------------
        // ERKANNTE GERADE GLEISE ÜBERGEBEN / HERVORHEBEN
        // ---------------------------------------------------------
        public void ShowStraightTracks(IEnumerable<StraightTrack> tracks)
        {
            _straightTracks = tracks?.ToList() ?? new List<StraightTrack>();
            Invalidate();
        }

        public void HighlightStraightTrack(StraightTrack track)
        {
            if (track == null)
                return;

            // Annahme: StraightTrack hat Property Id (int)
            _highlightedStraightTrackIds.Add(track.Id);
            Invalidate();
        }

        // ---------------------------------------------------------
        // GESAMTE ZEICHNUNG IN DAS FENSTER EINPASSEN
        // ---------------------------------------------------------
        public void FitToWindow()
        {
            if (Model == null)
            {
                _scale = 1.0;
                _offsetX = 0.0;
                _offsetY = 0.0;
                _viewIsInitialized = false;

                Invalidate();
                return;
            }

            if (!TryGetModelBounds(
                    out double minX,
                    out double minY,
                    out double maxX,
                    out double maxY))
            {
                _scale = 1.0;
                _offsetX = ClientSize.Width / 2.0;
                _offsetY = ClientSize.Height / 2.0;
                _viewIsInitialized = true;

                Invalidate();
                return;
            }

            double worldWidth = maxX - minX;
            double worldHeight = maxY - minY;

            if (worldWidth < MinimumWorldSize)
                worldWidth = MinimumWorldSize;

            if (worldHeight < MinimumWorldSize)
                worldHeight = MinimumWorldSize;

            double availableWidth = Math.Max(
                1.0,
                ClientSize.Width - 2.0 * ViewMargin);

            double availableHeight = Math.Max(
                1.0,
                ClientSize.Height - 2.0 * ViewMargin);

            double scaleX = availableWidth / worldWidth;
            double scaleY = availableHeight / worldHeight;

            _scale = Math.Min(scaleX, scaleY);

            if (double.IsNaN(_scale) ||
                double.IsInfinity(_scale) ||
                _scale <= 0.0)
            {
                _scale = 1.0;
            }

            double worldCenterX = (minX + maxX) / 2.0;
            double worldCenterY = (minY + maxY) / 2.0;

            // X wird normal dargestellt.
            _offsetX =
                ClientSize.Width / 2.0 -
                worldCenterX * _scale;

            // DXF verwendet Y nach oben, der Bildschirm Y nach unten.
            _offsetY =
                ClientSize.Height / 2.0 +
                worldCenterY * _scale;

            _viewIsInitialized = true;

            Debug.WriteLine(
                $"Viewer-Bounds: " +
                $"X={minX:F2} bis {maxX:F2}, " +
                $"Y={minY:F2} bis {maxY:F2}");

            Debug.WriteLine(
                $"Viewer-Massstab: {_scale:F4}");

            Invalidate();
        }

        // ---------------------------------------------------------
        // ALTE SCHNITTSTELLE BEIBEHALTEN
        // ---------------------------------------------------------
        public void ShowLines(List<List<PointF>> lines)
        {
            _legacyLines = lines ??
                           new List<List<PointF>>();

            Debug.WriteLine(
                $"Legacy-Linien: {_legacyLines.Count}");

            Invalidate();
        }

        // ---------------------------------------------------------
        // VORHANDENE SCHNITTSTELLEN BEIBEHALTEN
        // ---------------------------------------------------------
        public void ShowSegments<TSegment, TPolygon>(
            IEnumerable<TSegment> rawSegments,
            IEnumerable<TPolygon> dxfPolygons)
        {
            Invalidate();
        }

        public void ExportSegmentsToDxf(string fileName)
        {
            // Der Segmentexport wird später wieder ergänzt.
        }

        // ---------------------------------------------------------
        // ZEICHNEN
        // ---------------------------------------------------------
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);

            e.Graphics.Clear(BackColor);
            e.Graphics.SmoothingMode =
                SmoothingMode.AntiAlias;

            e.Graphics.PixelOffsetMode =
                PixelOffsetMode.HighQuality;

            if (Model == null)
            {
                DrawStatusText(
                    e.Graphics,
                    "Keine DXF-Datei geladen.");

                return;
            }

            if (!_viewIsInitialized)
                FitToWindow();

            bool hasRawGeometry =
                Model.Lines.Count > 0 ||
                Model.Arcs.Count > 0;

            using var rawLinePen =
                new Pen(RawLineColor, 1.0f);

            using var rawArcPen =
                new Pen(RawArcColor, 1.0f);

            using var polylinePen =
                new Pen(PolylineColor, 1.3f);

            using var legacyPen =
                new Pen(LegacyLineColor, 1.0f);

            // Wenn echte LINE- oder ARC-Objekte vorhanden sind,
            // wird zunächst ausschließlich die unveränderte
            // Rohgeometrie dargestellt.
            if (hasRawGeometry)
            {
                if (ShowRawLines)
                {
                    DrawRawLines(
                        e.Graphics,
                        rawLinePen);
                }

                if (ShowRawArcs)
                {
                    DrawRawArcs(
                        e.Graphics,
                        rawArcPen);
                }
            }
            else if (ShowPolylines)
            {
                // Dateien wie das Oval enthalten bereits
                // fertige LWPOLYLINE-Objekte.
                DrawPolylines(
                    e.Graphics,
                    polylinePen);
            }

            // Rekonstruierte Polylinien können bei Bedarf
            // zusätzlich eingeblendet werden.
            if (hasRawGeometry &&
                ShowPolylines &&
                ModifierKeys.HasFlag(Keys.Control))
            {
                DrawPolylines(
                    e.Graphics,
                    polylinePen);
            }

            if (ShowLegacyLines)
            {
                DrawLegacyLines(
                    e.Graphics,
                    legacyPen);
            }

            // Zeichne erkannte gerade Gleise (falls vorhanden)
            DrawStraightTracks(e.Graphics);

            // Zeichne erkannte Trassen (falls vorhanden)
            if (Model?.Trassen?.Count > 0)
            {
                DrawTrassen(e.Graphics);
            }

            DrawViewerInformation(e.Graphics);
        }

        // ---------------------------------------------------------
        // ROHE DXF-LINIEN ZEICHNEN
        // ---------------------------------------------------------
        private void DrawRawLines(
            Graphics graphics,
            Pen pen)
        {
            foreach (var line in Model.Lines)
            {
                PointF start = WorldToScreen(
                    line.P1.X,
                    line.P1.Y);

                PointF end = WorldToScreen(
                    line.P2.X,
                    line.P2.Y);

                graphics.DrawLine(
                    pen,
                    start,
                    end);
            }
        }

        // ---------------------------------------------------------
        // ROHE DXF-KREISBÖGEN ZEICHNEN
        //
        // Die Bögen werden in Stützpunkte zerlegt. Dadurch werden
        // DXF-Koordinaten, Y-Achsenspiegelung und Winkelrichtung
        // kontrolliert und unabhängig von Graphics.DrawArc behandelt.
        // ---------------------------------------------------------
        private void DrawRawArcs(
            Graphics graphics,
            Pen pen)
        {
            foreach (var arc in Model.Arcs)
            {
                var points = CreateArcScreenPoints(arc);

                if (points.Count < 2)
                    continue;

                graphics.DrawLines(
                    pen,
                    points.ToArray());
            }
        }

        // ---------------------------------------------------------
        // POLYLINIEN ZEICHNEN
        // ---------------------------------------------------------
        private void DrawPolylines(
            Graphics graphics,
            Pen pen)
        {
            foreach (var polyline in Model.Polylines)
            {
                if (polyline.Vertices.Count < 2)
                    continue;

                var points = polyline.Vertices
                    .Select(vertex =>
                        WorldToScreen(
                            vertex.X,
                            vertex.Y))
                    .ToList();

                if (points.Count < 2)
                    continue;

                graphics.DrawLines(
                    pen,
                    points.ToArray());

                if (polyline.IsClosed &&
                    points.Count > 2)
                {
                    graphics.DrawLine(
                        pen,
                        points[^1],
                        points[0]);
                }
            }
        }

        // ---------------------------------------------------------
        // ALTE NORMALISIERTE LINIEN ZEICHNEN
        // ---------------------------------------------------------
        private void DrawLegacyLines(
            Graphics graphics,
            Pen pen)
        {
            if (_legacyLines == null)
                return;

            foreach (var line in _legacyLines)
            {
                if (line == null ||
                    line.Count < 2)
                {
                    continue;
                }

                graphics.DrawLines(
                    pen,
                    line.ToArray());
            }
        }

        // ---------------------------------------------------------
        // ERKANNTE GERADE GLEISE ZEICHNEN
        // ---------------------------------------------------------
        private void DrawStraightTracks(Graphics graphics)
        {
            if (_straightTracks == null || _straightTracks.Count == 0)
                return;

            using var penDefault = new Pen(Color.Orange, 2.0f);
            using var penHighlight = new Pen(Color.Red, 3.0f);

            foreach (var t in _straightTracks)
            {
                // Annahme: StraightTrack hat Start/End als PointF oder ähnlichen Typ mit X/Y
                var s = WorldToScreen(t.Start.X, t.Start.Y);
                var e = WorldToScreen(t.End.X, t.End.Y);

                if (_highlightedStraightTrackIds.Contains(t.Id))
                    graphics.DrawLine(penHighlight, s, e);
                else
                    graphics.DrawLine(penDefault, s, e);
            }
        }

        // ---------------------------------------------------------
        // TRASSEN ZEICHNEN (LINKS / RECHTS)
        // ---------------------------------------------------------
        private void DrawTrassen(Graphics graphics)
        {
            if (Model == null || Model.Trassen == null || Model.Trassen.Count == 0)
                return;

            var trasse = Model.Trassen[0];
            // Links
            if (trasse?.Left != null && trasse.Left.Vertices.Count > 1)
            {
                using var penLeft = new Pen(TrasseLeftColor, 2.0f);
                var ptsLeft = trasse.Left.Vertices
                    .Select(v => WorldToScreen(v.X, v.Y))
                    .ToArray();
                if (ptsLeft.Length > 1)
                    graphics.DrawLines(penLeft, ptsLeft);
                if (trasse.Left.IsClosed && ptsLeft.Length > 2)
                    graphics.DrawLine(penLeft, ptsLeft[^1], ptsLeft[0]);
            }

            // Rechts
            if (trasse?.Right != null && trasse.Right.Vertices.Count > 1)
            {
                using var penRight = new Pen(TrasseRightColor, 2.0f);
                var ptsRight = trasse.Right.Vertices
                    .Select(v => WorldToScreen(v.X, v.Y))
                    .ToArray();
                if (ptsRight.Length > 1)
                    graphics.DrawLines(penRight, ptsRight);
                if (trasse.Right.IsClosed && ptsRight.Length > 2)
                    graphics.DrawLine(penRight, ptsRight[^1], ptsRight[0]);
            }
        }

        // ---------------------------------------------------------
        // BOGEN IN BILDSCHIRMPUNKTE UMWANDELN
        // ---------------------------------------------------------
        private List<PointF> CreateArcScreenPoints(
            DxfArc arc)
        {
            var result = new List<PointF>();

            double startAngle =
                NormalizeAngle(arc.StartAngle);

            double endAngle =
                NormalizeAngle(arc.EndAngle);

            double sweepAngle =
                endAngle - startAngle;

            if (sweepAngle <= 0.0)
                sweepAngle += 360.0;

            // Kleinere Winkelabschnitte ergeben glattere Bögen.
            // Mindestens vier Teilstücke verwenden.
            int segmentCount = Math.Max(
                4,
                (int)Math.Ceiling(
                    sweepAngle / 3.0));

            for (int index = 0;
                 index <= segmentCount;
                 index++)
            {
                double factor =
                    (double)index / segmentCount;

                double angleDegrees =
                    startAngle +
                    sweepAngle * factor;

                double angleRadians =
                    angleDegrees *
                    Math.PI / 180.0;

                double x =
                    arc.Center.X +
                    arc.Radius *
                    Math.Cos(angleRadians);

                double y =
                    arc.Center.Y +
                    arc.Radius *
                    Math.Sin(angleRadians);

                result.Add(
                    WorldToScreen(x, y));
            }

            return result;
        }

        // ---------------------------------------------------------
        // GESAMT-BOUNDING-BOX DER SICHTBAREN GEOMETRIE
        // ---------------------------------------------------------
        private bool TryGetModelBounds(
            out double minX,
            out double minY,
            out double maxX,
            out double maxY)
        {
            minX = double.MaxValue;
            minY = double.MaxValue;
            maxX = double.MinValue;
            maxY = double.MinValue;

            bool found = false;

            foreach (var line in Model.Lines)
            {
                IncludePoint(
                    line.P1.X,
                    line.P1.Y,
                    ref minX,
                    ref minY,
                    ref maxX,
                    ref maxY);

                IncludePoint(
                    line.P2.X,
                    line.P2.Y,
                    ref minX,
                    ref minY,
                    ref maxX,
                    ref maxY);

                found = true;
            }

            foreach (var arc in Model.Arcs)
            {
                IncludeArcBounds(
                    arc,
                    ref minX,
                    ref minY,
                    ref maxX,
                    ref maxY);

                found = true;
            }

            // Wenn Rohgeometrie vorhanden ist, wird ihre Bounding-Box
            // verwendet. Rekonstruierte Polylinien könnten bereits
            // fehlerhafte Verbindungen enthalten.
            if (found)
                return true;

            foreach (var polyline in Model.Polylines)
            {
                foreach (var vertex in polyline.Vertices)
                {
                    IncludePoint(
                        vertex.X,
                        vertex.Y,
                        ref minX,
                        ref minY,
                        ref maxX,
                        ref maxY);

                    found = true;
                }
            }

            return found;
        }

        // ---------------------------------------------------------
        // BOGEN-BOUNDING-BOX
        // ---------------------------------------------------------
        private void IncludeArcBounds(
            DxfArc arc,
            ref double minX,
            ref double minY,
            ref double maxX,
            ref double maxY)
        {
            double startAngle =
                NormalizeAngle(arc.StartAngle);

            double endAngle =
                NormalizeAngle(arc.EndAngle);

            IncludeArcPoint(
                arc,
                startAngle,
                ref minX,
                ref minY,
                ref maxX,
                ref maxY);

            IncludeArcPoint(
                arc,
                endAngle,
                ref minX,
                ref minY,
                ref maxX,
                ref maxY);

            double[] cardinalAngles =
            {
                0.0,
                90.0,
                180.0,
                270.0
            };

            foreach (double angle in cardinalAngles)
            {
                if (AngleIsOnArc(
                        angle,
                        startAngle,
                        endAngle))
                {
                    IncludeArcPoint(
                        arc,
                        angle,
                        ref minX,
                        ref minY,
                        ref maxX,
                        ref maxY);
                }
            }
        }

        private static void IncludeArcPoint(
            DxfArc arc,
            double angleDegrees,
            ref double minX,
            ref double minY,
            ref double maxX,
            ref double maxY)
        {
            double angleRadians =
                angleDegrees *
                Math.PI / 180.0;

            double x =
                arc.Center.X +
                arc.Radius *
                Math.Cos(angleRadians);

            double y =
                arc.Center.Y +
                arc.Radius *
                Math.Sin(angleRadians);

            IncludePoint(
                x,
                y,
                ref minX,
                ref minY,
                ref maxX,
                ref maxY);
        }

        private static void IncludePoint(
            double x,
            double y,
            ref double minX,
            ref double minY,
            ref double maxX,
            ref double maxY)
        {
            if (x < minX)
                minX = x;

            if (y < minY)
                minY = y;

            if (x > maxX)
                maxX = x;

            if (y > maxY)
                maxY = y;
        }

        private static bool AngleIsOnArc(
            double angle,
            double startAngle,
            double endAngle)
        {
            angle = NormalizeAngle(angle);
            startAngle = NormalizeAngle(startAngle);
            endAngle = NormalizeAngle(endAngle);

            if (endAngle < startAngle)
                endAngle += 360.0;

            if (angle < startAngle)
                angle += 360.0;

            return angle >= startAngle &&
                   angle <= endAngle;
        }

        private static double NormalizeAngle(
            double angle)
        {
            angle %= 360.0;

            if (angle < 0.0)
                angle += 360.0;

            return angle;
        }

        // ---------------------------------------------------------
        // KOORDINATENTRANSFORMATION
        // ---------------------------------------------------------
        private PointF WorldToScreen(
            double worldX,
            double worldY)
        {
            float screenX =
                (float)(worldX * _scale +
                        _offsetX);

            float screenY =
                (float)(-worldY * _scale +
                        _offsetY);

            return new PointF(
                screenX,
                screenY);
        }

        private PointF ScreenToWorld(
            Point screenPoint)
        {
            float worldX =
                (float)((screenPoint.X -
                         _offsetX) /
                        _scale);

            float worldY =
                (float)(-(screenPoint.Y -
                          _offsetY) /
                        _scale);

            return new PointF(
                worldX,
                worldY);
        }

        // ---------------------------------------------------------
        // MAUSRAD-ZOOM
        // ---------------------------------------------------------
        protected override void OnMouseWheel(
            MouseEventArgs e)
        {
            base.OnMouseWheel(e);

            if (Model == null ||
                !_viewIsInitialized)
            {
                return;
            }

            Focus();

            PointF worldBeforeZoom =
                ScreenToWorld(e.Location);

            double zoomFactor =
                e.Delta > 0
                    ? 1.15
                    : 1.0 / 1.15;

            double newScale =
                _scale * zoomFactor;

            newScale = Math.Max(
                0.0001,
                Math.Min(100000.0, newScale));

            _scale = newScale;

            // Der Punkt unter dem Mauszeiger bleibt an derselben
            // Bildschirmposition.
            _offsetX =
                e.X -
                worldBeforeZoom.X *
                _scale;

            _offsetY =
                e.Y +
                worldBeforeZoom.Y *
                _scale;

            Invalidate();
        }

        // ---------------------------------------------------------
        // ANSICHT MIT MAUS VERSCHIEBEN
        // ---------------------------------------------------------
        protected override void OnMouseDown(
            MouseEventArgs e)
        {
            base.OnMouseDown(e);

            if (e.Button != MouseButtons.Middle &&
                e.Button != MouseButtons.Left)
                return;

            if (e.Button == MouseButtons.Middle)
            {
                _isPanning = true;
                _lastMousePosition = e.Location;
                Cursor = Cursors.Hand;
                Capture = true;
            }
            else if (e.Button == MouseButtons.Left &&
                     ModifierKeys.HasFlag(Keys.Space))
            {
                _isPanning = true;
                _lastMousePosition = e.Location;
                Cursor = Cursors.Hand;
                Capture = true;
            }
        }

        protected override void OnMouseMove(
            MouseEventArgs e)
        {
            base.OnMouseMove(e);

            if (!_isPanning)
                return;

            int deltaX =
                e.X - _lastMousePosition.X;

            int deltaY =
                e.Y - _lastMousePosition.Y;

            _offsetX += deltaX;
            _offsetY += deltaY;

            _lastMousePosition = e.Location;

            Invalidate();
        }

        protected override void OnMouseUp(
            MouseEventArgs e)
        {
            base.OnMouseUp(e);

            if (!_isPanning)
                return;

            _isPanning = false;
            Cursor = Cursors.Default;
            Capture = false;
        }

        protected override void OnMouseDoubleClick(
            MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);

            if (e.Button == MouseButtons.Left)
                FitToWindow();
        }

        // ---------------------------------------------------------
        // GRÖSSENÄNDERUNG
        // ---------------------------------------------------------
        protected override void OnResize(
            EventArgs e)
        {
            base.OnResize(e);

            if (Model != null &&
                ClientSize.Width > 0 &&
                ClientSize.Height > 0)
            {
                FitToWindow();
            }
        }

        // ---------------------------------------------------------
        // STATUSANZEIGE
        // ---------------------------------------------------------
        private void DrawViewerInformation(
            Graphics graphics)
        {
            string information =
                $"Linien: {Model.Lines.Count}   " +
                $"Bögen: {Model.Arcs.Count}   " +
                $"Polylinien: {Model.Polylines.Count}";

            using var brush =
                new SolidBrush(
                    Color.FromArgb(
                        170,
                        Color.White));

            SizeF textSize =
                graphics.MeasureString(
                    information,
                    Font);

            var background =
                new RectangleF(
                    5,
                    5,
                    textSize.Width + 12,
                    textSize.Height + 6);

            graphics.FillRectangle(
                brush,
                background);

            graphics.DrawString(
                information,
                Font,
                Brushes.Black,
                11,
                8);
        }

        private void DrawStatusText(
            Graphics graphics,
            string text)
        {
            graphics.DrawString(
                text,
                Font,
                Brushes.Gray,
                new PointF(10, 10));
        }
    }
}