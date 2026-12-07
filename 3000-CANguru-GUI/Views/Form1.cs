using CANguru;
using CANguru.Controllers;
using CANguru.Controls;
using CANguru.GUI.Forms;
using CANguru.Models;
using CANguru.Networking;
using CANguru.Protocol;
using Microsoft.VisualBasic;
using Microsoft.VisualBasic.Logging;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Channels;
using System.Timers;
using System.Windows.Forms;
using System.Xml.Linq;
using static System.Net.Mime.MediaTypeNames;
using static System.Windows.Forms.VisualStyles.VisualStyleElement;
using Application = System.Windows.Forms.Application;

namespace CANguru.Views
{
    public partial class Form1 : Form
    {
        #region Felder und globale Zustände

        // CAN-Frames / Protokoll
        private CANFrames CANFrames;
        private CANguruLokRegistry lokRegistry = new();
        private MfxParser mfxParser;
        private LokStorage lokstorage;
        private readonly DecoderRegistry decoders = new();
        private volatile ParameterForm? activeParameterForm; // offenes allgemeines Parameter-Fenster
        private DecoderListForm decoderListForm;
        private LokListForm lokListForm;

        // Verbindung zur Bridge, CAN-Monitor
        private readonly BridgeSession session = new();
        private readonly CanMonitor canMonitor = new();

        // Firmware-Update
        private readonly CANguru.OTA.OtaService otaService;
        private CancellationTokenSource _uploadCts;

        // lokomotive.cs2 -Upload
        private Cs2FileUploader uploader;

        // Alive-Überwachung
        private bool guiClosing = false;

        // Gleisspannung laut Bridge (TRACK_POWER) und CV-Programmierung der Lok-Decoder
        private volatile bool trackOn = false;
        private CvProgrammer? cvProgrammer;

        // Counters of ready decoders per type, built from the bridge summary: only types that
        // exist appear (a new decoder type shows up without code changes)
        private sealed class TypeCounter
        {
            public Label Label = null!;
            public System.Windows.Forms.TextBox Box = null!;
            public int Last = -1;
        }
        private readonly Dictionary<int, TypeCounter> counters = new();

        // button grid on the Lok-Ctrl tab
        private const int LokColLeft = 10, LokColMiddle = 172, LokColRight = 334, LokRow0 = 115, LokRowStep = 34;
        private readonly FlowLayoutPanel countersPanel = new()
        {
            // six types of 46 pixels (label + box) fit without scrolling
            Location = new Point(499, 267),
            Size = new Size(105, 286),
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
            Margin = new Padding(0)
        };

        // Mobile Station on the CAN bus (from the ping answers, see MfxParser)
        private readonly System.Windows.Forms.TextBox ms2Box = new()
        {
            Size = new Size(100, 23),
            ReadOnly = true,
            BackColor = SystemColors.Window
        };
        private readonly System.Windows.Forms.ToolTip ms2Tip = new();

        private void ShowMs2(bool present)
        {
            UiInvoke(() =>
            {
                ms2Box.Text = present ? "angeschlossen" : "nicht da";
                ms2Tip.SetToolTip(ms2Box, present
                    ? "Die Mobile Station vergibt die Adressen neuer mfx-Loks, die GUI übernimmt sie."
                    : "Keine Mobile Station am Bus: Die GUI vergibt die Adressen neuer mfx-Loks.");
            });
        }

        // OTA choice: "Einzeldecoder" (radioSingle) on its own, next to it a frame with one
        // entry per registered decoder type for the group OTA
        private readonly GroupBox otaGroup = new()
        {
            Text = "Sammel-OTA (alle Decoder eines Typs)",
            Location = new Point(118, 248),
            Size = new Size(252, 100)
        };
        private readonly FlowLayoutPanel otaChoicePanel = new()
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = true,
            Margin = new Padding(0)
        };

        // CANguru-Steuerzustand
        private enum enum_canguruStatus
        {
            idle,
            startGleisbox,
            wait4LokListe,
            systemIsRunning
        }
        private enum_canguruStatus canguruStatus;

        // Einmal-Timer für verzögerten Start
        private System.Windows.Forms.Timer oneShotTimer = new System.Windows.Forms.Timer();

        //
        public PowerDecoderController PowerCtrl = new PowerDecoderController();
        #endregion

        #region Konstruktor und Form-Initialisierung
        //
        public static Form1 Instance { get; private set; }
        // Für Drag-Move
        public const int WM_NCLBUTTONDOWN = 0xA1;
        public const int HTCAPTION = 0x2;
        private VerticalDualProgressBar dualBar;
        private ToggleStopGoButton btnStopGo;

        [DllImport("user32.dll")]
        public static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        public static extern int SendMessage(IntPtr hWnd, int Msg, int wParam, int lParam);

        // Einmal-Timer für Start der CANguru-Loop
        private void InitOneShotTimer()
        {
            oneShotTimer.Interval = 1000;
            oneShotTimer.Tick += OneShotTimer_Tick;
            oneShotTimer.Start();
        }
        private void OneShotTimer_Tick(object sender, EventArgs e)
        {
            oneShotTimer.Stop();
            oneShotTimer.Dispose();
            StartCANguruLoop();
        }

        private void InitDualBar()
        {
            dualBar = new VerticalDualProgressBar();
            dualBar.Visible = false;
            dualBar.CurrentMaximum = 100;
            dualBar.TotalMaximum = 100;
            dualBar.CurrentValue = 0;
            dualBar.TotalValue = 0;
            dualBar.CurrentColor = Color.LimeGreen;
            dualBar.TotalColor = Color.DodgerBlue;
            dualBar.DividerColor = Color.Black;
            dualBar.TextColor = Color.Black;

            // rechte Spalte unter den Zählern (enden bei 553), über "Beenden" (ab 684)
            dualBar.Width = 100;
            dualBar.Height = 116;
            dualBar.Left = 500;
            dualBar.Top = 560;

            this.Controls.Add(dualBar);
        }
        private void InitStopGoButton()
        {
            btnStopGo = new ToggleStopGoButton();
            btnStopGo.Width = 75;
            btnStopGo.Height = 40;
            btnStopGo.Left = 513;
            btnStopGo.Top = 620;   // below the counters (end at 553), above "Beenden" (684)

            // Aktionen verbinden
            btnStopGo.StopClicked += BtnStopGo_StopClicked;
            btnStopGo.GoClicked += BtnStopGo_GoClicked;

            this.Controls.Add(btnStopGo);
            Log("Gleisspannung ausgeschaltet.");
            btnStopGo.SetMode(false);
        }

        public Form1()
        {
            InitializeComponent();
            // GUI version from the project file (<Version>) in the title bar
            var version = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
            string versionText = version == null ? "" : $"{version.Major}.{version.Minor}";
            lblTitle.Text = $"CANguru Version {versionText}";
            Text = $"CANguru-Server {versionText}";
            InitUploader();
            InitOneShotTimer();
            CANFrames = new CANFrames();
            mfxParser = new MfxParser(lokRegistry, CANFrames);
            lokListForm = new LokListForm();
            pictureBox1.Image = Icon.ExtractAssociatedIcon(Application.ExecutablePath).ToBitmap();
            GuiLogger.MessageLogged += OnGuiLog;
            // Parser-Callbacks
            mfxParser.LogMessage += OnParserLog;
            mfxParser.Ms2PresenceChanged += ShowMs2;
            mfxParser.LokCompleted += OnLokCompleted;
            mfxParser.LokReturned += (uid, sid) => Log($"mfx-Lok mit Adresse {sid} ist wieder da.");
            mfxParser.CounterChanged += OnCounterChanged;
            mfxParser.SendFrameRequested += OnSendFrameRequested;
            mfxParser.FindKnownSid = FindKnownMfxSid;
            mfxParser.FindSidOwner = FindMfxSidOwner;
            mfxParser.AddressConflict += OnMfxAddressConflict;
            mfxParser.NextFreeSid = () => (byte)Math.Clamp(lokstorage?.GetNextMfxSID() ?? 1, 1, 255);

            generateHash();

            canguruStatus = enum_canguruStatus.idle;

            // UI-Initialisierung für UpDowns
            UpDnnewSubscriptionCounter.Minimum = 1;
            UpDnnewSubscriptionCounter.Maximum = 255;
            CANFrames.newSubscriptionCounter = Properties.Settings.Default.newSubscriptionCounter;
            UpDnnewSubscriptionCounter.Value = CANFrames.newSubscriptionCounter;

            UpDnnextLokAddress.Minimum = 1;
            UpDnnextLokAddress.Maximum = 255;
            CANFrames.nextLokAddress = Properties.Settings.Default.nextLokAddress;
            UpDnnextLokAddress.Value = CANFrames.nextLokAddress;

            // mfx registration runs by itself (MfxParser): registration counter and next address
            // are kept internally and no longer shown
            UpDnnewSubscriptionCounter.Visible = false;
            UpDnnextLokAddress.Visible = false;
            label1.Visible = false;
            label2.Visible = false;
            btnCANguruLoks.Text = "mfx-Lok suchen";
            btnDelete.Text = "Lok entfernen";
            btnAddManualLok.Text = "Digital-Lok erfassen";

            // buttons in three columns below the message field: left Motorola, middle mfx and
            // programming (Lok entfernen set apart), right the list for WDP
            var buttonSize = new Size(140, 23);
            foreach (var b in new[] { btnAddManualLok, btnCANguruLoks, btnDelete, btnLokListe, showLokList })
                b.Size = buttonSize;
            btnAddManualLok.Location = new Point(LokColLeft, LokRow0);
            btnCANguruLoks.Location = new Point(LokColMiddle, LokRow0);
            // CV-Programmierung (built later) at LokColMiddle, LokRow0 + LokRowStep
            btnDelete.Location = new Point(LokColMiddle, LokRow0 + 2 * LokRowStep + 20);
            btnLokListe.Location = new Point(LokColRight, LokRow0);
            showLokList.Location = new Point(LokColRight, LokRow0 + LokRowStep);

            STOPP_Timer.Enabled = false;

            // Storage initialisieren
            lokstorage = new LokStorage("mfx_loks.json");
            ApplyNextMfxSIDToUI();

            // Fenster / Aussehen

            // Fenster ohne Rahmen
            this.FormBorderStyle = FormBorderStyle.None;
            this.MaximizeBox = false;
            this.MinimizeBox = false;

            // Schatten aktivieren
            this.Padding = new Padding(1);

            radioSingle.Checked = true;

            UpdateLokList();

            // Power
            PowerCtrl.ValuesUpdated += UpdatePowerUI;
            PowerCtrl.ShutdownTriggered += PowerShutdownUI;
            //
            Instance = this;

            // ListView Decoder-Liste
            decoderListForm = new DecoderListForm(decoders);
            // Firmware-Update: Fortschritt der Übertragung zur Bridge
            otaService = new CANguru.OTA.OtaService(uploadPercent: percent => UiInvoke(() =>
            {
                dualBar.CurrentValue = percent;
                dualBar.CurrentText = $"{percent}%";
                dualBar.Invalidate();
            }));
            InitOtaService();

            // Verbindung zur Bridge (Start mit "Verbinden")
            InitBridgeSession();
        }
        // Schatten hinzufügen
        protected override CreateParams CreateParams
        {
            get
            {
                const int CS_DROPSHADOW = 0x00020000;
                CreateParams cp = base.CreateParams;
                cp.ClassStyle |= CS_DROPSHADOW;
                return cp;
            }
        }

        // Abgerundete Ecken
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);

            int radius = 12;
            var path = new System.Drawing.Drawing2D.GraphicsPath();

            path.AddArc(0, 0, radius, radius, 180, 90);
            path.AddArc(this.Width - radius, 0, radius, radius, 270, 90);
            path.AddArc(this.Width - radius, this.Height - radius, radius, radius, 0, 90);
            path.AddArc(0, this.Height - radius, radius, radius, 90, 90);
            path.CloseAllFigures();

            this.Region = new Region(path);
        }

        // Drag-Move für Header
        private void headerPanel_MouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                ReleaseCapture();
                SendMessage(this.Handle, WM_NCLBUTTONDOWN, HTCAPTION, 0);
            }
        }

        // Schließen-Button: same as "Beenden" (the bridge must learn that the session ends)
        private void btnClose_Click(object sender, EventArgs e)
        {
            close_GUI(askIfWdpRuns: true);
        }

        // Alt+F4, "Fenster schließen" in the taskbar, Windows shutdown: also end the session
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!guiClosing)
            {
                if (e.CloseReason == CloseReason.UserClosing)
                {
                    // the user closes the window: same path as "Beenden", including the question
                    e.Cancel = true;
                    BeginInvoke(() => close_GUI(askIfWdpRuns: true));
                    return;
                }
                // Windows shuts down or similar: tidy up without asking
                EndSession();
            }
            base.OnFormClosing(e);
        }

        // Minimieren-Button
        private void btnMinimize_Click(object sender, EventArgs e)
        {
            this.WindowState = FormWindowState.Minimized;
        }
        private void setProgressBar()
        {
            dualBar.CurrentMaximum = 100;
            dualBar.TotalMaximum = 100;

            dualBar.CurrentValue = 0;
            dualBar.TotalValue = 0;

            dualBar.CurrentColor = Color.LimeGreen;
            dualBar.TotalColor = Color.DodgerBlue;
            dualBar.DividerColor = Color.Black;
            dualBar.TextColor = Color.Black;
        }

        // Flat buttons: white face, thin grey border, light blue under the mouse, 28 pixels high
        // (they grow downwards from their position). Left out: the header buttons (own style)
        // and the STOP/GO button (draws itself).
        private void StyleButtons(Control parent) =>
            CANguru.Controls.ButtonStyle.Apply(parent, 28, headerPanel);

        private void Form1_Load(object sender, EventArgs e)
        {
            // ListBox-Loks initial mit Header + Loks füllen
            RefreshLokListBox();
            InitDualBar();
            setProgressBar();
            InitStopGoButton();
            canTimer.Start();
            canTimer.Enabled = true;
            // Optional: OwnerDraw für Decoder aktivieren
            // listBoxDecoder.DrawItem += ListBoxDecoder_DrawItem;

            // decoder list drawn double-buffered (less flicker when a status colour changes)
            typeof(Control).GetProperty("DoubleBuffered", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                ?.SetValue(listBoxDecoder, true);

            // CV programming of locomotive decoders (window, as in CANguru-Server 3.02)
            var btnCv = new System.Windows.Forms.Button { Text = "CV-Programmierung …", Location = new Point(LokColMiddle, LokRow0 + LokRowStep), Size = new Size(140, 23) };
            btnCv.Click += (s, e) => OpenCvProgramming();
            tabPage2.Controls.Add(btnCv);

            // counters per type and OTA choice are built from the registered decoders
            Controls.Add(countersPanel);
            // below the counters (end at 553), above the GO button (620)
            var ms2Label = new Label { Text = "Mobile Station:", AutoSize = true, Location = new Point(499, 558) };
            ms2Box.Location = new Point(499, 576);
            Controls.Add(ms2Label);
            Controls.Add(ms2Box);
            ShowMs2(false);
            // the OTA bars use the same place: hide the field while they are shown
            dualBar.VisibleChanged += (s, e) => ms2Label.Visible = ms2Box.Visible = !dualBar.Visible;
            // "Einzeldecoder" on its own, the types for the group OTA in a frame next to it.
            // The radio buttons sit in different containers, so they are kept exclusive by hand.
            radioSingle.Text = "Einzeldecoder";
            radioSingle.AutoSize = true;
            radioSingle.Location = new Point(10, 262);
            radioSingle.CheckedChanged += (s, e) =>
            {
                if (radioSingle.Checked)
                    foreach (var r in otaChoicePanel.Controls.OfType<RadioButton>())
                        r.Checked = false;
            };
            otaGroup.Controls.Add(otaChoicePanel);
            tabPage1.Controls.Add(otaGroup);
            btnOtaUpdate.Location = new Point(377, 280);
            showDecoderList.Location = new Point(6, 360);
            buttonSettings.Location = new Point(377, 360);

            // all buttons of the window in one flat, modern style
            StyleButtons(this);

            // Rechtsklick auf einen Decoder: Einstellungen, umbenennen, Firmware, entfernen;
            // Doppelklick öffnet die Einstellungen
            var menu = new ContextMenuStrip();
            menu.Items.Add("Einstellungen …", null, DecoderParameter_Click);
            menu.Items.Add("Umbenennen …", null, DecoderUmbenennen_Click);
            menu.Items.Add("Firmware aktualisieren …", null, DecoderFirmware_Click);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Decoder entfernen", null, DecoderEntfernen_Click);
            listBoxDecoder.MouseDoubleClick += (s, e) =>
            {
                int i = listBoxDecoder.IndexFromPoint(e.Location);
                if (i >= 0 && listBoxDecoder.Items[i] is CANguruDecoder d)
                    OpenParameterForm(d);
            };
            menu.Opening += (s, e) => e.Cancel = listBoxDecoder.SelectedItem is not CANguruDecoder;
            listBoxDecoder.ContextMenuStrip = menu;
            listBoxDecoder.MouseDown += (s, e) =>
            {
                if (e.Button != MouseButtons.Right) return;
                int i = listBoxDecoder.IndexFromPoint(e.Location);
                if (i >= 0) listBoxDecoder.SelectedIndex = i;
            };
        }

        #endregion

        #region Hilfsmethoden Basis (BitWrite, Hash, StartLoop, BridgeIP)

        // Allgemeines Bit-Setzen/Löschenprivate
        void OnGuiLog(string text)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action(() => tbMessages.AppendText(text + "\r\n")));
            }
            else
            {
                tbMessages.AppendText(text + "\r\n");
            }
        }

        private void BitWrite(ref uint value, int bit, int bitValue)
        {
            if (bitValue != 0)
                value |= (1u << bit);   // Bit setzen
            else
                value &= ~(1u << bit);  // Bit löschen
        }

        // Hash für die CAN-UID generieren
        private void generateHash()
        {
            uint uid = 0x45009195; // CAN-UID
            uid--;
            uint highbyte = 0x4500;
            uint lowbyte = 0x9195;
            uint hash = highbyte ^ lowbyte;

            BitWrite(ref hash, 7, 0);
            BitWrite(ref hash, 8, 1);
            BitWrite(ref hash, 9, 1);

            CANFrames.SetHash((byte)(hash >> 8), (byte)hash);
        }

        // Start der CANguru-Loop (Timer)
        private void StartCANguruLoop()
        {
            looptimer.Start();
        }

        // Prüfen, ob Bridge-IP gesetzt ist
        private bool BridgeIPIsNotSet()
        {
            return string.IsNullOrEmpty(ProtocolConfig.ipString);
        }

        #endregion

        #region UDP / Paketverarbeitung

        // Connection to the bridge: the session receives, searches the bridge and raises one
        // event per message kind (on the receive thread)
        private void InitBridgeSession()
        {
            session.Log += text => { if (!guiClosing) Log(text); };
            session.BridgeFound += HandleBridgeFound;
            session.TrackPowerChanged += HandleTrackPower;
            session.CanFrameReceived += canMonitor.Enqueue;
            session.DecoderAdded += HandleDecoderAdded;
            session.DecoderAlive += HandleDecoderAlive;
            session.AliveSummary += HandleAliveSummary;
            session.DecoderEvent += HandleDecoderEvent;
            session.OtaProgress += otaService.OnProgress;
            session.OtaResult += otaService.OnResult;
        }

        // display order of the known types; unknown types follow by number
        private static int TypeOrder(int devType) => devType switch
        {
            ProtocolConstants.DEVTYPE_POWER => 0,
            ProtocolConstants.DEVTYPE_SWITCH => 1,
            ProtocolConstants.DEVTYPE_SIGNAL => 2,
            ProtocolConstants.DEVTYPE_RM => 3,
            ProtocolConstants.DEVTYPE_BLOCK => 4,
            ProtocolConstants.DEVTYPE_LEDSIGNAL => 5,
            ProtocolConstants.DEVTYPE_LIGHT => 6,
            _ => 100 + devType
        };

        // Bridge answered DISCOVER (also when no decoder is running yet)
        private async void HandleBridgeFound(BridgeInfo bridge)
        {
            Log($"Bridge gefunden: {bridge.Address}, Firmware {bridge.FwMajor}.{bridge.FwMinor}, Protokoll 2.{bridge.ProtoMinor}" +
                (bridge.Gleisbox ? ", Gleisbox erkannt" : ""));

            UiInvoke(() =>
            {
                txtBridgeIP.Text = ProtocolConfig.ipString;
                btnStopGo.Enabled = true;
                btnConnect.Text = "Verbunden";
            });

            // Lokliste zur Bridge, damit WDP sie abholen kann. Ohne Fortschrittsbalken:
            // die Datei ist klein und in Sekundenbruchteilen übertragen (der Balken blitzte
            // nur kurz auf und sah aus wie ein OTA-Update)
            // Beim allerersten Verbinden gibt es die Datei noch nicht: aus der (evtl. leeren)
            // Lokliste anlegen, statt "Datei nicht gefunden" zu melden.
            if (!File.Exists("lokomotive.cs2"))
            {
                new Cs2LokFileExporter { SessionId = CANFrames.newSubscriptionCounter, VersionMinor = 3 }
                    .Export("lokomotive.cs2", lokstorage?.Loks.Values.ToList() ?? new List<CANguruLok>());
                Log("Lokliste lokomotive.cs2 angelegt (erster Start).");
            }
            bool ok = await uploader.StartUploadAsync("lokomotive.cs2");
            if (ok)
                Log("lokomotive.cs2 zur Bridge übertragen.");

            // Decoder zur Anmeldung auffordern
            var start = await BridgeLink.Instance.RequestAsync(
                (byte)ProtocolConstants.CG2_F_SESSION, (byte)ProtocolConstants.CG2_SESSION_START,
                (byte)ProtocolConstants.CG2_ID_BRIDGE, null);
            if (start == null)
                Log("Bridge bestätigt den Start nicht.");

            canguruStatus = enum_canguruStatus.startGleisbox;
        }

        // ALIVE of a decoder with its measured values
        private void HandleDecoderAlive(byte decoderId, byte status, int[] values)
        {
            if (!decoders.TryGetById(decoderId, out var dec))
                return;
            dec.LastSeen = DateTime.Now; // den Status berechnet aliveTimer aus LastSeen

            // offenes Parameter-Fenster zeigt die Messwerte laut Beschreibung an
            activeParameterForm?.UpdateValues(decoderId, values);

            // Stromdecoder: Messwerte = Strom je Kanal in mA, 0xFFFF = nicht angeschlossen
            if (dec.Type == DecoderType.Power && values.Length >= 2)
            {
                PowerCtrl.UpdateCurrent(0, values[0] == 0xFFFF ? -1 : values[0]);
                PowerCtrl.UpdateCurrent(1, values[1] == 0xFFFF ? -1 : values[1]);
            }
        }

        // SUMMARY: ready decoders per type. A type appears once it has had a decoder in this
        // session; a falling count turns red (as before), so a lost decoder stays visible.
        private void HandleAliveSummary(IReadOnlyDictionary<byte, int> counts)
        {
            UiInvoke(() =>
            {
                bool added = false;
                foreach (var (type, n) in counts)
                {
                    if (!counters.TryGetValue(type, out var c))
                    {
                        if (n == 0)
                            continue;
                        c = new TypeCounter
                        {
                            // 40 pixels per type: seven types (with the block detector) fit into the 286-pixel panel
                            Label = new Label { Text = DecoderTypeNames.Plural(type) + ":", AutoSize = true, Margin = new Padding(0, 0, 0, 0) },
                            Box = new System.Windows.Forms.TextBox { Size = new Size(100, 23), ReadOnly = true, Margin = new Padding(0, 0, 0, 2), BackColor = SystemColors.Window }
                        };
                        counters[type] = c;
                        added = true;
                    }
                    c.Box.Text = n.ToString();
                    c.Box.BackColor = c.Last != -1 && n < c.Last ? Color.Red : SystemColors.Window;
                    c.Last = n;
                }
                if (!added)
                    return;
                countersPanel.SuspendLayout();
                countersPanel.Controls.Clear();
                foreach (var c in counters.OrderBy(kv => TypeOrder(kv.Key)).Select(kv => kv.Value))
                {
                    countersPanel.Controls.Add(c.Label);
                    countersPanel.Controls.Add(c.Box);
                }
                countersPanel.ResumeLayout();
            });
        }

        // OTA choice: "Einzeldecoder" plus one entry per registered decoder type
        private void UpdateOtaChoice()
        {
            var types = decoders.All().Select(d => (int)d.Type).Distinct().OrderBy(TypeOrder).ToList();
            var current = otaChoicePanel.Controls.OfType<RadioButton>().Where(r => r.Tag is int).Select(r => (int)r.Tag!).ToList();
            if (types.SequenceEqual(current))
                return;
            int? selected = otaChoicePanel.Controls.OfType<RadioButton>().FirstOrDefault(r => r.Checked && r.Tag is int)?.Tag as int?;
            otaChoicePanel.SuspendLayout();
            foreach (var r in otaChoicePanel.Controls.OfType<RadioButton>().Where(r => r.Tag is int).ToList())
            {
                otaChoicePanel.Controls.Remove(r);
                r.Dispose();
            }
            foreach (int t in types)
            {
                var r = new RadioButton
                {
                    Text = t == ProtocolConstants.DEVTYPE_POWER ? "Stromdecoder" : DecoderTypeNames.Plural(t),
                    Tag = t,
                    AutoSize = true,
                    Margin = new Padding(0, 2, 12, 2),
                    Checked = t == selected
                };
                r.CheckedChanged += (s, e) =>
                {
                    if (((RadioButton)s!).Checked)
                        radioSingle.Checked = false;
                };
                otaChoicePanel.Controls.Add(r);
            }
            if (!otaChoicePanel.Controls.OfType<RadioButton>().Any(r => r.Checked))
                radioSingle.Checked = true;
            otaChoicePanel.ResumeLayout();
        }

        // Event of a decoder (position, calibration, overcurrent ...)
        private void HandleDecoderEvent(byte decoderId, byte ev, byte[] data)
        {
            if (ev == ProtocolConstants.CG2_EV_OVERCURRENT)
                HandleOvercurrent(decoderId, data);
            activeParameterForm?.OnEvent(decoderId, ev, data);
        }

        // Gleisspannung an/aus (Sitzung TRACK_POWER von der Bridge, abgeleitet aus STOPP/GO)
        private void HandleTrackPower(bool on)
        {
            trackOn = on;
            if (on)
            {
                Log("GO – Gleisspannung liegt an.");
                UiInvoke(() => btnStopGo.SetMode(true));
            }
            else
            {
                Log("STOPP – Gleisspannung ausgeschaltet.");
                UiInvoke(() => btnStopGo.SetMode(false));
            }
        }

        // Ereignis Überstrom eines Stromdecoders: [kanal][strom mA u16].
        // Den STOPP an die Gleisbox hat die Bridge schon gesendet.
        private void HandleOvercurrent(byte decoderId, byte[] data)
        {
            var r = new Cg2Reader(data);
            int channel = r.U8();
            ushort mA = r.U16();
            if (!r.Ok)
                return;
            PowerCtrl.UpdateCurrent(channel, mA);
            PowerCtrl.TriggerShutdown(channel);
            Log($"ÜBERSTROM auf Kanal {channel + 1} (Decoder {decoderId}): {mA} mA – Gleisspannung abgeschaltet.");
            // Knopf auf GO stellen, damit ein Klick wieder einschaltet
            UiInvoke(() => btnStopGo.SetMode(false));
        }

        #endregion
        #region Power-Anzeige
        /*
         *  | Aufgabe                      | Ort                            |
            | ---------------------------- | ------------------------------ |
            | Daten speichern              | **PowerDecoderModel**          |
            | Einstellungen repräsentieren | **PowerDecoderSettings**       |
            | Netzwerk senden/empfangen    | **GUI‑Code / Controller‑Code** |
            | UI aktualisieren             | **GUI‑Code**                   |
        */
        private void UpdatePowerUI()
        {
            if (guiClosing) return;
            this.BeginInvoke(new Action(() =>
            {
                ShowCurrent(labelCurrent0, panelCurrent0, PowerCtrl.Current0_mA);
                ShowCurrent(labelCurrent1, panelCurrent1, PowerCtrl.Current1_mA);
            }));

        }

        // Stromwert anzeigen; negativ = Kanal nicht angeschlossen
        private void ShowCurrent(Control label, Panel panel, int mA)
        {
            if (mA < 0)
            {
                label.Text = "–";
                panel.BackColor = SystemColors.Control;
                return;
            }
            label.Text = $"{mA} mA";
            panel.BackColor = mA > PowerCtrl.Threshold_mA ? Color.Red : Color.LightGreen;
        }

        private void PowerShutdownUI(int channel)
        {
            this.BeginInvoke(new Action(() =>
            {
                if (channel == 0)
                    panelCurrent0.BackColor = Color.Red;
                else
                    panelCurrent1.BackColor = Color.Red;
            }));
        }

        private void buttonSettings_Click(object sender, EventArgs e)
        {
            if (listBoxDecoder.SelectedItem is not CANguruDecoder decoder)
            {
                MessageBox.Show("Bitte einen Decoder auswählen.");
                return;
            }

            switch (decoder.Type)
            {
                case DecoderType.Switch:
                case DecoderType.Signal:
                case DecoderType.LedSignal:
                    // Zubehör-Decoder (Phase 3): Einstellungen und Kalibrierung über das
                    // Parameter-Fenster. Das Fenster mit Weichenbild kommt in Phase 5 zurück.
                    OpenParameterForm(decoder);
                    return;
                case DecoderType.Feedback:
                    // Rückmelder (Phase 3): Meldeadressen der 16 Kontakte im Parameter-Fenster
                    OpenParameterForm(decoder);
                    return;
                case DecoderType.Power:
                    // Stromdecoder (Phase 3): Abschaltgrenze und Ströme im Parameter-Fenster
                    OpenParameterForm(decoder);
                    return;
                default:
                    // every other type (e.g. the house lighting or a new decoder type): the
                    // parameter window is built from the decoder's self-description
                    OpenParameterForm(decoder);
                    return;
            }
        }

        #endregion Power-Anzeige

        #region Over The Air
        private void StopAllGuiTimers()
        {
            aliveTimer?.Stop();
            canTimer?.Stop();
            PINGtimer?.Stop();
        }
        private void StartAllGuiTimers()
        {
            aliveTimer?.Start();
            canTimer?.Start();
            PINGtimer?.Start();
        }

        // ---- firmware type check before an OTA update ----
        // Every decoder firmware carries the text "CANGURU-FW:<type>;" (1000-CANguru-Decoder,
        // main.cpp). Older files without it are judged by their name ("decoder-<type>.bin").
        private static readonly Dictionary<int, string> FirmwareTokens = new()
        {
            [ProtocolConstants.DEVTYPE_SWITCH] = "switch",
            [ProtocolConstants.DEVTYPE_SIGNAL] = "signal",
            [ProtocolConstants.DEVTYPE_LEDSIGNAL] = "ledsignal",
            [ProtocolConstants.DEVTYPE_POWER] = "power",
            [ProtocolConstants.DEVTYPE_RM] = "feedback",
            [ProtocolConstants.DEVTYPE_LIGHT] = "light",
            [ProtocolConstants.DEVTYPE_BLOCK] = "block",
        };

        private static string? FirmwareMarker(byte[] firmware)
        {
            byte[] key = Encoding.ASCII.GetBytes("CANGURU-FW:");
            int i = firmware.AsSpan().IndexOf(key);
            if (i < 0)
                return null;
            int start = i + key.Length, end = start;
            while (end < firmware.Length && end - start < 20 && firmware[end] != (byte)';')
                end++;
            return end < firmware.Length && firmware[end] == (byte)';'
                ? Encoding.ASCII.GetString(firmware, start, end - start) : null;
        }

        private static string? FirmwareTokenFromFileName(string path)
        {
            var m = System.Text.RegularExpressions.Regex.Match(Path.GetFileNameWithoutExtension(path).ToLowerInvariant(),
                                                                 @"decoder-([a-z]+)");
            return m.Success && FirmwareTokens.ContainsValue(m.Groups[1].Value) ? m.Groups[1].Value : null;
        }

        // Folder with the firmware files: the one used last time; otherwise the "firmware" folder
        // of the operating package (GUI in programme\CANguru-GUI, firmware two levels up) or,
        // when built from source, _build in the repository. null: none found.
        private static string? FirmwareFolder()
        {
            string last = Properties.Settings.Default.firmwareFolder;
            if (!string.IsNullOrEmpty(last) && Directory.Exists(last))
                return last;
            string exe = AppContext.BaseDirectory;
            foreach (string rel in new[] { @"..\..\firmware", @"..\..\..\..\_build" })
            {
                string candidate = Path.GetFullPath(Path.Combine(exe, rel));
                if (Directory.Exists(candidate))
                    return candidate;
            }
            return null;
        }

        // true: the file may be sent. target: e.g. "alle Formsignale" or "Decoder „Signal 3“".
        private bool ConfirmFirmware(string path, byte[] firmware, int expectedType, string target)
        {
            string file = Path.GetFileName(path);
            if (file.Contains("-komplett", StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(this,
                    $"»{file}« ist ein Komplett-Abbild für das Aufspielen über USB mit dem Flasher.\n\n" +
                    "Für Updates über Funk nehmen Sie bitte die Datei ohne »-komplett«, etwa »decoder-signal.bin«.",
                    "Firmware-Update", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }

            string? token = FirmwareMarker(firmware) ?? FirmwareTokenFromFileName(path);
            FirmwareTokens.TryGetValue(expectedType, out string? expected);
            string expectedName = DecoderTypeNames.Singular(expectedType);

            if (token == null)
                return MessageBox.Show(this,
                    $"Für welchen Decodertyp »{file}« gebaut ist, lässt sich nicht feststellen.\n\n" +
                    $"Das Update ist für {target} ({expectedName}) bestimmt. Trotzdem aufspielen?",
                    "Firmware-Update", MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                    MessageBoxDefaultButton.Button2) == DialogResult.Yes;

            if (token != expected)
            {
                int otherType = FirmwareTokens.FirstOrDefault(kv => kv.Value == token).Key;
                string otherName = otherType != 0 ? DecoderTypeNames.Singular(otherType)
                                 : token == "bridge" ? "die Bridge (nur über USB)" : token;
                return MessageBox.Show(this,
                    $"Achtung: »{file}« enthält die Firmware für »{otherName}«.\n" +
                    $"Das Update ist aber für {target} ({expectedName}) bestimmt.\n\n" +
                    $"Nach dem Update würden diese Decoder als »{otherName}« arbeiten.\n\n" +
                    "Wollen Sie den Decodertyp wirklich bewusst wechseln?",
                    "Falsche Firmware?", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2) == DialogResult.Yes;
            }
            return true;
        }

        private async void btnOtaUpdate_Click(object sender, EventArgs e)
        {
            // selection first: one decoder or all decoders of a type
            byte selector;
            int expectedType;
            string target;
            bool single = radioSingle.Checked;
            if (single)
            {
                if (listBoxDecoder.SelectedItem is not CANguruDecoder decoder)
                {
                    MessageBox.Show("Bitte einen Decoder auswählen.");
                    return;
                }
                selector = (byte)decoder.AssignedId;
                expectedType = (int)decoder.Type;
                target = $"den Decoder »{decoder.DisplayName}«";
            }
            else
            {
                var choice = otaChoicePanel.Controls.OfType<RadioButton>().FirstOrDefault(r => r.Checked && r.Tag is int);
                if (choice == null)
                {
                    MessageBox.Show("Bitte einen OTA-Modus auswählen.");
                    return;
                }
                selector = (byte)(int)choice.Tag!;
                expectedType = (int)choice.Tag!;
                target = $"alle Decoder vom Typ »{DecoderTypeNames.Plural(expectedType)}«";
            }

            Log("Over The Air-Prozess gestartet.");

            // Firmware auswählen: Der Dialog nennt den Decodertyp, öffnet den zuletzt benutzten
            // Firmware-Ordner und hat die passende Datei schon ausgewählt - die technischen
            // Dateinamen (decoder-signal.bin ...) muss niemand kennen.
            using var ofd = new OpenFileDialog();
            FirmwareTokens.TryGetValue(expectedType, out string? token);
            string typeName = DecoderTypeNames.Singular(expectedType);
            string fileName = token != null ? $"decoder-{token}.bin" : "";
            ofd.Title = $"Firmware auswählen – {typeName}";
            ofd.Filter = token != null
                ? $"{typeName} ({fileName})|{fileName}|Alle Firmware-Dateien (*.bin)|*.bin"
                : "Firmware-Dateien (*.bin)|*.bin";
            string? folder = FirmwareFolder();
            if (folder != null)
            {
                ofd.InitialDirectory = folder;
                if (token != null && File.Exists(Path.Combine(folder, fileName)))
                    ofd.FileName = fileName;
            }
            if (ofd.ShowDialog() != DialogResult.OK)
                return;
            Properties.Settings.Default.firmwareFolder = Path.GetDirectoryName(ofd.FileName) ?? "";
            Properties.Settings.Default.Save();

            byte[] firmware = File.ReadAllBytes(ofd.FileName);
            // passt die Datei zum Decodertyp? (switch.bin für Formsignale wäre ein Versehen)
            if (!ConfirmFirmware(ofd.FileName, firmware, expectedType, target))
            {
                Log("Firmware-Update abgebrochen.");
                return;
            }
            Log($"Firmware-Datei wird geladen ({firmware.Length} Bytes).");

            // UI vorbereiten
            dualBar.Visible = true;
            dualBar.SingleBarMode = true;
            dualBar.CurrentValue = 0;
            StopAllGuiTimers();

            _uploadCts = new CancellationTokenSource();
            bool ok = await otaService.UploadAsync(firmware, _uploadCts.Token);
            StartAllGuiTimers();

            if (!ok)
            {
                Log("Firmware-Upload fehlgeschlagen.");
                dualBar.Visible = false;
                dualBar.SingleBarMode = false;
                return;
            }

            Log("Firmware erfolgreich an Bridge übertragen.");
            dualBar.Visible = true;
            dualBar.SingleBarMode = single;

            string? grund = await otaService.StartAsync(single, selector);
            if (grund != null)
            {
                dualBar.Visible = false;
                Log("OTA-Start nicht möglich: " + grund);
                MessageBox.Show(this, grund, "Firmware-Update", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        // Messages of the OTA service: progress bar and failure notice
        private void InitOtaService()
        {
            otaService.Log += text => Log(text);
            otaService.ProgressChanged += (percent, overall) => UiInvoke(() =>
            {
                dualBar.Visible = true;
                dualBar.CurrentValue = percent;
                dualBar.CurrentText = $"{percent}%";
                dualBar.TotalValue = overall;
                dualBar.TotalText = $"{overall}%";
                dualBar.Invalidate();
            });
            otaService.Finished += () => UiInvoke(() => dualBar.Visible = false);
            otaService.Failed += (decoderId, grund, oldFirmwareKept) => UiInvoke(() => MessageBox.Show(
                this,
                $"Das Update für Decoder {decoderId} ist fehlgeschlagen.\r\n\r\n{grund}\r\n\r\n" +
                (oldFirmwareKept
                    ? "Der Decoder arbeitet mit der bisherigen Firmware weiter."
                    : "Bitte prüfen, ob der Decoder in der Liste wieder erscheint; sonst kurz stromlos machen."),
                "Firmware-Update",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning));
        }

        #endregion over the air

        #region lokomotive.cs2 -Upload
        private void InitUploader()
        {
            uploader = new Cs2FileUploader();

            // Kein Fortschrittsbalken für die kleine Lokliste: der Balken gehört dem OTA-Update
            // und darf von hier nicht umgestellt werden

            uploader.UploadError += (msg) =>
            {
                Log("Fehler beim Upload lokomotive.cs2: " + msg);
                UiInvoke(() => MessageBox.Show(this, "Fehler beim Upload lokomotive.cs2: " + msg,
                    "lokomotive.cs2", MessageBoxButtons.OK, MessageBoxIcon.Warning));
            };
        }
        #endregion

        #region Alive-Überwachung (canTimer/aliveTimer + Statusanzeige)

        // Alive-Timer (100 ms)
        private void canTimer_Tick(object sender, EventArgs e)
        {
            if (BridgeIPIsNotSet())
                return;

            // CAN-Frames sortieren + anzeigen
            ProcessPendingCanFrames();
        }

        // Bridge status from the connection to the bridge itself: it sends a summary every
        // second. (Before, the field showed the state of the alphabetically last decoder in
        // the list - a single decoder with a weak radio link made it jump between ONLINE and
        // OFFLINE although the bridge was fine. The decoders show their own state in the list.)
        private void UpdateUI()
        {
            if (!session.IsBridgeFound || guiClosing)
                return;
            double age = (DateTime.Now - session.LastPacket).TotalSeconds;
            if (age < 3)
            {
                lblBRIDGEStatus.Text = "ONLINE";
                lblBRIDGEStatus.BackColor = Color.LimeGreen;
            }
            else if (age < 8)
            {
                lblBRIDGEStatus.Text = "WEAK";
                lblBRIDGEStatus.BackColor = Color.Gold;
            }
            else
            {
                lblBRIDGEStatus.Text = "OFFLINE";
                lblBRIDGEStatus.BackColor = Color.Red;
            }
        }

        // GUI sendet Alive an Bridge
        private void aliveTimer_Tick(object sender, EventArgs e)
        {
            mfxParser.CheckMs2Presence();
            CheckGleisbox();

            // status from the time of the last alive: under 2 s healthy, under 5 s weak
            bool changed = false;
            foreach (var decoder in decoders.All())
            {
                double age = (DateTime.Now - decoder.LastSeen).TotalSeconds;
                var status = age < 2 ? DecoderStatus.Healthy : age < 5 ? DecoderStatus.Weak : DecoderStatus.Lost;
                if (decoder.Status != status)
                {
                    decoder.Status = status;
                    changed = true;
                }
            }
            UpdateUI();
            // repaint the list only when a status colour changes (repainting on every tick flickers)
            if (changed)
                listBoxDecoder.Invalidate();
        }


        private void SendCANFrame2Bridge(byte[] canFrame)
        {
            // canFrame hat ein Zeichen mehr als CAN_FRAME_SIZE: "G"

            // Nur die ersten 13 Bytes senden, im CAN-Tunnel (Protokoll Version 2)
            byte[] frameToSend = new byte[ProtocolConstants.CAN_FRAME_SIZE];
            Array.Copy(canFrame, frameToSend, ProtocolConstants.CAN_FRAME_SIZE);

            BridgeLink.Instance.Send((byte)ProtocolConstants.CG2_F_CAN, (byte)ProtocolConstants.CG2_CAN_TO_TRACKBOX,
                                     (byte)ProtocolConstants.CG2_ID_BRIDGE, frameToSend);
            DisplayCanFrame(canFrame);
        }

        // Received CAN frames: sorted, shown and passed to the mfx parser
        private void ProcessPendingCanFrames()
        {
            foreach (var frame in canMonitor.TakeSorted())
            {
                DisplayCanFrame(frame);
                cvProgrammer?.OnCanFrame(frame);
                // during CV programming the config answers belong to the programmer, not to
                // the mfx registration (reading CV 3 would look like an mfx name character)
                bool configAnswer = frame[1] == CANFrames.ReadConfig_CMD_R || frame[1] == CANFrames.WriteConfig_CMD_R;
                if (!(configAnswer && cvProgrammer is { Busy: true }))
                    mfxParser.ProcessCanFrame(frame);
            }
        }

        // Show a CAN frame in the CAN list (and in the mfx list for registration frames)
        private void DisplayCanFrame(byte[] data)
        {
            string text = CanMonitor.Format(data);
            bool mfx = CanMonitor.IsMfxFrame(data);
            UiInvoke(() =>
            {
                listBoxCAN.AppendText(text);
                listBoxCAN.AppendText(Environment.NewLine);
                if (mfx)
                {
                    listBoxMFX.AppendText(text);
                    listBoxMFX.AppendText(Environment.NewLine);
                }
            });
        }

        #endregion

        #region Decoder-Handling (Liste + Zeichnen)

        private void HandleDecoderAdded(byte id, DecoderType type, byte[] mac,
                                        int fwMajor, int fwMinor)
        {
            CANguruDecoder decoder = type switch
            {
                DecoderType.Power => new PowerDecoder(),
                DecoderType.Switch => new StepperDecoder(),
                DecoderType.Signal => new StepperDecoder(),
                DecoderType.Feedback => new FeedbackDecoder(),
                DecoderType.LedSignal => new LedSignalDecoder(),
                DecoderType.Light => new LightDecoder(),
                DecoderType.Block => new BlockDecoder(),
                _ => new CANguruDecoder()
            };

            decoder.AssignedId = id;
            decoder.Type = type;
            decoder.Mac = mac;
            decoder.Firmware = $"{fwMajor}.{fwMinor}";
            decoder.LastSeen = DateTime.Now;

            Log($"Decoder angemeldet: ID={id}, Typ={type}, Firmware {decoder.Firmware}" +
                (decoder.FirmwareOutdated ? $" – neuere Firmware {decoder.LatestFirmwareText} verfügbar (OTA)" : ""));

            decoders.AddOrUpdate(decoder);
            RefreshDecoderListBox();

            // Einstellungen holen (Liste, beim Stromdecoder die Abschaltgrenze für die Anzeige)
            Task.Run(async () =>
            {
                await Task.Delay(300); // Decoder Zeit geben
                RefreshDecoderInfo(decoder);
            });
        }

        // Kontextmenü der Decoderliste: allgemeines Parameter-Fenster aus der Selbstbeschreibung
        private void DecoderParameter_Click(object? sender, EventArgs e)
        {
            if (listBoxDecoder.SelectedItem is CANguruDecoder decoder)
                OpenParameterForm(decoder);
        }

        private void OpenParameterForm(CANguruDecoder decoder)
        {
            // one settings window at a time (modal)
            using var form = new ParameterForm(decoder);
            activeParameterForm = form;
            try
            {
                form.ShowDialog(this);
            }
            finally
            {
                activeParameterForm = null;
            }
            // Einstellungen könnten geändert sein: Angaben in der Liste und Stromanzeige auffrischen
            RefreshDecoderInfo(decoder);
        }

        // Liest die Einstellungen eines Decoders für Liste und Hauptseite (im Hintergrund).
        // Stromdecoder: Abschaltgrenze für die Farbe der Stromanzeige.
        private void RefreshDecoderInfo(CANguruDecoder decoder)
        {
            Task.Run(() =>
            {
                decoder.UpdateFromDecoder();
                if (decoder is PowerDecoder p && p.MaxCurrent > 0)
                    PowerCtrl.Threshold_mA = p.MaxCurrent;
                RefreshDecoderListBox(); // addresses in the list
            });
        }

        // Kontextmenü der Decoderliste: eigenen Namen vergeben (bleibt je MAC gespeichert)
        private void DecoderUmbenennen_Click(object? sender, EventArgs e)
        {
            if (listBoxDecoder.SelectedItem is not CANguruDecoder decoder)
                return;
            string? name = RenameDialog.Ask(this, decoder.TypeText, decoder.Name);
            if (name == null)
                return;
            decoders.SetName(decoder, name);
            RefreshDecoderListBox();
            Log(name.Length == 0 ? $"Decoder {decoder.AssignedId}: eigener Name entfernt."
                                 : $"Decoder {decoder.AssignedId} heißt jetzt „{name}“.");
        }

        // Kontextmenü der Decoderliste: Firmware nur dieses Decoders aktualisieren
        private void DecoderFirmware_Click(object? sender, EventArgs e)
        {
            if (listBoxDecoder.SelectedItem is not CANguruDecoder)
                return;
            radioSingle.Checked = true;
            btnOtaUpdate_Click(btnOtaUpdate, EventArgs.Empty);
        }

        // Kontextmenü der Decoderliste: Decoder aus der Liste der Bridge entfernen
        // (die Bridge vergisst die feste ID; meldet er sich wieder, erhält er eine neue)
        private async void DecoderEntfernen_Click(object? sender, EventArgs e)
        {
            if (listBoxDecoder.SelectedItem is not CANguruDecoder decoder)
                return;
            byte id = (byte)decoder.AssignedId;
            if (MessageBox.Show(this, $"Decoder „{decoder.DisplayName}“ (ID {id}) aus der Liste der Bridge entfernen?",
                    "Decoder entfernen", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;

            var r = await BridgeLink.Instance.RequestAsync((byte)ProtocolConstants.CG2_F_DECODER,
                (byte)ProtocolConstants.CG2_DECODER_REMOVE, (byte)ProtocolConstants.CG2_ID_BRIDGE, new[] { id });
            if (r == null || r.IsError)
            {
                MessageBox.Show(this, "Die Bridge hat den Decoder nicht entfernt: " +
                    (r == null ? "keine Antwort." : BridgeLink.ErrorText(r.ErrorCode)),
                    "Decoder entfernen", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            decoders.Remove(id);
            RefreshDecoderListBox();
            Log($"Decoder {id} entfernt.");
        }

        // Decoder-ListBox neu aufbauen (Header + Decoder)
        private void RefreshDecoderListBox()
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action(RefreshDecoderListBox));
                return;
            }

            // keep the selection (the list is rebuilt e.g. after reading the addresses)
            var selected = (listBoxDecoder.SelectedItem as CANguruDecoder)?.MacText;
            listBoxDecoder.BeginUpdate();
            listBoxDecoder.Items.Clear();
            listBoxDecoder.Items.Add("HEADER");
            foreach (var decoder in decoders.All())
            {
                int i = listBoxDecoder.Items.Add(decoder);
                if (decoder.MacText == selected)
                    listBoxDecoder.SelectedIndex = i;
            }
            listBoxDecoder.EndUpdate();
            UpdateOtaChoice();
        }

        // Spalte auf feste Breite: kürzen mit "…" oder auffüllen
        private static string Column(string text, int width) =>
            text.Length > width ? text[..(width - 1)] + "…" : text.PadRight(width);

        // OwnerDraw für Decoder-ListBox
        private void ListBoxDecoder_DrawItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0)
                return;

            var lb = (ListBox)sender;
            var item = lb.Items[e.Index];

            e.DrawBackground();

            // Header-Zeile
            if (item is string s && s == "HEADER")
            {
                using var bg = new SolidBrush(Color.LightGray);
                e.Graphics.FillRectangle(bg, e.Bounds);

                string header = Column("Name", 17) + " " + Column("Typ", 12) + " " + Column("Adresse", 10) + " FW";

                using var textBrush = new SolidBrush(Color.Black);
                e.Graphics.DrawString(header, lb.Font, textBrush, e.Bounds.Left + 2, e.Bounds.Top + 1);
                return;
            }


            // Normale Decoder-Zeile
            if (item is CANguruDecoder decoder)
            {
                // Name (eigener Name oder Typ), Typ, Zubehöradresse(n), Firmware
                string line = Column(decoder.DisplayName, 17) + " " + Column(decoder.TypeText, 12) + " " +
                              Column(decoder.AddressText, 10) + " " + decoder.Firmware +
                              (decoder.FirmwareOutdated ? " ↑" : ""); // newer firmware available

                // 1. Hintergrundfarbe bestimmen
                Color back;
                if ((e.State & DrawItemState.Selected) == DrawItemState.Selected)
                {
                    // Benutzer hat die Zeile angeklickt → Highlight-Farbe
                    back = Color.LightBlue;   // oder SystemColors.Highlight
                }
                else
                {
                    // Normaler Zustand → DecoderStatus-Farbe
                    switch (decoder.Status)
                    {
                        case DecoderStatus.Weak:
                            back = Color.LightYellow;
                            break;
                        case DecoderStatus.Lost:
                            back = Color.LightCoral;
                            break;
                        default:
                            back = Color.White;
                            break;
                    }
                }

                using var backBrush = new SolidBrush(back);
                using var textBrush = new SolidBrush(e.ForeColor);

                // 2. Hintergrund zeichnen
                e.Graphics.FillRectangle(backBrush, e.Bounds);

                // 3. Text zeichnen
                e.Graphics.DrawString(line, lb.Font, textBrush, e.Bounds.Left + 2, e.Bounds.Top + 1);

                // 4. Fokusrechteck (optional)
                e.DrawFocusRectangle(); return;
            }

            // Fallback
            e.Graphics.DrawString(item.ToString(), lb.Font, Brushes.Black, e.Bounds.Left + 2, e.Bounds.Top + 1);
        }

        #endregion

        #region Lok-Handling (Liste, Zeichnen, Export, Manuelle Loks)

        private void UpdateNextMfxSID()
        {
            int maxSid = 0;

            foreach (var item in listBoxLoks.Items)
            {
                if (item is CANguruLok lok)
                {
                    if (!lok.IsManual) // echte mfx-Lok
                    {
                        if (lok.MfxSID > maxSid)
                            maxSid = lok.MfxSID;
                    }
                }
            }

            int nextSid = maxSid + 1;

            // UI-thread-sicher setzen
            if (UpDnnextLokAddress.InvokeRequired)
            {
                UpDnnextLokAddress.Invoke(new Action(() =>
                {
                    UpDnnextLokAddress.Value = nextSid;
                }));
            }
            else
            {
                UpDnnextLokAddress.Value = nextSid;
            }
        }

        private void RefreshLokListBox()
        {
            listBoxLoks.Items.Clear();

            listBoxLoks.Items.Add("HEADER");

            foreach (var lok in lokstorage.Loks.Values.OrderBy(l => l.Name))
                listBoxLoks.Items.Add(lok);
        }

        // OwnerDraw für Lok-ListBox
        private void listBoxLoks_DrawItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0)
                return;

            var lb = (ListBox)sender;
            var item = lb.Items[e.Index];

            e.DrawBackground();

            // Header-Zeile
            if (item is string s && s == "HEADER")
            {
                using var bg = new SolidBrush(Color.LightGray);
                e.Graphics.FillRectangle(bg, e.Bounds);

                string header = "Name                 Adr  Typ    UID";

                using var textBrush = new SolidBrush(Color.Black);
                e.Graphics.DrawString(header, lb.Font, textBrush, e.Bounds.Left + 2, e.Bounds.Top + 1);
                return;
            }


            // Normale Lok-Zeile
            if (item is CANguruLok lok)
            {
                string name = lok.Name.PadRight(20);
                string adr = lok.MfxSID.ToString().PadRight(4);
                string typ = (lok.IsManual ? lok.DecoderType : "mfx").PadRight(6);
                string uid = lok.UID.ToString("X8").PadRight(10);

                string line = $"{name} {adr} {typ} {uid}";

                using var textBrush = new SolidBrush(e.ForeColor);
                e.Graphics.DrawString(line, lb.Font, textBrush, e.Bounds.Left + 2, e.Bounds.Top + 1);
                return;
            }

            // Fallback
            e.Graphics.DrawString(item.ToString(), lb.Font, Brushes.Black, e.Bounds.Left + 2, e.Bounds.Top + 1);
        }

        // Lok-Liste (nur Loks, ohne Header) aktualisieren
        private void UpdateLokList()
        {
            listBoxLoks.Items.Clear();

            foreach (var lok in lokstorage.Loks.Values.OrderBy(l => l.Name))
                listBoxLoks.Items.Add(lok);
            UpdateNextMfxSID();
        }

        // Callback: Lok vollständig eingelesen
        private void OnLokCompleted(CANguruLok lok)
        {
            lokstorage.AddOrUpdate(lok);
            UpdateLokList();
            // mfx: read the functions right after the name (the registration ends with
            // FINISHCONFIG, give it a moment)
            if (!lok.IsManual && !BridgeIPIsNotSet())
                _ = Task.Run(async () =>
                {
                    await Task.Delay(1500);
                    UiInvoke(async () =>
                    {
                        await ReadLokFunctionsAsync(lok);
                        // Win-Digipet gets the new locomotive without pressing a button
                        await ExportLokListAsync();
                    });
                });
        }

        // Reads the functions of an mfx locomotive (on the programming track) and stores them
        // in the locomotive list; lokomotive.cs2 takes them from there. Returns a text for the user.
        private async Task<string> ReadLokFunctionsAsync(CANguruLok lok)
        {
            var programmer = EnsureCvProgrammer();
            if (programmer.Busy)
                return "Es läuft bereits eine Programmierung.";
            Log($"Lese die Funktionen von „{lok.Name}“ ...");
            var (ok, functions, message) = await programmer.ReadMfxFunctionsAsync(lok.MfxSID);
            if (!ok)
            {
                Log($"Funktionen von „{lok.Name}“ nicht gelesen: {message}");
                return message;
            }
            if (functions.Count == 0)
            {
                Log($"„{lok.Name}“ beschreibt keine Funktionen; die Lokliste bleibt unverändert.");
                return "Die Lok beschreibt keine Funktionen.";
            }
            // decoder symbol -> CS2 function type (different numbering); unknown -> no type
            lok.Funktionen = functions.Select(fn => new LokFunktion { Nr = fn.Nr, Typ = MfxSymbols.ToCs2(fn.Symbol, fn.Detail) }).ToList();
            lokstorage.AddOrUpdate(lok);
            UpdateLokList();
            string list = string.Join(", ", functions);
            Log($"Funktionen von „{lok.Name}“: {list}. Für WDP: „Lok-Liste anlegen“ drücken.");
            return $"Funktionen: {list} – in die Lokliste übernommen.";
        }

        private CvProgrammer EnsureCvProgrammer() =>
            cvProgrammer ??= new CvProgrammer(CANFrames.SysGO[2], CANFrames.SysGO[3],
                sendFrame: frame => SendCANFrame2Bridge(frame),
                trackOn: () => trackOn,
                switchTrack: on => SendCANFrame2Bridge(on ? CANFrames.SysGO : CANFrames.SysSTOPP));

        // Lok entfernen. An mfx locomotive is also logged off at the track box like the MS2 does:
        // end its cycle, release the address, increase the registration counter.
        private async void btnDelete_Click(object sender, EventArgs e)
        {
            if (listBoxLoks.SelectedItem is not CANguruLok lok)
                return;
            if (!lok.IsManual)
            {
                if (MessageBox.Show(this,
                        $"mfx-Lok „{lok.Name}“ entfernen?\r\n\r\n" +
                        "Nehmen Sie die Lok vorher vom Gleis – sonst meldet sie sich sofort wieder an.",
                        "Lok entfernen", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK)
                    return;
                if (!BridgeIPIsNotSet())
                    mfxParser.RemoveLok(lok);
            }
            lokstorage.Remove(lok.UID);
            UpdateLokList();
            await ExportLokListAsync();
        }

        // CV programming: CVs of the locomotive on the programming track, name of the
        // selected mfx locomotive. Needs the connection to the bridge (track box).
        private void OpenCvProgramming()
        {
            if (BridgeIPIsNotSet())
            {
                MessageBox.Show(this, "Bitte zuerst mit der Bridge verbinden.", "CV-Programmierung",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (listBoxLoks.SelectedItem is not CANguruLok selectedLok)
            {
                MessageBox.Show(this, "Bitte zuerst in der Lokliste die Lok auswählen, die auf dem Programmiergleis steht.",
                    "CV-Programmierung", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            using var form = new CvProgrammingForm(EnsureCvProgrammer(), selectedLok, ReadLokFunctionsAsync,
                nameChanged: lok =>
                {
                    lokstorage.AddOrUpdate(lok);
                    UpdateLokList();
                    Log($"Lokname geändert: „{lok.Name}“. Für WDP: „Lok-Liste anlegen“ drücken.");
                },
                addressChanged: (lok, oldUid) =>
                {
                    // the artificial UID of a Motorola locomotive contains the address
                    lokstorage.Remove(oldUid);
                    lokstorage.AddOrUpdate(lok);
                    UpdateLokList();
                    Log($"Adresse von „{lok.Name}“ auf {lok.MfxSID} geändert. Für WDP: „Lok-Liste anlegen“ drücken.");
                });
            form.ShowDialog(this);
        }

        // CS2-Lokliste exportieren und zur Bridge übertragen
        private async void btnLokListe_Click(object sender, EventArgs e) => await ExportLokListAsync();

        private async Task ExportLokListAsync()
        {
            if (BridgeIPIsNotSet())
                return;
            var exporter = new Cs2LokFileExporter
            {
                SessionId = CANFrames.newSubscriptionCounter,
                VersionMinor = 3
            };

            string tempFile = "lokomotive.cs2";
            var loks = lokstorage.Loks.Values.ToList();

            exporter.Export(tempFile, loks);

            await exporter.UploadLokFileToBridge(ProtocolConfig.ipString, tempFile);

            Log("Lokliste exportiert und zur Bridge übertragen.");

        }

        // Manuelle Lok hinzufügen
        private void btnAddManualLok_Click(object sender, EventArgs e)
        {
            using var dlg = new ManualLokDialog(() => EnsureCvProgrammer().DetectMmAddressAsync());

            if (dlg.ShowDialog() == DialogResult.OK)
            {
                lokstorage.AddOrUpdate(dlg.ResultLok);
                RefreshLokListBox();
            }
        }

        private void btnShowLokList_Click(object sender, EventArgs e)
        {
            Log("Lok-Liste anzeigen...");
            lokListForm.RefreshLokList(lokstorage.Loks.Values);
            lokListForm.Show();
            lokListForm.BringToFront();
        }

        #endregion

        #region CANguru-Steuerloop (Gleisbox-Start, PING, LoopTimer)

        // Gleisbox-Startprozedur
        private void proc_startGleisbox()
        {
            if (BridgeIPIsNotSet())
                return;

            SendCANFrame2Bridge(CANFrames.magicStart0);
            SendCANFrame2Bridge(CANFrames.magicStart1);
            SendCANFrame2Bridge(CANFrames.CAN_PING);
            // Spannung wird von WDP eingeschaltet
            gleisboxSearchStart = gleisboxLastWake = DateTime.Now;
            gleisboxHintShown = false;
        }

        // Until the track box has answered: wake it again every few seconds (start signal +
        // ping), so a track box switched on after connecting starts as well; after 10 s tell
        // the user. Called from aliveTimer.
        private DateTime? gleisboxSearchStart;
        private DateTime gleisboxLastWake;
        private bool gleisboxHintShown;
        private const int GleisboxWakeSeconds = 3, GleisboxHintSeconds = 10;

        private void CheckGleisbox()
        {
            if (gleisboxSearchStart == null || BridgeIPIsNotSet())
                return;
            if (mfxParser.GleisboxFound)
            {
                gleisboxSearchStart = null; // found: stop waking it
                return;
            }
            DateTime now = DateTime.Now;
            if ((now - gleisboxLastWake).TotalSeconds >= GleisboxWakeSeconds)
            {
                gleisboxLastWake = now;
                SendCANFrame2Bridge(CANFrames.magicStart0);
                SendCANFrame2Bridge(CANFrames.magicStart1);
                SendCANFrame2Bridge(CANFrames.CAN_PING);
            }
            if (!gleisboxHintShown && (now - gleisboxSearchStart.Value).TotalSeconds >= GleisboxHintSeconds)
            {
                gleisboxHintShown = true;
                Log("Die Gleisbox antwortet nicht. Hat sie Strom, und ist das CAN-Kabel zur Bridge gesteckt? " +
                    "Decoder lassen sich trotzdem einrichten; die GUI versucht es weiter.");
            }
        }

        // PING-Timer
        private void PINGtimer_Tick(object sender, EventArgs e)
        {
            if (BridgeIPIsNotSet())
                return;

            SendCANFrame2Bridge(CANFrames.CAN_PING);
        }

        // Haupt-Loop für CANguru-Steuerlogik
        private void looptimer_Tick(object sender, EventArgs e)
        {
            if (BridgeIPIsNotSet())
                return;

            switch (canguruStatus)
            {
                case enum_canguruStatus.idle:
                    // nichts zu tun
                    break;

                case enum_canguruStatus.startGleisbox:
                    proc_startGleisbox();
                    canguruStatus = enum_canguruStatus.wait4LokListe;
                    break;

                case enum_canguruStatus.wait4LokListe:
                    // hier könnte später  andere Logik folgen
                    canguruStatus = enum_canguruStatus.systemIsRunning;

                    break;
                case enum_canguruStatus.systemIsRunning:
                    looptimer.Stop();
                    break;
            }
        }

        #endregion

        #region UI-Eventhandler (Buttons, UpDowns)

        // Verbinden mit Bridge
        private void btnConnect_Click(object sender, EventArgs e)
        {
            try
            {
                btnConnect.Enabled = false;
                btnConnect.Text = "Verbinde ..."; // "Verbunden", sobald die Bridge antwortet (HandleBridgeFound)

                session.Start();

                Log(string.Empty);
                Log("Verbinde mit CANguru-Bridge ...");
            }
            catch (Exception ex)
            {
                Log("Fehler: " + ex.Message);
                btnConnect.Text = "Verbinden";
                btnConnect.Enabled = true;
            }
        }

        // Win-Digipet on this PC? Recognised by its window title (e.g. "Win-Digipet 2025.0c Small Edition").
        private static bool WinDigipetRuns()
        {
            int own = Environment.ProcessId;
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    if (p.Id == own)
                        continue;
                    if (p.MainWindowTitle.Contains("Win-Digipet", StringComparison.OrdinalIgnoreCase) ||
                        p.ProcessName.Contains("Digipet", StringComparison.OrdinalIgnoreCase))
                        return true;
                }
                catch
                {
                    // process gone or not accessible
                }
                finally
                {
                    p.Dispose();
                }
            }
            return false;
        }

        // End the program. askIfWdpRuns: warn first if Win-Digipet is still running, because
        // without the GUI the track voltage goes off and Win-Digipet cannot switch it on again.
        private void close_GUI(bool askIfWdpRuns)
        {
            if (guiClosing)
                return;
            if (askIfWdpRuns && WinDigipetRuns() &&
                MessageBox.Show(this,
                    "Win-Digipet läuft noch.\n\n" +
                    "Beim Beenden der CANguru-GUI wird die Gleisspannung abgeschaltet, und die Bridge startet neu. " +
                    "Win-Digipet kann ohne die GUI die Gleisspannung nicht wieder einschalten.\n\n" +
                    "Bitte schließen Sie zuerst Win-Digipet.\n\nDie CANguru-GUI trotzdem jetzt beenden?",
                    "CANguru-GUI beenden", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return;
            EndSession();
            Application.Exit();
        }

        // Switch off the track voltage, save the settings, tell the bridge that the session ends
        private void EndSession()
        {
            try
            {
                guiClosing = true;
                session.Stop();
                Log(".");
                Log("Programm wird beendet...");
                SendCANFrame2Bridge(CANFrames.SysSTOPP);

                lblBRIDGEStatus.Text = "Offline";
                lblBRIDGEStatus.ForeColor = Color.Red;

                // 2 Sekunden warten
                System.Threading.Thread.Sleep(2000);

                Properties.Settings.Default.newSubscriptionCounter = CANFrames.newSubscriptionCounter;
                Properties.Settings.Default.nextLokAddress = (byte)UpDnnextLokAddress.Value;
                Properties.Settings.Default.Save();
                // Sitzungsende: Bridge hält die Gleisbox an, setzt die Decoder zurück und startet neu
                BridgeLink.Instance.Send((byte)ProtocolConstants.CG2_F_SESSION, (byte)ProtocolConstants.CG2_SESSION_END,
                                         (byte)ProtocolConstants.CG2_ID_BRIDGE, null);
            }
            catch
            {
                // Ignorieren, beim Beenden nicht kritisch
            }
        }

        // Programm beenden
        private void btnExit_Click(object sender, EventArgs e)
        {
            close_GUI(askIfWdpRuns: true);
        }

        // UpDown: neuer Subscription-Counter
        private void UpDnnewSubscriptionCounter_ValueChanged(object sender, EventArgs e)
        {
            CANFrames.newSubscriptionCounter = (byte)UpDnnewSubscriptionCounter.Value;
        }

        // UpDown: nächste Lokadresse
        private void UpDnnextLokAddress_ValueChanged(object sender, EventArgs e)
        {
            CANFrames.nextLokAddress = (byte)UpDnnextLokAddress.Value;
        }
        private void ApplyNextMfxSIDToUI()
        {
            if (lokstorage == null)
                return;

            int next = lokstorage.NextMfxSID;

            // UI-thread-sicher
            if (UpDnnextLokAddress.InvokeRequired)
            {
                UpDnnextLokAddress.Invoke(new Action(() =>
                {
                    UpDnnextLokAddress.Value = next;
                }));
            }
            else
            {
                UpDnnextLokAddress.Value = next;
            }
        }

        // "mfx-Lok suchen": the track box searches the track for mfx locomotives not yet registered
        private void btnCANguruLoks_Click_1(object sender, EventArgs e)
        {
            if (BridgeIPIsNotSet())
                return;
            listBoxMFX.Clear();
            mfxParser.StartSearch();
        }

        // the registration counter changed (an mfx locomotive was removed): save it at once
        private void OnCounterChanged(byte counter)
        {
            Properties.Settings.Default.newSubscriptionCounter = counter;
            Properties.Settings.Default.Save();
            UiInvoke(() => UpDnnewSubscriptionCounter.Value =
                Math.Clamp(counter, UpDnnewSubscriptionCounter.Minimum, UpDnnewSubscriptionCounter.Maximum));
        }

        // STOPP-Timer: System GO nach kurzer Zeit
        private void STOPP_Timer_Tick(object sender, EventArgs e)
        {
            SendCANFrame2Bridge(CANFrames.SysGO);
            STOPP_Timer.Enabled = false;
        }

        #endregion

        #region Parser-Callbacks und Logging

        // Parser: nächste Lok-ID
        private void OnincnextLocid(byte val)
        {
            CANFrames.nextLokAddress++;
            UpDnnextLokAddress.Value = CANFrames.nextLokAddress;
        }

        // Parser: bisherige Adresse einer bereits bekannten mfx-Lok (null = neue Lok)
        private byte? FindKnownMfxSid(uint uid)
        {
            if (lokstorage != null &&
                lokstorage.Loks.TryGetValue(uid, out var lok) &&
                !lok.IsManual && lok.MfxSID != 0)
                return lok.MfxSID;
            return null;
        }

        // another mfx locomotive (not uid) with this address, otherwise null
        private string? FindMfxSidOwner(byte sid, uint uid)
        {
            var other = lokstorage?.Loks.Values.FirstOrDefault(l => !l.IsManual && l.MfxSID == sid && l.UID != uid);
            return other == null ? null : (string.IsNullOrWhiteSpace(other.Name) ? $"UID {other.UID:X8}" : other.Name);
        }

        // The Mobile Station gave an address that another locomotive already has (it does not
        // know the locomotives the GUI registered without it). Both would drive on this address.
        private void OnMfxAddressConflict(uint uid, byte sid, string owner)
        {
            string text = $"Achtung: Die Mobile Station hat der mfx-Lok {uid:X8} die Adresse {sid} gegeben. " +
                          $"Diese Adresse hat in der CANguru-GUI schon die Lok »{owner}«.";
            Log(text);
            // not modal for the caller (timer thread): show it later on the UI thread
            BeginInvoke(new Action(() => MessageBox.Show(this,
                text + "\n\nStehen beide Loks auf dem Gleis, fahren sie gemeinsam, wenn Adresse " + sid + " gesteuert wird.\n\n" +
                "Abhilfe: Eine der beiden Loks in der GUI (»Lok entfernen«) und an der Mobile Station löschen " +
                "und neu anmelden – neue mfx-Loks immer mit derselben Zentrale anmelden, also immer mit " +
                "oder immer ohne Mobile Station.",
                "Doppelte Lokadresse", MessageBoxButtons.OK, MessageBoxIcon.Warning)));
        }

        // Parser: Log-Meldung
        public void OnParserLog(string msg)
        {
            Log(msg);
        }

        // Parser: CAN-Frame soll gesendet werden
        private void OnSendFrameRequested(byte[] data)
        {
            if (BridgeIPIsNotSet())
                return;

            SendCANFrame2Bridge(data);
        }

        // Text ins Log-Fenster schreiben
        public void Log(string text)
        {
            Invoke(new Action(() =>
            {
                tbMessages.AppendText(text + "\r\n");
            }));
        }

        #endregion

        #region Utility-Methoden (Thread-Sicherheit, Senden)

        // Thread-sicherer UI-Aufruf
        private void UiInvoke(Action action)
        {
            if (InvokeRequired)
                BeginInvoke(action);
            else
                action();
        }

        #endregion
        private void BtnStopGo_StopClicked(object sender, EventArgs e)
        {
            Log("Stopp gedrückt");
            SendCANFrame2Bridge(CANFrames.SysSTOPP);
            //    btnStopGo.PerformClick();
        }

        private void BtnStopGo_GoClicked(object sender, EventArgs e)
        {
            Log("GO gedrückt");
            SendCANFrame2Bridge(CANFrames.SysGO);
            //   btnStopGo.PerformClick();
        }

        private async void showDecoderList_Click(object sender, EventArgs e)
        {
            Log("Decoder-Liste anzeigen...");

            // 1. Live-Werte holen
            foreach (var dec in decoders.All())
            {
                // 2. Decoder Zeit geben, sich zu initialisieren
                await Task.Delay(150);
                dec.UpdateFromDecoder();
            }

            // 3. ListView neu aufbauen
            decoderListForm.LoadDecoderList();

            // 4. Anzeigen
            decoderListForm.Show();
        }
    }
}
