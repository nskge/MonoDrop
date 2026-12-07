using System.Globalization;
using System.IO;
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
    public int AudioHits { get; set; }
    public string? ReferenceUrl { get; set; }
    public string? ArtworkUrl { get; set; }
    public bool NeedsReview { get; set; }
    public bool ManuallyEdited { get; set; }
    [JsonIgnore]
    public SetRecordingCandidate? SuggestedRecording { get; set; }
    [JsonIgnore]
    public bool LookupCompleted { get; set; }
    [JsonIgnore]
    public string DownloadChoice { get; set; } = "";
    [JsonIgnore]
    public bool CanDownloadChoice { get; set; }
    [JsonIgnore]
    public bool CanDownloadFullTrack { get; set; }
    [JsonIgnore]
    public bool CanDownloadClip { get; set; }
    [JsonIgnore]
    public bool CanPreviewRecording { get; set; }
    [JsonIgnore]
    public bool CanOpenTrackLink { get; set; }
    [JsonIgnore]
    public string TimeText => TimeSpan.FromSeconds(Start).ToString(Start >= 3600 ? @"h\:mm\:ss" : @"m\:ss", CultureInfo.InvariantCulture);
    [JsonIgnore]
    public string Name => string.IsNullOrWhiteSpace(Artist) ? Title : Artist + " — " + Title;
    [JsonIgnore]
    public string SourcesText => string.Join(" + ", Sources.Select(x => Localization.Translate(x == "Chapters" ? "Metadata chapters" : x)));
    [JsonIgnore]
    public string Confidence => Localization.Translate(ManuallyEdited ? "Manually reviewed" : NeedsReview ? "Review" :
        Sources.Contains("Shazam audio") && Sources.Count >= 2 ? "High" :
        (!string.IsNullOrWhiteSpace(Artist) && (Sources.Contains("Chapters") || Sources.Contains("Description"))) || AudioHits >= 2 ? "Medium" : "Low");
}

public sealed class SetSession
{
    public string Url { get; set; } = "";
    public string Title { get; set; } = "";
    public double Duration { get; set; }
    public List<SetTrack> Tracks { get; set; } = [];
    public bool AudioAnalyzed { get; set; }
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
                AddCommentTracklist(session, text);
            }
        session.Tracks = Merge(session.Tracks);
        InferTextEnds(session);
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

    private static void AddCommentTracklist(SetSession session, string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 12000) return;
        var candidate = new SetSession { Duration = session.Duration };
        AddLines(candidate, text, "Comments", true);
        var tracks = candidate.Tracks.ToArray();
        var distinctTimes = tracks.Select(x => x.Start).Distinct().Count();
        var hasHeading = Regex.IsMatch(text, @"\b(track\s*list|tracklist|setlist|song\s*list|faixas|músicas)\b", RegexOptions.IgnoreCase);
        if (distinctTimes < (hasHeading ? 3 : 4)) return;
        if (!hasHeading && tracks.Count(x => !string.IsNullOrWhiteSpace(x.Artist)) < Math.Max(2, tracks.Length / 2)) return;
        if (tracks.Any(x => GenericLabel(x.Title))) return;
        var lines = text.Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0).ToArray();
        var timestampLines = lines.Count(x => Timestamp.IsMatch(x));
        if (timestampLines == 0 || tracks.Length < timestampLines * 0.7) return;
        if (tracks.Zip(tracks.Skip(1), (a, b) => b.Start - a.Start).Any(x => x is <= 0 or > 1800)) return;
        session.Tracks.AddRange(tracks);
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

    private static void InferTextEnds(SetSession session)
    {
        if (session.Duration <= 0 || session.Tracks.Count < 3) return;
        var tracks = session.Tracks.OrderBy(x => x.Start).ToArray();
        for (var index = 0; index < tracks.Length; index++)
        {
            var track = tracks[index];
            if (track.End is not null || !(track.Sources.Contains("Description") || track.Sources.Contains("Comments"))) continue;
            var next = index + 1 < tracks.Length ? tracks[index + 1].Start : session.Duration;
            if (next > track.Start && next - track.Start <= 600) track.End = next;
        }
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
        var credited = Regex.Match(value.Trim(), @"^(?<title>.+?),\s+by\s+(?<artist>[^,]{2,120})$", RegexOptions.IgnoreCase);
        if (credited.Success)
            return (credited.Groups["artist"].Value.Trim(), credited.Groups["title"].Value.Trim());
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
