using System.Text.Json;

internal static class ScanProcessingSettings
{
    private static readonly object Sync = new();
    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "RegularizaFarma", "Scanner", "image-processing.json");
    private static bool _enabled = Read();
    public static bool Enabled { get { lock (Sync) return _enabled; } }
    public static object SetEnabled(bool enabled)
    {
        lock (Sync)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            string temporary = SettingsPath + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(new { enabled }));
            File.Move(temporary, SettingsPath, true);
            _enabled = enabled;
            return new { enabled };
        }
    }
    private static bool Read()
    {
        try { using var document = JsonDocument.Parse(File.ReadAllText(SettingsPath)); return document.RootElement.GetProperty("enabled").GetBoolean(); }
        catch { return true; }
    }
}
