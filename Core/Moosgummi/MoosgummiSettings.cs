using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DxfSegmenter.Core.Moosgummi
{
    /// <summary>
    /// Parameters of the foam rubber layer ("Moosgummi") that is glued
    /// between roadbed and track to damp the noise.
    /// </summary>
    /// <remarks>
    /// All lengths are in millimetres. The values are kept separate from the
    /// roadbed settings and persisted as JSON in
    /// %AppData%\DxfSegmenter\moosgummi.json.
    /// </remarks>
    public class MoosgummiSettings
    {
        /// <summary>Compute the foam rubber pieces together with the roadbed pieces (F5).</summary>
        public bool Erzeugen { get; set; } = true;

        /// <summary>Width of the foam rubber strip, centred on the track.</summary>
        public double StreifenBreite { get; set; } = 50.0;

        /// <summary>Engrave the strip edges on the roadbed pieces as guide lines for gluing.</summary>
        public bool HilfslinienAufHolz { get; set; } = true;

        // ---------------------------------------------------------
        // SHEET (laser cutter work area for the foam rubber)
        // ---------------------------------------------------------

        public double PlattenBreite { get; set; } = 410.0;

        public double PlattenHoehe { get; set; } = 400.0;

        public double Randabstand { get; set; } = 5.0;

        public double Teileabstand { get; set; } = 3.0;

        /// <summary>Maximum piece length; 0 = limited by the sheet only.</summary>
        public double MaxSegmentLaenge { get; set; } = 0.0;

        // ---------------------------------------------------------
        // EXPORT
        // ---------------------------------------------------------

        /// <summary>Engrave the piece numbers ("M12") on the foam rubber.</summary>
        public bool NummernGravieren { get; set; } = true;

        public double SchriftHoehe { get; set; } = 6.0;

        [JsonIgnore]
        public double NutzBreite => PlattenBreite - 2.0 * Randabstand;

        [JsonIgnore]
        public double NutzHoehe => PlattenHoehe - 2.0 * Randabstand;

        public MoosgummiSettings Clone() => (MoosgummiSettings)MemberwiseClone();

        /// <summary>
        /// Settings for the shared segmentation, nesting and export code:
        /// the roadbed settings with the foam sheet, without connectors and
        /// without gap closing.
        /// </summary>
        public SegmenterSettings AlsSegmenterSettings(SegmenterSettings holz)
        {
            var s = holz.Clone();
            s.KachelBreite = PlattenBreite;
            s.KachelHoehe = PlattenHoehe;
            s.Randabstand = Randabstand;
            s.Teileabstand = Teileabstand;
            s.MaxSegmentLaenge = MaxSegmentLaenge;
            s.TrassenBreite = StreifenBreite;
            s.LueckenSchliessen = false;
            s.VerbinderErzeugen = false;
            s.NummernGravieren = NummernGravieren;
            s.SchriftHoehe = SchriftHoehe;
            return s;
        }

        // ---------------------------------------------------------
        // LOAD / SAVE
        // ---------------------------------------------------------
        private static string SettingsPath =>
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "DxfSegmenter",
                "moosgummi.json");

        /// <summary>Loads the saved settings, or returns the defaults if none exist or the file is unreadable.</summary>
        public static MoosgummiSettings Load()
        {
            try
            {
                if (File.Exists(SettingsPath))
                {
                    var loaded = JsonSerializer.Deserialize<MoosgummiSettings>(File.ReadAllText(SettingsPath));
                    if (loaded != null)
                        return loaded;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Moosgummi-Einstellungen nicht lesbar: {ex.Message}");
            }

            return new MoosgummiSettings();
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
                System.Diagnostics.Debug.WriteLine($"Moosgummi-Einstellungen nicht speicherbar: {ex.Message}");
            }
        }
    }
}
