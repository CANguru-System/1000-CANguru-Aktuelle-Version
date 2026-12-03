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
using DxfSegmenter.Core.Moosgummi;
using DxfSegmenter.Core.Segmentierung;
using DxfSegmenter.Core.Trassen;

namespace DxfSegmenter
{
    /// <summary>
    /// Main window: menus, the two views and the status bar.
    /// </summary>
    /// <remarks>
    /// Workflow: open DXF → roadbeds are detected immediately → segment and
    /// arrange (F5, runs in the background) → check/adjust the tiles →
    /// export. User-facing texts are German.
    /// </remarks>
    public partial class MainForm : Form
    {
        private SegmenterSettings _settings = SegmenterSettings.Load();
        private MoosgummiSettings _mg = MoosgummiSettings.Load();

        private TrackModel? _model;
        private TrassenNetz? _netz;
        private List<Segment> _segmente = new();
        private List<Segment> _moosgummi = new();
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
            kachelViewMoosgummi.Settings = _mg.AlsSegmenterSettings(_settings);
            kachelViewMoosgummi.PlattenFarbe = Color.FromArgb(232, 234, 236);
            kachelViewMoosgummi.LeerText =
                "Noch keine Moosgummiteile. Erst die Trassen segmentieren (F5); der Moosgummi wird dabei mitberechnet " +
                "(Menü „Moosgummi“ → „Einstellungen Moosgummi“).";

            // Keep the selection in sync between both views.
            trackView1.SegmentGewaehlt += (_, seg) => kachelView1.Waehle(seg);
            kachelView1.SegmentGewaehlt += (_, seg) => trackView1.Waehle(seg);
            kachelView1.AnordnungGeaendert += (_, _) => AktualisiereStatus();
            kachelViewMoosgummi.AnordnungGeaendert += (_, _) => AktualisiereStatus();

            AktualisiereMenues();
        }

        // ---------------------------------------------------------
        // LOAD DXF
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
                _moosgummi = new List<Segment>();

                trackView1.SetModel(_model);
                kachelView1.SetSegmente(_segmente);
                kachelViewMoosgummi.SetSegmente(_moosgummi);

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
        // DETECT ROADBEDS (fast, runs right after loading)
        // ---------------------------------------------------------
        private void ErkenneTrassen()
        {
            if (_model == null)
                return;

            var sw = Stopwatch.StartNew();
            _netz = TrassenErkennung.Erkenne(_model, _settings);
            _segmente = new List<Segment>();
            _moosgummi = new List<Segment>();

            _hinweise.Clear();
            _hinweise.AddRange(_netz.Hinweise);

            trackView1.SetErgebnis(_netz, _segmente);
            trackView1.SetMoosgummi(_moosgummi);
            kachelView1.SetSegmente(_segmente);
            kachelViewMoosgummi.SetSegmente(_moosgummi);

            Debug.WriteLine($"Trassenerkennung: {sw.ElapsedMilliseconds} ms");

            statusLabel.Text = _netz.Flaechen.Count == 0
                ? "Keine Trassen erkannt. Farben unter Segmentierung → Einstellungen prüfen."
                : $"{_netz.Flaechen.Count} Trassenfläche(n) erkannt, Trassenbreite {_netz.Breite:F1} mm. " +
                  "Weiter mit F5: Segmentieren und anordnen.";

            AktualisiereHinweise();
        }

        // ---------------------------------------------------------
        // SEGMENT AND ARRANGE
        //
        // The heavy work runs on a background task with progress
        // reported to the status bar; the menus are disabled meanwhile.
        // ---------------------------------------------------------
        private async void segmentierenToolStripMenuItem_Click(object? sender, EventArgs e)
        {
            if (_netz == null || _beschaeftigt)
                return;

            var netz = _netz;
            var settings = _settings.Clone();
            var mg = _mg.Clone();
            var hinweise = new List<string>(netz.Hinweise);

            await Rechne(progress =>
            {
                var segmente = TrassenSegmentierer.Segmentiere(netz, settings, hinweise, progress);

                progress.Report("Setze Verbinder …");
                segmente = Verbinder.Erzeuge(segmente, netz, settings, hinweise);

                Nester.Anordnen(segmente, settings, progress);

                var moosgummi = BerechneMoosgummi(segmente, netz, settings, mg, hinweise, progress);
                return (segmente, moosgummi);
            }, hinweise, tabKacheln);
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
                return (segmente, null);
            }, hinweise, tabKacheln);
        }

        // Foam rubber pieces and the guide lines on the roadbed pieces; an
        // empty list (and no guide lines) if the foam rubber is switched off.
        private static List<Segment> BerechneMoosgummi(
            List<Segment> holz, TrassenNetz netz, SegmenterSettings settings, MoosgummiSettings mg,
            List<string> hinweise, IProgress<string> progress)
        {
            MoosgummiPlaner.SetzeHilfslinien(holz, netz, mg.StreifenBreite, mg.Erzeugen && mg.HilfslinienAufHolz);

            if (!mg.Erzeugen)
                return new List<Segment>();

            progress.Report("Zerlege Moosgummi …");
            return MoosgummiPlaner.Segmentiere(netz, mg, settings, hinweise, progress, default, holz);
        }

        // Recomputes only the foam rubber (F7, or after changing its settings).
        private async void moosgummiBerechnenToolStripMenuItem_Click(object? sender, EventArgs e) =>
            await RechneMoosgummi();

        private async Task RechneMoosgummi()
        {
            if (_netz == null || _segmente.Count == 0 || _beschaeftigt)
                return;

            var netz = _netz;
            var segmente = _segmente;
            var settings = _settings.Clone();
            var mg = _mg.Clone();
            var hinweise = _hinweise.Where(h => !h.StartsWith("Moosgummi:")).ToList();

            await Rechne(progress => (segmente, BerechneMoosgummi(segmente, netz, settings, mg, hinweise, progress)),
                hinweise, mg.Erzeugen ? tabMoosgummi : null);
        }

        // Runs the work in the background. The work returns the roadbed
        // pieces and, if recomputed, the foam rubber pieces (null = unchanged).
        private async Task Rechne(
            Func<IProgress<string>, (List<Segment> Holz, List<Segment>? Moosgummi)> arbeit,
            List<string> hinweise,
            TabPage? zeige)
        {
            _beschaeftigt = true;
            AktualisiereMenues();
            UseWaitCursor = true;

            var progress = new Progress<string>(text => statusLabel.Text = text);

            try
            {
                var sw = Stopwatch.StartNew();
                var (holz, moosgummi) = await Task.Run(() => arbeit(progress));
                _segmente = holz;
                if (moosgummi != null)
                    _moosgummi = moosgummi;

                _hinweise.Clear();
                _hinweise.AddRange(hinweise.Distinct());

                // Parts that are too large are reported (with numbers) by the
                // segmentation; here only parts that fit but found no place.
                var nichtPlatziert = _segmente.Concat(_moosgummi).Where(s => !s.IstPlatziert && !s.ZuGross).ToList();
                if (nichtPlatziert.Count > 0)
                {
                    _hinweise.Add(
                        $"{nichtPlatziert.Count} Teil(e) konnten nicht auf Kacheln verteilt werden: " +
                        string.Join(", ", nichtPlatziert.Select(s => (s.IstVerbinder ? "Verbinder " : "Segment ") + s.Bezeichnung)) +
                        ". Bitte in der Kachelansicht von Hand platzieren oder neu anordnen (F6 bzw. F7).");
                }

                trackView1.SetErgebnis(_netz, _segmente);
                trackView1.SetMoosgummi(_moosgummi);
                kachelView1.SetSegmente(_segmente);
                kachelViewMoosgummi.SetSegmente(_moosgummi);
                if (zeige != null)
                    tabControl1.SelectedTab = zeige;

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
        // SETTINGS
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
            kachelViewMoosgummi.Settings = _mg.AlsSegmenterSettings(_settings);

            // Re-run the detection; existing segments no longer match the
            // changed settings.
            if (_model != null)
                ErkenneTrassen();

            kachelView1.Aktualisieren();
            kachelViewMoosgummi.Aktualisieren();
            AktualisiereMenues();
        }

        // Foam rubber settings; the foam rubber is recomputed at once if
        // roadbed pieces exist (the roadbed itself stays as it is).
        private async void moosgummiEinstellungenToolStripMenuItem_Click(object? sender, EventArgs e)
        {
            using var dlg = new MoosgummiDialog(_mg, _netz?.Breite ?? 0.0);

            if (dlg.ShowDialog(this) != DialogResult.OK)
                return;

            _mg = dlg.Ergebnis;
            _mg.Save();
            kachelViewMoosgummi.Settings = _mg.AlsSegmenterSettings(_settings);
            kachelViewMoosgummi.Aktualisieren();

            await RechneMoosgummi();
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

        // Printable assembly plan (one A4 page) with segment and tile numbers.
        private void exportMontageplanPdfToolStripMenuItem_Click(object? sender, EventArgs e)
        {
            if (_model == null || _segmente.Count == 0)
                return;

            using var dlg = new SaveFileDialog
            {
                Filter = "PDF-Datei (*.pdf)|*.pdf",
                FileName = Path.GetFileNameWithoutExtension(_model.FileName) + "_Montageplan.pdf"
            };

            if (dlg.ShowDialog(this) != DialogResult.OK)
                return;

            try
            {
                PdfExport.ExportiereMontageplan(_model, _segmente, dlg.FileName);
                statusLabel.Text = $"Montageplan gespeichert: {Path.GetFileName(dlg.FileName)}";
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Export fehlgeschlagen:\n{ex.Message}",
                    "Montageplan exportieren", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        // Foam rubber sheets for the laser: "<name>_Moosgummi_Kachel01.dxf", …
        private void exportMoosgummiToolStripMenuItem_Click(object? sender, EventArgs e)
        {
            if (_moosgummi.Count == 0)
                return;

            if (kachelViewMoosgummi.KonfliktAnzahl > 0 &&
                MessageBox.Show(this,
                    $"{kachelViewMoosgummi.KonfliktAnzahl} Moosgummiteil(e) überlappen oder ragen aus dem Nutzbereich.\n" +
                    "Trotzdem exportieren?",
                    "Moosgummi exportieren", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
            {
                return;
            }

            using var dlg = new SaveFileDialog
            {
                Filter = "DXF-Datei (*.dxf)|*.dxf",
                Title = "Basisname für die Moosgummi-Kacheldateien",
                FileName = Path.GetFileNameWithoutExtension(_model?.FileName ?? "Trasse") + "_Moosgummi.dxf"
            };

            if (dlg.ShowDialog(this) != DialogResult.OK)
                return;

            try
            {
                var dateien = DxfExport.ExportiereKacheln(_moosgummi, _mg.AlsSegmenterSettings(_settings), dlg.FileName);

                MessageBox.Show(this,
                    $"{dateien.Count} Moosgummi-Kacheldatei(en) geschrieben:\n" +
                    string.Join("\n", dateien.Select(Path.GetFileName)) +
                    "\n\nLayer SCHNITT: Konturen, GRAVUR: Nummern (M1, M2, …)." +
                    "\n\nNur Moosgummi aus EVA oder PE lasern – PVC und Neopren setzen giftiges Chlorgas frei!",
                    "Moosgummi exportieren", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Export fehlgeschlagen:\n{ex.Message}",
                    "Moosgummi exportieren", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        // Assembly plan of the foam rubber over the roadbed pieces (one A4 page).
        private void exportMoosgummiPdfToolStripMenuItem_Click(object? sender, EventArgs e)
        {
            if (_model == null || _moosgummi.Count == 0)
                return;

            using var dlg = new SaveFileDialog
            {
                Filter = "PDF-Datei (*.pdf)|*.pdf",
                FileName = Path.GetFileNameWithoutExtension(_model.FileName) + "_Montageplan_Moosgummi.pdf"
            };

            if (dlg.ShowDialog(this) != DialogResult.OK)
                return;

            try
            {
                PdfExport.ExportiereMontageplan(_model, _moosgummi, dlg.FileName, _segmente);
                statusLabel.Text = $"Montageplan Moosgummi gespeichert: {Path.GetFileName(dlg.FileName)}";
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Export fehlgeschlagen:\n{ex.Message}",
                    "Montageplan Moosgummi exportieren", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        // ---------------------------------------------------------
        // VIEW OPTIONS, INFO AND MESSAGES
        // ---------------------------------------------------------
        private void ansichtOption_CheckedChanged(object? sender, EventArgs e)
        {
            trackView1.ShowTrassenflaeche = trassenflaecheToolStripMenuItem.Checked;
            trackView1.ShowSegmente = segmenteToolStripMenuItem.Checked;
            trackView1.ShowMittellinien = mittellinienToolStripMenuItem.Checked;
            trackView1.ShowHoehen = hoehenToolStripMenuItem.Checked;
            trackView1.ShowMoosgummi = moosgummiAnzeigenToolStripMenuItem.Checked;
            trackView1.Invalidate();
        }

        // Magnifier for both views (Ctrl+L).
        private void lupeToolStripMenuItem_CheckedChanged(object? sender, EventArgs e)
        {
            trackView1.LupeAktiv = lupeToolStripMenuItem.Checked;
            kachelView1.LupeAktiv = lupeToolStripMenuItem.Checked;
        }

        // Short user guide (F1); non-modal so it can stay open while working.
        private void bedienungToolStripMenuItem_Click(object? sender, EventArgs e) =>
            HilfeDialog.Zeige(this);

        private void infoToolStripMenuItem_Click(object? sender, EventArgs e)
        {
            using var dlg = new InfoDialog();
            dlg.ShowDialog(this);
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
        // STATUS BAR AND MENU STATE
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

            if (_moosgummi.Count > 0)
            {
                text += $"; {_moosgummi.Count} Moosgummiteile auf {kachelViewMoosgummi.KachelAnzahl} Kachel(n)";
                if (kachelViewMoosgummi.KonfliktAnzahl > 0)
                    text += $", {kachelViewMoosgummi.KonfliktAnzahl} Konflikt(e)";
            }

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
            exportMontageplanPdfToolStripMenuItem.Enabled = frei && _segmente.Count > 0;

            moosgummiEinstellungenToolStripMenuItem.Enabled = frei;
            moosgummiBerechnenToolStripMenuItem.Enabled = frei && _segmente.Count > 0;
            exportMoosgummiToolStripMenuItem.Enabled = frei && _moosgummi.Count > 0;
            exportMoosgummiPdfToolStripMenuItem.Enabled = frei && _moosgummi.Count > 0;
        }
    }
}
