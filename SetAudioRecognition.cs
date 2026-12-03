using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json;

namespace MonoDrop;

public static class SetAudioRecognition
{
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromMinutes(8) };
    public static int EstimateRequests(double duration) => !double.IsFinite(duration) || duration <= 0 ? 0 : Math.Min(180, (int)Math.Ceiling(Math.Min(duration, 43200) / 60));
    private static int SkipForDuration(double duration) => Math.Max(4, (int)Math.Ceiling(duration / (12 * 180)) - 1);
    internal static Dictionary<string, string> RequestFields(string url, string token, double duration, double? gapStart)
    {
        var limit = gapStart is null ? EstimateRequests(duration) : 1;
        return new Dictionary<string, string>
        {
            ["api_token"] = token,
            ["url"] = url,
            ["skip"] = gapStart is null ? SkipForDuration(duration).ToString(CultureInfo.InvariantCulture) : "0",
            ["every"] = "1",
            ["limit"] = limit.ToString(CultureInfo.InvariantCulture),
            ["accurate_offsets"] = "true",
            ["skip_first_seconds"] = ((int)Math.Clamp(gapStart ?? 0, 0, duration - 1)).ToString(CultureInfo.InvariantCulture)
        };
    }

    public static async Task<List<SetTrack>> ScanAsync(string url, string token, double duration, double? gapStart, CancellationToken cancellationToken)
    {
        var uri = SafeUrl.Parse(url);
        await SafeUrl.EnsurePublicHostAsync(uri, cancellationToken);
        if (uri.Scheme != Uri.UriSchemeHttps) throw new ArgumentException("Audio recognition requires an HTTPS link.");
        if (string.IsNullOrWhiteSpace(token) || token.Length > 512) throw new ArgumentException("Enter a valid AudD token.");
        if (duration <= 0 || duration > 43200) throw new ArgumentException("Audio recognition requires a known duration of up to 12 hours.");
        using var form = new FormUrlEncodedContent(RequestFields(uri.AbsoluteUri, token, duration, gapStart));
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://enterprise.audd.io/") { Content = form };
        using var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (!response.IsSuccessStatusCode) throw new InvalidOperationException($"AudD returned HTTP {(int)response.StatusCode}.");
        if (response.Content.Headers.ContentLength > 4_000_000) throw new InvalidDataException("AudD response is too large.");
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + read > 4_000_000) throw new InvalidDataException("AudD response is too large.");
            buffer.Write(chunk, 0, read);
        }
        return Parse(buffer.ToArray(), duration, gapStart);
    }

    public static List<SetTrack> Parse(byte[] json, double duration, double? gapStart = null)
    {
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 32 });
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("status", out var status) || status.ValueKind != JsonValueKind.String || status.GetString() != "success")
            throw new InvalidOperationException("AudD could not analyze this media. Check the token and public link.");
        if (!root.TryGetProperty("result", out var result) || result.ValueKind != JsonValueKind.Array) return [];
        var tracks = new List<SetTrack>();
        foreach (var part in result.EnumerateArray().Take(500))
        {
            if (part.ValueKind != JsonValueKind.Object || !part.TryGetProperty("offset", out var offset) || offset.ValueKind != JsonValueKind.String ||
                !SetTrackParser.TryParseTime(offset.GetString() ?? "", out var offsetSeconds) ||
                !part.TryGetProperty("songs", out var songs) || songs.ValueKind != JsonValueKind.Array) continue;
            var start = gapStart is { } skipped && offsetSeconds < skipped ? skipped + offsetSeconds : offsetSeconds;
            if (start < 0 || start >= duration) continue;
            foreach (var song in songs.EnumerateArray().Take(3))
            {
                if (song.ValueKind != JsonValueKind.Object || !song.TryGetProperty("title", out var titleElement) || titleElement.ValueKind != JsonValueKind.String) continue;
                var title = titleElement.GetString() ?? "";
                var artist = song.TryGetProperty("artist", out var artistElement) && artistElement.ValueKind == JsonValueKind.String ? artistElement.GetString() ?? "" : "";
                if (string.IsNullOrWhiteSpace(title)) continue;
                var score = song.TryGetProperty("score", out var scoreElement) && scoreElement.ValueKind == JsonValueKind.Number && scoreElement.TryGetInt32(out var value) ? Math.Clamp(value, 0, 100) : (int?)null;
                tracks.Add(new SetTrack { Start = start, End = Math.Min(duration, start + 12), Artist = artist[..Math.Min(artist.Length, 200)],
                    Title = title[..Math.Min(title.Length, 200)], ProviderScore = score, AudioHits = 1, Sources = ["AudD audio"], Evidence = "AudD audio match" });
            }
        }
        return SetTrackParser.Merge(tracks);
    }
}
