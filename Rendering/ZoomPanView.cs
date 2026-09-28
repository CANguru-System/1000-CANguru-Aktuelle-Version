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
    /// <item>Magnifier (<see cref="LupeAktiv"/>): a round lens follows the
    /// cursor; Shift + mouse wheel changes its magnification</item>
    /// </list>
    /// Derived views implement <see cref="ZeichneInhalt"/> (the world
    /// content, also used for the lens) and optionally
    /// <see cref="ZeichneEinblendungen"/> (screen overlays such as the info
    /// line, not magnified).
    /// </remarks>
    public class ZoomPanView : Control
    {
        private const float ViewMargin = 30.0f;
        private const double MinimumWorldSize = 0.001;

        // Magnifier: lens radius in pixels and magnification limits.
        private const int LupenRadius = 140;
        private const double LupeMin = 1.5;
        private const double LupeMax = 10.0;

        private double _scale = 1.0;
        private double _offsetX;
        private double _offsetY;

        private bool _isPanning;
        private Point _lastMousePosition;

        private bool _lupeAktiv;
        private double _lupenFaktor = 3.0;

        // Current cursor position for the lens; null while the cursor is outside.
        private Point? _maus;

        protected bool ViewIsInitialized { get; set; }

        protected double ViewScale => _scale;

        /// <summary>Shows a magnifying lens at the mouse cursor.</summary>
        [System.ComponentModel.DefaultValue(false)]
        public bool LupeAktiv
        {
            get => _lupeAktiv;
            set
            {
                _lupeAktiv = value;
                Cursor = value ? Cursors.Cross : Cursors.Default;
                Invalidate();
            }
        }

        /// <summary>Magnification of the lens relative to the current view (1.5 … 10).</summary>
        [System.ComponentModel.DefaultValue(3.0)]
        public double LupenFaktor
        {
            get => _lupenFaktor;
            set
            {
                _lupenFaktor = Math.Clamp(value, LupeMin, LupeMax);
                Invalidate();
            }
        }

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
        // PAINTING (template for the derived views)
        // ---------------------------------------------------------

        /// <summary>True if there is anything to draw; otherwise <see cref="ZeichneLeer"/> is called.</summary>
        protected virtual bool HatInhalt => false;

        /// <summary>Draws the placeholder shown when there is no content.</summary>
        protected virtual void ZeichneLeer(Graphics graphics)
        {
        }

        /// <summary>
        /// Draws the world content using <see cref="WorldToScreen(double, double)"/>.
        /// Called for the window and again, with a larger scale, for the lens,
        /// so it must not depend on the window size.
        /// </summary>
        protected virtual void ZeichneInhalt(Graphics graphics)
        {
        }

        /// <summary>Draws screen overlays (info line etc.); not shown in the lens.</summary>
        protected virtual void ZeichneEinblendungen(Graphics graphics)
        {
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            PrepareGraphics(e.Graphics);

            if (!HatInhalt)
            {
                ZeichneLeer(e.Graphics);
                return;
            }

            if (!ViewIsInitialized)
                FitToWindow();

            ZeichneInhalt(e.Graphics);
            ZeichneEinblendungen(e.Graphics);

            if (_lupeAktiv && _maus.HasValue)
                ZeichneLupe(e.Graphics, _maus.Value);
        }

        // ---------------------------------------------------------
        // MAGNIFIER
        //
        // The content is rendered a second time into a small bitmap
        // with the scale multiplied by the lens factor and the point
        // under the cursor in its centre, then drawn clipped to a
        // circle at the cursor position.
        // ---------------------------------------------------------
        private void ZeichneLupe(Graphics graphics, Point maus)
        {
            int d = 2 * LupenRadius;
            PointD welt = ScreenToWorld(maus);

            var (scale, offsetX, offsetY) = (_scale, _offsetX, _offsetY);

            using var bild = new Bitmap(d, d);
            using (var lg = Graphics.FromImage(bild))
            {
                try
                {
                    _scale = scale * _lupenFaktor;
                    _offsetX = LupenRadius - welt.x * _scale;
                    _offsetY = LupenRadius + welt.y * _scale;

                    PrepareGraphics(lg);
                    ZeichneInhalt(lg);
                }
                finally
                {
                    (_scale, _offsetX, _offsetY) = (scale, offsetX, offsetY);
                }
            }

            var rect = LupenRechteck(maus);
            var zustand = graphics.Save();

            using (var kreis = new GraphicsPath())
            {
                kreis.AddEllipse(rect);
                graphics.SetClip(kreis, CombineMode.Intersect);
                graphics.DrawImageUnscaled(bild, rect.Location);
            }

            graphics.Restore(zustand);

            // Frame, small crosshair and magnification label.
            using var rand = new Pen(Color.FromArgb(70, 70, 70), 3f);
            graphics.DrawEllipse(rand, rect);

            using var kreuz = new Pen(Color.FromArgb(150, 200, 0, 0), 1f);
            graphics.DrawLine(kreuz, maus.X - 8, maus.Y, maus.X + 8, maus.Y);
            graphics.DrawLine(kreuz, maus.X, maus.Y - 8, maus.X, maus.Y + 8);

            string text = $"{_lupenFaktor:0.#}×";
            SizeF groesse = graphics.MeasureString(text, Font);
            var hinter = new RectangleF(maus.X - groesse.Width / 2 - 4, rect.Bottom - groesse.Height - 10,
                groesse.Width + 8, groesse.Height + 2);
            using var hintergrund = new SolidBrush(Color.FromArgb(200, Color.White));
            graphics.FillRectangle(hintergrund, hinter);
            graphics.DrawString(text, Font, Brushes.Black, hinter.X + 4, hinter.Y + 1);
        }

        private static Rectangle LupenRechteck(Point maus) =>
            new Rectangle(maus.X - LupenRadius, maus.Y - LupenRadius, 2 * LupenRadius, 2 * LupenRadius);

        // Repaints only the area of the lens (old and new position).
        private void LupeNeuZeichnen(Point? alt, Point? neu)
        {
            foreach (var p in new[] { alt, neu })
            {
                if (p.HasValue)
                {
                    var r = LupenRechteck(p.Value);
                    r.Inflate(4, 4);
                    Invalidate(r);
                }
            }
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

            // Shift + wheel changes the lens magnification instead of zooming.
            if (_lupeAktiv && (ModifierKeys & Keys.Shift) != 0 && (ModifierKeys & Keys.Control) == 0)
            {
                LupenFaktor = _lupenFaktor * (e.Delta > 0 ? 1.25 : 1.0 / 1.25);
                return;
            }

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

            if (_lupeAktiv)
            {
                var alt = _maus;
                _maus = e.Location;
                LupeNeuZeichnen(alt, _maus);
            }
            else
            {
                _maus = e.Location;
            }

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
            Cursor = _lupeAktiv ? Cursors.Cross : Cursors.Default;
            Capture = false;
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);

            // Hide the lens while the cursor is outside the view.
            var alt = _maus;
            _maus = null;
            if (_lupeAktiv)
                LupeNeuZeichnen(alt, null);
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
