using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Windows.Media.Imaging;

namespace MonoDrop;

public enum MediaKind { Music, Video, Playlist, Album, Set }

public sealed class TrackInfo : INotifyPropertyChanged
{
    private string _title = "";
    private string _artist = "";
    private string? _thumbnailUrl;
    private TimeSpan? _duration;
    public required string Title { get => _title; set { _title = value; PropertyChanged?.Invoke(this, new(nameof(Title))); } }
    public required string Artist { get => _artist; set { _artist = value; PropertyChanged?.Invoke(this, new(nameof(Artist))); } }
    public required string Id { get; init; }
    public string? Url { get; init; }
    public string? ThumbnailUrl { get => _thumbnailUrl; set { _thumbnailUrl = value; PropertyChanged?.Invoke(this, new(nameof(ThumbnailUrl))); } }
    private BitmapSource? _thumbnail;
    public BitmapSource? Thumbnail { get => _thumbnail; set { _thumbnail = value; PropertyChanged?.Invoke(this, new(nameof(Thumbnail))); } }
    public TimeSpan? Duration { get => _duration; set { _duration = value; PropertyChanged?.Invoke(this, new(nameof(DurationText))); } }
    public bool NeedsEnrichment { get; set; }
    public bool IsAvailable => Url is not null;
    public string AvailabilityText => IsAvailable ? "" : "Faixa indisponível para download individual";
    public string DurationText => Duration?.ToString(@"m\:ss") ?? "—";
    private bool _selected = true;
    public bool Selected { get => _selected; set { if (_selected == value) return; _selected = value; PropertyChanged?.Invoke(this, new(nameof(Selected))); } }
    public event PropertyChangedEventHandler? PropertyChanged;
}

public sealed class MediaAnalysis
{
    public required string SourceUrl { get; init; }
    public required string CanonicalUrl { get; init; }
    public required string Title { get; init; }
    public required string Artist { get; init; }
    public required string Platform { get; init; }
    public required MediaKind Kind { get; init; }
    public required IReadOnlyList<string> ThumbnailCandidates { get; init; }
    public required IReadOnlyList<TrackInfo> Tracks { get; init; }
    public required IReadOnlyList<string> AvailableFormats { get; init; }
    public TimeSpan? Duration { get; init; }
    public string? OriginalQuality { get; init; }
    public bool Truncated { get; init; }
    public int? ReportedCount { get; init; }
    public SetSession? SetMetadata { get; init; }
    public bool IsCollection => Kind is MediaKind.Playlist or MediaKind.Album or MediaKind.Set;

    public static MediaAnalysis Parse(string json, string sourceUrl)
    {
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 40 });
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Metadados em formato inesperado.");
        var entries = Array(root, "entries");
        var isCollection = entries is not null || String(root, "_type") is "playlist" or "multi_video";
        var kind = isCollection ? CollectionKind(sourceUrl, root) :
            String(root, "vcodec") is "none" ? MediaKind.Music : MediaKind.Video;
        var tracks = new List<TrackInfo>();
        if (entries is { } list)
        {
            foreach (var entry in list.EnumerateArray().Take(2000))
            {
                if (entry.ValueKind != JsonValueKind.Object) continue;
                var url = TrackUrl(entry);
                var id = String(entry, "id") ?? "";
                var rawTitle = String(entry, "title");
                var rawArtist = String(entry, "uploader") ?? String(entry, "channel") ?? String(entry, "artist");
                var missingTitle = string.IsNullOrWhiteSpace(rawTitle) || rawTitle == id;
                var missingArtist = string.IsNullOrWhiteSpace(rawArtist);
                var key = String(entry, "ie_key") ?? String(entry, "extractor_key") ?? "";
                tracks.Add(new TrackInfo
                {
                    Title = missingTitle ? (url is null ? "Faixa sem título" : "Identificando faixa…") : Clean(rawTitle!),
                    Artist = missingArtist ? "Artista não informado" : Clean(rawArtist!),
                    Id = id,
                    Url = url,
                    ThumbnailUrl = Thumbnails(entry).FirstOrDefault() ?? YoutubeThumbnail(id, key),
                    Duration = DurationOf(entry),
                    NeedsEnrichment = url is not null && (missingTitle || missingArtist),
                    Selected = url is not null
                });
            }
        }
        var thumbs = Thumbnails(root).ToList();
        foreach (var track in tracks.Where(x => x.ThumbnailUrl is not null).Take(4))
            if (!thumbs.Contains(track.ThumbnailUrl!)) thumbs.Add(track.ThumbnailUrl!);
        var formats = Array(root, "formats") is { } formatArray
            ? formatArray.EnumerateArray().Select(x => String(x, "ext")).Where(x => x is not null).Distinct().Take(12).Cast<string>().ToArray()
            : [];
        var platform = Clean(String(root, "extractor_key") ?? String(root, "extractor") ?? SafeUrl.Parse(sourceUrl).Host);
        var duration = DurationOf(root);
        if (duration is null && tracks.Count > 0 && tracks.All(x => x.Duration is not null))
            duration = TimeSpan.FromSeconds(tracks.Sum(x => x.Duration!.Value.TotalSeconds));
        var quality = Number(root, "abr") is { } abr ? Localization.Format("{0:0} kbps {1}", abr, Localization.Translate("na origem")) :
            Number(root, "tbr") is { } tbr ? Localization.Format("{0:0} kbps {1}", tbr, Localization.Translate("na origem")) : null;
        SetSession? setMetadata = null;
        if (!isCollection)
            try { setMetadata = SetTrackParser.Parse(json, sourceUrl); }
            catch (Exception ex) when (ex is JsonException or InvalidDataException) { }
        return new MediaAnalysis
        {
            SourceUrl = sourceUrl,
            CanonicalUrl = ValidAbsolute(String(root, "webpage_url")) ?? sourceUrl,
            Title = Clean(String(root, "title") ?? (isCollection ? "Playlist sem título" : "Mídia sem título")),
            Artist = Clean(String(root, "uploader") ?? String(root, "channel") ?? String(root, "artist") ?? "Autor não informado"),
            Platform = platform,
            Kind = kind,
            ThumbnailCandidates = thumbs,
            Tracks = tracks,
            AvailableFormats = formats,
            Duration = duration,
            OriginalQuality = quality,
            Truncated = entries is { } e && e.GetArrayLength() > 2000,
            ReportedCount = Int(root, "playlist_count") ?? (entries is { } a ? a.GetArrayLength() : null),
            SetMetadata = setMetadata
        };
    }

    private static MediaKind CollectionKind(string url, JsonElement root)
    {
        var text = (url + " " + (String(root, "extractor_key") ?? "") + " " + (String(root, "_type") ?? "")).ToLowerInvariant();
        if (text.Contains("album")) return MediaKind.Album;
        if (text.Contains("/sets/")) return MediaKind.Set;
        return MediaKind.Playlist;
    }

    private static string? TrackUrl(JsonElement item)
    {
        foreach (var name in new[] { "webpage_url", "url", "original_url" })
        {
            var valid = ValidAbsolute(String(item, name));
            if (valid is not null) return valid;
        }
        var id = String(item, "id");
        var key = String(item, "ie_key") ?? String(item, "extractor_key") ?? "";
        if (id is not null && key.StartsWith("Youtube", StringComparison.OrdinalIgnoreCase) &&
            id.All(x => char.IsLetterOrDigit(x) || x is '_' or '-'))
            return "https://www.youtube.com/watch?v=" + id;
        return null;
    }

    private static string? YoutubeThumbnail(string id, string key) =>
        key.StartsWith("Youtube", StringComparison.OrdinalIgnoreCase) && id.Length is >= 8 and <= 32 &&
        id.All(x => char.IsAsciiLetterOrDigit(x) || x is '_' or '-')
            ? $"https://i.ytimg.com/vi/{id}/hqdefault.jpg" : null;

    private static string? ValidAbsolute(string? value)
    {
        if (value is null) return null;
        if (value.StartsWith("//")) value = "https:" + value;
        try { return SafeUrl.Parse(value).AbsoluteUri; }
        catch (ArgumentException) { return null; }
    }

    private static IReadOnlyList<string> Thumbnails(JsonElement value)
    {
        var result = new List<string>();
        if (ValidAbsolute(String(value, "thumbnail")) is { } primary) result.Add(primary);
        if (Array(value, "thumbnails") is { } list)
            foreach (var item in list.EnumerateArray().Reverse())
            {
                if (item.ValueKind != JsonValueKind.Object) continue;
                if (ValidAbsolute(String(item, "url")) is { } url && !result.Contains(url)) result.Add(url);
                if (result.Count >= 12) break;
            }
        return result;
    }

    private static JsonElement? Array(JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.Array ? property : null;

    private static string? String(JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.String ? property.GetString() : null;

    private static double? Number(JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.Number && property.TryGetDouble(out var number) && double.IsFinite(number) ? number : null;

    private static int? Int(JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.Number && property.TryGetInt32(out var number) ? number : null;

    private static TimeSpan? DurationOf(JsonElement value) => Number(value, "duration") is { } seconds && seconds is >= 0 and < 864000 ? TimeSpan.FromSeconds(seconds) : null;

    private static string Clean(string value) => value.Length > 300 ? value[..300] + "…" : value;
}

public sealed class MediaAnalyzer
{
    private readonly ProcessRunner _runner;
    public MediaAnalyzer(ProcessRunner runner) => _runner = runner;

    public async Task<MediaAnalysis> AnalyzeAsync(string url, CancellationToken cancellationToken, bool singleItem = false)
    {
        var uri = SafeUrl.Parse(url);
        await SafeUrl.EnsurePublicHostAsync(uri, cancellationToken);
        var arguments = new List<string> { "--ignore-config", "--no-plugin-dirs", "--skip-download", "--flat-playlist", "--dump-single-json", "--no-warnings" };
        if (singleItem) arguments.Add("--no-playlist");
        arguments.AddRange(["--", url]);
        var json = await _runner.CaptureJsonAsync(arguments,
            TimeSpan.FromSeconds(75), cancellationToken);
        return MediaAnalysis.Parse(json, url);
    }
}
