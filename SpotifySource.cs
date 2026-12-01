using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MonoDrop;

// Reads Spotify's public embed metadata. Audio is resolved separately by yt-dlp.
public static class SpotifySource
{
    private const int MaxEmbedBytes = 8 * 1024 * 1024;
    private static readonly HttpClient Client = new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli
    }) { Timeout = TimeSpan.FromSeconds(30) };
    private static readonly Regex NextData = new("<script id=\"__NEXT_DATA__\"[^>]*>([^<]+)</script>", RegexOptions.Compiled);

    public static async Task<MediaAnalysis> AnalyzeAsync(string url, CancellationToken token)
    {
        var uri = SafeUrl.Parse(url);
        if (!TryIdentify(uri, out var kind, out var id)) throw new ArgumentException("Use um link de faixa, álbum ou playlist do Spotify.");
        await SafeUrl.EnsurePublicHostAsync(uri, token);
        var embedUrl = $"https://open.spotify.com/embed/{kind}/{id}";
        using var response = await Client.GetAsync(embedUrl, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength is > MaxEmbedBytes)
            throw new InvalidDataException("Os metadados do Spotify excedem o limite de análise.");
        await using var input = await response.Content.ReadAsStreamAsync(token);
        using var output = new MemoryStream();
        var buffer = new byte[32 * 1024];
        while (true)
        {
            var count = await input.ReadAsync(buffer, token);
            if (count == 0) break;
            if (output.Length + count > MaxEmbedBytes)
                throw new InvalidDataException("Os metadados do Spotify excedem o limite de análise.");
            output.Write(buffer, 0, count);
        }
        var html = Encoding.UTF8.GetString(output.GetBuffer(), 0, (int)output.Length);
        var match = NextData.Match(html);
        if (!match.Success) throw new InvalidDataException("O Spotify não retornou metadados públicos para este link.");
        using var doc = JsonDocument.Parse(match.Groups[1].Value, new JsonDocumentOptions { MaxDepth = 64 });
        var entity = Get(Get(Get(Get(doc.RootElement, "props"), "pageProps"), "state"), "data");
        entity = Get(entity, "entity");
        if (entity.ValueKind != JsonValueKind.Object) throw new InvalidDataException("O conteúdo não está disponível no Spotify.");

        var canonical = $"https://open.spotify.com/{kind}/{id}";
        if (kind == "track")
        {
            var title = Text(entity, "name") ?? Text(entity, "title") ?? "Faixa sem título";
            var artist = Artists(entity);
            return new MediaAnalysis
            {
                SourceUrl = url, CanonicalUrl = canonical, Title = title, Artist = artist,
                Platform = "Spotify", Kind = MediaKind.Music, Tracks = [], AvailableFormats = [],
                ThumbnailCandidates = Images(entity), Duration = Duration(entity)
            };
        }

        var rows = Get(entity, "trackList");
        if (rows.ValueKind != JsonValueKind.Array) throw new InvalidDataException("O Spotify não retornou as faixas desta coleção.");
        var tracks = new List<TrackInfo>();
        foreach (var row in rows.EnumerateArray().Take(2000))
        {
            var spotifyUri = Text(row, "uri");
            var trackId = spotifyUri?.StartsWith("spotify:track:", StringComparison.Ordinal) == true ? spotifyUri[14..] : null;
            if (trackId is null || !IsId(trackId)) continue;
            tracks.Add(new TrackInfo
            {
                Id = trackId, Url = $"https://open.spotify.com/track/{trackId}",
                Title = Text(row, "title") ?? Text(row, "name") ?? "Faixa sem título",
                Artist = Text(row, "subtitle") ?? Artists(row),
                Duration = Duration(row)
            });
        }
        if (tracks.Count == 0) throw new InvalidDataException("Nenhuma faixa pública foi encontrada nesta coleção.");
        var reported = Number(entity, "trackCount") ?? Number(entity, "totalTracks") ?? tracks.Count;
        return new MediaAnalysis
        {
            SourceUrl = url, CanonicalUrl = canonical,
            Title = Text(entity, "name") ?? Text(entity, "title") ?? "Coleção sem título",
            Artist = Text(entity, "subtitle") ?? "Spotify", Platform = "Spotify",
            Kind = kind == "album" ? MediaKind.Album : MediaKind.Playlist,
            Tracks = tracks, AvailableFormats = [], ThumbnailCandidates = Images(entity),
            ReportedCount = reported, Truncated = rows.GetArrayLength() > 2000 || reported > tracks.Count || (kind == "playlist" && rows.GetArrayLength() >= 100),
            Duration = tracks.All(x => x.Duration is not null) ? TimeSpan.FromTicks(tracks.Sum(x => x.Duration!.Value.Ticks)) : null
        };
    }

    public static bool TryIdentify(Uri uri, out string kind, out string id)
    {
        kind = id = "";
        if (!uri.IdnHost.Equals("open.spotify.com", StringComparison.OrdinalIgnoreCase)) return false;
        var parts = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var offset = parts.Length > 0 && parts[0].StartsWith("intl-", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        if (parts.Length != offset + 2 || parts[offset] is not ("track" or "album" or "playlist") || !IsId(parts[offset + 1])) return false;
        kind = parts[offset]; id = parts[offset + 1]; return true;
    }

    private static bool IsId(string value) => value.Length == 22 && value.All(char.IsAsciiLetterOrDigit);
    private static JsonElement Get(JsonElement value, string key) => value.ValueKind == JsonValueKind.Object && value.TryGetProperty(key, out var found) ? found : default;
    private static string? Text(JsonElement value, string key) => Get(value, key) is { ValueKind: JsonValueKind.String } item ? item.GetString() : null;
    private static int? Number(JsonElement value, string key) => Get(value, key) is { ValueKind: JsonValueKind.Number } item && item.TryGetInt32(out var number) ? number : null;
    private static TimeSpan? Duration(JsonElement value) => Number(value, "duration") is { } ms && ms >= 0 ? TimeSpan.FromMilliseconds(ms) : null;
    private static string Artists(JsonElement value)
    {
        var artists = Get(value, "artists");
        if (artists.ValueKind != JsonValueKind.Array) return Text(value, "subtitle") ?? "Artista não informado";
        var names = artists.EnumerateArray().Select(x => Text(x, "name")).Where(x => !string.IsNullOrWhiteSpace(x));
        return string.Join(", ", names) is { Length: > 0 } result ? result : "Artista não informado";
    }
    private static IReadOnlyList<string> Images(JsonElement value)
    {
        var visual = Get(Get(value, "visualIdentity"), "image");
        if (visual.ValueKind != JsonValueKind.Array) visual = Get(Get(value, "coverArt"), "sources");
        if (visual.ValueKind != JsonValueKind.Array) return [];
        return visual.EnumerateArray().Select(x => Text(x, "url")).Where(x => x is not null)
            .Select(x => x!).Where(x => Uri.TryCreate(x, UriKind.Absolute, out var uri) && uri.Scheme == "https")
            .Take(8).ToArray();
    }
}
