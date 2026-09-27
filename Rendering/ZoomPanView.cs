using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using Clipper2Lib;

namespace DxfSegmenter.Rendering
{
    /// <summary>
    /// Base class for zoomable and pannable 2D views.
    /// </summary>
    /// <remarks>
    /// World coordinates are in mm with Y pointing up (as in DXF).
    /// <list type="bullet">
    /// <item>Mouse wheel: zoom around the cursor</item>
    /// <item>Middle mouse button: pan</item>
    /// <item>Left double-click: fit everything into the window</item>
    /// </list>
    /// </remarks>
    public class ZoomPanView : Control
    {
        private const float ViewMargin = 30.0f;
        private const double MinimumWorldSize = 0.001;

        private double _scale = 1.0;
        private double _offsetX;
        private double _offsetY;

        private bool _isPanning;
        private Point _lastMousePosition;

        protected bool ViewIsInitialized { get; set; }

        protected double ViewScale => _scale;

        public ZoomPanView()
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

        /// <summary>Derived views return the world extent of their content (false = nothing to show).</summary>
        protected virtual bool TryGetWorldBounds(out RectD bounds)
        {
            bounds = new RectD(0, 0, 0, 0);
            return false;
        }

        // ---------------------------------------------------------
        // FIT THE WHOLE DRAWING INTO THE WINDOW
        // ---------------------------------------------------------
        public void FitToWindow()
        {
            if (!TryGetWorldBounds(out var b))
            {
                _scale = 1.0;
                _offsetX = ClientSize.Width / 2.0;
                _offsetY = ClientSize.Height / 2.0;
                ViewIsInitialized = false;
                Invalidate();
                return;
            }

            double worldWidth = Math.Max(MinimumWorldSize, b.right - b.left);
            double worldHeight = Math.Max(MinimumWorldSize, b.bottom - b.top);

            double availableWidth = Math.Max(1.0, ClientSize.Width - 2.0 * ViewMargin);
            double availableHeight = Math.Max(1.0, ClientSize.Height - 2.0 * ViewMargin);

            _scale = Math.Min(availableWidth / worldWidth, availableHeight / worldHeight);

            if (double.IsNaN(_scale) || double.IsInfinity(_scale) || _scale <= 0.0)
                _scale = 1.0;

            double worldCenterX = (b.left + b.right) / 2.0;
            double worldCenterY = (b.top + b.bottom) / 2.0;

            // DXF has Y pointing up, the screen has Y pointing down.
            _offsetX = ClientSize.Width / 2.0 - worldCenterX * _scale;
            _offsetY = ClientSize.Height / 2.0 + worldCenterY * _scale;

            ViewIsInitialized = true;
            Invalidate();
        }

        // ---------------------------------------------------------
        // COORDINATE TRANSFORMATION (world mm <-> screen pixels)
        // ---------------------------------------------------------
        protected PointF WorldToScreen(double worldX, double worldY) =>
            new PointF(
                (float)(worldX * _scale + _offsetX),
                (float)(-worldY * _scale + _offsetY));

        protected PointF WorldToScreen(PointD p) => WorldToScreen(p.x, p.y);

        protected PointD ScreenToWorld(Point screenPoint) =>
            new PointD(
                (screenPoint.X - _offsetX) / _scale,
                -(screenPoint.Y - _offsetY) / _scale);

        protected GraphicsPath CreatePath(PathsD part)
        {
            var gp = new GraphicsPath(FillMode.Alternate);

            foreach (var path in part)
            {
                if (path.Count < 3)
                    continue;

                var pts = new PointF[path.Count];
                for (int i = 0; i < path.Count; i++)
                    pts[i] = WorldToScreen(path[i]);

                gp.AddPolygon(pts);
            }

            return gp;
        }

        protected void PrepareGraphics(Graphics graphics)
        {
            graphics.Clear(BackColor);
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
        }

        protected void DrawInfoText(Graphics graphics, string information)
        {
            using var brush = new SolidBrush(Color.FromArgb(190, Color.White));
            SizeF textSize = graphics.MeasureString(information, Font);

            graphics.FillRectangle(brush, new RectangleF(5, 5, textSize.Width + 12, textSize.Height + 6));
            graphics.DrawString(information, Font, Brushes.Black, 11, 8);
        }

        // ---------------------------------------------------------
        // MOUSE WHEEL ZOOM
        //
        // Derived views may consume the wheel event (e.g. to rotate a
        // part) by setting HandledMouseEventArgs.Handled.
        // ---------------------------------------------------------
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);

            if (!ViewIsInitialized || (e is HandledMouseEventArgs h && h.Handled))
                return;

            Focus();
            ZoomAt(e.Location, e.Delta > 0 ? 1.15 : 1.0 / 1.15);
        }

        protected void ZoomAt(Point location, double factor)
        {
            PointD worldBeforeZoom = ScreenToWorld(location);

            _scale = Math.Max(0.0001, Math.Min(100000.0, _scale * factor));

            // The point under the mouse cursor stays where it is.
            _offsetX = location.X - worldBeforeZoom.x * _scale;
            _offsetY = location.Y + worldBeforeZoom.y * _scale;

            Invalidate();
        }

        // ---------------------------------------------------------
        // PAN THE VIEW WITH THE MOUSE
        // ---------------------------------------------------------
        protected void BeginPan(Point location)
        {
            _isPanning = true;
            _lastMousePosition = location;
            Cursor = Cursors.Hand;
            Capture = true;
        }

        protected bool IsPanning => _isPanning;

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();

            if (e.Button == MouseButtons.Middle)
                BeginPan(e.Location);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);

            if (!_isPanning)
                return;

            _offsetX += e.X - _lastMousePosition.X;
            _offsetY += e.Y - _lastMousePosition.Y;
            _lastMousePosition = e.Location;

            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);

            if (!_isPanning)
                return;

            _isPanning = false;
            Cursor = Cursors.Default;
            Capture = false;
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);

            if (e.Button == MouseButtons.Left)
                FitToWindow();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);

            if (ClientSize.Width > 0 && ClientSize.Height > 0)
                FitToWindow();
        }
    }
}
