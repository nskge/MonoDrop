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
    bool CoverArt = false)
{
    public static readonly string[] VideoFormats = ["Original", "GIF original (se disponível)", "MP4", "MKV", "WEBM"];
    public static readonly string[] AudioFormats = ["MP3", "M4A", "AAC", "OPUS", "FLAC", "WAV", "Original"];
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
    }

    public IReadOnlyList<string> BuildArguments(string url, bool singleItem = false, string? searchQuery = null)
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

        if (CoverArt) args.Add("--write-thumbnail");

        if (AudioOnly)
        {
            args.AddRange(["-f", "bestaudio/best"]);
            if (Format != "Original")
            {
                args.AddRange(["-x", "--audio-format", Format.ToLowerInvariant()]);
                if (Format is not ("FLAC" or "WAV"))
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
            if (Format == "GIF original (se disponível)")
            {
                args.AddRange(["-f", "best[ext=gif]"]);
            }
            else
            {
                var max = Quality == "Melhor disponível" ? "" : $"[height<={Quality[..^1]}]";
                args.AddRange(["-f", Quality == "Melhor disponível" ? "bv+ba/b" : $"bv{max}+ba/b{max}"]);
                if (Format != "Original")
                {
                    var ext = Format.ToLowerInvariant();
                    args.AddRange(["--merge-output-format", ext, "--remux-video", ext]);
                }
            }
        }

        args.AddRange(["--print", "after_move:MONODROP_FILE:%(filepath)s", "--", searchQuery is null ? url : "ytsearch1:" + searchQuery]);
        return args;
    }
}
