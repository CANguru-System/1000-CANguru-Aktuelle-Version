using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using DxfSegmenter.Core;
using DxfSegmenter.Core.Anordnung;
using DxfSegmenter.Core.Export;
using DxfSegmenter.Core.Geometry;
using DxfSegmenter.Core.Segmentierung;
using DxfSegmenter.Core.Trassen;

namespace DxfSegmenter
{
    // ---------------------------------------------------------
    // HAUPTFENSTER
    //
    // Ablauf: DXF öffnen → Trassen werden erkannt → Segmentieren
    // und anordnen (F5) → Kacheln prüfen/anpassen → exportieren.
    // ---------------------------------------------------------
    public partial class MainForm : Form
    {
        private SegmenterSettings _settings = SegmenterSettings.Load();

        private TrackModel? _model;
        private TrassenNetz? _netz;
        private List<Segment> _segmente = new();
        private readonly List<string> _hinweise = new();

        private bool _beschaeftigt;

        public MainForm()
        {
            InitializeComponent();

            using (var icon = typeof(MainForm).Assembly.GetManifestResourceStream("DxfSegmenter.ico"))
            {
                if (icon != null)
                    Icon = new Icon(icon);
            }

            trackView1.Settings = _settings;
            kachelView1.Settings = _settings;

            // Auswahl zwischen beiden Ansichten abgleichen.
            trackView1.SegmentGewaehlt += (_, seg) => kachelView1.Waehle(seg);
            kachelView1.SegmentGewaehlt += (_, seg) => trackView1.Waehle(seg);
            kachelView1.AnordnungGeaendert += (_, _) => AktualisiereStatus();

            AktualisiereMenues();
        }

        // ---------------------------------------------------------
        // DXF LADEN
        // ---------------------------------------------------------
        private void openFileToolStripMenuItem_Click(object? sender, EventArgs e)
        {
            using var dlg = new OpenFileDialog
            {
                Filter = "DXF-Dateien (*.dxf)|*.dxf|Alle Dateien (*.*)|*.*"
            };

            if (dlg.ShowDialog(this) != DialogResult.OK)
                return;

            try
            {
                UseWaitCursor = true;

                _model = DxfConverter.Load(dlg.FileName);
                _segmente = new List<Segment>();

                trackView1.SetModel(_model);
                kachelView1.SetSegmente(_segmente);
                geradeGleiseToolStripMenuItem.Checked = false;

                Text = $"DXF Segmenter – {Path.GetFileName(dlg.FileName)}";
                ErkenneTrassen();
                tabControl1.SelectedTab = tabPlan;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Die Datei konnte nicht gelesen werden:\n{ex.Message}",
                    "DXF öffnen", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                UseWaitCursor = false;
                AktualisiereMenues();
            }
        }

        // ---------------------------------------------------------
        // TRASSEN ERKENNEN (schnell, direkt nach dem Laden)
        // ---------------------------------------------------------
        private void ErkenneTrassen()
        {
            if (_model == null)
                return;

            var sw = Stopwatch.StartNew();
            _netz = TrassenErkennung.Erkenne(_model, _settings);
            _segmente = new List<Segment>();

            _hinweise.Clear();
            _hinweise.AddRange(_netz.Hinweise);

            trackView1.SetErgebnis(_netz, _segmente);
            kachelView1.SetSegmente(_segmente);

            Debug.WriteLine($"Trassenerkennung: {sw.ElapsedMilliseconds} ms");

            statusLabel.Text = _netz.Flaechen.Count == 0
                ? "Keine Trassen erkannt. Farben unter Segmentierung → Einstellungen prüfen."
                : $"{_netz.Flaechen.Count} Trassenfläche(n) erkannt, Trassenbreite {_netz.Breite:F1} mm. " +
                  "Weiter mit F5: Segmentieren und anordnen.";

            AktualisiereHinweise();
        }

        // ---------------------------------------------------------
        // SEGMENTIEREN UND ANORDNEN
        // ---------------------------------------------------------
        private async void segmentierenToolStripMenuItem_Click(object? sender, EventArgs e)
        {
            if (_netz == null || _beschaeftigt)
                return;

            var netz = _netz;
            var settings = _settings.Clone();
            var hinweise = new List<string>(netz.Hinweise);

            await Rechne(progress =>
            {
                var segmente = TrassenSegmentierer.Segmentiere(netz, settings, hinweise, progress);

                progress.Report("Setze Verbinder …");
                segmente = Verbinder.Erzeuge(segmente, netz, settings, hinweise);

                Nester.Anordnen(segmente, settings, progress);
                return segmente;
            }, hinweise);
        }

        private async void anordnenToolStripMenuItem_Click(object? sender, EventArgs e)
        {
            if (_segmente.Count == 0 || _beschaeftigt)
                return;

            var segmente = _segmente;
            var settings = _settings.Clone();
            var hinweise = new List<string>(_hinweise);

            await Rechne(progress =>
            {
                Nester.Anordnen(segmente, settings, progress);
                return segmente;
            }, hinweise);
        }

        private async Task Rechne(Func<IProgress<string>, List<Segment>> arbeit, List<string> hinweise)
        {
            _beschaeftigt = true;
            AktualisiereMenues();
            UseWaitCursor = true;

            var progress = new Progress<string>(text => statusLabel.Text = text);

            try
            {
                var sw = Stopwatch.StartNew();
                _segmente = await Task.Run(() => arbeit(progress));

                _hinweise.Clear();
                _hinweise.AddRange(hinweise.Distinct());

                int zuGross = _segmente.Count(s => s.ZuGross);
                if (zuGross > 0)
                    _hinweise.Add($"{zuGross} Segment(e) passen auf keine Kachel und wurden nicht platziert.");

                trackView1.SetErgebnis(_netz, _segmente);
                kachelView1.SetSegmente(_segmente);
                tabControl1.SelectedTab = tabKacheln;

                AktualisiereStatus();
                statusLabel.Text += $"  ({sw.ElapsedMilliseconds / 1000.0:F1} s)";
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Fehler bei der Berechnung:\n{ex.Message}",
                    "Segmentierung", MessageBoxButtons.OK, MessageBoxIcon.Error);
                statusLabel.Text = "Berechnung fehlgeschlagen.";
            }
            finally
            {
                _beschaeftigt = false;
                UseWaitCursor = false;
                AktualisiereMenues();
                AktualisiereHinweise();
            }
        }

        // ---------------------------------------------------------
        // EINSTELLUNGEN
        // ---------------------------------------------------------
        private void einstellungenToolStripMenuItem_Click(object? sender, EventArgs e)
        {
            using var dlg = new EinstellungenDialog(_settings);

            if (dlg.ShowDialog(this) != DialogResult.OK)
                return;

            _settings = dlg.Ergebnis;
            _settings.Save();

            trackView1.Settings = _settings;
            kachelView1.Settings = _settings;

            // Erkennung neu ausführen; vorhandene Segmente passen
            // nicht mehr zu geänderten Einstellungen.
            if (_model != null)
                ErkenneTrassen();

            kachelView1.Aktualisieren();
            AktualisiereMenues();
        }

        // ---------------------------------------------------------
        // EXPORT
        // ---------------------------------------------------------
        private void exportKachelnToolStripMenuItem_Click(object? sender, EventArgs e)
        {
            if (_segmente.Count == 0)
                return;

            if (kachelView1.KonfliktAnzahl > 0 &&
                MessageBox.Show(this,
                    $"{kachelView1.KonfliktAnzahl} Segment(e) überlappen oder ragen aus dem Nutzbereich.\n" +
                    "Trotzdem exportieren?",
                    "Kacheln exportieren", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
            {
                return;
            }

            using var dlg = new SaveFileDialog
            {
                Filter = "DXF-Datei (*.dxf)|*.dxf",
                Title = "Basisname für die Kacheldateien",
                FileName = Path.GetFileNameWithoutExtension(_model?.FileName ?? "Trasse") + ".dxf"
            };

            if (dlg.ShowDialog(this) != DialogResult.OK)
                return;

            try
            {
                var dateien = DxfExport.ExportiereKacheln(_segmente, _settings, dlg.FileName);

                string nichtPlatziert = _segmente.Any(s => !s.IstPlatziert)
                    ? $"\n\nAchtung: {_segmente.Count(s => !s.IstPlatziert)} Segment(e) sind nicht platziert."
                    : string.Empty;

                MessageBox.Show(this,
                    $"{dateien.Count} Kacheldatei(en) geschrieben:\n" +
                    string.Join("\n", dateien.Select(Path.GetFileName)) + nichtPlatziert +
                    "\n\nLayer SCHNITT: Konturen, GRAVUR: Nummern.",
                    "Kacheln exportieren", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Export fehlgeschlagen:\n{ex.Message}",
                    "Kacheln exportieren", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void exportMontageplanToolStripMenuItem_Click(object? sender, EventArgs e)
        {
            if (_model == null || _segmente.Count == 0)
                return;

            using var dlg = new SaveFileDialog
            {
                Filter = "DXF-Datei (*.dxf)|*.dxf",
                FileName = Path.GetFileNameWithoutExtension(_model.FileName) + "_Montageplan.dxf"
            };

            if (dlg.ShowDialog(this) != DialogResult.OK)
                return;

            try
            {
                DxfExport.ExportiereMontageplan(_model, _segmente, _settings, dlg.FileName);
                statusLabel.Text = $"Montageplan gespeichert: {Path.GetFileName(dlg.FileName)}";
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Export fehlgeschlagen:\n{ex.Message}",
                    "Montageplan exportieren", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        // ---------------------------------------------------------
        // ANSICHT
        // ---------------------------------------------------------
        private void ansichtOption_CheckedChanged(object? sender, EventArgs e)
        {
            trackView1.ShowTrassenflaeche = trassenflaecheToolStripMenuItem.Checked;
            trackView1.ShowSegmente = segmenteToolStripMenuItem.Checked;
            trackView1.ShowMittellinien = mittellinienToolStripMenuItem.Checked;
            trackView1.ShowHoehen = hoehenToolStripMenuItem.Checked;
            trackView1.Invalidate();
        }

        private void geradeGleiseToolStripMenuItem_CheckedChanged(object? sender, EventArgs e)
        {
            if (_model == null || !geradeGleiseToolStripMenuItem.Checked)
            {
                trackView1.ShowStraightTracks(null);
                return;
            }

            var gleisLinien = _model.Lines.Where(l => _model.ColorOf(l) == _settings.GleisFarbe);
            var tracks = new TrackRecognizer().RecognizeStraightTracks(gleisLinien);

            trackView1.ShowStraightTracks(tracks);
            statusLabel.Text = $"Gerade Gleisstücke erkannt: {tracks.Count}";
        }

        private void hinweiseToolStripMenuItem_Click(object? sender, EventArgs e)
        {
            string text = _hinweise.Count == 0
                ? "Keine Hinweise."
                : string.Join("\n\n", _hinweise.Select(h => "• " + h));

            MessageBox.Show(this, text, "Hinweise", MessageBoxButtons.OK,
                _hinweise.Count == 0 ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
        }

        // ---------------------------------------------------------
        // STATUS UND MENÜS
        // ---------------------------------------------------------
        private void AktualisiereStatus()
        {
            int kacheln = kachelView1.KachelAnzahl;
            int verbinder = _segmente.Count(s => s.IstVerbinder);
            string text = $"{_segmente.Count - verbinder} Segmente";

            if (verbinder > 0)
                text += $" und {verbinder} Verbinder";

            text += $" auf {kacheln} Kachel(n)";

            if (kachelView1.KonfliktAnzahl > 0)
                text += $", {kachelView1.KonfliktAnzahl} Konflikt(e)";

            statusLabel.Text = text + ".";
        }

        private void AktualisiereHinweise()
        {
            hinweisLabel.Text = _hinweise.Count == 0 ? string.Empty : $"⚠ {_hinweise.Count} Hinweis(e)";
        }

        private void AktualisiereMenues()
        {
            bool frei = !_beschaeftigt;

            openFileToolStripMenuItem.Enabled = frei;
            einstellungenToolStripMenuItem.Enabled = frei;
            segmentierenToolStripMenuItem.Enabled = frei && _netz != null && _netz.Flaechen.Count > 0;
            anordnenToolStripMenuItem.Enabled = frei && _segmente.Count > 0;
            exportKachelnToolStripMenuItem.Enabled = frei && _segmente.Count > 0;
            exportMontageplanToolStripMenuItem.Enabled = frei && _segmente.Count > 0;
            geradeGleiseToolStripMenuItem.Enabled = _model != null;
        }
    }
}
