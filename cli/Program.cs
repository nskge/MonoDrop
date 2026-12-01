using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using MonoDrop;

return await MainAsync(args);

static async Task<int> MainAsync(string[] args)
{
    if (args.Length == 0 || args[0] is "help" or "--help" or "-h")
    {
        Help();
        return 0;
    }
    if (args[0] is not ("info" or "download") || args.Length < 2)
    {
        Help();
        return 2;
    }
    var command = args[0];
    var url = args[1];
    string? output = null;
    string? format = null;
    var audio = false;
    for (var i = 2; i < args.Length; i++)
    {
        if (args[i] == "--out" && i + 1 < args.Length) output = args[++i];
        else if (args[i] == "--format" && i + 1 < args.Length) format = args[++i].ToLowerInvariant();
        else if (args[i] == "--audio") audio = true;
        else { Console.Error.WriteLine("Opção inválida: " + args[i]); return 2; }
    }
    if (command == "info" && (output is not null || format is not null || audio)) return UsageError("info aceita apenas um link.");
    if (format is not null && format is not ("mp3" or "m4a" or "opus" or "flac" or "wav"))
        return UsageError("Formato de áudio inválido. Use mp3, m4a, opus, flac ou wav.");
    if (format is not null) audio = true;

    using var cancel = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancel.Cancel(); };
    try
    {
        var uri = SafeUrl.Parse(url);
        await SafeUrl.EnsurePublicHostAsync(uri, cancel.Token);
        var spotify = SpotifyCatalog.TryIdentify(uri, out _, out _);
        if (SafeUrl.IsSpotifyMusic(uri) && !spotify)
            return UsageError("Use um link público de faixa, álbum ou playlist em open.spotify.com.");
        if (command == "info")
        {
            if (spotify) PrintSpotify(await SpotifyCatalog.ReadAsync(url, cancel.Token));
            else await PrintGenericAsync(url, cancel.Token);
            return 0;
        }

        output = Path.GetFullPath(output ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"));
        Directory.CreateDirectory(output);
        if (spotify)
        {
            var catalog = await SpotifyCatalog.ReadAsync(url, cancel.Token);
            var tracks = catalog.Tracks.Count > 0 ? catalog.Tracks : [new SpotifyTrack(catalog.Title, catalog.Artist)];
            Console.WriteLine($"{catalog.Title} — {tracks.Count} faixa(s)");
            if (catalog.Truncated) Console.WriteLine("Aviso: a página pública do Spotify mostrou apenas parte da playlist.");
            var failed = 0;
            foreach (var track in tracks)
            {
                cancel.Token.ThrowIfCancellationRequested();
                Console.WriteLine($"\nBuscando: {track.Artist} — {track.Title}");
                var query = $"ytsearch1:{track.Artist} {track.Title} official audio";
                if (await RunYtDlpAsync(DownloadArgs(query, output, format ?? "mp3"), cancel.Token) != 0) failed++;
            }
            Console.WriteLine($"Concluído: {tracks.Count - failed}/{tracks.Count} faixa(s).");
            return failed == 0 ? 0 : 1;
        }
        return await RunYtDlpAsync(DownloadArgs(url, output, audio ? format ?? "mp3" : null), cancel.Token);
    }
    catch (OperationCanceledException) { Console.Error.WriteLine("Cancelado."); return 130; }
    catch (Exception ex) when (ex is ArgumentException or IOException or HttpRequestException or JsonException or InvalidOperationException or System.Net.Sockets.SocketException or System.ComponentModel.Win32Exception)
    {
        Console.Error.WriteLine(SafeUrl.RedactInline(ex.Message));
        return 1;
    }
}

static void Help()
{
    Console.WriteLine("MONODROP CLI — Linux, macOS e Windows");
    Console.WriteLine("  monodrop info <url>");
    Console.WriteLine("  monodrop download <url> [--out PASTA] [--audio] [--format mp3|m4a|opus|flac|wav]");
    Console.WriteLine("Requer yt-dlp e FFmpeg instalados no PATH. Ctrl+C cancela.");
}

static int UsageError(string message) { Console.Error.WriteLine(message); return 2; }

static void PrintSpotify(SpotifyCatalog catalog)
{
    Console.WriteLine($"{catalog.Title} — {catalog.Artist} [Spotify]");
    for (var i = 0; i < catalog.Tracks.Count; i++)
        Console.WriteLine($"{i + 1,3}. {catalog.Tracks[i].Artist} — {catalog.Tracks[i].Title}");
    if (catalog.Truncated) Console.WriteLine("Aviso: o Spotify mostrou apenas parte da playlist pública.");
}

static async Task PrintGenericAsync(string url, CancellationToken token)
{
    var output = await CaptureYtDlpAsync(["--ignore-config", "--no-plugin-dirs", "--skip-download", "--flat-playlist", "--dump-single-json", "--", url], token);
    using var doc = JsonDocument.Parse(output);
    var root = doc.RootElement;
    Console.WriteLine(root.TryGetProperty("title", out var title) ? title.GetString() : "Mídia sem título");
    if (root.TryGetProperty("entries", out var entries) && entries.ValueKind == JsonValueKind.Array)
        Console.WriteLine($"{entries.GetArrayLength()} item(ns) na lista.");
}

static List<string> DownloadArgs(string input, string output, string? format)
{
    var result = new List<string> { "--ignore-config", "--no-plugin-dirs", "--no-overwrites", "--newline", "--no-colors", "-P", output, "-o", "%(title)s.%(ext)s" };
    if (format is not null) result.AddRange(["-f", "bestaudio/best", "-x", "--audio-format", format]);
    result.AddRange(["--", input]);
    return result;
}

static async Task<int> RunYtDlpAsync(IReadOnlyList<string> args, CancellationToken token)
{
    using var process = StartYtDlp(args);
    using var registration = token.Register(() => Kill(process));
    try
    {
        var stdout = ReadLines(process.StandardOutput, Console.WriteLine);
        var stderr = ReadLines(process.StandardError, Console.Error.WriteLine);
        var exit = process.WaitForExitAsync(token);
        var first = await Task.WhenAny(stdout, stderr, exit);
        if (first.IsFaulted) { Kill(process); await first; }
        await Task.WhenAll(stdout, stderr, exit);
        return process.ExitCode;
    }
    catch { Kill(process); throw; }
}

static async Task<string> CaptureYtDlpAsync(IReadOnlyList<string> args, CancellationToken token)
{
    using var process = StartYtDlp(args);
    using var registration = token.Register(() => Kill(process));
    try
    {
        var stdout = ReadLimited(process.StandardOutput, 24 * 1024 * 1024, token);
        var stderr = ReadLimited(process.StandardError, 64 * 1024, token);
        var exit = process.WaitForExitAsync(token);
        var first = await Task.WhenAny(stdout, stderr, exit);
        if (first.IsFaulted) { Kill(process); await first; }
        await Task.WhenAll(stdout, stderr, exit);
        if (process.ExitCode != 0) throw new InvalidOperationException(SafeUrl.RedactInline((await stderr).Trim()));
        return await stdout;
    }
    catch { Kill(process); throw; }
}

static Process StartYtDlp(IReadOnlyList<string> args)
{
    var name = OperatingSystem.IsWindows() ? "yt-dlp.exe" : "yt-dlp";
    var process = new Process { StartInfo = new ProcessStartInfo
    {
        FileName = name, UseShellExecute = false, CreateNoWindow = true,
        RedirectStandardOutput = true, RedirectStandardError = true,
        StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
    } };
    foreach (var arg in args) process.StartInfo.ArgumentList.Add(arg);
    process.Start();
    return process;
}

static async Task ReadLines(StreamReader reader, Action<string> write)
{
    while (await reader.ReadLineAsync() is { } line) write(SafeUrl.RedactInline(line));
}

static async Task<string> ReadLimited(StreamReader reader, int limit, CancellationToken token)
{
    var text = new StringBuilder();
    var buffer = new char[8192];
    while (true)
    {
        var count = await reader.ReadAsync(buffer.AsMemory(), token);
        if (count == 0) return text.ToString();
        if (text.Length + count > limit) throw new InvalidDataException("A resposta excedeu o limite permitido.");
        text.Append(buffer, 0, count);
    }
}

static void Kill(Process process)
{
    try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
    catch (InvalidOperationException) { }
    catch (System.ComponentModel.Win32Exception) { }
}

internal sealed record SpotifyTrack(string Title, string Artist);

internal sealed record SpotifyCatalog(string Title, string Artist, IReadOnlyList<SpotifyTrack> Tracks, bool Truncated)
{
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = TimeSpan.FromSeconds(30) };
    private static readonly Regex NextData = new("<script id=\"__NEXT_DATA__\"[^>]*>([^<]+)</script>", RegexOptions.Compiled);

    public static bool TryIdentify(Uri uri, out string kind, out string id)
    {
        kind = id = "";
        if (!uri.IdnHost.Equals("open.spotify.com", StringComparison.OrdinalIgnoreCase)) return false;
        var parts = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var offset = parts.Length > 0 && parts[0].StartsWith("intl-", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        if (parts.Length != offset + 2 || parts[offset] is not ("track" or "album" or "playlist") || parts[offset + 1].Length != 22 || !parts[offset + 1].All(char.IsAsciiLetterOrDigit)) return false;
        kind = parts[offset]; id = parts[offset + 1]; return true;
    }

    public static async Task<SpotifyCatalog> ReadAsync(string url, CancellationToken token)
    {
        if (!TryIdentify(SafeUrl.Parse(url), out var kind, out var id)) throw new ArgumentException("Link Spotify inválido.");
        using var response = await Client.GetAsync($"https://open.spotify.com/embed/{kind}/{id}", HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
        const int max = 8 * 1024 * 1024;
        if (response.Content.Headers.ContentLength is > max) throw new InvalidDataException("Metadados Spotify muito grandes.");
        await using var input = await response.Content.ReadAsStreamAsync(token);
        using var output = new MemoryStream();
        var buffer = new byte[32 * 1024];
        while (true)
        {
            var count = await input.ReadAsync(buffer, token);
            if (count == 0) break;
            if (output.Length + count > max) throw new InvalidDataException("Metadados Spotify muito grandes.");
            output.Write(buffer, 0, count);
        }
        var match = NextData.Match(Encoding.UTF8.GetString(output.GetBuffer(), 0, (int)output.Length));
        if (!match.Success) throw new InvalidDataException("Metadados públicos do Spotify indisponíveis.");
        using var doc = JsonDocument.Parse(match.Groups[1].Value);
        var entity = Get(Get(Get(Get(Get(doc.RootElement, "props"), "pageProps"), "state"), "data"), "entity");
        if (entity.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Conteúdo indisponível no Spotify.");
        var title = Text(entity, "name") ?? Text(entity, "title") ?? "Sem título";
        var artist = Text(entity, "subtitle") ?? Artists(entity);
        if (kind == "track") return new(title, artist, [], false);
        var list = Get(entity, "trackList");
        if (list.ValueKind != JsonValueKind.Array) throw new InvalidDataException("Lista de faixas indisponível.");
        var tracks = list.EnumerateArray().Where(x => Text(x, "uri")?.StartsWith("spotify:track:", StringComparison.Ordinal) == true)
            .Select(x => new SpotifyTrack(Text(x, "title") ?? "Sem título", Text(x, "subtitle") ?? Artists(x))).ToArray();
        if (tracks.Length == 0) throw new InvalidDataException("Nenhuma faixa pública encontrada.");
        return new(title, artist, tracks, kind == "playlist" && list.GetArrayLength() >= 100);
    }

    private static JsonElement Get(JsonElement value, string key) => value.ValueKind == JsonValueKind.Object && value.TryGetProperty(key, out var found) ? found : default;
    private static string? Text(JsonElement value, string key) => Get(value, key) is { ValueKind: JsonValueKind.String } found ? found.GetString() : null;
    private static string Artists(JsonElement value)
    {
        var artists = Get(value, "artists");
        if (artists.ValueKind != JsonValueKind.Array) return "Artista não informado";
        return string.Join(", ", artists.EnumerateArray().Select(x => Text(x, "name")).Where(x => !string.IsNullOrWhiteSpace(x)));
    }
}
