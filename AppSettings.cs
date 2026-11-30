using System.Text.Json;
using System.IO;

namespace MonoDrop;

public sealed class AppSettings
{
    public string OutputDirectory { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
    public bool AudioOnly { get; set; } = true;
    public string VideoFormat { get; set; } = "Original";
    public string AudioFormat { get; set; } = "MP3";
    public string VideoQuality { get; set; } = "Melhor disponível";
    public string AudioQuality { get; set; } = "Melhor";
    public string NameStyle { get; set; } = "Título";
    public bool Playlist { get; set; }
    public bool CoverArt { get; set; }

    private static string SettingsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MonoDrop", "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath)) ?? new();
        }
        catch (Exception) { }
        return new();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(this));
        }
        catch (Exception) { }
    }
}
