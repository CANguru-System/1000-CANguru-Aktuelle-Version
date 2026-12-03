namespace DxfSegmenter
{
    partial class MainForm
    {
        private System.ComponentModel.IContainer components = null;

        private MenuStrip menuStrip1;
        private ToolStripMenuItem dateiToolStripMenuItem;
        private ToolStripMenuItem openFileToolStripMenuItem;
        private ToolStripSeparator dateiSeparator1;
        private ToolStripMenuItem exportKachelnToolStripMenuItem;
        private ToolStripMenuItem exportMontageplanToolStripMenuItem;
        private ToolStripMenuItem exportMontageplanPdfToolStripMenuItem;
        private ToolStripSeparator dateiSeparator2;
        private ToolStripMenuItem beendenToolStripMenuItem;

        private ToolStripMenuItem segmentierungToolStripMenuItem;
        private ToolStripMenuItem segmentierenToolStripMenuItem;
        private ToolStripMenuItem anordnenToolStripMenuItem;
        private ToolStripSeparator segmentierungSeparator1;
        private ToolStripMenuItem einstellungenToolStripMenuItem;

        private ToolStripMenuItem moosgummiToolStripMenuItem;
        private ToolStripMenuItem moosgummiEinstellungenToolStripMenuItem;
        private ToolStripMenuItem moosgummiBerechnenToolStripMenuItem;
        private ToolStripSeparator moosgummiSeparator1;
        private ToolStripMenuItem exportMoosgummiToolStripMenuItem;
        private ToolStripMenuItem exportMoosgummiPdfToolStripMenuItem;
        private ToolStripMenuItem moosgummiAnzeigenToolStripMenuItem;

        private ToolStripMenuItem ansichtToolStripMenuItem;
        private ToolStripMenuItem trassenflaecheToolStripMenuItem;
        private ToolStripMenuItem segmenteToolStripMenuItem;
        private ToolStripMenuItem mittellinienToolStripMenuItem;
        private ToolStripMenuItem hoehenToolStripMenuItem;
        private ToolStripSeparator ansichtSeparator1;
        private ToolStripMenuItem hinweiseToolStripMenuItem;
        private ToolStripMenuItem lupeToolStripMenuItem;

        private ToolStripMenuItem hilfeToolStripMenuItem;
        private ToolStripMenuItem bedienungToolStripMenuItem;
        private ToolStripSeparator hilfeSeparator1;
        private ToolStripMenuItem infoToolStripMenuItem;

        private TabControl tabControl1;
        private TabPage tabPlan;
        private TabPage tabKacheln;
        private TabPage tabMoosgummi;
        private TrackView trackView1;
        private KachelView kachelView1;
        private KachelView kachelViewMoosgummi;

        private StatusStrip statusStrip1;
        private ToolStripStatusLabel statusLabel;
        private ToolStripStatusLabel hinweisLabel;

        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null))
                components.Dispose();
            base.Dispose(disposing);
        }

        private void InitializeComponent()
        {
            menuStrip1 = new MenuStrip();
            dateiToolStripMenuItem = new ToolStripMenuItem();
            openFileToolStripMenuItem = new ToolStripMenuItem();
            dateiSeparator1 = new ToolStripSeparator();
            exportKachelnToolStripMenuItem = new ToolStripMenuItem();
            exportMontageplanToolStripMenuItem = new ToolStripMenuItem();
            exportMontageplanPdfToolStripMenuItem = new ToolStripMenuItem();
            dateiSeparator2 = new ToolStripSeparator();
            beendenToolStripMenuItem = new ToolStripMenuItem();
            segmentierungToolStripMenuItem = new ToolStripMenuItem();
            segmentierenToolStripMenuItem = new ToolStripMenuItem();
            anordnenToolStripMenuItem = new ToolStripMenuItem();
            segmentierungSeparator1 = new ToolStripSeparator();
            einstellungenToolStripMenuItem = new ToolStripMenuItem();
            moosgummiToolStripMenuItem = new ToolStripMenuItem();
            moosgummiEinstellungenToolStripMenuItem = new ToolStripMenuItem();
            moosgummiBerechnenToolStripMenuItem = new ToolStripMenuItem();
            moosgummiSeparator1 = new ToolStripSeparator();
            exportMoosgummiToolStripMenuItem = new ToolStripMenuItem();
            exportMoosgummiPdfToolStripMenuItem = new ToolStripMenuItem();
            moosgummiAnzeigenToolStripMenuItem = new ToolStripMenuItem();
            ansichtToolStripMenuItem = new ToolStripMenuItem();
            trassenflaecheToolStripMenuItem = new ToolStripMenuItem();
            segmenteToolStripMenuItem = new ToolStripMenuItem();
            mittellinienToolStripMenuItem = new ToolStripMenuItem();
            hoehenToolStripMenuItem = new ToolStripMenuItem();
            ansichtSeparator1 = new ToolStripSeparator();
            hinweiseToolStripMenuItem = new ToolStripMenuItem();
            lupeToolStripMenuItem = new ToolStripMenuItem();
            hilfeToolStripMenuItem = new ToolStripMenuItem();
            bedienungToolStripMenuItem = new ToolStripMenuItem();
            hilfeSeparator1 = new ToolStripSeparator();
            infoToolStripMenuItem = new ToolStripMenuItem();
            tabControl1 = new TabControl();
            tabPlan = new TabPage();
            trackView1 = new TrackView();
            tabKacheln = new TabPage();
            kachelView1 = new KachelView();
            tabMoosgummi = new TabPage();
            kachelViewMoosgummi = new KachelView();
            statusStrip1 = new StatusStrip();
            statusLabel = new ToolStripStatusLabel();
            hinweisLabel = new ToolStripStatusLabel();
            menuStrip1.SuspendLayout();
            tabControl1.SuspendLayout();
            tabPlan.SuspendLayout();
            tabKacheln.SuspendLayout();
            tabMoosgummi.SuspendLayout();
            statusStrip1.SuspendLayout();
            SuspendLayout();
            //
            // menuStrip1
            //
            menuStrip1.Items.AddRange(new ToolStripItem[] { dateiToolStripMenuItem, segmentierungToolStripMenuItem, moosgummiToolStripMenuItem, ansichtToolStripMenuItem, hilfeToolStripMenuItem });
            menuStrip1.Location = new Point(0, 0);
            menuStrip1.Name = "menuStrip1";
            menuStrip1.Size = new Size(1200, 24);
            menuStrip1.TabIndex = 0;
            //
            // dateiToolStripMenuItem
            //
            dateiToolStripMenuItem.DropDownItems.AddRange(new ToolStripItem[] { openFileToolStripMenuItem, dateiSeparator1, exportKachelnToolStripMenuItem, exportMontageplanToolStripMenuItem, exportMontageplanPdfToolStripMenuItem, dateiSeparator2, beendenToolStripMenuItem });
            dateiToolStripMenuItem.Name = "dateiToolStripMenuItem";
            dateiToolStripMenuItem.Text = "&Datei";
            //
            // openFileToolStripMenuItem
            //
            openFileToolStripMenuItem.Name = "openFileToolStripMenuItem";
            openFileToolStripMenuItem.ShortcutKeys = Keys.Control | Keys.O;
            openFileToolStripMenuItem.Text = "DXF &öffnen …";
            openFileToolStripMenuItem.Click += openFileToolStripMenuItem_Click;
            //
            // exportKachelnToolStripMenuItem
            //
            exportKachelnToolStripMenuItem.Name = "exportKachelnToolStripMenuItem";
            exportKachelnToolStripMenuItem.ShortcutKeys = Keys.Control | Keys.E;
            exportKachelnToolStripMenuItem.Text = "&Kacheln als DXF exportieren …";
            exportKachelnToolStripMenuItem.Click += exportKachelnToolStripMenuItem_Click;
            //
            // exportMontageplanToolStripMenuItem
            //
            exportMontageplanToolStripMenuItem.Name = "exportMontageplanToolStripMenuItem";
            exportMontageplanToolStripMenuItem.Text = "&Montageplan als DXF exportieren …";
            exportMontageplanToolStripMenuItem.Click += exportMontageplanToolStripMenuItem_Click;
            //
            // exportMontageplanPdfToolStripMenuItem
            //
            exportMontageplanPdfToolStripMenuItem.Name = "exportMontageplanPdfToolStripMenuItem";
            exportMontageplanPdfToolStripMenuItem.ShortcutKeys = Keys.Control | Keys.P;
            exportMontageplanPdfToolStripMenuItem.Text = "Montageplan als &PDF exportieren …";
            exportMontageplanPdfToolStripMenuItem.Click += exportMontageplanPdfToolStripMenuItem_Click;
            //
            // beendenToolStripMenuItem
            //
            beendenToolStripMenuItem.Name = "beendenToolStripMenuItem";
            beendenToolStripMenuItem.Text = "&Beenden";
            beendenToolStripMenuItem.Click += (_, _) => Close();
            //
            // segmentierungToolStripMenuItem
            //
            segmentierungToolStripMenuItem.DropDownItems.AddRange(new ToolStripItem[] { segmentierenToolStripMenuItem, anordnenToolStripMenuItem, segmentierungSeparator1, einstellungenToolStripMenuItem });
            segmentierungToolStripMenuItem.Name = "segmentierungToolStripMenuItem";
            segmentierungToolStripMenuItem.Text = "&Segmentierung";
            //
            // segmentierenToolStripMenuItem
            //
            segmentierenToolStripMenuItem.Name = "segmentierenToolStripMenuItem";
            segmentierenToolStripMenuItem.ShortcutKeys = Keys.F5;
            segmentierenToolStripMenuItem.Text = "Segmentieren und &anordnen";
            segmentierenToolStripMenuItem.Click += segmentierenToolStripMenuItem_Click;
            //
            // anordnenToolStripMenuItem
            //
            anordnenToolStripMenuItem.Name = "anordnenToolStripMenuItem";
            anordnenToolStripMenuItem.ShortcutKeys = Keys.F6;
            anordnenToolStripMenuItem.Text = "Nur neu a&nordnen";
            anordnenToolStripMenuItem.Click += anordnenToolStripMenuItem_Click;
            //
            // einstellungenToolStripMenuItem
            //
            einstellungenToolStripMenuItem.Name = "einstellungenToolStripMenuItem";
            einstellungenToolStripMenuItem.Text = "&Einstellungen …";
            einstellungenToolStripMenuItem.Click += einstellungenToolStripMenuItem_Click;
            //
            // moosgummiToolStripMenuItem
            //
            moosgummiToolStripMenuItem.DropDownItems.AddRange(new ToolStripItem[] { moosgummiBerechnenToolStripMenuItem, moosgummiEinstellungenToolStripMenuItem, moosgummiSeparator1, exportMoosgummiToolStripMenuItem, exportMoosgummiPdfToolStripMenuItem });
            moosgummiToolStripMenuItem.Name = "moosgummiToolStripMenuItem";
            moosgummiToolStripMenuItem.Text = "&Moosgummi";
            //
            // moosgummiBerechnenToolStripMenuItem
            //
            moosgummiBerechnenToolStripMenuItem.Name = "moosgummiBerechnenToolStripMenuItem";
            moosgummiBerechnenToolStripMenuItem.ShortcutKeys = Keys.F7;
            moosgummiBerechnenToolStripMenuItem.Text = "Moosgummi neu &berechnen";
            moosgummiBerechnenToolStripMenuItem.Click += moosgummiBerechnenToolStripMenuItem_Click;
            //
            // moosgummiEinstellungenToolStripMenuItem
            //
            moosgummiEinstellungenToolStripMenuItem.Name = "moosgummiEinstellungenToolStripMenuItem";
            moosgummiEinstellungenToolStripMenuItem.Text = "&Einstellungen Moosgummi …";
            moosgummiEinstellungenToolStripMenuItem.Click += moosgummiEinstellungenToolStripMenuItem_Click;
            //
            // exportMoosgummiToolStripMenuItem
            //
            exportMoosgummiToolStripMenuItem.Name = "exportMoosgummiToolStripMenuItem";
            exportMoosgummiToolStripMenuItem.ShortcutKeys = Keys.Control | Keys.Shift | Keys.E;
            exportMoosgummiToolStripMenuItem.Text = "Moosgummi-&Kacheln als DXF exportieren …";
            exportMoosgummiToolStripMenuItem.Click += exportMoosgummiToolStripMenuItem_Click;
            //
            // exportMoosgummiPdfToolStripMenuItem
            //
            exportMoosgummiPdfToolStripMenuItem.Name = "exportMoosgummiPdfToolStripMenuItem";
            exportMoosgummiPdfToolStripMenuItem.ShortcutKeys = Keys.Control | Keys.Shift | Keys.P;
            exportMoosgummiPdfToolStripMenuItem.Text = "Montageplan Moosgummi als &PDF exportieren …";
            exportMoosgummiPdfToolStripMenuItem.Click += exportMoosgummiPdfToolStripMenuItem_Click;
            //
            // moosgummiAnzeigenToolStripMenuItem
            //
            moosgummiAnzeigenToolStripMenuItem.Name = "moosgummiAnzeigenToolStripMenuItem";
            moosgummiAnzeigenToolStripMenuItem.Checked = true;
            moosgummiAnzeigenToolStripMenuItem.CheckOnClick = true;
            moosgummiAnzeigenToolStripMenuItem.Text = "M&oosgummi im Gleisplan";
            moosgummiAnzeigenToolStripMenuItem.CheckedChanged += ansichtOption_CheckedChanged;
            //
            // ansichtToolStripMenuItem
            //
            ansichtToolStripMenuItem.DropDownItems.AddRange(new ToolStripItem[] { trassenflaecheToolStripMenuItem, segmenteToolStripMenuItem, mittellinienToolStripMenuItem, hoehenToolStripMenuItem, moosgummiAnzeigenToolStripMenuItem, ansichtSeparator1, lupeToolStripMenuItem, hinweiseToolStripMenuItem });
            ansichtToolStripMenuItem.Name = "ansichtToolStripMenuItem";
            ansichtToolStripMenuItem.Text = "A&nsicht";
            //
            // trassenflaecheToolStripMenuItem
            //
            trassenflaecheToolStripMenuItem.Name = "trassenflaecheToolStripMenuItem";
            trassenflaecheToolStripMenuItem.Checked = true;
            trassenflaecheToolStripMenuItem.CheckOnClick = true;
            trassenflaecheToolStripMenuItem.Text = "&Trassenfläche";
            trassenflaecheToolStripMenuItem.CheckedChanged += ansichtOption_CheckedChanged;
            //
            // segmenteToolStripMenuItem
            //
            segmenteToolStripMenuItem.Name = "segmenteToolStripMenuItem";
            segmenteToolStripMenuItem.Checked = true;
            segmenteToolStripMenuItem.CheckOnClick = true;
            segmenteToolStripMenuItem.Text = "&Segmente";
            segmenteToolStripMenuItem.CheckedChanged += ansichtOption_CheckedChanged;
            //
            // mittellinienToolStripMenuItem
            //
            mittellinienToolStripMenuItem.Name = "mittellinienToolStripMenuItem";
            mittellinienToolStripMenuItem.CheckOnClick = true;
            mittellinienToolStripMenuItem.Text = "&Mittellinien";
            mittellinienToolStripMenuItem.CheckedChanged += ansichtOption_CheckedChanged;
            //
            // hoehenToolStripMenuItem
            //
            hoehenToolStripMenuItem.Name = "hoehenToolStripMenuItem";
            hoehenToolStripMenuItem.Checked = true;
            hoehenToolStripMenuItem.CheckOnClick = true;
            hoehenToolStripMenuItem.Text = "&Höhenmarken";
            hoehenToolStripMenuItem.CheckedChanged += ansichtOption_CheckedChanged;
            //
            // hinweiseToolStripMenuItem
            //
            hinweiseToolStripMenuItem.Name = "hinweiseToolStripMenuItem";
            hinweiseToolStripMenuItem.Text = "H&inweise anzeigen …";
            hinweiseToolStripMenuItem.Click += hinweiseToolStripMenuItem_Click;
            //
            // lupeToolStripMenuItem
            //
            lupeToolStripMenuItem.Name = "lupeToolStripMenuItem";
            lupeToolStripMenuItem.CheckOnClick = true;
            lupeToolStripMenuItem.ShortcutKeys = Keys.Control | Keys.L;
            lupeToolStripMenuItem.Text = "&Lupe";
            lupeToolStripMenuItem.CheckedChanged += lupeToolStripMenuItem_CheckedChanged;
            //
            // hilfeToolStripMenuItem
            //
            hilfeToolStripMenuItem.DropDownItems.AddRange(new ToolStripItem[] { bedienungToolStripMenuItem, hilfeSeparator1, infoToolStripMenuItem });
            hilfeToolStripMenuItem.Name = "hilfeToolStripMenuItem";
            hilfeToolStripMenuItem.Text = "&Hilfe";
            //
            // bedienungToolStripMenuItem
            //
            bedienungToolStripMenuItem.Name = "bedienungToolStripMenuItem";
            bedienungToolStripMenuItem.ShortcutKeys = Keys.F1;
            bedienungToolStripMenuItem.Text = "&Bedienung …";
            bedienungToolStripMenuItem.Click += bedienungToolStripMenuItem_Click;
            //
            // infoToolStripMenuItem
            //
            infoToolStripMenuItem.Name = "infoToolStripMenuItem";
            infoToolStripMenuItem.Text = "&Info …";
            infoToolStripMenuItem.Click += infoToolStripMenuItem_Click;
            //
            // tabControl1
            //
            tabControl1.Controls.Add(tabPlan);
            tabControl1.Controls.Add(tabKacheln);
            tabControl1.Controls.Add(tabMoosgummi);
            tabControl1.Dock = DockStyle.Fill;
            tabControl1.Location = new Point(0, 24);
            tabControl1.Name = "tabControl1";
            tabControl1.SelectedIndex = 0;
            tabControl1.Size = new Size(1200, 754);
            tabControl1.TabIndex = 1;
            //
            // tabPlan
            //
            tabPlan.Controls.Add(trackView1);
            tabPlan.Name = "tabPlan";
            tabPlan.Text = "Gleisplan";
            tabPlan.UseVisualStyleBackColor = true;
            //
            // trackView1
            //
            trackView1.Dock = DockStyle.Fill;
            trackView1.Name = "trackView1";
            trackView1.TabIndex = 0;
            //
            // tabKacheln
            //
            tabKacheln.Controls.Add(kachelView1);
            tabKacheln.Name = "tabKacheln";
            tabKacheln.Text = "Kacheln";
            tabKacheln.UseVisualStyleBackColor = true;
            //
            // kachelView1
            //
            kachelView1.Dock = DockStyle.Fill;
            kachelView1.Name = "kachelView1";
            kachelView1.TabIndex = 0;
            //
            // tabMoosgummi
            //
            tabMoosgummi.Controls.Add(kachelViewMoosgummi);
            tabMoosgummi.Name = "tabMoosgummi";
            tabMoosgummi.Text = "Moosgummi";
            tabMoosgummi.UseVisualStyleBackColor = true;
            //
            // kachelViewMoosgummi
            //
            kachelViewMoosgummi.Dock = DockStyle.Fill;
            kachelViewMoosgummi.Name = "kachelViewMoosgummi";
            kachelViewMoosgummi.TabIndex = 0;
            //
            // statusStrip1
            //
            statusStrip1.Items.AddRange(new ToolStripItem[] { statusLabel, hinweisLabel });
            statusStrip1.Location = new Point(0, 778);
            statusStrip1.Name = "statusStrip1";
            statusStrip1.Size = new Size(1200, 22);
            statusStrip1.TabIndex = 2;
            //
            // statusLabel
            //
            statusLabel.Name = "statusLabel";
            statusLabel.Spring = true;
            statusLabel.TextAlign = ContentAlignment.MiddleLeft;
            statusLabel.Text = "Bereit. Datei → DXF öffnen (Strg+O).   Hilfe zur Bedienung: F1";
            //
            // hinweisLabel
            //
            hinweisLabel.Name = "hinweisLabel";
            hinweisLabel.IsLink = true;
            hinweisLabel.Click += hinweiseToolStripMenuItem_Click;
            //
            // MainForm
            //
            ClientSize = new Size(1200, 800);
            Controls.Add(tabControl1);
            Controls.Add(statusStrip1);
            Controls.Add(menuStrip1);
            MainMenuStrip = menuStrip1;
            Name = "MainForm";
            StartPosition = FormStartPosition.CenterScreen;
            Text = "DXF Segmenter";
            menuStrip1.ResumeLayout(false);
            menuStrip1.PerformLayout();
            tabControl1.ResumeLayout(false);
            tabPlan.ResumeLayout(false);
            tabKacheln.ResumeLayout(false);
            tabMoosgummi.ResumeLayout(false);
            statusStrip1.ResumeLayout(false);
            statusStrip1.PerformLayout();
            ResumeLayout(false);
            PerformLayout();
        }
    }
}
