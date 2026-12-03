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

var setJson = """
{
  "title":"Long live set", "duration":6000,
  "description":"00:00 Artist A - First Song\n90:00 Artist C - Third Song",
  "chapters":[{"start_time":0,"end_time":180,"title":"Artist A - First Song"},
              {"start_time":180,"end_time":360,"title":"Artist B - Second Song"}],
  "comments":[{"text":"03:00 Artist B - Second Song\n05:00 Artist D - Fourth Song"}]
}
""";
var set = SetTrackParser.Parse(setJson, "https://www.youtube.com/watch?v=set123");
Check(set.Tracks.Count == 4, "Set tracklists from chapters, description, and comments were not merged.");
Check(set.Tracks[0].Sources.Contains("Chapters") && set.Tracks[0].Sources.Contains("Description"), "Set source labels missing.");
Check(set.Tracks.Any(x => x.Start == 5400 && x.Title == "Third Song"), "90-minute timestamp was not parsed.");
Check(set.Tracks.Any(x => x.Start == 300 && x.Sources.Contains("Comments")), "Community tracklist was not parsed.");
Check(set.CoverageSeconds() > 300 && set.CoverageSeconds() < 500, "Coverage should use known spans, not the whole set.");
Check(SetTrackParser.TryParseTime("1:30:00", out var parsedTime) && parsedTime == 5400, "Hour timestamp parse failed.");
Check(!SetTrackParser.TryParseTime("2:99", out _), "Invalid timestamp accepted.");
var ordinaryVideo = SetTrackParser.Parse("""{"title":"Me at the zoo","duration":19,"description":"00:00 Intro\n00:05 The cool thing\n00:17 End","chapters":[{"start_time":0,"end_time":5,"title":"Intro"},{"start_time":5,"end_time":17,"title":"The cool thing"},{"start_time":17,"end_time":19,"title":"End"}]}""", "https://www.youtube.com/watch?v=jNQXAC9IVRw");
Check(ordinaryVideo.Tracks.Count == 0, "Ordinary video chapters were falsely identified as songs.");
var trailingTime = SetTrackParser.Parse("""{"title":"Club set","duration":300,"description":"Artist Z - Closing Song [04:00]"}""", "https://example.org/set");
Check(trailingTime.Tracks.Count == 1 && trailingTime.Tracks[0].Start == 240, "Tracklist with a trailing timestamp was not parsed.");
var audioJson = System.Text.Encoding.UTF8.GetBytes("""
{"status":"success","result":[{"offset":"00:48","songs":[{"title":"Second Song","artist":"Artist B","score":81}]},{"offset":"01:48","songs":[{"title":"Second Song","artist":"Artist B","score":82}]}]}
""");
var audioMatches = SetAudioRecognition.Parse(audioJson, 6000);
Check(audioMatches.Count == 2 && audioMatches[0].Sources.Contains("AudD audio"), "AudD response parsing failed.");
Check(SetAudioRecognition.Parse(System.Text.Encoding.UTF8.GetBytes("""{"status":"success","result":null}"""), 6000).Count == 0,
    "No audio match should produce an empty list.");
Check(SetAudioRecognition.EstimateRequests(3600) == 60, "Audio use estimate is incorrect.");
var fullScanFields = SetAudioRecognition.RequestFields("https://example.org/set", "secret", 14400, null);
Check(fullScanFields["limit"] == "180" && int.Parse(fullScanFields["skip"]) >= 6 && fullScanFields["url"] == "https://example.org/set",
    "Long-set audio request did not cap usage or send the public URL.");
var gapFields = SetAudioRecognition.RequestFields("https://example.org/set", "secret", 14400, 1800);
Check(gapFields["limit"] == "1" && gapFields["skip_first_seconds"] == "1800" && gapFields["skip"] == "0",
    "Gap rescan should analyze only one chunk at the requested timestamp.");
Localization.SetLanguage(Localization.BrazilianPortuguese);
Check(Localization.Translate("Identify set tracks") == "Identificar faixas do set" && Localization.Translate("AudD audio") == "Áudio AudD",
    "Set UI translation failed.");
Localization.SetLanguage(Localization.English);
var setStoreRoot = Path.Combine(Path.GetTempPath(), "monodrop-set-check-" + Guid.NewGuid().ToString("N"));
try
{
    SetSessionStore.DirectoryPathOverride = setStoreRoot;
    SetSessionStore.Save(set);
    var reloaded = SetSessionStore.Load(set.Url);
    Check(reloaded?.Tracks.Count == set.Tracks.Count && reloaded.Tracks[0].Sources.Contains("Chapters"), "Set session could not be resumed.");
}
finally
{
    SetSessionStore.DirectoryPathOverride = null;
    if (Directory.Exists(setStoreRoot)) Directory.Delete(setStoreRoot, recursive: true);
}
if (Environment.GetEnvironmentVariable("MONODROP_LIVE_SET_URL") is { Length: > 0 } liveUrl && ToolLocator.Find("yt-dlp.exe") is { } ytDlp)
{
    using var liveCancel = new CancellationTokenSource(TimeSpan.FromSeconds(85));
    var liveSet = await new SetAnalyzer(new ProcessRunner(ytDlp)).AnalyzeAsync(liveUrl, false, liveCancel.Token);
    Check(liveSet.Title.Length > 0 && liveSet.Duration > 0, "Live set metadata extraction failed.");
    Console.WriteLine($"Live metadata OK: {liveSet.Title}; {liveSet.Duration:0}s; {liveSet.Tracks.Count} detected tracks");
}

Console.WriteLine("Checks OK: downloads, playlists, set tracklists, audio response, translations, persistence, and cancellation");
