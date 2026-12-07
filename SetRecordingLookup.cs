using System.IO;
using System.Text.Json;
using System.Text;
using System.Globalization;

namespace MonoDrop;

public sealed record SetRecordingCandidate(string Url, string Title, string Artist, double? Duration, string? ThumbnailUrl,
    string Platform = "YouTube", double MatchScore = 0);

public sealed class SetRecordingLookup(ProcessRunner runner)
{
    public async Task<SetRecordingCandidate?> FindAsync(SetTrack track, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(track.Title)) return null;
        var query = string.Join(' ', new[] { track.Artist, track.Title }.Where(x => !string.IsNullOrWhiteSpace(x))).Trim();
        if (query.Length > 160) query = query[..160];
        async Task<SetRecordingCandidate?> TrySource(Func<Task<SetRecordingCandidate?>> search)
        {
            try { return await search(); }
            catch (OperationCanceledException) { throw; }
            catch (Exception) { return null; }
        }
        var youtube = TrySource(() => FindYouTubeAsync(track, query, token));
        var soundcloud = TrySource(() => FindSoundCloudAsync(track, query, token));
        await Task.WhenAll(youtube, soundcloud);
        return new[] { youtube.Result, soundcloud.Result }.OfType<SetRecordingCandidate>()
            .Where(x => x.MatchScore >= 2.5).OrderByDescending(x => x.MatchScore).FirstOrDefault();
    }

    private async Task<SetRecordingCandidate?> FindYouTubeAsync(SetTrack track, string query, CancellationToken token)
    {
        var json = await runner.CaptureJsonAsync(
            ["--ignore-config", "--no-plugin-dirs", "--skip-download", "--no-playlist", "--dump-single-json", "--no-warnings", "--", "ytsearch5:" + query],
            TimeSpan.FromSeconds(45), token);
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 40 });
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object) return null;
        var candidates = root.TryGetProperty("entries", out var entries) && entries.ValueKind == JsonValueKind.Array
            ? entries.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Object).Take(5).ToArray()
            : [root];
        var best = candidates.Select(x => (Json: x, Score: Score(track, Text(x, "title"),
            x.TryGetProperty("duration", out var length) && length.ValueKind == JsonValueKind.Number && length.TryGetDouble(out var seconds) ? seconds : (double?)null)))
            .OrderByDescending(x => x.Score).FirstOrDefault();
        if (best.Score < 2.5) return null;
        root = best.Json;
        var id = Text(root, "id");
        var rawUrl = Text(root, "webpage_url") ?? (id is { Length: 11 } && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')
            ? "https://www.youtube.com/watch?v=" + id : null);
        if (rawUrl is null) return null;
        var uri = SafeUrl.Parse(rawUrl);
        if (uri.Host is not ("www.youtube.com" or "youtube.com" or "youtu.be" or "music.youtube.com")) return null;
        await SafeUrl.EnsurePublicHostAsync(uri, token);
        var title = Text(root, "title") ?? "";
        if (title.Length is 0 or > 300) throw new InvalidDataException("Invalid recording title.");
        var artist = Text(root, "uploader") ?? Text(root, "channel") ?? "";
        var duration = root.TryGetProperty("duration", out var number) && number.ValueKind == JsonValueKind.Number && number.TryGetDouble(out var seconds) && double.IsFinite(seconds) && seconds > 0 ? seconds : (double?)null;
        var thumbnail = id is { Length: 11 } && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')
            ? "https://i.ytimg.com/vi/" + id + "/hqdefault.jpg" : Text(root, "thumbnail");
        try { thumbnail = thumbnail is { Length: <= 2048 } ? SafeUrl.Parse(thumbnail).AbsoluteUri : null; }
        catch (ArgumentException) { thumbnail = null; }
        return new SetRecordingCandidate(uri.AbsoluteUri, title, artist[..Math.Min(artist.Length, 200)], duration, thumbnail,
            "YouTube", best.Score);
    }

    private async Task<SetRecordingCandidate?> FindSoundCloudAsync(SetTrack track, string query, CancellationToken token)
    {
        var json = await runner.CaptureJsonAsync(
            ["--ignore-config", "--no-plugin-dirs", "--skip-download", "--flat-playlist", "--dump-single-json", "--no-warnings", "--", "scsearch5:" + query],
            TimeSpan.FromSeconds(25), token);
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 40 });
        var root = document.RootElement;
        if (!root.TryGetProperty("entries", out var entries) || entries.ValueKind != JsonValueKind.Array) return null;
        var ranked = entries.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Object)
            .Select(x => (Json: x, Score: Score(track, Text(x, "title"),
                x.TryGetProperty("duration", out var length) && length.ValueKind == JsonValueKind.Number && length.TryGetDouble(out var seconds) ? seconds : (double?)null)))
            .Where(x => x.Score >= 2.5).OrderByDescending(x => x.Score).Take(2).ToArray();
        foreach (var entry in ranked)
        {
            var rawUrl = Text(entry.Json, "webpage_url");
            if (rawUrl is null) continue;
            Uri uri;
            try { uri = SafeUrl.Parse(rawUrl); }
            catch (ArgumentException) { continue; }
            if (uri.Host is not ("soundcloud.com" or "www.soundcloud.com")) continue;
            await SafeUrl.EnsurePublicHostAsync(uri, token);
            try
            {
                var details = await runner.CaptureJsonAsync(
                    ["--ignore-config", "--no-plugin-dirs", "--skip-download", "--no-playlist", "--dump-single-json", "--no-warnings", "--", uri.AbsoluteUri],
                    TimeSpan.FromSeconds(25), token);
                using var detailDoc = JsonDocument.Parse(details, new JsonDocumentOptions { MaxDepth = 40 });
                var detail = detailDoc.RootElement;
                if (!detail.TryGetProperty("formats", out var formats) || formats.ValueKind != JsonValueKind.Array || formats.GetArrayLength() == 0)
                    continue;
                var title = Text(detail, "title") ?? Text(entry.Json, "title") ?? "";
                var artist = Text(detail, "uploader") ?? "";
                var duration = detail.TryGetProperty("duration", out var d) && d.ValueKind == JsonValueKind.Number && d.TryGetDouble(out var seconds) ? seconds : (double?)null;
                var thumbnail = Text(detail, "thumbnail");
                try { thumbnail = thumbnail is { Length: <= 2048 } ? SafeUrl.Parse(thumbnail).AbsoluteUri : null; }
                catch (ArgumentException) { thumbnail = null; }
                return new SetRecordingCandidate(uri.AbsoluteUri, title[..Math.Min(title.Length, 300)], artist[..Math.Min(artist.Length, 200)],
                    duration, thumbnail, "SoundCloud", entry.Score);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception) { }
        }
        return null;
    }

    private static string? Text(JsonElement root, string property) => root.TryGetProperty(property, out var value) &&
        value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    public static double Score(SetTrack track, string? candidateTitle, double? duration)
    {
        if (string.IsNullOrWhiteSpace(candidateTitle) || duration is null or > 900 or <= 0) return 0;
        var wanted = Tokens(track.Title);
        var title = Tokens(candidateTitle);
        if (wanted.Count == 0 || title.Count == 0) return 0;
        var titleShare = wanted.Count(x => title.Contains(x)) / (double)wanted.Count;
        if (titleShare < 0.65) return 0;
        var artist = Tokens(track.Artist);
        var artistShare = artist.Count == 0 ? 1 : artist.Count(x => title.Contains(x)) / (double)artist.Count;
        if (artist.Count > 0 && artistShare < 0.25) return 0;
        var variants = new[] { "live", "remix", "remastered", "extended", "edit", "bootleg", "slowed", "sped", "cover", "instrumental", "mixxx" };
        var variantMismatch = variants.Count(term => wanted.Contains(term) != title.Contains(term));
        return titleShare * 2 + artistShare + (duration is > 60 and < 600 ? 0.2 : 0) - variantMismatch * 0.7;
    }

    private static HashSet<string> Tokens(string text)
    {
        var normalized = text.Normalize(NormalizationForm.FormD);
        var clean = new string(normalized.Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            .Select(c => char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ').ToArray());
        return clean.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(x => x.Length >= 2 &&
            x is not ("the" or "and" or "official" or "audio" or "video" or "feat" or "ft")).ToHashSet(StringComparer.Ordinal);
    }
}
