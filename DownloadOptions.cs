using System.IO;

namespace MonoDrop;

public sealed record DownloadOptions(
    IReadOnlyList<string> Urls,
    bool AudioOnly,
    string Format,
    string Quality,
    string OutputDirectory,
    string NameStyle,
    bool Playlist,
    bool CoverArt = false,
    double? SegmentStart = null,
    double? SegmentEnd = null,
    string? SegmentTitle = null)
{
    public const string GifFormat = "GIF";
    public static readonly string[] VideoFormats = ["Original", GifFormat, "MP4", "MKV", "WEBM"];
    public static readonly string[] AudioFormats = ["MP3", "M4A", "AAC", "OPUS", "FLAC", "WAV", "AIFF", "Original"];
    public static readonly string[] VideoQualities = ["Melhor disponível", "2160p", "1440p", "1080p", "720p", "480p", "360p"];
    public static readonly string[] AudioQualities = ["Melhor", "320 kbps", "256 kbps", "192 kbps", "128 kbps"];
    public static readonly string[] NameStyles = ["Título", "Canal - título", "Título [ID]"];

    public void Validate()
    {
        if (Urls.Count == 0) throw new ArgumentException("Cole pelo menos um link.");
        if (Urls.Count > 500) throw new ArgumentException("Limite de 500 links por lote.");
        foreach (var url in Urls)
        {
            var uri = SafeUrl.Parse(url);
            if (SafeUrl.IsSpotifyMusic(uri) && (!AudioOnly || !SpotifySource.TryIdentify(uri, out _, out _)))
                throw new ArgumentException("Links do Spotify exigem um link válido de faixa, álbum ou playlist e o modo Música.");
        }
        if (string.IsNullOrWhiteSpace(OutputDirectory) || !Path.IsPathFullyQualified(OutputDirectory))
            throw new ArgumentException("Escolha uma pasta de saída com caminho absoluto.");
        if (File.Exists(OutputDirectory)) throw new ArgumentException("O destino é um arquivo, não uma pasta.");
        if (!(AudioOnly ? AudioFormats : VideoFormats).Contains(Format)) throw new ArgumentException("Formato inválido.");
        if (!(AudioOnly ? AudioQualities : VideoQualities).Contains(Quality)) throw new ArgumentException("Qualidade inválida.");
        if (!NameStyles.Contains(NameStyle)) throw new ArgumentException("Padrão de nome inválido.");
        if (SegmentStart is not null || SegmentEnd is not null)
        {
            if (!AudioOnly || Playlist || Urls.Count != 1 || SegmentStart is not { } start || SegmentEnd is not { } end ||
                !double.IsFinite(start) || !double.IsFinite(end) || start < 0 || end <= start || end - start < 2 || end - start > 14400)
                throw new ArgumentException("Choose a valid audio segment between 2 seconds and 4 hours.");
        }
    }

    public IReadOnlyList<string> BuildArguments(string url, bool singleItem = false, string? searchQuery = null, string? ffmpegDirectory = null)
    {
        Validate();
        SafeUrl.Parse(url);
        var args = new List<string>
        {
            "--ignore-config", "--no-plugin-dirs", "--no-overwrites", "--windows-filenames",
            "--newline", "--no-colors", "--no-simulate",
            singleItem || !Playlist ? "--no-playlist" : "--yes-playlist",
            "-P", OutputDirectory,
            "-o", NameStyle switch
            {
                "Canal - título" => "%(uploader,channel|Autor)s - %(title)s.%(ext)s",
                "Título [ID]" => "%(title)s [%(id)s].%(ext)s",
                _ => "%(title)s.%(ext)s"
            }
        };

        if (!string.IsNullOrWhiteSpace(ffmpegDirectory))
            args.AddRange(["--ffmpeg-location", ffmpegDirectory]);

        if (CoverArt) args.Add("--write-thumbnail");

        if (SegmentStart is { } clipStart && SegmentEnd is { } clipEnd)
        {
            static string Clock(double seconds) => TimeSpan.FromSeconds(seconds).ToString(@"hh\:mm\:ss\.fff", System.Globalization.CultureInfo.InvariantCulture);
            args.AddRange(["--download-sections", $"*{Clock(clipStart)}-{Clock(clipEnd)}", "--force-keyframes-at-cuts"]);
            var name = new string((SegmentTitle ?? "set clip").Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' or '.' or '(' or ')').Take(90).ToArray()).Trim(' ', '.');
            if (name.Length == 0) name = "set clip";
            var outputIndex = args.IndexOf("-o") + 1;
            args[outputIndex] = $"{name} [set {Math.Floor(clipStart):0}-{Math.Ceiling(clipEnd):0}].%(ext)s";
        }

        if (AudioOnly)
        {
            args.AddRange(["-f", "bestaudio/best"]);
            args.Add("--embed-metadata");
            if (Format is "MP3" or "M4A" or "OPUS" or "FLAC") args.Add("--embed-thumbnail");
            if (Format == "AIFF") args.AddRange(["--write-thumbnail", "--convert-thumbnails", "jpg"]);
            if (Format != "Original")
            {
                args.AddRange(["-x", "--audio-format", Format == "AIFF" ? "wav" : Format.ToLowerInvariant()]);
                if (Format is not ("FLAC" or "WAV" or "AIFF"))
                {
                    args.Add("--audio-quality");
                    args.Add(Quality switch
                    {
                        "Melhor" => "0",
                        "320 kbps" => "320K",
                        "256 kbps" => "256K",
                        "192 kbps" => "192K",
                        _ => "128K"
                    });
                }
            }
        }
        else
        {
            var max = Quality == "Melhor disponível" ? "" : $"[height<={Quality[..^1]}]";
            args.AddRange(["-f", Quality == "Melhor disponível" ? "bv+ba/b" : $"bv{max}+ba/b{max}"]);
            if (Format == GifFormat)
            {
                args.AddRange(["--recode-video", "gif"]);
            }
            else if (Format != "Original")
            {
                var ext = Format.ToLowerInvariant();
                args.AddRange(["--merge-output-format", ext, "--remux-video", ext]);
            }
        }

        args.AddRange(["--print", "after_move:MONODROP_FILE:%(filepath)s", "--", searchQuery is null ? url : "ytsearch1:" + searchQuery]);
        return args;
    }
}
