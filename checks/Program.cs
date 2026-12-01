using System.Diagnostics;
using System.IO;
using System.Text.Json;
using MonoDrop;

static void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}

Localization.SetLanguage(Localization.English);
Check(Localization.Translate("Início") == "Home", "English UI translation failed.");
Localization.SetLanguage(Localization.BrazilianPortuguese);
Check(Localization.Translate("Download queue") == "Fila de downloads", "Brazilian Portuguese UI translation failed.");
Localization.SetLanguage(Localization.English);

var video = new DownloadOptions(["https://www.youtube.com/watch?v=abc"], false, "MP4", "1080p", @"C:\Downloads", "Título [ID]", true);
var videoArgs = video.BuildArguments(video.Urls[0], singleItem: true);
Check(videoArgs.Contains("bv[height<=1080]+ba/b[height<=1080]"), "Limite de resolução não aplicado.");
Check(videoArgs.Contains("--remux-video") && videoArgs.Contains("mp4"), "Formato MP4 não aplicado.");
Check(videoArgs.Contains("--no-playlist") && !videoArgs.Contains("--yes-playlist"), "Faixa individual deve bloquear playlist.");
var gifArgs = (video with { Format = DownloadOptions.GifFormat }).BuildArguments(video.Urls[0], singleItem: true);
Check(gifArgs.Contains("--recode-video") && gifArgs.Contains("gif") && gifArgs.Contains("bv[height<=1080]+ba/b[height<=1080]"),
    "O modo GIF deve baixar vídeo e convertê-lo com FFmpeg.");
Check(!gifArgs.Contains("best[ext=gif]") && !gifArgs.Contains("--remux-video"),
    "O modo GIF não pode depender de uma fonte GIF nem tentar apenas remuxar vídeo.");
Check(videoArgs[^2] == "--" && videoArgs[^1] == video.Urls[0], "URL deve vir após o terminador de opções.");
Check(videoArgs.Contains("--no-plugin-dirs"), "Plugins locais deveriam estar desativados.");

var audio = new DownloadOptions(["https://example.org/media"], true, "MP3", "192 kbps", @"C:\Downloads", "Título", true);
var audioArgs = audio.BuildArguments(audio.Urls[0]);
Check(audioArgs.Contains("-x") && audioArgs.Contains("mp3") && audioArgs.Contains("192K"), "Conversão de áudio incorreta.");
Check(audioArgs.Contains("--yes-playlist"), "Playlist deveria estar ativada.");
Check((audio with { CoverArt = true }).BuildArguments(audio.Urls[0]).Contains("--write-thumbnail"), "Download de capa não ativado.");
Check(!(audio with { Format = "FLAC", Quality = "Melhor" }).BuildArguments(audio.Urls[0]).Contains("--audio-quality"), "FLAC não deve receber bitrate.");
var original = (audio with { Format = "Original" }).BuildArguments(audio.Urls[0]);
Check(!audioArgs.Any(argument => argument.Contains("cookies", StringComparison.OrdinalIgnoreCase)), "O build público não deve encaminhar cookies.");
Check(!original.Contains("-x") && !original.Contains("--audio-quality"), "Formato original não deve converter.");

var spotifyUrl = "https://open.spotify.com/track/4uLU6hMCjMI75M1A2tKUQC";
Check(SpotifySource.TryIdentify(SafeUrl.Parse(spotifyUrl), out var spotifyKind, out var spotifyId) &&
    spotifyKind == "track" && spotifyId == "4uLU6hMCjMI75M1A2tKUQC", "Link Spotify válido não identificado.");
var spotify = audio with { Urls = [spotifyUrl] };
var spotifyArgs = spotify.BuildArguments(spotifyUrl, singleItem: true, searchQuery: "Rick Astley Never Gonna Give You Up official audio");
Check(spotifyArgs[^1] == "ytsearch1:Rick Astley Never Gonna Give You Up official audio", "Busca da faixa Spotify não encaminhada ao yt-dlp.");
try { (spotify with { AudioOnly = false, Format = "MP4", Quality = "1080p" }).Validate(); throw new Exception("Spotify aceito como vídeo."); }
catch (ArgumentException) { }

foreach (var badUrl in new[]
{
    "file:///C:/private.txt", "javascript:alert(1)", "data:text/plain,a",
    "http://localhost/admin", "http://127.0.0.1/a", "http://192.168.1.2/a",
    "http://[::1]/", "https://user:pass@example.org/x",
    "https://open.spotify.com/intl-pt/track/abc"
})
{
    try
    {
        (audio with { Urls = [badUrl] }).Validate();
        throw new Exception($"URL insegura aceita: {badUrl}");
    }
    catch (ArgumentException) { }
}
Check(SafeUrl.Redact("https://example.org/a?token=secret") == "https://example.org/a", "Parâmetros não foram removidos do log.");

var playlistJson = """
{
  "_type": "playlist",
  "title": "Set de teste",
  "uploader": "Autor",
  "extractor_key": "YoutubeTab",
  "thumbnail": "https://img.example.org/playlist.jpg",
  "playlist_count": 3,
  "entries": [
    {"id":"a1","title":"Faixa 1","uploader":"Artista A","url":"https://www.youtube.com/watch?v=a1","duration":120,"thumbnail":"https://img.example.org/a.jpg"},
    {"id":"b2","title":"Faixa 2","ie_key":"Youtube","duration":180},
    {"id":"c3","title":"Indisponível","url":"relative"}
  ]
}
""";
var playlist = MediaAnalysis.Parse(playlistJson, "https://www.youtube.com/playlist?list=PL123");
Check(playlist.IsCollection && playlist.Kind == MediaKind.Playlist, "Playlist não identificada.");
Check(playlist.Tracks.Count == 3 && playlist.ReportedCount == 3, "Faixas da playlist não lidas.");
Check(playlist.Tracks[0].Url!.Contains("watch?v=a1"), "URL da primeira faixa incorreta.");
Check(playlist.Tracks[1].Url == "https://www.youtube.com/watch?v=b2", "URL individual do YouTube não construída.");
Check(!playlist.Tracks[2].IsAvailable && !playlist.Tracks[2].Selected, "Faixa indisponível deveria ser desmarcada.");
Check(playlist.ThumbnailCandidates[0] == "https://img.example.org/playlist.jpg", "Capa oficial deveria ter prioridade.");
Check(playlist.Duration is null, "Duração parcial não deve ser apresentada como total.");
var flatPlaylist = MediaAnalysis.Parse("""{"_type":"playlist","entries":[{"id":"1084501414","ie_key":"Soundcloud","url":"https://soundcloud.com/example/track"}]}""", "https://soundcloud.com/example/sets/sample");
Check(flatPlaylist.Tracks[0].Title == "Identificando faixa…" && flatPlaylist.Tracks[0].NeedsEnrichment,
    "IDs sem título não devem aparecer como nomes de músicas.");
var changedNames = new List<string>();
flatPlaylist.Tracks[0].PropertyChanged += (_, change) => changedNames.Add(change.PropertyName ?? "");
flatPlaylist.Tracks[0].Title = "Título identificado";
flatPlaylist.Tracks[0].Artist = "Artista identificado";
Check(changedNames.Contains(nameof(TrackInfo.Title)) && changedNames.Contains(nameof(TrackInfo.Artist)),
    "Detalhes complementares devem atualizar os cards sem recriar a playlist.");
playlist.Tracks[0].Selected = false;
Check(playlist.Tracks.Count(x => x.Selected) == 1, "Seleção individual da faixa falhou.");
var single = MediaAnalysis.Parse("""{"title":"Música","uploader":"Autor","vcodec":"none","abr":128,"webpage_url":"https://example.org/song"}""", "https://example.org/song");
Check(single.Kind == MediaKind.Music && single.OriginalQuality!.Contains("128"), "Música individual ou qualidade original não identificada.");

var settingsPath = Path.Combine(Path.GetTempPath(), "monodrop-check-" + Guid.NewGuid().ToString("N") + ".json");
try
{
    Check(Path.IsPathFullyQualified(DownloadsFolder.GetPath()), "O Windows não retornou uma pasta Downloads válida.");
    Check(AppSettings.LoadFrom(settingsPath, @"D:\Downloads").OutputDirectory == @"D:\Downloads",
        "Uma instalação nova deve usar a pasta Downloads retornada pelo Windows.");
    var settings = new AppSettings { OutputDirectory = @"C:\Media", UseSystemDownloads = false, AudioOnly = false, AnimateBackground = false, Language = Localization.BrazilianPortuguese };
    settings.SaveTo(settingsPath);
    var restored = AppSettings.LoadFrom(settingsPath);
    Check(restored.OutputDirectory == @"C:\Media" && !restored.AudioOnly && !restored.AnimateBackground && restored.Language == Localization.BrazilianPortuguese,
        "Persistência de configurações falhou.");
    var redirectedDownloads = @"D:\Downloads";
    File.WriteAllText(settingsPath, "{\"SchemaVersion\":1,\"OutputDirectory\":" + JsonSerializer.Serialize(DownloadsFolder.LegacyPath) + "}");
    var redirected = AppSettings.LoadFrom(settingsPath, redirectedDownloads);
    Check(redirected.OutputDirectory == redirectedDownloads && redirected.UseSystemDownloads && redirected.SchemaVersion == 2,
        "O padrão antigo não foi migrado para a pasta Downloads redirecionada.");
    Check(AppSettings.LoadFrom(settingsPath, @"E:\Downloads").OutputDirectory == @"E:\Downloads",
        "A pasta padrão deve acompanhar mudanças futuras no Windows.");
    Check(AppSettings.LoadFrom(settingsPath, @"F:\Downloads").OutputDirectory == @"F:\Downloads",
        "A preferência por Downloads deve permanecer após a migração.");
    settings.SaveTo(settingsPath);
    Check(AppSettings.LoadFrom(settingsPath, redirectedDownloads).OutputDirectory == @"C:\Media",
        "Uma pasta escolhida manualmente não deve ser substituída.");
    File.WriteAllText(settingsPath, """{"OutputDirectory":"C:\\Media","Language":"pt-BR","CookiesSource":"file","CookiesFile":"C:\\private\\reddit.txt"}""");
    var migratedSettings = AppSettings.LoadFrom(settingsPath);
    Check(migratedSettings.Language == Localization.English, "Legacy settings should migrate to English once.");
    var migratedJson = File.ReadAllText(settingsPath);
    Check(!migratedJson.Contains("CookiesFile", StringComparison.Ordinal) && !migratedJson.Contains("CookiesSource", StringComparison.Ordinal),
        "Legacy authentication settings should be removed during migration.");
    migratedSettings.Language = Localization.BrazilianPortuguese;
    migratedSettings.SaveTo(settingsPath);
    Check(AppSettings.LoadFrom(settingsPath).Language == Localization.BrazilianPortuguese, "The selected language should persist after migration.");
    File.WriteAllText(settingsPath, """{"SchemaVersion":1,"VideoFormat":"GIF original (se disponível)"}""");
    Check(AppSettings.LoadFrom(settingsPath).VideoFormat == DownloadOptions.GifFormat &&
          File.ReadAllText(settingsPath).Contains("\"VideoFormat\":\"GIF\"", StringComparison.Ordinal),
        "A escolha antiga de GIF deve migrar para a conversão de vídeo em GIF.");
    File.WriteAllText(settingsPath, "{bad json");
    var fallback = AppSettings.LoadFrom(settingsPath);
    Check(fallback.AudioOnly && AppSettings.LastWarning is not null, "Configuração corrompida deveria usar padrão e avisar.");
}
finally { if (File.Exists(settingsPath)) File.Delete(settingsPath); }

var deleteRoot = Path.Combine(Path.GetTempPath(), "monodrop-delete-" + Guid.NewGuid().ToString("N"));
var outsideFile = Path.Combine(Path.GetTempPath(), "monodrop-outside-" + Guid.NewGuid().ToString("N") + ".mp3");
Directory.CreateDirectory(deleteRoot);
try
{
    var insideFile = Path.Combine(deleteRoot, "sample.mp3");
    File.WriteAllText(insideFile, "fixture");
    File.WriteAllText(outsideFile, "keep");
    var deleteJob = new DownloadJob
    {
        Url = "https://example.org/media", Title = "Teste", Options = audio with { OutputDirectory = deleteRoot },
        State = DownloadState.Completed, OutputPath = insideFile
    };
    DownloadFileActions.DeleteCompleted(deleteJob);
    Check(!File.Exists(insideFile), "Exclusão de arquivo concluído falhou.");
    deleteJob.OutputPath = outsideFile;
    try
    {
        DownloadFileActions.DeleteCompleted(deleteJob);
        throw new Exception("Arquivo fora da pasta de saída foi aceito para exclusão.");
    }
    catch (InvalidOperationException) { }
    Check(File.Exists(outsideFile), "Arquivo fora da pasta de saída foi excluído.");
}
finally
{
    if (File.Exists(outsideFile)) File.Delete(outsideFile);
    Directory.Delete(deleteRoot);
}

var outputRoot = Path.Combine(Path.GetTempPath(), "monodrop-output-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(outputRoot);
try
{
    File.WriteAllText(Path.Combine(outputRoot, "previous.mp4"), "old");
    var before = DownloadOutputResolver.Snapshot(outputRoot);
    var downloaded = Path.Combine(outputRoot, "tiktok-video.mp4");
    File.WriteAllText(downloaded, "new");
    Check(DownloadOutputResolver.Resolve(outputRoot, [], before) == downloaded,
        "O arquivo novo deveria ser encontrado mesmo sem caminho informado pelo yt-dlp.");

    var job = new DownloadJob
    {
        Url = "https://example.org/video", Title = "Video", Options = video with { OutputDirectory = outputRoot },
        OutputPath = downloaded
    };
    var openChanged = false;
    job.PropertyChanged += (_, change) => { if (change.PropertyName == nameof(DownloadJob.CanOpen)) openChanged = true; };
    Check(!job.CanOpen, "Abrir arquivo deve ficar desativado antes de concluir.");
    job.State = DownloadState.Completed;
    Check(job.CanOpen && job.CanOpenFolder && openChanged, "Abrir arquivo/pasta deve ativar ao concluir.");

    File.WriteAllText(Path.Combine(outputRoot, "another.mp4"), "new");
    Check(DownloadOutputResolver.Resolve(outputRoot, [], before) is null,
        "Arquivos novos ambíguos não devem ser adivinhados.");
    Check(DownloadOutputResolver.Resolve(outputRoot, [downloaded], before) == downloaded,
        "O caminho informado pelo yt-dlp deve ter prioridade.");
    File.WriteAllText(outsideFile, "external");
    Check(DownloadOutputResolver.Resolve(outputRoot, [outsideFile], before) is null,
        "Um caminho fora da pasta não deve ser usado.");
}
finally
{
    if (File.Exists(outsideFile)) File.Delete(outsideFile);
    Directory.Delete(outputRoot, recursive: true);
}

var powershell = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"WindowsPowerShell\v1.0\powershell.exe");
using (var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(500)))
{
    var stopwatch = Stopwatch.StartNew();
    try
    {
        await new ProcessRunner(powershell).RunLinesAsync(
            ["-NoProfile", "-Command", "Start-Sleep -Seconds 20"], _ => { }, cancel.Token);
        throw new Exception("Cancelamento do processo não funcionou.");
    }
    catch (OperationCanceledException) { }
    Check(stopwatch.Elapsed < TimeSpan.FromSeconds(6), "Processo filho não encerrou prontamente.");
}

Console.WriteLine("Checks OK: validação, argumentos, playlists, seleção, persistência, exclusão segura e cancelamento");
