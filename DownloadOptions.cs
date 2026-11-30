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
    public static readonly string[] VideoFormats = ["Original", "MP4", "MKV", "WEBM"];
    public static readonly string[] AudioFormats = ["MP3", "M4A", "OPUS", "FLAC", "WAV"];
    public static readonly string[] VideoQualities = ["Melhor disponível", "2160p", "1440p", "1080p", "720p", "480p", "360p"];
    public static readonly string[] AudioQualities = ["Melhor", "320 kbps", "256 kbps", "192 kbps", "128 kbps"];
    public static readonly string[] NameStyles = ["Título", "Canal - título", "Título [ID]"];

    public void Validate()
    {
        if (Urls.Count == 0) throw new ArgumentException("Cole pelo menos um link.");
        foreach (var url in Urls)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
                (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                throw new ArgumentException($"Link inválido: {url}");

            if (uri.Host.EndsWith("spotify.com", StringComparison.OrdinalIgnoreCase) &&
                (uri.AbsolutePath.StartsWith("/track/", StringComparison.OrdinalIgnoreCase) ||
                 uri.AbsolutePath.StartsWith("/album/", StringComparison.OrdinalIgnoreCase) ||
                 uri.AbsolutePath.StartsWith("/playlist/", StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException("O yt-dlp não baixa músicas, álbuns ou playlists musicais do Spotify. Use o link da mídia na plataforma que hospeda o áudio ou vídeo.");
        }
        if (string.IsNullOrWhiteSpace(OutputDirectory)) throw new ArgumentException("Escolha uma pasta de saída.");
        if (!(AudioOnly ? AudioFormats : VideoFormats).Contains(Format)) throw new ArgumentException("Formato inválido.");
        if (!(AudioOnly ? AudioQualities : VideoQualities).Contains(Quality)) throw new ArgumentException("Qualidade inválida.");
        if (!NameStyles.Contains(NameStyle)) throw new ArgumentException("Padrão de nome inválido.");
    }

    public IReadOnlyList<string> BuildArguments(string url)
    {
        Validate();
        var args = new List<string>
        {
            "--ignore-config", "--no-overwrites", "--windows-filenames", "--newline", "--no-colors",
            Playlist ? "--yes-playlist" : "--no-playlist",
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
            args.AddRange(["-f", "bestaudio/best", "-x", "--audio-format", Format.ToLowerInvariant()]);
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

        args.Add(url);
        return args;
    }
}
