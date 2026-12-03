using System;
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DxfSegmenter
{
    /// <summary>
    /// "About" dialog: program name, version and icon.
    /// </summary>
    /// <remarks>
    /// All values come from the assembly attributes generated from the
    /// project file (Product, Version, Description, Copyright), so the
    /// version only needs to be maintained in DxfSegmenter.csproj.
    /// </remarks>
    public class InfoDialog : Form
    {
        public InfoDialog()
        {
            var assembly = typeof(InfoDialog).Assembly;

            string produkt = assembly.GetCustomAttribute<AssemblyProductAttribute>()?.Product ?? "DXF Segmenter";
            string beschreibung = assembly.GetCustomAttribute<AssemblyDescriptionAttribute>()?.Description ?? string.Empty;
            string copyright = assembly.GetCustomAttribute<AssemblyCopyrightAttribute>()?.Copyright ?? string.Empty;
            Version version = assembly.GetName().Version ?? new Version(1, 0, 0);

            Text = $"Info über {produkt}";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(16);

            var layout = new TableLayoutPanel
            {
                ColumnCount = 2,
                AutoSize = true,
                Dock = DockStyle.Fill
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            // Program icon in high resolution (256 px frame of the embedded .ico).
            var bild = new PictureBox
            {
                Size = new Size(128, 128),
                SizeMode = PictureBoxSizeMode.Zoom,
                Margin = new Padding(0, 0, 20, 0)
            };

            using (var stream = assembly.GetManifestResourceStream("DxfSegmenter.ico"))
            {
                if (stream != null)
                {
                    using var icon = new Icon(stream, 256, 256);
                    bild.Image = icon.ToBitmap();
                    Icon = new Icon(icon, 32, 32);
                }
            }

            layout.Controls.Add(bild, 0, 0);
            layout.SetRowSpan(bild, 2);

            var texte = new FlowLayoutPanel
            {
                FlowDirection = FlowDirection.TopDown,
                AutoSize = true,
                WrapContents = false,
                Margin = new Padding(0, 8, 0, 0)
            };

            texte.Controls.Add(new Label
            {
                Text = produkt,
                AutoSize = true,
                Font = new Font(Font.FontFamily, 16f, FontStyle.Bold),
                Margin = new Padding(0, 0, 0, 4)
            });

            texte.Controls.Add(new Label
            {
                Text = $"Version {version.Major}.{version.Minor}.{version.Build}",
                AutoSize = true,
                Font = new Font(Font.FontFamily, 10f),
                Margin = new Padding(0, 0, 0, 12)
            });

            texte.Controls.Add(new Label
            {
                Text = beschreibung,
                AutoSize = true,
                MaximumSize = new Size(320, 0),
                Margin = new Padding(0, 0, 0, 12)
            });

            texte.Controls.Add(new Label
            {
                Text = $"{copyright}\n{RuntimeInformation.FrameworkDescription}",
                AutoSize = true,
                ForeColor = SystemColors.GrayText
            });

            layout.Controls.Add(texte, 1, 0);

            var ok = new Button
            {
                Text = "OK",
                DialogResult = DialogResult.OK,
                AutoSize = true,
                Anchor = AnchorStyles.Right,
                Margin = new Padding(0, 16, 0, 0)
            };

            layout.Controls.Add(ok, 1, 1);

            Controls.Add(layout);
            AcceptButton = ok;
            CancelButton = ok;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                foreach (Control c in Controls)
                    DisposeBilder(c);
            }

            base.Dispose(disposing);
        }

        private static void DisposeBilder(Control control)
        {
            if (control is PictureBox { Image: not null } pb)
                pb.Image.Dispose();

            foreach (Control kind in control.Controls)
                DisposeBilder(kind);
        }
    }
}
