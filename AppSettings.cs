using System.Text.Json;
using System.IO;

namespace MonoDrop;

public sealed class AppSettings
{
    private const int CurrentSchemaVersion = 2;

    public static string? LastWarning { get; private set; }
    public string OutputDirectory { get; set; } = DownloadsFolder.GetPath();
    public bool UseSystemDownloads { get; set; } = true;
    public bool AudioOnly { get; set; } = true;
    public string VideoFormat { get; set; } = "Original";
    public string AudioFormat { get; set; } = "MP3";
    public string VideoQuality { get; set; } = "Melhor disponível";
    public string AudioQuality { get; set; } = "Melhor";
    public string NameStyle { get; set; } = "Título";
    public bool Playlist { get; set; }
    public bool CoverArt { get; set; }
    public bool AnimateBackground { get; set; } = true;
    public string Language { get; set; } = Localization.English;
    public int? SchemaVersion { get; set; }
    internal static string? SettingsPathOverride { get; set; }
    private static string SettingsPath => SettingsPathOverride ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MonoDrop", "settings.json");

    public static AppSettings Load() => LoadFrom(SettingsPath);

    public static AppSettings LoadFrom(string path) => LoadFrom(path, DownloadsFolder.GetPath());

    internal static AppSettings LoadFrom(string path, string systemDownloads)
    {
        LastWarning = null;
        try
        {
            if (File.Exists(path))
            {
                var json = File.ReadAllText(path);
                var settings = JsonSerializer.Deserialize<AppSettings>(json) ?? new();
                var migrate = settings.SchemaVersion is null;
                var upgrade = settings.SchemaVersion is null or < CurrentSchemaVersion;
                if (upgrade)
                    settings.UseSystemDownloads = !json.Contains("\"OutputDirectory\"", StringComparison.Ordinal) ||
                        DownloadsFolder.SamePath(settings.OutputDirectory, DownloadsFolder.LegacyPath);
                var redirected = settings.UseSystemDownloads && !DownloadsFolder.SamePath(settings.OutputDirectory, systemDownloads);
                if (redirected) settings.OutputDirectory = systemDownloads;
                var legacyGif = settings.VideoFormat == "GIF original (se disponível)";
                if (legacyGif) settings.VideoFormat = DownloadOptions.GifFormat;
                if (migrate)
                {
                    settings.Language = Localization.English;
                    settings.SchemaVersion = CurrentSchemaVersion;
                }
                if (upgrade) settings.SchemaVersion = CurrentSchemaVersion;
                if (upgrade || redirected || legacyGif || json.Contains("\"CookiesSource\"", StringComparison.Ordinal) ||
                    json.Contains("\"CookiesFile\"", StringComparison.Ordinal) ||
                    json.Contains("\"CookiesBrowserProfile\"", StringComparison.Ordinal))
                    settings.SaveTo(path);
                return settings;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            LastWarning = "As configurações locais não puderam ser lidas; padrões seguros foram carregados.";
        }
        return new() { OutputDirectory = systemDownloads };
    }

    public void Save() => SaveTo(SettingsPath);

    public void SaveTo(string path)
    {
        try
        {
            SchemaVersion = CurrentSchemaVersion;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temporary = path + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(this));
            File.Move(temporary, path, overwrite: true);
            LastWarning = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LastWarning = "Não foi possível salvar as configurações locais.";
        }
    }
}
