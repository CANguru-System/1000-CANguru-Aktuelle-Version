using System;
using System.IO;
using System.Text.Json;

namespace DxfSegmenter.Core
{
    // ---------------------------------------------------------
    // EINSTELLUNGEN
    //
    // Alle Längen in Millimetern. Die Werte werden unter
    // %AppData%\DxfSegmenter\einstellungen.json gespeichert.
    // ---------------------------------------------------------
    public class SegmenterSettings
    {
        // Bauraum des Lasercutters (eine Kachel).
        public double KachelBreite { get; set; } = 410.0;
        public double KachelHoehe { get; set; } = 400.0;

        // Freier Rand an den Kachelkanten.
        public double Randabstand { get; set; } = 5.0;

        // Mindestabstand zwischen zwei Teilen auf einer Kachel.
        public double Teileabstand { get; set; } = 3.0;

        // Größte Segmentlänge; 0 = durch die Kachel begrenzt.
        public double MaxSegmentLaenge { get; set; } = 0.0;

        // Trassenbreite; 0 = automatisch aus dem DXF ermitteln.
        public double TrassenBreite { get; set; } = 0.0;

        // Lücken zwischen benachbarten Trassen schließen.
        public bool LueckenSchliessen { get; set; } = true;
        public double MaxLuecke { get; set; } = 10.0;

        // Überlappende Trassen nur bei passender Höhe vereinigen.
        public bool HoehenBeruecksichtigen { get; set; } = true;
        public double HoehenToleranz { get; set; } = 10.0;

        // Farben (AutoCAD-Farbindex) der WinTrack-Elemente.
        public int TrassenFarbe { get; set; } = 16;
        public int GleisFarbe { get; set; } = 250;
        public int HoehenFarbe { get; set; } = 230;

        // Schwalbenschwanz-Doppelverbinder an den Stoßstellen.
        // Länge quer zur Fuge (beide Hälften), Breite an der Taille
        // (in der Fuge) und an den Enden.
        public bool VerbinderErzeugen { get; set; } = true;
        public double VerbinderLaenge { get; set; } = 40.0;
        public double VerbinderBreiteTaille { get; set; } = 12.0;
        public double VerbinderBreiteEnde { get; set; } = 22.0;

        // Das Verbinderstück wird ringsum um die Hälfte kleiner
        // geschnitten; ggf. zusätzlich zur Schnittfugenkorrektur
        // der Lasersoftware.
        public double VerbinderSpiel { get; set; } = 0.1;

        // Mindestens so viel Holz bleibt um die Aussparung stehen.
        public double VerbinderMindeststeg { get; set; } = 5.0;

        // Export
        public bool NummernGravieren { get; set; } = true;
        public double SchriftHoehe { get; set; } = 8.0;
        public bool KachelrahmenExportieren { get; set; } = false;

        public double NutzBreite => KachelBreite - 2.0 * Randabstand;
        public double NutzHoehe => KachelHoehe - 2.0 * Randabstand;

        public SegmenterSettings Clone() => (SegmenterSettings)MemberwiseClone();

        // ---------------------------------------------------------
        // LADEN / SPEICHERN
        // ---------------------------------------------------------
        private static string SettingsPath =>
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "DxfSegmenter",
                "einstellungen.json");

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
