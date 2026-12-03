using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace MonoDrop;

public sealed class SetTrack
{
    public double Start { get; set; }
    public double? End { get; set; }
    public string Artist { get; set; } = "";
    public string Title { get; set; } = "";
    public List<string> Sources { get; set; } = [];
    public string Evidence { get; set; } = "";
    public int? ProviderScore { get; set; }
    public int AudioHits { get; set; }
    public bool NeedsReview { get; set; }
    public bool ManuallyEdited { get; set; }
    [JsonIgnore]
    public string TimeText => TimeSpan.FromSeconds(Start).ToString(Start >= 3600 ? @"h\:mm\:ss" : @"m\:ss", CultureInfo.InvariantCulture);
    [JsonIgnore]
    public string Name => string.IsNullOrWhiteSpace(Artist) ? Title : Artist + " — " + Title;
    [JsonIgnore]
    public string SourcesText => string.Join(" + ", Sources.Select(x => Localization.Translate(x == "Chapters" ? "Metadata chapters" : x)));
    [JsonIgnore]
    public string Confidence => Localization.Translate(ManuallyEdited ? "Manually reviewed" : NeedsReview ? "Review" :
        Sources.Contains("AudD audio") && Sources.Count >= 2 ? "High" :
        (!string.IsNullOrWhiteSpace(Artist) && (Sources.Contains("Chapters") || Sources.Contains("Description"))) || AudioHits >= 2 ? "Medium" : "Low");
}

public sealed class SetSession
{
    public string Url { get; set; } = "";
    public string Title { get; set; } = "";
    public double Duration { get; set; }
    public List<SetTrack> Tracks { get; set; } = [];
    public DateTimeOffset Updated { get; set; } = DateTimeOffset.UtcNow;
    [JsonIgnore]
    public string CoverageText
    {
        get
        {
            if (Duration <= 0) return Localization.Translate("Duration unavailable");
            var seconds = CoverageSeconds();
            return Localization.Format("About {0} of {1} mapped", Format(seconds), Format(Duration));
        }
    }
    public double CoverageSeconds()
    {
        if (Duration <= 0) return 0;
        var intervals = Tracks.Where(x => x.Start < Duration && !x.NeedsReview).Select(x => (Start: Math.Max(0, x.Start), End: Math.Min(Duration, x.End ?? x.Start + 30)))
            .Where(x => x.End > x.Start).OrderBy(x => x.Start).ToArray();
        double total = 0, end = 0;
        foreach (var span in intervals) { total += Math.Max(0, span.End - Math.Max(span.Start, end)); end = Math.Max(end, span.End); }
        return total;
    }
    private static string Format(double seconds) => TimeSpan.FromSeconds(seconds).ToString(seconds >= 3600 ? @"h\:mm\:ss" : @"m\:ss", CultureInfo.InvariantCulture);
}

public static class SetTrackParser
{
    private static readonly Regex Timestamp = new(@"(?<!\d)(?<time>(?:\d{1,2}:)?\d{1,2}:\d{2})(?!\d)", RegexOptions.Compiled);
    private static readonly Regex Separator = new(@"\s+[—–-]\s+", RegexOptions.Compiled);

    public static SetSession Parse(string json, string url, bool commentsOnly = false)
    {
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 50 });
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Invalid media metadata.");
        var session = new SetSession { Url = url, Title = Text(root, "title") ?? "Set", Duration = Number(root, "duration") ?? 0 };
        var description = Text(root, "description") ?? "";
        var likelySet = Regex.IsMatch(session.Title, @"\b(dj|set|mix|tracklist|radio show)\b", RegexOptions.IgnoreCase) ||
            description.Contains("tracklist", StringComparison.OrdinalIgnoreCase) ||
            description.Contains("track list", StringComparison.OrdinalIgnoreCase);
        if (!commentsOnly && root.TryGetProperty("chapters", out var chapters) && chapters.ValueKind == JsonValueKind.Array)
        {
            foreach (var chapter in chapters.EnumerateArray().Take(1000))
            {
                var start = Number(chapter, "start_time");
                var end = Number(chapter, "end_time");
                var name = Text(chapter, "title");
                if (start is null || !Valid(start.Value, session.Duration) || string.IsNullOrWhiteSpace(name)) continue;
                var (artist, title) = SplitName(name);
                if (artist.Length == 0 && (!likelySet || GenericLabel(title))) continue;
                session.Tracks.Add(new SetTrack { Start = start.Value, End = end > start && (session.Duration <= 0 || end <= session.Duration + 1) ? end : null,
                    Artist = artist[..Math.Min(artist.Length, 200)], Title = title[..Math.Min(title.Length, 200)], Sources = ["Chapters"], Evidence = name[..Math.Min(name.Length, 300)] });
            }
        }
        if (!commentsOnly) AddLines(session, description, "Description", likelySet);
        if (root.TryGetProperty("comments", out var comments) && comments.ValueKind == JsonValueKind.Array)
            foreach (var comment in comments.EnumerateArray().Take(250))
            {
                var text = Text(comment, "text");
                AddLines(session, text, "Comments", likelySet || text?.Contains("tracklist", StringComparison.OrdinalIgnoreCase) == true);
            }
        session.Tracks = Merge(session.Tracks);
        return session;
    }

    private static void AddLines(SetSession session, string? text, string source, bool likelySet)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        foreach (var raw in text.AsSpan(0, Math.Min(text.Length, source == "Comments" ? 12000 : 50000)).ToString().Split('\n').Take(1000))
        {
            var line = raw.Trim();
            var match = Timestamp.Match(line);
            if (!match.Success || !TryParseTime(match.Groups["time"].Value, out var start)) continue;
            if (!Valid(start, session.Duration)) continue;
            string label;
            if (match.Index <= 12) label = line[(match.Index + match.Length)..].Trim(' ', '-', '–', '—', ':', '.', ']', ')', '|');
            else if (line.Length - match.Index - match.Length <= 3) label = line[..match.Index].Trim(' ', '-', '–', '—', ':', '.', '[', '(', '|');
            else continue;
            if (label.Length < 3 || label.StartsWith("http", StringComparison.OrdinalIgnoreCase)) continue;
            var (artist, title) = SplitName(label);
            if (artist.Length == 0 && (!likelySet || GenericLabel(title) || match.Index > 12)) continue;
            session.Tracks.Add(new SetTrack { Start = start, Artist = artist[..Math.Min(artist.Length, 200)], Title = title[..Math.Min(title.Length, 200)],
                Sources = [source], Evidence = line[..Math.Min(line.Length, 300)] });
        }
    }

    public static List<SetTrack> Merge(IEnumerable<SetTrack> tracks)
    {
        var output = new List<SetTrack>();
        foreach (var track in tracks.Where(x => x.Start >= 0 && !string.IsNullOrWhiteSpace(x.Title)).OrderBy(x => x.Start).Take(2000))
        {
            var existing = output.FirstOrDefault(x => Math.Abs(x.Start - track.Start) <= 15 && Same(x, track));
            if (existing is null) { output.Add(track); continue; }
            foreach (var source in track.Sources) if (!existing.Sources.Contains(source)) existing.Sources.Add(source);
            if (track.End is { } end) existing.End = Math.Max(existing.End ?? existing.Start, end);
            if (track.ProviderScore is { } score) existing.ProviderScore = Math.Max(existing.ProviderScore ?? 0, score);
            existing.AudioHits += track.AudioHits;
            if (existing.Artist.Length == 0 && track.Artist.Length > 0) existing.Artist = track.Artist;
            if (track.Evidence.Length > 0 && !existing.Evidence.Contains(track.Evidence, StringComparison.Ordinal))
            {
                var evidence = (existing.Evidence + " | " + track.Evidence).Trim(' ', '|');
                existing.Evidence = evidence[..Math.Min(evidence.Length, 500)];
            }
        }
        return output.OrderBy(x => x.Start).ToList();
    }

    private static bool Same(SetTrack a, SetTrack b)
    {
        static string Key(string s) => new(s.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
        var aTitle = Key(a.Title); var bTitle = Key(b.Title);
        return aTitle == bTitle || (aTitle.Length >= 5 && bTitle.Length >= 5 && (aTitle.Contains(bTitle) || bTitle.Contains(aTitle)));
    }
    private static bool Valid(double value, double duration) => double.IsFinite(value) && value >= 0 && value < 864000 && (duration <= 0 || value <= duration + 1);
    private static bool GenericLabel(string title) => Regex.IsMatch(title.Trim(), @"^(intro|outro|end|start|break|interlude|conclusion|credits|thanks for watching|track\s*\d+)$", RegexOptions.IgnoreCase);
    public static bool TryParseTime(string text, out double seconds)
    {
        seconds = 0;
        var parts = text.Split(':');
        if (parts.Length is < 2 or > 3 || parts.Any(x => !int.TryParse(x, CultureInfo.InvariantCulture, out _))) return false;
        var numbers = parts.Select(x => int.Parse(x, CultureInfo.InvariantCulture)).ToArray();
        if (numbers.Any(x => x < 0) || numbers[^1] >= 60 || (parts.Length == 3 && numbers[1] >= 60)) return false;
        seconds = parts.Length == 2 ? numbers[0] * 60d + numbers[1] : numbers[0] * 3600d + numbers[1] * 60d + numbers[2];
        return seconds < 864000;
    }
    private static (string Artist, string Title) SplitName(string value)
    {
        var pieces = Separator.Split(value.Trim(), 2);
        return pieces.Length == 2 ? (pieces[0].Trim(), pieces[1].Trim()) : ("", value.Trim());
    }
    private static string? Text(JsonElement root, string property) => root.ValueKind == JsonValueKind.Object && root.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    private static double? Number(JsonElement root, string property) => root.ValueKind == JsonValueKind.Object && root.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number) && double.IsFinite(number) ? number : null;
}

public sealed class SetAnalyzer(ProcessRunner runner)
{
    public async Task<SetSession> AnalyzeAsync(string url, bool comments, CancellationToken token)
    {
        var uri = SafeUrl.Parse(url);
        await SafeUrl.EnsurePublicHostAsync(uri, token);
        var args = new List<string> { "--ignore-config", "--no-plugin-dirs", "--skip-download", "--no-playlist", "--dump-single-json", "--no-warnings" };
        if (comments)
        {
            args.Add("--write-comments");
            args.AddRange(["--extractor-args", "youtube:comment-sort=top;max-comments=150,150,0,0,1"]);
        }
        else args.Add("--no-write-comments");
        args.AddRange(["--", url]);
        var json = await runner.CaptureJsonAsync(args, comments ? TimeSpan.FromSeconds(120) : TimeSpan.FromSeconds(75), token);
        return SetTrackParser.Parse(json, url, commentsOnly: comments);
    }
}

public static class SetSessionStore
{
    internal static string? DirectoryPathOverride { get; set; }
    private static string DirectoryPath => DirectoryPathOverride ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MonoDrop", "sets");
    private static string PathFor(string url) => Path.Combine(DirectoryPath, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url))) + ".json");
    public static SetSession? Load(string url)
    {
        try
        {
            var path = PathFor(url);
            if (!File.Exists(path) || new FileInfo(path).Length > 2_000_000) return null;
            var session = JsonSerializer.Deserialize<SetSession>(File.ReadAllText(path));
            return session?.Url == url && session.Tracks is { Count: <= 2000 } && double.IsFinite(session.Duration) &&
                session.Duration is >= 0 and <= 864000 && session.Tracks.All(x => x is not null && double.IsFinite(x.Start) &&
                x.Start is >= 0 and <= 864000 && (x.End is null || double.IsFinite(x.End.Value)) &&
                x.Title is { Length: <= 200 } && x.Artist is { Length: <= 200 } && x.Evidence is { Length: <= 500 } &&
                x.Sources is { Count: <= 8 } && x.Sources.All(source => source is { Length: <= 30 })) ? session : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }
    public static void Save(SetSession session)
    {
        Directory.CreateDirectory(DirectoryPath);
        var path = PathFor(session.Url);
        var temp = path + ".tmp";
        session.Updated = DateTimeOffset.UtcNow;
        File.WriteAllText(temp, JsonSerializer.Serialize(session));
        File.Move(temp, path, overwrite: true);
    }
}
