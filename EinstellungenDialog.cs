using System;
using System.Drawing;
using System.Windows.Forms;
using DxfSegmenter.Core;

namespace DxfSegmenter
{
    /// <summary>
    /// Dialog for editing <see cref="SegmenterSettings"/>. The layout is built
    /// in code (two columns of label/value rows); on OK the edited copy is
    /// available in <see cref="Ergebnis"/>.
    /// </summary>
    public class EinstellungenDialog : Form
    {
        // Column that Ueberschrift/Zahl/Schalter currently add their rows to.
        private TableLayoutPanel _tabelle;
        private readonly ToolTip _tipps = new();

        private readonly NumericUpDown _kachelBreite;
        private readonly NumericUpDown _kachelHoehe;
        private readonly NumericUpDown _rand;
        private readonly NumericUpDown _abstand;
        private readonly NumericUpDown _maxLaenge;

        private readonly NumericUpDown _trassenBreite;
        private readonly CheckBox _lueckenSchliessen;
        private readonly NumericUpDown _maxLuecke;
        private readonly CheckBox _hoehen;
        private readonly NumericUpDown _hoehenToleranz;

        private readonly CheckBox _verbinder;
        private readonly NumericUpDown _verbinderLaenge;
        private readonly NumericUpDown _verbinderTaille;
        private readonly NumericUpDown _verbinderEnde;
        private readonly NumericUpDown _verbinderSpiel;
        private readonly NumericUpDown _verbinderSteg;

        private readonly CheckBox _nummern;
        private readonly NumericUpDown _schrift;
        private readonly CheckBox _rahmen;

        private readonly NumericUpDown _farbeTrasse;
        private readonly NumericUpDown _farbeGleis;
        private readonly NumericUpDown _farbeHoehe;

        public SegmenterSettings Ergebnis { get; private set; }

        public EinstellungenDialog(SegmenterSettings settings)
        {
            Ergebnis = settings.Clone();

            Text = "Einstellungen";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(12);

            // Two columns so that the dialog stays fully visible on small screens.
            var haupt = new TableLayoutPanel
            {
                ColumnCount = 2,
                AutoSize = true,
                Dock = DockStyle.Fill
            };
            haupt.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            haupt.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            var links = NeueSpalte();
            var rechts = NeueSpalte();
            rechts.Margin = new Padding(24, 0, 0, 0);
            haupt.Controls.Add(links, 0, 0);
            haupt.Controls.Add(rechts, 1, 0);

            _tabelle = links;

            Ueberschrift("Bauraum (Kachel)");
            _kachelBreite = Zahl("Kachelbreite (mm):", 50, 3000, 1, "Nutzbare Breite des Lasercutters.");
            _kachelHoehe = Zahl("Kachelhöhe (mm):", 50, 3000, 1, "Nutzbare Tiefe des Lasercutters.");
            _rand = Zahl("Randabstand (mm):", 0, 100, 1, "Freier Rand an den Kachelkanten.");
            _abstand = Zahl("Teileabstand (mm):", 0, 50, 1, "Mindestabstand zwischen zwei Teilen (Schnittfuge + Steg).");
            _maxLaenge = Zahl("Max. Segmentlänge (mm):", 0, 3000, 1, "0 = nur durch die Kachel begrenzt.");

            Ueberschrift("Trasse");
            _trassenBreite = Zahl("Trassenbreite (mm):", 0, 500, 1, "0 = automatisch aus dem DXF ermitteln.");
            _lueckenSchliessen = Schalter("Lücken zwischen Trassen schließen",
                "Parallele Trassen (z. B. im Bahnhof) zu einem Brett zusammenfassen.");
            _maxLuecke = Zahl("  bis Lückenbreite (mm):", 0, 100, 1, "Größere Lücken bleiben offen.");
            _hoehen = Schalter("Höhen berücksichtigen",
                "Überlappende Trassen nur vereinigen, wenn die Höhenmarken zusammenpassen.");
            _hoehenToleranz = Zahl("  Höhentoleranz (mm):", 0, 200, 1, "Größte Höhendifferenz überlappender Trassen einer Fläche.");

            Ueberschrift("DXF-Farben (AutoCAD-Farbindex)");
            _farbeTrasse = Zahl("Trassenlinien:", 1, 255, 0, "WinTrack: 16");
            _farbeGleis = Zahl("Gleise:", 1, 255, 0, "WinTrack: 250");
            _farbeHoehe = Zahl("Höhenmarken:", 1, 255, 0, "WinTrack: 230");

            _tabelle = rechts;

            Ueberschrift("Verbinder (Schwalbenschwanz)");
            _verbinder = Schalter("Verbinder an den Stoßstellen erzeugen",
                "Beide Teile erhalten je eine halbe Aussparung, ein separates Verbinderstück füllt sie aus.");
            _verbinderLaenge = Zahl("  Länge über die Fuge (mm):", 10, 200, 1, "Gesamtlänge des Verbinders quer zur Fuge (beide Hälften).");
            _verbinderTaille = Zahl("  Breite in der Fuge (mm):", 2, 100, 1, "Schmalste Stelle des Verbinders, liegt in der Fuge.");
            _verbinderEnde = Zahl("  Breite an den Enden (mm):", 2, 100, 1, "Breiteste Stelle; muss größer als die Breite in der Fuge sein.");
            _verbinderSpiel = Zahl("  Spiel (mm):", 0, 2, 2, "Das Verbinderstück wird um dieses Maß kleiner geschnitten.");
            _verbinderSteg = Zahl("  Mindeststeg (mm):", 1, 50, 1, "So viel Holz bleibt mindestens um die Aussparung stehen.");

            Ueberschrift("Export");
            _nummern = Schalter("Segmentnummern gravieren", "Nummern als Linien auf dem Layer GRAVUR ausgeben.");
            _schrift = Zahl("Schrifthöhe (mm):", 2, 50, 1, "Größte Höhe der Nummern.");
            _rahmen = Schalter("Kachelrahmen exportieren", "Rahmen auf dem Layer KACHEL (nicht schneiden!).");

            _lueckenSchliessen.CheckedChanged += (_, _) => _maxLuecke.Enabled = _lueckenSchliessen.Checked;
            _hoehen.CheckedChanged += (_, _) => _hoehenToleranz.Enabled = _hoehen.Checked;
            _verbinder.CheckedChanged += (_, _) => VerbinderFelderSchalten();

            var knoepfe = new FlowLayoutPanel
            {
                FlowDirection = FlowDirection.RightToLeft,
                AutoSize = true,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 12, 0, 0)
            };

            var abbrechen = new Button { Text = "Abbrechen", DialogResult = DialogResult.Cancel, AutoSize = true };
            var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, AutoSize = true };
            var standard = new Button { Text = "Standardwerte", AutoSize = true };

            ok.Click += (_, _) =>
            {
                var neu = Lesen();
                string? fehler =
                    neu.NutzBreite < 20 || neu.NutzHoehe < 20
                        ? "Der Randabstand ist für diese Kachelgröße zu groß."
                        : neu.VerbinderErzeugen && neu.VerbinderBreiteEnde <= neu.VerbinderBreiteTaille
                            ? "Der Verbinder muss an den Enden breiter sein als in der Fuge, sonst hält er nicht."
                            : null;

                if (fehler != null)
                {
                    MessageBox.Show(this, fehler, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    DialogResult = DialogResult.None;
                    return;
                }
                Ergebnis = neu;
            };
            standard.Click += (_, _) => Schreiben(new SegmenterSettings());

            knoepfe.Controls.Add(abbrechen);
            knoepfe.Controls.Add(ok);
            knoepfe.Controls.Add(standard);

            haupt.Controls.Add(knoepfe, 0, 1);
            haupt.SetColumnSpan(knoepfe, 2);

            Controls.Add(haupt);
            AcceptButton = ok;
            CancelButton = abbrechen;

            Schreiben(settings);
        }

        // ---------------------------------------------------------
        // LAYOUT HELPERS (heading, numeric field, check box)
        // ---------------------------------------------------------
        private static TableLayoutPanel NeueSpalte()
        {
            var spalte = new TableLayoutPanel
            {
                ColumnCount = 2,
                AutoSize = true,
                Anchor = AnchorStyles.Top | AnchorStyles.Left
            };
            spalte.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            spalte.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            return spalte;
        }

        private void Ueberschrift(string text)
        {
            var label = new Label
            {
                Text = text,
                AutoSize = true,
                Font = new Font(Font, FontStyle.Bold),
                Margin = new Padding(0, _tabelle.Controls.Count == 0 ? 0 : 10, 0, 4)
            };

            _tabelle.Controls.Add(label);
            _tabelle.SetColumnSpan(label, 2);
        }

        private NumericUpDown Zahl(string text, decimal min, decimal max, int stellen, string tipp)
        {
            var label = new Label { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 12, 3) };
            var zahl = new NumericUpDown
            {
                Minimum = min,
                Maximum = max,
                DecimalPlaces = stellen,
                Width = 100,
                TextAlign = HorizontalAlignment.Right
            };

            _tipps.SetToolTip(label, tipp);
            _tipps.SetToolTip(zahl, tipp);

            _tabelle.Controls.Add(label);
            _tabelle.Controls.Add(zahl);
            return zahl;
        }

        private CheckBox Schalter(string text, string tipp)
        {
            var box = new CheckBox { Text = text, AutoSize = true, Margin = new Padding(3, 6, 3, 3) };
            _tipps.SetToolTip(box, tipp);

            _tabelle.Controls.Add(box);
            _tabelle.SetColumnSpan(box, 2);
            return box;
        }

        private void VerbinderFelderSchalten()
        {
            foreach (var feld in new[] { _verbinderLaenge, _verbinderTaille, _verbinderEnde, _verbinderSpiel, _verbinderSteg })
                feld.Enabled = _verbinder.Checked;
        }

        private static void Setze(NumericUpDown feld, double wert) =>
            feld.Value = Math.Clamp((decimal)wert, feld.Minimum, feld.Maximum);

        // ---------------------------------------------------------
        // TRANSFER VALUES BETWEEN SETTINGS AND CONTROLS
        // ---------------------------------------------------------
        private void Schreiben(SegmenterSettings s)
        {
            Setze(_kachelBreite, s.KachelBreite);
            Setze(_kachelHoehe, s.KachelHoehe);
            Setze(_rand, s.Randabstand);
            Setze(_abstand, s.Teileabstand);
            Setze(_maxLaenge, s.MaxSegmentLaenge);

            Setze(_trassenBreite, s.TrassenBreite);
            _lueckenSchliessen.Checked = s.LueckenSchliessen;
            Setze(_maxLuecke, s.MaxLuecke);
            _maxLuecke.Enabled = s.LueckenSchliessen;
            _hoehen.Checked = s.HoehenBeruecksichtigen;
            Setze(_hoehenToleranz, s.HoehenToleranz);
            _hoehenToleranz.Enabled = s.HoehenBeruecksichtigen;

            _verbinder.Checked = s.VerbinderErzeugen;
            Setze(_verbinderLaenge, s.VerbinderLaenge);
            Setze(_verbinderTaille, s.VerbinderBreiteTaille);
            Setze(_verbinderEnde, s.VerbinderBreiteEnde);
            Setze(_verbinderSpiel, s.VerbinderSpiel);
            Setze(_verbinderSteg, s.VerbinderMindeststeg);
            VerbinderFelderSchalten();

            _nummern.Checked = s.NummernGravieren;
            Setze(_schrift, s.SchriftHoehe);
            _rahmen.Checked = s.KachelrahmenExportieren;

            Setze(_farbeTrasse, s.TrassenFarbe);
            Setze(_farbeGleis, s.GleisFarbe);
            Setze(_farbeHoehe, s.HoehenFarbe);
        }

        private SegmenterSettings Lesen() =>
            new SegmenterSettings
            {
                KachelBreite = (double)_kachelBreite.Value,
                KachelHoehe = (double)_kachelHoehe.Value,
                Randabstand = (double)_rand.Value,
                Teileabstand = (double)_abstand.Value,
                MaxSegmentLaenge = (double)_maxLaenge.Value,

                TrassenBreite = (double)_trassenBreite.Value,
                LueckenSchliessen = _lueckenSchliessen.Checked,
                MaxLuecke = (double)_maxLuecke.Value,
                HoehenBeruecksichtigen = _hoehen.Checked,
                HoehenToleranz = (double)_hoehenToleranz.Value,

                VerbinderErzeugen = _verbinder.Checked,
                VerbinderLaenge = (double)_verbinderLaenge.Value,
                VerbinderBreiteTaille = (double)_verbinderTaille.Value,
                VerbinderBreiteEnde = (double)_verbinderEnde.Value,
                VerbinderSpiel = (double)_verbinderSpiel.Value,
                VerbinderMindeststeg = (double)_verbinderSteg.Value,

                NummernGravieren = _nummern.Checked,
                SchriftHoehe = (double)_schrift.Value,
                KachelrahmenExportieren = _rahmen.Checked,

                TrassenFarbe = (int)_farbeTrasse.Value,
                GleisFarbe = (int)_farbeGleis.Value,
                HoehenFarbe = (int)_farbeHoehe.Value
            };
    }
}
