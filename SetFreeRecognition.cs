using System.Globalization;
using System.IO;
using System.Text.Json;

namespace MonoDrop;

public sealed record SetRecognitionResult(List<SetTrack> Tracks, int FailedSamples, bool RateLimited);

public sealed class SetFreeRecognition(string executable)
{
    private readonly ProcessRunner _runner = new(executable);

    public async Task<SetRecognitionResult> ScanAsync(string url, double duration, string workdir, string ytDlp,
        string ffmpeg, double? start, double? end, Action<int, int, string>? progress, CancellationToken token)
    {
        var uri = SafeUrl.Parse(url);
        await SafeUrl.EnsurePublicHostAsync(uri, token);
        if (duration is < 12 or > 14400 || !double.IsFinite(duration))
            throw new ArgumentException("Set audio recognition supports media from 12 seconds to 4 hours.");
        var args = new List<string> { "--url", uri.AbsoluteUri, "--workdir", workdir, "--duration",
            ((int)duration).ToString(CultureInfo.InvariantCulture), "--yt-dlp", ytDlp, "--ffmpeg", ffmpeg };
        if (start is { } from && end is { } to)
        {
            args.AddRange(["--start", ((int)from).ToString(CultureInfo.InvariantCulture), "--end",
                ((int)to).ToString(CultureInfo.InvariantCulture), "--rescan"]);
        }
        var hits = new List<SetTrack>();
        string? error = null;
        var failedSamples = 0;
        var rateLimited = false;
        var exit = await _runner.RunLinesAsync(args, line =>
        {
            if (line.Length > 8192 || !line.StartsWith('{')) return;
            try
            {
                using var doc = JsonDocument.Parse(line, new JsonDocumentOptions { MaxDepth = 12 });
                var root = doc.RootElement;
                if (!root.TryGetProperty("type", out var kind) || kind.ValueKind != JsonValueKind.String) return;
                switch (kind.GetString())
                {
                    case "stage":
                        if (root.TryGetProperty("value", out var stage) && stage.ValueKind == JsonValueKind.String)
                            progress?.Invoke(0, 0, stage.GetString() ?? "");
                        break;
                    case "progress":
                        if (root.TryGetProperty("done", out var done) && root.TryGetProperty("total", out var total) &&
                            done.TryGetInt32(out var d) && total.TryGetInt32(out var t)) progress?.Invoke(d, t, "recognizing-audio");
                        break;
                    case "error":
                        if (root.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.String)
                            error = message.GetString();
                        break;
                    case "done":
                        if (root.TryGetProperty("failed", out var failed) && failed.ValueKind == JsonValueKind.Number &&
                            failed.TryGetInt32(out var count)) failedSamples = Math.Max(0, count);
                        if (root.TryGetProperty("rate_limited", out var limited) && limited.ValueKind is JsonValueKind.True or JsonValueKind.False)
                            rateLimited = limited.GetBoolean();
                        break;
                    case "track":
                        if (TryTrack(root, duration, out var track)) hits.Add(track);
                        break;
                }
            }
            catch (JsonException) { }
        }, token);
        token.ThrowIfCancellationRequested();
        if (exit != 0) throw new InvalidOperationException(SafeUrl.RedactInline(error ?? "Free audio recognition failed."));
        return new SetRecognitionResult(Consolidate(hits), failedSamples, rateLimited);
    }

    public static bool TryTrack(JsonElement root, double duration, out SetTrack track)
    {
        track = null!;
        if (!root.TryGetProperty("position", out var position) || position.ValueKind != JsonValueKind.Number ||
            !position.TryGetDouble(out var sample) || !double.IsFinite(sample) || sample < 0 || sample >= duration ||
            !root.TryGetProperty("start", out var startElement) || startElement.ValueKind != JsonValueKind.Number ||
            !startElement.TryGetDouble(out var start) || !double.IsFinite(start) || start < 0 || start > sample ||
            !root.TryGetProperty("title", out var titleElement) || titleElement.ValueKind != JsonValueKind.String) return false;
        var title = titleElement.GetString()?.Trim() ?? "";
        if (title.Length is 0 or > 200 || LooksLikeWholeMix(title)) return false;
        var artist = root.TryGetProperty("artist", out var artistElement) && artistElement.ValueKind == JsonValueKind.String
            ? artistElement.GetString()?.Trim() ?? "" : "";
        if (artist.Length > 200) artist = artist[..200];
        var matches = root.TryGetProperty("matches", out var matchesElement) && matchesElement.ValueKind == JsonValueKind.Number &&
            matchesElement.TryGetInt32(out var count) ? Math.Clamp(count, 0, 99) : 0;
        track = new SetTrack { Start = start, End = Math.Min(duration, sample + 12), Artist = artist, Title = title,
            ReferenceUrl = GetPublicUrl(root, "reference"), ArtworkUrl = GetPublicUrl(root, "artwork"),
            AudioHits = 1, Sources = ["Shazam audio"], Evidence = "Audio sample at " +
                TimeSpan.FromSeconds(sample).ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture) + $"; {matches} database match(es)" };
        return true;
    }

    private static string? GetPublicUrl(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String) return null;
        try
        {
            var url = value.GetString();
            if (url is null || url.Length > 2048) return null;
            var uri = SafeUrl.Parse(url);
            return uri.Scheme == Uri.UriSchemeHttps && !uri.IsLoopback ? uri.AbsoluteUri : null;
        }
        catch (ArgumentException) { return null; }
    }

    private static bool LooksLikeWholeMix(string title) =>
        title.Contains("continuous dj mix", StringComparison.OrdinalIgnoreCase) ||
        title.Contains("full set", StringComparison.OrdinalIgnoreCase) ||
        title.Contains("full dj set", StringComparison.OrdinalIgnoreCase);

    public static List<SetTrack> Consolidate(IEnumerable<SetTrack> hits)
    {
        var result = new List<SetTrack>();
        foreach (var hit in hits.OrderBy(x => x.Start))
        {
            var existing = result.LastOrDefault(x => string.Equals(x.Title, hit.Title, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(x.Artist, hit.Artist, StringComparison.OrdinalIgnoreCase) &&
                hit.Start <= (x.End ?? x.Start) + 150);
            if (existing is null) { result.Add(hit); continue; }
            existing.Start = Math.Min(existing.Start, hit.Start);
            existing.End = Math.Max(existing.End ?? existing.Start, hit.End ?? hit.Start);
            existing.AudioHits += hit.AudioHits;
            existing.ReferenceUrl ??= hit.ReferenceUrl;
            existing.ArtworkUrl ??= hit.ArtworkUrl;
            if (!existing.Evidence.Contains(hit.Evidence, StringComparison.Ordinal) && existing.Evidence.Length < 350)
                existing.Evidence += " | " + hit.Evidence;
        }
        return result;
    }
}
