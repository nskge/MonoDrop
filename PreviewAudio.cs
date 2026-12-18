using System.Globalization;
using System.IO;

namespace MonoDrop;

public static class PreviewAudio
{
    private static readonly HashSet<string> AudioExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".m4a", ".webm", ".opus", ".mp3", ".ogg", ".mp4", ".wav" };

    public static async Task<string> CreateAsync(string url, double at, double? duration, string workdir, CancellationToken token)
    {
        if (!double.IsFinite(at) || at < 0 || at >= 14400 || duration is { } limit && at >= limit)
            throw new ArgumentOutOfRangeException(nameof(at));
        var ffmpeg = ToolLocator.Find("ffmpeg.exe") ?? throw new FileNotFoundException("FFmpeg is unavailable.");
        Directory.CreateDirectory(workdir);
        var target = Path.Combine(workdir, "preview-" + ((int)at).ToString(CultureInfo.InvariantCulture) + ".mp3");
        if (ValidPreview(target)) return target;

        var source = Directory.GetFiles(workdir, "source.*").FirstOrDefault(path => AudioExtensions.Contains(Path.GetExtension(path)));
        var sourceName = "preview-source-" + ((int)at).ToString(CultureInfo.InvariantCulture);
        var temporaryPreview = target + ".tmp.mp3";
        try
        {
            if (source is null)
            {
                var ytDlp = ToolLocator.Find("yt-dlp.exe") ?? throw new FileNotFoundException("yt-dlp is unavailable.");
                var uri = SafeUrl.Parse(url);
                await SafeUrl.EnsurePublicHostAsync(uri, token);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromSeconds(45));
                var end = Math.Min(duration ?? at + 15, at + 15);
                static string Clock(double seconds) => TimeSpan.FromSeconds(seconds).ToString(@"hh\:mm\:ss\.fff", CultureInfo.InvariantCulture);
                var exit = await new ProcessRunner(ytDlp).RunLinesAsync(
                    ["--ignore-config", "--no-plugin-dirs", "--no-playlist", "--quiet", "--no-warnings",
                        "--download-sections", $"*{Clock(at)}-{Clock(end)}", "--force-keyframes-at-cuts",
                        "--ffmpeg-location", Path.GetDirectoryName(ffmpeg)!, "-f", "worstaudio/bestaudio",
                        "-P", workdir, "-o", sourceName + ".%(ext)s", "--", uri.AbsoluteUri], _ => { }, timeout.Token);
                if (exit != 0) throw new InvalidDataException("Could not fetch the short preview.");
                source = Directory.GetFiles(workdir, sourceName + ".*").FirstOrDefault(path => AudioExtensions.Contains(Path.GetExtension(path)));
                if (source is null || new FileInfo(source).Length > 2_000_000)
                    throw new InvalidDataException("Short preview exceeded the safe size limit.");
            }

            var offset = Path.GetFileName(source).StartsWith(sourceName + ".", StringComparison.Ordinal) ? 0 : at;
            var converted = await new ProcessRunner(ffmpeg).RunLinesAsync(
                ["-nostdin", "-hide_banner", "-loglevel", "error", "-y", "-ss", offset.ToString(CultureInfo.InvariantCulture),
                    "-i", source, "-t", "15", "-vn", "-ac", "1", "-b:a", "48k", temporaryPreview], _ => { }, token);
            if (converted != 0 || !ValidPreview(temporaryPreview)) throw new InvalidDataException("Could not create the short preview.");
            File.Move(temporaryPreview, target, overwrite: true);
            return target;
        }
        finally
        {
            try { if (File.Exists(temporaryPreview)) File.Delete(temporaryPreview); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static bool ValidPreview(string path) => File.Exists(path) && new FileInfo(path).Length is >= 1000 and <= 300000;
}
