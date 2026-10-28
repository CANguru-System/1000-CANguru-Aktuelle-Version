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
using DxfSegmenter.Rendering;
using DxfSegmenter.Utils;

namespace DxfSegmenter
{
    /// <summary>
    /// Tile view ("Kacheln" tab): the laser cutter work areas with the placed parts.
    /// </summary>
    /// <remarks>
    /// All tiles are shown in a grid, followed by one empty tile onto which a
    /// part can be dragged to start a new tile.
    /// <list type="bullet">
    /// <item>Drag with left mouse button: move a part (also to another tile)</item>
    /// <item>Ctrl + mouse wheel: rotate the selected part by 5° (with Shift: 1°)</item>
    /// <item>R / Shift + R: rotate by +90° / -90°</item>
    /// <item>Left button on empty space: pan the view</item>
    /// </list>
    /// Parts outlined in red overlap others (including the required spacing)
    /// or extend beyond the usable area.
    /// </remarks>
    public class KachelView : ZoomPanView
    {
        private const double KachelAbstand = 40.0;

        private List<Segment> _segmente = new();
        private readonly Dictionary<Segment, PathsD> _formCache = new();
        private readonly HashSet<Segment> _konflikte = new();

        private Segment? _zieht;
        private PointD _greifVersatz;

        public event EventHandler<Segment?>? SegmentGewaehlt;
        public event EventHandler? AnordnungGeaendert;

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public SegmenterSettings Settings { get; set; } = new();

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Segment? AusgewaehltesSegment { get; private set; }

        /// <summary>Hint shown while the view is empty.</summary>
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public string LeerText { get; set; } = "Noch keine Segmente. Menü „Segmentierung“ → „Segmentieren und anordnen“ (F5).";

        /// <summary>Background of an occupied tile (wood or foam rubber sheet).</summary>
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Color PlattenFarbe { get; set; } = Color.FromArgb(250, 244, 230);

        public int KachelAnzahl =>
            _segmente.Where(s => s.IstPlatziert).Select(s => s.Kachel + 1).DefaultIfEmpty(0).Max();

        public int KonfliktAnzahl => _konflikte.Count;

        public KachelView()
        {
            var menu = new ContextMenuStrip();
            menu.Items.Add("Um 90° drehen", null, (_, _) => Drehe(AusgewaehltesSegment, 90));
            menu.Items.Add("Auf neue Kachel legen", null, (_, _) => AufNeueKachel(AusgewaehltesSegment));
            menu.Opening += (_, e) => e.Cancel = AusgewaehltesSegment == null;
            ContextMenuStrip = menu;
        }

        // ---------------------------------------------------------
        // SET DATA
        // ---------------------------------------------------------
        public void SetSegmente(List<Segment>? segmente)
        {
            _segmente = segmente ?? new List<Segment>();
            _formCache.Clear();
            AusgewaehltesSegment = null;
            PruefeKonflikte();
            FitToWindow();
        }

        public void Waehle(Segment? segment)
        {
            AusgewaehltesSegment = segment;
            Invalidate();
        }

        public void Aktualisieren()
        {
            _formCache.Clear();
            PruefeKonflikte();
            FitToWindow();
        }

        // ---------------------------------------------------------
        // TILE LAYOUT
        //
        // Tiles are arranged in a roughly square grid. Tile k's
        // origin (lower-left corner) is returned by Ursprung(k).
        // ---------------------------------------------------------

        // While dragging, the grid is frozen so that tiles do not jump
        // under the mouse cursor when the tile count changes.
        private int? _anzeigeFix;

        private int AnzeigeKacheln => _anzeigeFix ?? KachelAnzahl + 1;

        private int Spalten => Math.Max(1, (int)Math.Ceiling(Math.Sqrt(AnzeigeKacheln)));

        private PointD Ursprung(int kachel)
        {
            int spalte = kachel % Spalten;
            int zeile = kachel / Spalten;

            return new PointD(
                spalte * (Settings.KachelBreite + KachelAbstand),
                -zeile * (Settings.KachelHoehe + KachelAbstand));
        }

        private int KachelBei(PointD welt)
        {
            for (int k = 0; k < AnzeigeKacheln; k++)
            {
                var o = Ursprung(k);
                if (welt.x >= o.x && welt.x <= o.x + Settings.KachelBreite &&
                    welt.y >= o.y && welt.y <= o.y + Settings.KachelHoehe)
                {
                    return k;
                }
            }

            return -1;
        }

        protected override bool TryGetWorldBounds(out RectD bounds)
        {
            int n = AnzeigeKacheln;
            int zeilen = (n + Spalten - 1) / Spalten;

            bounds = new RectD(
                -10,
                -(zeilen - 1) * (Settings.KachelHoehe + KachelAbstand) - 10,
                Math.Min(n, Spalten) * (Settings.KachelBreite + KachelAbstand),
                Settings.KachelHoehe + 30);

            return true;
        }

        // Shape of a segment in this view's world coordinates (cached).
        private PathsD Form(Segment seg)
        {
            if (!_formCache.TryGetValue(seg, out var form))
            {
                form = Geo.Transform(seg.Form, seg.Schwerpunkt, seg.Winkel, seg.Position.Add(Ursprung(seg.Kachel)));
                _formCache[seg] = form;
            }

            return form;
        }

        private void Geaendert(Segment seg)
        {
            _formCache.Clear();
            PruefeKonflikte();
            Invalidate();
            AnordnungGeaendert?.Invoke(this, EventArgs.Empty);
        }

        // ---------------------------------------------------------
        // CONFLICTS: OVERLAP OR OUTSIDE THE USABLE AREA
        //
        // Exact test with Clipper2: each part is grown by half the
        // spacing; any intersection between two grown parts means
        // the spacing is violated.
        // ---------------------------------------------------------
        private void PruefeKonflikte()
        {
            _konflikte.Clear();
            double halb = Math.Max(0.0, Settings.Teileabstand / 2.0 - 0.05);

            foreach (var gruppe in _segmente.Where(s => s.IstPlatziert).GroupBy(s => s.Kachel))
            {
                var liste = gruppe.ToList();
                var gross = liste
                    .Select(s => Clipper.InflatePaths(s.FormAufKachel(), halb, JoinType.Round, EndType.Polygon, 2.0, Geo.Precision, 0.2))
                    .ToList();

                for (int i = 0; i < liste.Count; i++)
                {
                    var b = Clipper.GetBounds(liste[i].FormAufKachel());
                    double r = Settings.Randabstand - 0.05;

                    if (b.left < r || b.top < r ||
                        b.right > Settings.KachelBreite - r ||
                        b.bottom > Settings.KachelHoehe - r)
                    {
                        _konflikte.Add(liste[i]);
                    }

                    for (int j = i + 1; j < liste.Count; j++)
                    {
                        var schnitt = Clipper.Intersect(gross[i], gross[j], FillRule.NonZero, Geo.Precision);
                        if (Math.Abs(Clipper.Area(schnitt)) > 0.5)
                        {
                            _konflikte.Add(liste[i]);
                            _konflikte.Add(liste[j]);
                        }
                    }
                }
            }
        }

        // ---------------------------------------------------------
        // EDITING
        // ---------------------------------------------------------
        public void Drehe(Segment? seg, double winkel)
        {
            if (seg == null || !seg.IstPlatziert)
                return;

            seg.Winkel = ((seg.Winkel + winkel) % 360.0 + 360.0) % 360.0;
            Geaendert(seg);
        }

        public void AufNeueKachel(Segment? seg)
        {
            if (seg == null)
                return;

            seg.Kachel = KachelAnzahl;
            seg.Winkel = seg.PassWinkel;
            seg.Position = new PointD(Settings.KachelBreite / 2.0, Settings.KachelHoehe / 2.0);
            Geaendert(seg);
        }

        // Remove empty tiles and renumber the remaining ones without gaps.
        private void KachelnVerdichten()
        {
            var belegt = _segmente.Where(s => s.IstPlatziert).Select(s => s.Kachel).Distinct().OrderBy(k => k).ToList();
            var neu = belegt.Select((k, i) => (k, i)).ToDictionary(x => x.k, x => x.i);

            foreach (var s in _segmente.Where(s => s.IstPlatziert))
                s.Kachel = neu[s.Kachel];
        }

        // ---------------------------------------------------------
        // MOUSE AND KEYBOARD
        // ---------------------------------------------------------
        private Segment? SegmentBei(PointD welt) =>
            _segmente.Where(s => s.IstPlatziert).LastOrDefault(s => Geo.Inside(Form(s), welt));

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);

            if (e.Button != MouseButtons.Left && e.Button != MouseButtons.Right)
                return;

            var welt = ScreenToWorld(e.Location);
            var seg = SegmentBei(welt);

            AusgewaehltesSegment = seg;
            SegmentGewaehlt?.Invoke(this, seg);
            Invalidate();

            if (e.Button != MouseButtons.Left)
                return;

            if (seg == null)
            {
                BeginPan(e.Location);
                return;
            }

            _zieht = seg;
            _greifVersatz = welt.Sub(seg.Position.Add(Ursprung(seg.Kachel)));
            _anzeigeFix = AnzeigeKacheln;
            Capture = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);

            if (_zieht == null)
                return;

            var global = ScreenToWorld(e.Location).Sub(_greifVersatz);
            int kachel = KachelBei(global);

            if (kachel >= 0)
                _zieht.Kachel = kachel;

            _zieht.Position = global.Sub(Ursprung(_zieht.Kachel));
            _formCache.Remove(_zieht);
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);

            if (_zieht == null)
                return;

            var seg = _zieht;
            _zieht = null;
            _anzeigeFix = null;
            Capture = false;

            KachelnVerdichten();
            Geaendert(seg);

            // The number of tiles may have changed.
            FitToWindow();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if ((ModifierKeys & Keys.Control) != 0 && AusgewaehltesSegment != null)
            {
                double schritt = (ModifierKeys & Keys.Shift) != 0 ? 1.0 : 5.0;
                Drehe(AusgewaehltesSegment, e.Delta > 0 ? schritt : -schritt);

                if (e is HandledMouseEventArgs h)
                    h.Handled = true;
                return;
            }

            base.OnMouseWheel(e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);

            if (e.KeyCode == Keys.R && AusgewaehltesSegment != null)
            {
                Drehe(AusgewaehltesSegment, e.Shift ? -90 : 90);
                e.Handled = true;
            }
        }

        // ---------------------------------------------------------
        // PAINTING
        // ---------------------------------------------------------
        protected override bool HatInhalt => _segmente.Count > 0;

        protected override void ZeichneLeer(Graphics graphics) =>
            graphics.DrawString(LeerText, Font, Brushes.Gray, new PointF(10, 10));

        protected override void ZeichneInhalt(Graphics g)
        {
            int belegt = KachelAnzahl;

            using var rahmen = new Pen(Color.FromArgb(60, 60, 60), 1.5f);
            using var leerRahmen = new Pen(Color.Gray, 1.0f) { DashStyle = DashStyle.Dash };
            using var nutz = new Pen(Color.FromArgb(160, 160, 160), 1.0f) { DashStyle = DashStyle.Dot };
            using var holz = new SolidBrush(PlattenFarbe);

            for (int k = 0; k < AnzeigeKacheln; k++)
            {
                var o = Ursprung(k);
                var r = Rechteck(o.x, o.y, Settings.KachelBreite, Settings.KachelHoehe);
                bool leer = k >= belegt;

                if (!leer)
                    g.FillRectangle(holz, r);

                g.DrawRectangle(leer ? leerRahmen : rahmen, r.X, r.Y, r.Width, r.Height);

                var n = Rechteck(o.x + Settings.Randabstand, o.y + Settings.Randabstand,
                    Settings.KachelBreite - 2 * Settings.Randabstand, Settings.KachelHoehe - 2 * Settings.Randabstand);
                g.DrawRectangle(nutz, n.X, n.Y, n.Width, n.Height);

                string titel = leer ? "Neue Kachel (Segment hierher ziehen)" : $"Kachel {k + 1}";
                g.DrawString(titel, Font, leer ? Brushes.Gray : Brushes.Black, r.X, r.Y - Font.Height - 2);
            }

            using var pen = new Pen(Color.FromArgb(60, 60, 60), 1.0f);
            using var konfliktPen = new Pen(Color.Red, 2.5f);
            using var auswahlPen = new Pen(Color.Black, 3.0f);
            using var auswahlKonfliktPen = new Pen(Color.Black, 1.0f) { DashStyle = DashStyle.Dash };
            using var font = new Font(Font, FontStyle.Bold);
            using var hilfslinie = new Pen(Color.FromArgb(30, 140, 30), 1.0f);

            foreach (var seg in _segmente.Where(s => s.IstPlatziert))
            {
                using var gp = CreatePath(Form(seg));
                using var brush = new SolidBrush(seg.IstVerbinder ? SegmentColors.Verbinder : SegmentColors.Fill(seg.Nummer, 200));

                g.FillPath(brush, gp);

                var stift = _konflikte.Contains(seg) ? konfliktPen
                    : ReferenceEquals(seg, AusgewaehltesSegment) ? auswahlPen
                    : pen;
                g.DrawPath(stift, gp);

                if (ReferenceEquals(seg, AusgewaehltesSegment) && stift == konfliktPen)
                    g.DrawPath(auswahlKonfliktPen, gp);

                if (seg.IstVerbinder)
                    continue;

                // Guide lines for the foam rubber, as they will be engraved.
                foreach (var linie in Geo.Transform(seg.Hilfslinien, seg.Schwerpunkt, seg.Winkel,
                             seg.Position.Add(Ursprung(seg.Kachel))).Where(l => l.Count > 1))
                {
                    g.DrawLines(hilfslinie, linie.Select(WorldToScreen).ToArray());
                }

                var p = WorldToScreen(Geo.Transform(seg.Beschriftung, seg.Schwerpunkt, seg.Winkel,
                    seg.Position.Add(Ursprung(seg.Kachel))));
                string text = seg.Bezeichnung;
                var size = g.MeasureString(text, font);
                g.DrawString(text, font, Brushes.Black, p.X - size.Width / 2, p.Y - size.Height / 2);
            }
        }

        protected override void ZeichneEinblendungen(Graphics g)
        {
            int belegt = KachelAnzahl;
            int nichtPlatziert = _segmente.Count(s => !s.IstPlatziert);
            int verbinder = _segmente.Count(s => s.IstVerbinder);
            string teile = _segmente.Any(s => s.IstMoosgummi) ? "Moosgummiteile" : "Segmente";
            string info = $"Kacheln: {belegt}   {teile}: {_segmente.Count - verbinder}";
            if (verbinder > 0)
                info += $"   Verbinder: {verbinder}";
            if (nichtPlatziert > 0)
                info += $"   Nicht platziert: {nichtPlatziert}";
            if (_konflikte.Count > 0)
                info += $"   Konflikte: {_konflikte.Count}";

            double flaeche = _segmente.Where(s => s.IstPlatziert).Sum(s => s.Flaeche);
            if (belegt > 0)
                info += $"   Auslastung: {flaeche / (belegt * Settings.KachelBreite * Settings.KachelHoehe) * 100:F0} %";

            info += "   |  Ziehen: verschieben, Strg+Mausrad: drehen, R: 90°";

            if (LupeAktiv)
                info += ", Umschalt+Mausrad: Lupe";

            DrawInfoText(g, info);
        }

        private RectangleF Rechteck(double x, double y, double breite, double hoehe)
        {
            var a = WorldToScreen(x, y + hoehe);
            var b = WorldToScreen(x + breite, y);
            return new RectangleF(a.X, a.Y, b.X - a.X, b.Y - a.Y);
        }
    }
}
