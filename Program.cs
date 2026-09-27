using System;
using System.Windows.Forms;

namespace DxfSegmenter
{
    /// <summary>Application entry point.</summary>
    static class Program
    {
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.Run(new MainForm());
        }
    }
}
