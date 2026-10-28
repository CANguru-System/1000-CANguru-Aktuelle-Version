using System;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;

namespace DxfSegmenter
{
    /// <summary>
    /// Short user guide ("Hilfe → Bedienung", F1).
    /// </summary>
    /// <remarks>
    /// Non-modal, resizable window so it can stay open next to the program.
    /// The text is German like the rest of the UI. It is built from simple
    /// markup lines (see <see cref="Inhalt"/>) and rendered into a read-only
    /// RichTextBox: "# " = heading, "- " = bullet, "1. " = numbered step,
    /// "Taste | Wirkung" = key table row, anything else = paragraph.
    /// </remarks>
    public class HilfeDialog : Form
    {
        private static HilfeDialog? _offen;

        private readonly RichTextBox _text;

        /// <summary>Shows the help window, or brings an already open one to the front.</summary>
        public static void Zeige(IWin32Window besitzer)
        {
            if (_offen == null || _offen.IsDisposed)
            {
                _offen = new HilfeDialog();
                _offen.Show(besitzer);
            }
            else
            {
                if (_offen.WindowState == FormWindowState.Minimized)
                    _offen.WindowState = FormWindowState.Normal;
                _offen.Activate();
            }
        }

        private HilfeDialog()
        {
            Text = "Hilfe – Bedienung des DXF Segmenters";
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(760, 820);
            MinimumSize = new Size(480, 400);
            ShowInTaskbar = false;
            KeyPreview = true;

            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("DxfSegmenter.ico"))
            {
                if (stream != null)
                    Icon = new Icon(stream);
            }

            _text = new RichTextBox
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                BorderStyle = BorderStyle.None,
                BackColor = Color.White,
                DetectUrls = false,
                ScrollBars = RichTextBoxScrollBars.Vertical,
                Font = new Font("Segoe UI", 10f)
            };

            var rand = new Panel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(18, 12, 12, 8),
                BackColor = Color.White
            };
            rand.Controls.Add(_text);

            var schliessen = new Button
            {
                Text = "Schließen",
                AutoSize = true,
                Anchor = AnchorStyles.Right | AnchorStyles.Bottom
            };
            schliessen.Click += (_, _) => Close();

            var fuss = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom,
                FlowDirection = FlowDirection.RightToLeft,
                AutoSize = true,
                Padding = new Padding(8)
            };
            fuss.Controls.Add(schliessen);

            Controls.Add(rand);
            Controls.Add(fuss);
            CancelButton = schliessen;

            Schreibe();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);

            // F1 again or Escape closes the window.
            if (e.KeyCode == Keys.F1)
                Close();
        }

        // ---------------------------------------------------------
        // RENDERING OF THE SIMPLE MARKUP
        // ---------------------------------------------------------
        private void Schreibe()
        {
            var basis = _text.Font;
            using var titel = new Font(basis.FontFamily, 16f, FontStyle.Bold);
            using var ueberschrift = new Font(basis.FontFamily, 12f, FontStyle.Bold);
            using var fett = new Font(basis, FontStyle.Bold);
            var akzent = Color.FromArgb(122, 74, 30);

            void Anhaengen(string text, Font font, Color farbe, int einzug = 0, int haengend = 0)
            {
                _text.SelectionStart = _text.TextLength;
                _text.SelectionFont = font;
                _text.SelectionColor = farbe;
                _text.SelectionIndent = einzug;
                _text.SelectionHangingIndent = haengend;
                _text.AppendText(text);
            }

            Anhaengen("DXF Segmenter – Kurzanleitung\n", titel, akzent);

            foreach (string zeile in Inhalt)
            {
                if (zeile.StartsWith("# "))
                {
                    Anhaengen("\n" + zeile[2..] + "\n", ueberschrift, akzent);
                }
                else if (zeile.StartsWith("- "))
                {
                    Anhaengen("•  " + zeile[2..] + "\n", basis, Color.Black, 12, 16);
                }
                else if (zeile.Length > 2 && char.IsDigit(zeile[0]) && zeile[1] == '.')
                {
                    // Numbered step "1. …": number in bold, hanging indent like a bullet.
                    Anhaengen(zeile[..2] + "  ", fett, Color.Black, 12, 18);
                    Anhaengen(zeile[2..].TrimStart() + "\n", basis, Color.Black, 12, 18);
                }
                else if (zeile.Contains(" | "))
                {
                    // Key table row: key in bold, description after a tab.
                    var teile = zeile.Split(" | ", 2);
                    _text.SelectionTabs = new[] { 210 };
                    Anhaengen(teile[0], fett, Color.Black, 12);
                    Anhaengen("\t" + teile[1] + "\n", basis, Color.Black, 12);
                }
                else if (zeile.Length == 0)
                {
                    Anhaengen("\n", basis, Color.Black);
                }
                else
                {
                    Anhaengen(zeile + "\n", basis, Color.Black);
                }
            }

            _text.SelectionStart = 0;
            _text.ScrollToCaret();
        }

        // ---------------------------------------------------------
        // HELP TEXT
        // ---------------------------------------------------------
        private static readonly string[] Inhalt =
        {
            "Das Programm zerlegt die Trassen eines WinTrack-Gleisplans in Teile, die in den Bauraum eines Lasercutters passen, verbindet sie mit Schwalbenschwänzen, verteilt sie auf Laserplatten („Kacheln“) und gibt je Platte eine DXF-Datei zum Schneiden aus.",

            "# Ablauf in fünf Schritten",
            "1. Gleisplan in WinTrack als DXF-Datei exportieren.",
            "2. Datei → DXF öffnen (Strg+O). Der Plan erscheint, die Trassen werden sofort erkannt und grün hinterlegt.",
            "3. Segmentierung → Einstellungen: vor allem den Bauraum des eigenen Lasers prüfen (Vorgabe 410 × 400 mm).",
            "4. Segmentierung → Segmentieren und anordnen (F5). Danach wechselt das Programm zur Registerkarte „Kacheln“.",
            "5. Datei → Kacheln als DXF exportieren (Strg+E). Je Kachel entsteht eine Datei „Name_Kachel01.dxf“ usw.",

            "# Registerkarte „Gleisplan“",
            "Zeigt den eingelesenen Plan: Trassenränder rot (gepunktet = verdeckte Strecke), Gleise grau, Höhenmarken blau. Nach dem Segmentieren sind die Teile farbig mit ihrer Nummer dargestellt, die braunen Schwalbenschwänze verbinden benachbarte Teile.",
            "- Ein Klick auf ein Teil wählt es aus; die Infozeile oben nennt Fläche, Höhe und Kachel. Die Auswahl wird auch in der Kachelansicht markiert.",
            "- Über das Menü „Ansicht“ lassen sich Trassenfläche, Segmente, Mittellinien und Höhenmarken ein- und ausblenden.",

            "# Registerkarte „Kacheln“",
            "Zeigt alle Laserplatten mit den darauf verteilten Teilen. Die gestrichelte Linie markiert den Nutzbereich (Kachel abzüglich Randabstand).",
            "- Teile lassen sich mit der Maus verschieben – auch auf eine andere Kachel oder auf die leere „Neue Kachel“.",
            "- Rot umrandete Teile überlappen ein anderes Teil (einschließlich Teileabstand) oder ragen aus dem Nutzbereich. Vor dem Export beheben.",
            "- Segmentierung → Nur neu anordnen (F6) verteilt alle Teile neu, z. B. nach Änderungen per Hand.",
            "- Rechtsklick auf ein Teil: um 90° drehen oder auf eine neue Kachel legen.",

            "# Moosgummi (Trittschalldämmung)",
            "Zwischen Trasse und Gleis kommt ein dünner Streifen Moosgummi, der den Fahrschall dämpft. Das Programm plant ihn gleich mit: einen Streifen (Vorgabe 50 mm breit) mittig unter jedem Gleis, an Weichen und Kreuzungen zu einem passenden Weichenstück verschmolzen.",
            "- Beim Segmentieren (F5) werden die Moosgummiteile mitberechnet und in der Registerkarte „Moosgummi“ auf eigenen Kacheln angeordnet. Sie tragen die Nummern M1, M2, … und haben glatte Enden ohne Schwalbenschwanz.",
            "- Die Stöße des Moosgummis werden unabhängig vom Holz gesetzt und liegen deshalb meist versetzt zu den Holzstößen.",
            "- Auf jedes Holzteil kommen zwei feine Hilfslinien (Layer HILFSLINIEN), zwischen die der Moosgummistreifen geklebt wird. In der Lasersoftware als schwache Linie oder Gravur einstellen – nicht schneiden!",
            "- Moosgummi → Einstellungen Moosgummi: Streifenbreite, Kachelgröße, Ränder, Nummern und ob Hilfslinien gesetzt werden. Danach wird nur der Moosgummi neu berechnet, die Holzteile bleiben.",
            "- Moosgummi → Moosgummi-Kacheln als DXF exportieren erzeugt „Name_Moosgummi_Kachel01.dxf“ usw., Moosgummi → Montageplan Moosgummi als PDF zeigt alle Moosgummiteile über den Holztrassen.",
            "- Ansicht → Moosgummi im Gleisplan blendet die Moosgummiteile gestrichelt über den Holzteilen ein.",
            "- Achtung: Nur Moosgummi aus EVA oder PE (Polyethylen) lasern. PVC und Neopren setzen beim Lasern giftiges Chlorgas frei und greifen den Laser an.",

            "# Lupe",
            "Bei großen Plänen werden Einzelheiten klein. Ansicht → Lupe (Strg+L) blendet eine runde Lupe ein, die dem Mauszeiger folgt und die Stelle darunter vergrößert zeigt – in beiden Registerkarten. Umschalt+Mausrad ändert die Vergrößerung (1,5- bis 10-fach).",

            "# Maus und Tastatur",
            "Mausrad | Vergrößern / verkleinern um den Mauszeiger",
            "Mittlere Maustaste | Ansicht verschieben",
            "Doppelklick | Ganze Zeichnung ins Fenster einpassen",
            "Linke Maustaste ziehen | Teil verschieben (Kacheln); auf freier Fläche: Ansicht verschieben",
            "Strg + Mausrad | Gewähltes Teil um 5° drehen (Kacheln)",
            "Strg + Umschalt + Mausrad | Gewähltes Teil um 1° drehen (Kacheln)",
            "R  /  Umschalt + R | Gewähltes Teil um +90° / −90° drehen (Kacheln)",
            "Umschalt + Mausrad | Vergrößerung der Lupe ändern",
            "Strg+O | DXF öffnen",
            "F5 | Segmentieren und anordnen",
            "F6 | Nur neu anordnen",
            "Strg+E | Kacheln als DXF exportieren",
            "Strg+P | Montageplan als PDF exportieren",
            "F7 | Moosgummi neu berechnen",
            "Strg+Umschalt+E | Moosgummi-Kacheln als DXF exportieren",
            "Strg+Umschalt+P | Montageplan Moosgummi als PDF exportieren",
            "Strg+L | Lupe ein/aus",
            "F1 | Diese Hilfe öffnen / schließen",

            "# Wichtige Einstellungen",
            "- Kachelbreite und -höhe: Bauraum Ihres Lasers.",
            "- Randabstand und Teileabstand: freier Rand an der Platte bzw. Mindestabstand zwischen zwei Teilen.",
            "- Trassenbreite: 0 = automatisch aus dem DXF ermitteln.",
            "- Lücken schließen: parallele Trassen (z. B. im Bahnhof) werden zu einem Brett zusammengefasst.",
            "- Höhen berücksichtigen: übereinanderliegende Trassen (Brücken, Rampen) bleiben getrennte Teile.",
            "- Verbinder: Maße des Schwalbenschwanzes; „Spiel“ macht das Verbinderstück etwas kleiner, damit es sich einsetzen lässt.",
            "Die Einstellungen werden gespeichert und stehen beim nächsten Start wieder zur Verfügung. Nach einer Änderung neu segmentieren (F5).",

            "# Export und Laser",
            "- Die Kacheldateien enthalten den Layer SCHNITT (Konturen zum Schneiden), GRAVUR (Teilenummern zum Gravieren) und bei Holzteilen HILFSLINIEN (Klebelinien für den Moosgummi, nur leicht gravieren).",
            "- In der Lasersoftware SCHNITT als Schnitt und GRAVUR als schwache Linie oder Gravur einstellen; die Einheit ist Millimeter.",
            "- Datei → Montageplan als DXF exportieren liefert alle nummerierten Teile an ihrer Einbaulage – als Vorlage für den Zusammenbau.",
            "- Datei → Montageplan als PDF exportieren (Strg+P) erzeugt dasselbe als druckfertige DIN-A4-Seite; unter jeder Segmentnummer steht die Kachel, auf der das Teil liegt (z. B. „K3“).",
            "- Vor der ganzen Anlage ein Probestück schneiden (zwei Teile mit einem Verbinder) und bei Bedarf das Spiel anpassen.",

            "# Wenn etwas nicht stimmt",
            "- „Keine Trassen erkannt“: In den Einstellungen die DXF-Farben prüfen (WinTrack: Trasse 16, Gleis 250, Höhenmarken 230).",
            "- Ein Hinweis-Symbol in der Statusleiste bedeutet, dass das Programm Auffälligkeiten gefunden hat, z. B. Trassen, die sich bei sehr geringem Höhenunterschied überlappen. Ein Klick darauf (oder Ansicht → Hinweise) zeigt die Einzelheiten.",
            "- Ein Teil passt auf keine Kachel: Die Hinweise nennen die Segmentnummern und Maße der betroffenen Teile; im Gleisplan sind sie rot schraffiert. Sind Teile breiter als die Kachel (typisch bei großen Bahnhöfen mit vielen parallelen Gleisen), „Lücken zwischen Trassen schließen“ ausschalten; sonst Bauraum und Randabstand prüfen.",
            "- Fehlt an einer Stoßstelle ein Verbinder, nennen die Hinweise die beiden Segmentnummern (z. B. „12/13“).",
        };
    }
}
