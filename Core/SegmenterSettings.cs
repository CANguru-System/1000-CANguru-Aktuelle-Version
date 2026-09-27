using System;
using System.IO;
using System.Text.Json;

namespace DxfSegmenter.Core
{
    /// <summary>
    /// All user-adjustable parameters of the segmenter.
    /// </summary>
    /// <remarks>
    /// All lengths are in millimetres. The values are persisted as JSON in
    /// %AppData%\DxfSegmenter\einstellungen.json and edited via the
    /// settings dialog.
    /// </remarks>
    public class SegmenterSettings
    {
        // ---------------------------------------------------------
        // TILE (laser cutter work area)
        // ---------------------------------------------------------

        /// <summary>Width of one tile, i.e. the laser cutter work area.</summary>
        public double KachelBreite { get; set; } = 410.0;

        /// <summary>Height (depth) of one tile.</summary>
        public double KachelHoehe { get; set; } = 400.0;

        /// <summary>Free margin along the tile edges.</summary>
        public double Randabstand { get; set; } = 5.0;

        /// <summary>Minimum gap between two parts on a tile.</summary>
        public double Teileabstand { get; set; } = 3.0;

        /// <summary>Maximum segment length; 0 = limited by the tile only.</summary>
        public double MaxSegmentLaenge { get; set; } = 0.0;

        // ---------------------------------------------------------
        // ROADBED (German: "Trasse")
        // ---------------------------------------------------------

        /// <summary>Roadbed width; 0 = detect automatically from the DXF.</summary>
        public double TrassenBreite { get; set; } = 0.0;

        /// <summary>Close small gaps between neighbouring roadbeds (e.g. parallel station tracks).</summary>
        public bool LueckenSchliessen { get; set; } = true;

        /// <summary>Largest gap that is closed.</summary>
        public double MaxLuecke { get; set; } = 10.0;

        /// <summary>Merge overlapping roadbeds only if their heights match.</summary>
        public bool HoehenBeruecksichtigen { get; set; } = true;

        /// <summary>Largest height difference of overlapping roadbeds that are still merged.</summary>
        public double HoehenToleranz { get; set; } = 10.0;

        // ---------------------------------------------------------
        // DXF COLOURS (AutoCAD colour index) USED BY WINTRACK
        // ---------------------------------------------------------

        /// <summary>Colour of the roadbed edge lines.</summary>
        public int TrassenFarbe { get; set; } = 16;

        /// <summary>Colour of the track outlines.</summary>
        public int GleisFarbe { get; set; } = 250;

        /// <summary>Colour of the height markers (text + "T" symbol).</summary>
        public int HoehenFarbe { get; set; } = 230;

        // ---------------------------------------------------------
        // DOVETAIL CONNECTORS AT THE JOINTS
        // ---------------------------------------------------------

        /// <summary>Create double-dovetail ("butterfly") connectors at all joints.</summary>
        public bool VerbinderErzeugen { get; set; } = true;

        /// <summary>Total length across the joint (both halves).</summary>
        public double VerbinderLaenge { get; set; } = 40.0;

        /// <summary>Width at the waist, which lies in the joint.</summary>
        public double VerbinderBreiteTaille { get; set; } = 12.0;

        /// <summary>Width at both ends; must be larger than the waist.</summary>
        public double VerbinderBreiteEnde { get; set; } = 22.0;

        /// <summary>
        /// Clearance: the connector piece is cut smaller by half this value on
        /// every side, in addition to any kerf compensation of the laser software.
        /// </summary>
        public double VerbinderSpiel { get; set; } = 0.1;

        /// <summary>Minimum amount of wood that must remain around a connector pocket.</summary>
        public double VerbinderMindeststeg { get; set; } = 5.0;

        // ---------------------------------------------------------
        // EXPORT
        // ---------------------------------------------------------

        /// <summary>Engrave the segment numbers (layer GRAVUR).</summary>
        public bool NummernGravieren { get; set; } = true;

        /// <summary>Maximum height of the engraved numbers.</summary>
        public double SchriftHoehe { get; set; } = 8.0;

        /// <summary>Also export the tile frame (layer KACHEL, must not be cut).</summary>
        public bool KachelrahmenExportieren { get; set; } = false;

        /// <summary>Usable tile width (tile width minus both margins).</summary>
        public double NutzBreite => KachelBreite - 2.0 * Randabstand;

        /// <summary>Usable tile height (tile height minus both margins).</summary>
        public double NutzHoehe => KachelHoehe - 2.0 * Randabstand;

        public SegmenterSettings Clone() => (SegmenterSettings)MemberwiseClone();

        // ---------------------------------------------------------
        // LOAD / SAVE
        // ---------------------------------------------------------
        private static string SettingsPath =>
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "DxfSegmenter",
                "einstellungen.json");

        /// <summary>Loads the saved settings, or returns the defaults if none exist or the file is unreadable.</summary>
        public static SegmenterSettings Load()
        {
            try
            {
                if (File.Exists(SettingsPath))
                {
                    var loaded = JsonSerializer.Deserialize<SegmenterSettings>(
                        File.ReadAllText(SettingsPath));

                    if (loaded != null)
                        return loaded;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Einstellungen nicht lesbar: {ex.Message}");
            }

            return new SegmenterSettings();
        }

        /// <summary>Saves the settings; failures are only logged, never thrown.</summary>
        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
                File.WriteAllText(
                    SettingsPath,
                    JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Einstellungen nicht speicherbar: {ex.Message}");
            }
        }
    }
}
