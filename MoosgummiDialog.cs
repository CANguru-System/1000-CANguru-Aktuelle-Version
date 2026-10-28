using System;
using System.Drawing;
using System.Windows.Forms;
using DxfSegmenter.Core.Moosgummi;

namespace DxfSegmenter
{
    /// <summary>
    /// Dialog for editing <see cref="MoosgummiSettings"/> (foam rubber layer).
    /// On OK the edited copy is available in <see cref="Ergebnis"/>.
    /// </summary>
    public class MoosgummiDialog : Form
    {
        private readonly TableLayoutPanel _tabelle;
        private readonly ToolTip _tipps = new();

        private readonly CheckBox _erzeugen;
        private readonly NumericUpDown _breite;
        private readonly CheckBox _hilfslinien;

        private readonly NumericUpDown _plattenBreite;
        private readonly NumericUpDown _plattenHoehe;
        private readonly NumericUpDown _rand;
        private readonly NumericUpDown _abstand;
        private readonly NumericUpDown _maxLaenge;

        private readonly CheckBox _nummern;
        private readonly NumericUpDown _schrift;

        public MoosgummiSettings Ergebnis { get; private set; }

        public MoosgummiDialog(MoosgummiSettings settings, double trassenBreite)
        {
            Ergebnis = settings.Clone();

            Text = "Einstellungen Moosgummi";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(12);

            _tabelle = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Fill };
            _tabelle.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _tabelle.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            Ueberschrift("Moosgummistreifen");
            _erzeugen = Schalter("Moosgummi mit F5 berechnen",
                "Beim Segmentieren der Trassen auch die Moosgummiteile zerlegen und anordnen.");
            _breite = Zahl("Streifenbreite (mm):", 10, 300, 1,
                "Breite des Moosgummistreifens, mittig unter dem Gleis." +
                (trassenBreite > 0 ? $" Die Trasse ist {trassenBreite:F0} mm breit." : ""));
            _hilfslinien = Schalter("Hilfslinien auf die Holztrassen gravieren",
                "Die beiden Streifenränder als feine Linien auf dem Layer HILFSLINIEN – dazwischen wird der Moosgummi geklebt.");

            Ueberschrift("Bauraum (Kachel) für Moosgummi");
            _plattenBreite = Zahl("Kachelbreite (mm):", 50, 3000, 1, "Nutzbare Breite des Lasers bzw. der Moosgummiplatte.");
            _plattenHoehe = Zahl("Kachelhöhe (mm):", 50, 3000, 1, "Nutzbare Tiefe des Lasers bzw. der Moosgummiplatte.");
            _rand = Zahl("Randabstand (mm):", 0, 100, 1, "Freier Rand an den Kachelkanten.");
            _abstand = Zahl("Teileabstand (mm):", 0, 50, 1, "Mindestabstand zwischen zwei Teilen.");
            _maxLaenge = Zahl("Max. Teillänge (mm):", 0, 3000, 1, "0 = nur durch die Kachel begrenzt.");

            Ueberschrift("Export");
            _nummern = Schalter("Teilenummern gravieren (M1, M2, …)",
                "Nummern als feine Linien auf dem Layer GRAVUR; in der Lasersoftware abschaltbar.");
            _schrift = Zahl("Schrifthöhe (mm):", 2, 50, 1, "Größte Höhe der Nummern.");

            var hinweis = new Label
            {
                Text = "Nur Moosgummi aus EVA oder PE lasern – PVC und Neopren setzen\nbeim Lasern giftiges Chlorgas frei!",
                AutoSize = true,
                ForeColor = Color.DarkRed,
                Margin = new Padding(3, 12, 3, 3)
            };
            _tabelle.Controls.Add(hinweis);
            _tabelle.SetColumnSpan(hinweis, 2);

            _erzeugen.CheckedChanged += (_, _) => FelderSchalten();
            _nummern.CheckedChanged += (_, _) => _schrift.Enabled = _nummern.Checked;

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
                        : trassenBreite > 0 && neu.StreifenBreite > trassenBreite
                            ? $"Der Moosgummistreifen darf nicht breiter sein als die Trasse ({trassenBreite:F0} mm)."
                            : null;

                if (fehler != null)
                {
                    MessageBox.Show(this, fehler, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    DialogResult = DialogResult.None;
                    return;
                }
                Ergebnis = neu;
            };
            standard.Click += (_, _) => Schreiben(new MoosgummiSettings());

            knoepfe.Controls.Add(abbrechen);
            knoepfe.Controls.Add(ok);
            knoepfe.Controls.Add(standard);
            _tabelle.Controls.Add(knoepfe);
            _tabelle.SetColumnSpan(knoepfe, 2);

            Controls.Add(_tabelle);
            AcceptButton = ok;
            CancelButton = abbrechen;

            Schreiben(settings);
        }

        // ---------------------------------------------------------
        // LAYOUT HELPERS (same style as EinstellungenDialog)
        // ---------------------------------------------------------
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

        private void FelderSchalten()
        {
            foreach (Control c in new Control[] { _breite, _hilfslinien, _plattenBreite, _plattenHoehe, _rand, _abstand, _maxLaenge, _nummern })
                c.Enabled = _erzeugen.Checked;
            _schrift.Enabled = _erzeugen.Checked && _nummern.Checked;
        }

        private static void Setze(NumericUpDown feld, double wert) =>
            feld.Value = Math.Clamp((decimal)wert, feld.Minimum, feld.Maximum);

        // ---------------------------------------------------------
        // TRANSFER VALUES BETWEEN SETTINGS AND CONTROLS
        // ---------------------------------------------------------
        private void Schreiben(MoosgummiSettings s)
        {
            _erzeugen.Checked = s.Erzeugen;
            Setze(_breite, s.StreifenBreite);
            _hilfslinien.Checked = s.HilfslinienAufHolz;

            Setze(_plattenBreite, s.PlattenBreite);
            Setze(_plattenHoehe, s.PlattenHoehe);
            Setze(_rand, s.Randabstand);
            Setze(_abstand, s.Teileabstand);
            Setze(_maxLaenge, s.MaxSegmentLaenge);

            _nummern.Checked = s.NummernGravieren;
            Setze(_schrift, s.SchriftHoehe);

            FelderSchalten();
        }

        private MoosgummiSettings Lesen() =>
            new MoosgummiSettings
            {
                Erzeugen = _erzeugen.Checked,
                StreifenBreite = (double)_breite.Value,
                HilfslinienAufHolz = _hilfslinien.Checked,

                PlattenBreite = (double)_plattenBreite.Value,
                PlattenHoehe = (double)_plattenHoehe.Value,
                Randabstand = (double)_rand.Value,
                Teileabstand = (double)_abstand.Value,
                MaxSegmentLaenge = (double)_maxLaenge.Value,

                NummernGravieren = _nummern.Checked,
                SchriftHoehe = (double)_schrift.Value
            };
    }
}
