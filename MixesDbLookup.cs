using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MonoDrop;

public sealed record MixesDbResult(IReadOnlyList<SetTrack> Tracks, bool Unavailable = false);

public sealed class MixesDbLookup(HttpClient? client = null)
{
    private static readonly HttpClient DefaultClient = new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
    });
    private readonly HttpClient _client = client ?? DefaultClient;
    private static readonly Regex Cue = new(@"^\s*(?:\#+\s*)?\[(?<time>(?:\d{1,3}:)?\d{1,2}:\d{2})\]\s*(?<name>.+)$", RegexOptions.Compiled);
    private static readonly Regex PlayerTemplate = new(@"\{\{\s*Player\s*\|(?<body>[\s\S]{0,3000}?)\}\}", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex PlayerUrl = new(@"https?://[^\s|{}\]]{5,500}", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex Heading = new(@"(?im)^={2,}\s*Tracklist\s*={2,}\s*$", RegexOptions.Compiled);
    private static readonly Regex NextHeading = new(@"(?m)^={2,}\s*[^=].*?={2,}\s*$", RegexOptions.Compiled);

    public static string? SearchPageUrl(string mediaUrl)
    {
        var uri = SafeUrl.Parse(mediaUrl);
        return TryPlayerKey(uri, out var key, out _) ?
            "https://www.mixesdb.com/w/index.php?search=" + Uri.EscapeDataString(key) : null;
    }

    public async Task<MixesDbResult> FindAsync(string mediaUrl, double duration, CancellationToken token)
    {
        var uri = SafeUrl.Parse(mediaUrl);
        if (!TryPlayerKey(uri, out var key, out var youtubeId)) return new MixesDbResult([]);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(9));
        try
        {
            using var search = await GetJsonAsync("action=query&format=json&formatversion=2&list=search&srlimit=5&srsearch=" +
                Uri.EscapeDataString("insource:\"" + key + "\""), timeout.Token);
            if (!search.RootElement.TryGetProperty("query", out var query) ||
                !query.TryGetProperty("search", out var matches) || matches.ValueKind != JsonValueKind.Array)
                return new MixesDbResult([]);
            foreach (var match in matches.EnumerateArray().Take(5))
            {
                if (!match.TryGetProperty("pageid", out var id) || !id.TryGetInt32(out var pageId) || pageId <= 0 ||
                    !match.TryGetProperty("title", out var titleElement) || titleElement.ValueKind != JsonValueKind.String)
                    continue;
                var title = titleElement.GetString() ?? "";
                if (title.Length is < 1 or > 240) continue;
                using var page = await GetJsonAsync("action=parse&format=json&formatversion=2&prop=wikitext&pageid=" + pageId, timeout.Token);
                if (!page.RootElement.TryGetProperty("parse", out var parsed) ||
                    !parsed.TryGetProperty("wikitext", out var content) || content.ValueKind != JsonValueKind.String)
                    continue;
                var wiki = content.GetString() ?? "";
                if (!MatchesPlayer(wiki, key, youtubeId)) continue;
                var pageUrl = "https://www.mixesdb.com/w/" + Uri.EscapeDataString(title.Replace(' ', '_'));
                var tracks = ParseTracklist(wiki, duration, pageUrl);
                if (tracks.Count > 0) return new MixesDbResult(tracks);
            }
            return new MixesDbResult([]);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return new MixesDbResult([], true); }
        catch (OperationCanceledException) { throw; }
        catch (HttpRequestException) { return new MixesDbResult([], true); }
        catch (InvalidDataException) { return new MixesDbResult([], true); }
        catch (JsonException) { return new MixesDbResult([], true); }
    }

    private async Task<JsonDocument> GetJsonAsync(string query, CancellationToken token)
    {
        using var response = await _client.GetAsync("https://www.mixesdb.com/w/api.php?" + query,
            HttpCompletionOption.ResponseHeadersRead, token);
        if (response.StatusCode != HttpStatusCode.OK || response.Content.Headers.ContentLength is > 1_000_000)
            throw new HttpRequestException("MixesDB unavailable.");
        await using var input = await response.Content.ReadAsStreamAsync(token);
        using var output = new MemoryStream();
        var buffer = new byte[8192];
        int read;
        while ((read = await input.ReadAsync(buffer, token)) > 0)
        {
            if (output.Length + read > 1_000_000) throw new InvalidDataException("MixesDB response too large.");
            output.Write(buffer, 0, read);
        }
        output.Position = 0;
        return await JsonDocument.ParseAsync(output, new JsonDocumentOptions { MaxDepth = 35 }, token);
    }

    private static bool TryPlayerKey(Uri uri, out string key, out string? youtubeId)
    {
        key = "";
        youtubeId = null;
        var host = uri.IdnHost.ToLowerInvariant();
        if (host is "youtu.be" or "www.youtu.be" or "youtube.com" or "www.youtube.com" or "m.youtube.com" or "music.youtube.com")
        {
            var path = uri.AbsolutePath.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
            var id = host.EndsWith("youtu.be", StringComparison.Ordinal) ? path.FirstOrDefault() :
                path.Length == 1 && path[0].Equals("watch", StringComparison.OrdinalIgnoreCase)
                    ? uri.Query.TrimStart('?').Split('&').Select(x => x.Split('=', 2)).FirstOrDefault(x => x.Length == 2 && x[0] == "v")?.ElementAtOrDefault(1)
                    : path.Length == 2 && path[0] is "live" or "shorts" or "embed" ? path[1] : null;
            if (id is null || !Regex.IsMatch(id, @"^[A-Za-z0-9_-]{11}$")) return false;
            key = youtubeId = id;
            return true;
        }
        if (host is "soundcloud.com" or "www.soundcloud.com" or "mixcloud.com" or "www.mixcloud.com")
        {
            var path = Uri.UnescapeDataString(uri.AbsolutePath).TrimEnd('/');
            if (path.Length is < 4 or > 220 || path.Contains("..", StringComparison.Ordinal)) return false;
            key = (host.StartsWith("www.", StringComparison.Ordinal) ? host[4..] : host) + path;
            return true;
        }
        return false;
    }

    private static bool MatchesPlayer(string wiki, string key, string? youtubeId) => PlayerTemplate.Matches(wiki)
        .SelectMany(template => PlayerUrl.Matches(template.Groups["body"].Value))
        .Select(match => WebUtility.HtmlDecode(match.Value).Trim())
        .Any(raw => Uri.TryCreate(raw, UriKind.Absolute, out var player) &&
            TryPlayerKey(player, out var playerKey, out var playerYoutubeId) &&
            (youtubeId is not null ? playerYoutubeId == youtubeId : playerKey.Equals(key, StringComparison.OrdinalIgnoreCase)));

    public static IReadOnlyList<SetTrack> ParseTracklist(string wiki, double duration, string pageUrl)
    {
        if (wiki.Length > 1_000_000 || !Uri.TryCreate(pageUrl, UriKind.Absolute, out var source) ||
            source.Scheme != "https" || source.Host != "www.mixesdb.com") return [];
        var heading = Heading.Match(wiki);
        if (!heading.Success) return [];
        var body = wiki[(heading.Index + heading.Length)..];
        var next = NextHeading.Match(body);
        if (next.Success) body = body[..next.Index];
        var tracks = new List<SetTrack>();
        foreach (var line in body.Split('\n').Take(1000))
        {
            var cue = Cue.Match(line);
            if (!cue.Success || !SetTrackParser.TryParseTime(cue.Groups["time"].Value, out var start) ||
                duration > 0 && start >= duration) continue;
            var label = Regex.Replace(cue.Groups["name"].Value, @"<[^>]{0,200}>|\[\[[^\]]+\|", "").Trim(' ', '\r', '\'');
            if (label.Length is < 4 or > 250 || Regex.IsMatch(label,
                    @"^(?:\?|ID\b|Unknown\b)|\s[-–—]\s(?:ID|\?|Unknown)\s*$", RegexOptions.IgnoreCase)) continue;
            var split = Regex.Split(label, @"\s+[-–—]\s+", RegexOptions.None, TimeSpan.FromMilliseconds(50));
            var artist = split.Length >= 2 ? split[0].Trim() : "";
            var title = split.Length >= 2 ? split[1].Trim() : label;
            if (title.Length < 3 || title == "?" || artist == "?") continue;
            tracks.Add(new SetTrack { Start = start, Artist = artist[..Math.Min(artist.Length, 200)],
                Title = title[..Math.Min(title.Length, 200)], Sources = ["MixesDB"], ReferenceUrl = pageUrl });
            if (tracks.Count >= 500) break;
        }
        return SetTrackParser.Merge(tracks);
    }
}
