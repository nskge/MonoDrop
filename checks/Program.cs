using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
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
using (var queue = new DownloadManager(new ProcessRunner("unused"), System.Windows.Threading.Dispatcher.CurrentDispatcher))
{
    try
    {
        queue.Enqueue([
            new DownloadJob { Url = "https://example.org/valid", Title = "Valid", Options = audio },
            new DownloadJob { Url = "file:///private", Title = "Invalid", Options = audio }
        ]);
        throw new Exception("Invalid batch was accepted.");
    }
    catch (ArgumentException) { }
    Check(queue.Jobs.Count == 0, "An invalid batch must not leave earlier jobs queued.");
}
var audioArgs = audio.BuildArguments(audio.Urls[0]);
Check(audioArgs.Contains("-x") && audioArgs.Contains("mp3") && audioArgs.Contains("192K"), "Conversão de áudio incorreta.");
Check(audioArgs.Contains("--yes-playlist"), "Playlist deveria estar ativada.");
Check(audioArgs.Contains("--embed-metadata") && audioArgs.Contains("--embed-thumbnail"), "MP3 deve incorporar tags e capa.");
var wavArgs = (audio with { Format = "WAV" }).BuildArguments(audio.Urls[0]);
Check(wavArgs.Contains("--embed-metadata") && !wavArgs.Contains("--embed-thumbnail"), "WAV não aceita capa incorporada pelo yt-dlp.");
var aiffArgs = (audio with { Format = "AIFF" }).BuildArguments(audio.Urls[0]);
Check(aiffArgs[aiffArgs.ToList().IndexOf("--audio-format") + 1] == "wav" && aiffArgs.Contains("--convert-thumbnails") &&
    !aiffArgs.Contains("--embed-thumbnail"), "AIFF deve gerar WAV e capa para incorporação posterior.");
Check(DownloadOutputResolver.IsMediaFile("track.aiff"), "AIFF deve ser reconhecido como mídia baixada.");
Check((audio with { CoverArt = true }).BuildArguments(audio.Urls[0]).Contains("--write-thumbnail"), "Download de capa não ativado.");
Check(!(audio with { Format = "FLAC", Quality = "Melhor" }).BuildArguments(audio.Urls[0]).Contains("--audio-quality"), "FLAC não deve receber bitrate.");
var original = (audio with { Format = "Original" }).BuildArguments(audio.Urls[0]);
Check(!audioArgs.Any(argument => argument.Contains("cookies", StringComparison.OrdinalIgnoreCase)), "O build público não deve encaminhar cookies.");
Check(!original.Contains("-x") && !original.Contains("--audio-quality"), "Formato original não deve converter.");
var setClip = audio with { Playlist = false, SegmentStart = 62, SegmentEnd = 153, SegmentTitle = "Artist/Track: Test" };
var clipArgs = setClip.BuildArguments(setClip.Urls[0], singleItem: true, ffmpegDirectory: @"C:\media-tools");
Check(clipArgs.Contains("--download-sections") && clipArgs.Contains("*00:01:02.000-00:02:33.000") &&
    clipArgs.Contains("--force-keyframes-at-cuts") &&
    clipArgs.Contains("--no-playlist") && clipArgs[clipArgs.ToList().IndexOf("-o") + 1].StartsWith("ArtistTrack Test [set 62-153]") &&
    clipArgs[clipArgs.ToList().IndexOf("--ffmpeg-location") + 1] == @"C:\media-tools",
    "A fila deve pedir apenas o trecho validado e gerar um nome seguro.");
try { (setClip with { SegmentEnd = 61 }).Validate(); throw new Exception("Recorte invertido aceito."); }
catch (ArgumentException) { }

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
    var existingCover = Path.Combine(outputRoot, "previous.jpg");
    File.WriteAllText(existingCover, "user artwork");
    var before = DownloadOutputResolver.Snapshot(outputRoot);
    Check(before is not null && before.Contains(existingCover), "Capas existentes devem ser preservadas na conversão AIFF.");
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
  "comments":[{"text":"Tracklist:\n03:00 Artist B - Second Song\n05:00 Artist D - Fourth Song\n07:00 Artist E - Fifth Song"}]
}
""";
var set = SetTrackParser.Parse(setJson, "https://www.youtube.com/watch?v=set123");
Check(MediaAnalysis.Parse(setJson, "https://www.youtube.com/watch?v=set123").SetMetadata?.Tracks.Count == 5,
    "Initial media analysis should retain set chapters and description for immediate reuse.");
Check(set.Tracks.Count == 5, "Set tracklists from chapters, description, and comments were not merged.");
Check(set.Tracks[0].Sources.Contains("Chapters") && set.Tracks[0].Sources.Contains("Description"), "Set source labels missing.");
Check(set.Tracks.Any(x => x.Start == 5400 && x.Title == "Third Song"), "90-minute timestamp was not parsed.");
Check(set.Tracks.Any(x => x.Start == 300 && x.Sources.Contains("Comments")), "Community tracklist was not parsed.");
var strayComment = SetTrackParser.Parse("""{"title":"DJ set","duration":600,"comments":[{"text":"What's that song at 03:00? Artist X - maybe?"},{"text":"05:00 Artist Y - sounds familiar"}]}""",
    "https://www.youtube.com/watch?v=stray", commentsOnly: true);
Check(strayComment.Tracks.Count == 0, "Isolated comments should not become a tracklist.");
var casualTimestamps = SetTrackParser.Parse("""{"title":"DJ set","duration":600,"comments":[{"text":"00:10 great beat\n01:00 that drop\n02:00 love this\n03:00 amazing crowd"}]}""",
    "https://www.youtube.com/watch?v=casual", commentsOnly: true);
Check(casualTimestamps.Tracks.Count == 0, "A comment with several casual timestamps should not become a tracklist.");
var unorderedComment = SetTrackParser.Parse("""{"title":"DJ set","duration":600,"comments":[{"text":"Tracklist:\n03:00 Artist C - Third\n01:00 Artist A - First\n02:00 Artist B - Second"}]}""",
    "https://www.youtube.com/watch?v=unordered", commentsOnly: true);
Check(unorderedComment.Tracks.Count == 0, "An unordered comment should not be trusted as a tracklist.");
Check(set.CoverageSeconds() > 300 && set.CoverageSeconds() < 1200, "Coverage should use known spans, not the whole set.");
var markerOnlySet = SetTrackParser.Parse("""{"title":"DJ set","duration":600,"chapters":[{"start_time":0,"end_time":200,"title":"Opening track"},{"start_time":200,"end_time":400,"title":"Another song"},{"start_time":400,"end_time":600,"title":"Closing tune"}]}""",
    "https://www.youtube.com/watch?v=chapterset");
Check(markerOnlySet.Tracks.Count == 3 && markerOnlySet.Tracks.All(x => x.Sources.Contains("Chapters")) &&
    markerOnlySet.CoverageSeconds() == 600, "YouTube chapter markers should create a complete set timeline even without artist names.");
var creditedChapter = SetTrackParser.Parse("""{"title":"DJ set","duration":300,"chapters":[{"start_time":0,"end_time":300,"title":"Love Made Me Do It (Guy J Remix), by Guy J"}]}""",
    "https://www.youtube.com/watch?v=credited");
Check(creditedChapter.Tracks.Count == 1 && creditedChapter.Tracks[0].Artist == "Guy J" &&
    creditedChapter.Tracks[0].Title == "Love Made Me Do It (Guy J Remix)", "Chapter artist credit was not parsed.");
if (Environment.GetEnvironmentVariable("MONODROP_CHAPTER_JSON") is { Length: > 0 } chapterFixture)
{
    var actualChapters = SetTrackParser.Parse(File.ReadAllText(chapterFixture), "https://www.youtube.com/watch?v=oplp8BMjC38");
    Check(actualChapters.Tracks.Count >= 25 && actualChapters.Tracks.Any(x => x.Artist == "Guy J"),
        "Real YouTube chapter list was not interpreted correctly.");
}
Check(SetTrackParser.TryParseTime("1:30:00", out var parsedTime) && parsedTime == 5400, "Hour timestamp parse failed.");
Check(!SetTrackParser.TryParseTime("2:99", out _), "Invalid timestamp accepted.");
var ordinaryVideo = SetTrackParser.Parse("""{"title":"Me at the zoo","duration":19,"description":"00:00 Intro\n00:05 The cool thing\n00:17 End","chapters":[{"start_time":0,"end_time":5,"title":"Intro"},{"start_time":5,"end_time":17,"title":"The cool thing"},{"start_time":17,"end_time":19,"title":"End"}]}""", "https://www.youtube.com/watch?v=jNQXAC9IVRw");
Check(ordinaryVideo.Tracks.Count == 0, "Ordinary video chapters were falsely identified as songs.");
var trailingTime = SetTrackParser.Parse("""{"title":"Club set","duration":300,"description":"Artist Z - Closing Song [04:00]"}""", "https://example.org/set");
Check(trailingTime.Tracks.Count == 1 && trailingTime.Tracks[0].Start == 240, "Tracklist with a trailing timestamp was not parsed.");
using var firstHit = JsonDocument.Parse("""{"type":"track","position":350,"start":263,"artist":"Delta 9 & DJ Dave","title":"Breaking the Sound","matches":1}""");
using var secondHit = JsonDocument.Parse("""{"type":"track","position":305,"start":263,"artist":"Delta 9 & DJ Dave","title":"Breaking the Sound","matches":1}""");
Check(SetFreeRecognition.TryTrack(firstHit.RootElement, 3849, out var hit1), "First free recognition result was not parsed.");
Check(hit1.End == 362, "Recognized interval must match the 12-second fingerprint sample.");
Check(SetFreeRecognition.TryTrack(secondHit.RootElement, 3849, out var hit2), "Second free recognition result was not parsed.");
var consolidated = SetFreeRecognition.Consolidate([hit1, hit2]);
Check(consolidated.Count == 1 && consolidated[0].AudioHits == 2 && consolidated[0].Sources.Contains("Shazam audio"),
    "Repeated audio recognition should confirm one track.");
Check(hit1.AudioHits == 1 && hit2.AudioHits == 1,
    "Consolidating streamed recognition must not change tracks already displayed.");
using var wrongMix = JsonDocument.Parse("""{"type":"track","position":575,"start":575,"artist":"Various Artists","title":"Continuous DJ Mix","matches":3}""");
Check(!SetFreeRecognition.TryTrack(wrongMix.RootElement, 3849, out _), "Whole-mix false positive accepted as a song.");
Check(SetRecordingLookup.Score(hit1, "Delta 9 & DJ Dave - Breaking the Sound (Official Audio)", 278) > 2 &&
    SetRecordingLookup.Score(hit1, "Delta 9 & DJ Dave - Breaking the Sound (Live)", 278) < 3 &&
    SetRecordingLookup.Score(hit1, "Delta 9 - Hardcorps (Side A)", 1840) == 0,
    "Suggested recordings must reject unrelated long mixes.");
using var linkedHit = JsonDocument.Parse("""{"type":"track","position":350,"start":263,"artist":"Delta 9","title":"Breaking the Sound","matches":1,"reference":"https://www.shazam.com/song/123","artwork":"https://is1-ssl.mzstatic.com/image/test.jpg"}""");
Check(SetFreeRecognition.TryTrack(linkedHit.RootElement, 3849, out var linked) && linked.ReferenceUrl is not null && linked.ArtworkUrl is not null,
    "Audio identification should keep its reference link and art.");
var noTrackSet = SetTrackParser.Parse("""{"title":"TokyoGabber Radio #004 Egomania vs Kamikaze","duration":3849,"description":"Evil mixxxxxxxxxxxx","chapters":[]}""",
    "https://youtu.be/HqvsiiS-edY");
Check(noTrackSet.Tracks.Count == 0, "The reported set should proceed to audio recognition.");
var wikiPage = "== File details ==\n{{Player|https://youtu.be/ViNSjYircPs}}\n== Tracklist ==\n" +
    "<list>\n# [0:00:41] Aphex Twin - First Track\n# [0:06:21] Artist B - Next Track\n" +
    "# [87] Artist C - Approximate Minute\n# [0:10:00] ? Artist - ID\n</list>\n== Notes ==\n[0:15:00] Unrelated - Note";
var pageReads = 0;
using var wikiClient = new HttpClient(new StubHandler(uri =>
{
    Check(uri.Host == "www.mixesdb.com" && uri.Scheme == "https", "MixesDB lookup left the fixed host.");
    if (uri.Query.Contains("list=search", StringComparison.Ordinal))
    {
        Check(uri.Query.Contains("ViNSjYircPs", StringComparison.Ordinal) && !uri.Query.Contains("si%3D", StringComparison.Ordinal),
            "MixesDB search should send only the media ID, without tracking parameters.");
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"query\":{\"search\":[{\"pageid\":42,\"title\":\"2017-06-04 - Aphex Twin\"}]}}") };
    }
    pageReads++;
    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new { parse = new { wikitext = wikiPage } })) };
}));
var wikiResult = await new MixesDbLookup(wikiClient).FindAsync("https://youtu.be/ViNSjYircPs?si=private", 1200, CancellationToken.None);
Check(!wikiResult.Unavailable && pageReads == 1 && wikiResult.Tracks.Count == 2 &&
    wikiResult.Tracks[0].Start == 41 && wikiResult.Tracks[0].Sources.Contains("MixesDB") &&
    wikiResult.Tracks[0].ReferenceUrl?.StartsWith("https://www.mixesdb.com/w/", StringComparison.Ordinal) == true &&
    wikiResult.Tracks[0].Confidence == "Low" && wikiResult.Tracks.All(x => x.End is null),
    "Verified MixesDB cue list should preserve source without inventing clip boundaries or confidence.");
var liveWiki = await new MixesDbLookup(wikiClient).FindAsync("https://www.youtube.com/live/ViNSjYircPs", 1200, CancellationToken.None);
Check(liveWiki.Tracks.Count == 2, "A YouTube live URL should match the same MixesDB player ID.");
wikiPage = wikiPage.Replace("{{Player|https://youtu.be/ViNSjYircPs}}",
    "{{Player|mode=multi\n|https://youtu.be/ViNSjYircPs\n|https://soundcloud.com/artist/set}}", StringComparison.Ordinal);
var multiWiki = await new MixesDbLookup(wikiClient).FindAsync("https://www.youtube.com/shorts/ViNSjYircPs", 1200, CancellationToken.None);
Check(multiWiki.Tracks.Count == 2, "A multi-player MixesDB template should match a YouTube shorts URL.");
wikiPage = wikiPage.Replace("|https://youtu.be/ViNSjYircPs\n",
    "|https://youtu.be/qgG5-C0K0rk\n", StringComparison.Ordinal) + "\nNote: https://youtu.be/ViNSjYircPs";
var mismatched = await new MixesDbLookup(wikiClient).FindAsync("https://youtu.be/ViNSjYircPs", 1200, CancellationToken.None);
Check(mismatched.Tracks.Count == 0, "A video ID mentioned only in notes must not authorize the MixesDB tracklist.");
using var blockedClient = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.Forbidden)));
var blocked = await new MixesDbLookup(blockedClient).FindAsync("https://youtu.be/ViNSjYircPs", 1200, CancellationToken.None);
Check(blocked.Unavailable && blocked.Tracks.Count == 0, "A blocked MixesDB API must not fail the whole set analysis.");
if (Environment.GetEnvironmentVariable("MONODROP_COMMENT_JSON") is { Length: > 0 } commentFixture)
{
    var actualComments = SetTrackParser.Parse(File.ReadAllText(commentFixture), "https://youtu.be/HqvsiiS-edY", commentsOnly: true);
    Check(actualComments.Tracks.Count == 0, "Timestamped reactions from the reported set must not be treated as a tracklist.");
}
Localization.SetLanguage(Localization.BrazilianPortuguese);
Check(Localization.Translate("Analyze tracks") == "Analisar faixas" && Localization.Translate("Shazam audio") == "Áudio Shazam",
    "Set UI translation failed.");
Check(Localization.Translate("Audio recognition service is rate limited. Try again later.").StartsWith("O serviço", StringComparison.Ordinal),
    "Audio rate-limit warning must be translated.");
Localization.SetLanguage(Localization.English);
if (Environment.GetEnvironmentVariable("MONODROP_LIVE_SET_URL") is { Length: > 0 } liveUrl && ToolLocator.Find("yt-dlp.exe") is { } ytDlp)
{
    using var liveCancel = new CancellationTokenSource(TimeSpan.FromSeconds(85));
    var liveSet = await new SetAnalyzer(new ProcessRunner(ytDlp)).AnalyzeAsync(liveUrl, false, liveCancel.Token);
    Check(liveSet.Title.Length > 0 && liveSet.Duration > 0, "Live set metadata extraction failed.");
    Console.WriteLine($"Live metadata OK: {liveSet.Title}; {liveSet.Duration:0}s; {liveSet.Tracks.Count} detected tracks");
}
if (Environment.GetEnvironmentVariable("MONODROP_LIVE_SPOTIFY_URL") is { Length: > 0 } spotifyLiveUrl &&
    ToolLocator.Find("yt-dlp.exe") is { } spotifyTool)
{
    using var spotifyCancel = new CancellationTokenSource(TimeSpan.FromSeconds(45));
    var spotifyTrack = await SpotifySource.AnalyzeAsync(spotifyLiveUrl, spotifyCancel.Token);
    Check(spotifyTrack.Title.Length > 0 && spotifyTrack.Artist.Length > 0 && spotifyTrack.Platform == "Spotify",
        "Live Spotify metadata was not parsed.");
    Console.WriteLine("Spotify metadata: " + spotifyTrack.Artist + " - " + spotifyTrack.Title);
    var spotifyRoot = Path.Combine(Path.GetTempPath(), "monodrop-live-spotify-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(spotifyRoot);
    try
    {
        using var manager = new DownloadManager(new ProcessRunner(spotifyTool), System.Windows.Threading.Dispatcher.CurrentDispatcher);
        var spotifyLogs = new List<string>();
        manager.Log += line => spotifyLogs.Add(line);
        var completed = new TaskCompletionSource<DownloadJob>(TaskCreationOptions.RunContinuationsAsynchronously);
        manager.Finished += job => completed.TrySetResult(job);
        var spotifyFormat = Environment.GetEnvironmentVariable("MONODROP_LIVE_SPOTIFY_FORMAT") ?? "MP3";
        var options = new DownloadOptions([spotifyLiveUrl], true, spotifyFormat, "128 kbps", spotifyRoot, "Título", false);
        manager.Enqueue([new DownloadJob { Url = spotifyLiveUrl, Title = spotifyTrack.Title, Artist = spotifyTrack.Artist,
            Options = options, SingleItem = true }]);
        var result = await completed.Task.WaitAsync(TimeSpan.FromMinutes(3));
        Check(result.State == DownloadState.Completed && result.CanOpen && result.OutputPath is { } path &&
            File.Exists(path) && new FileInfo(path).Length > 100_000,
            "Spotify metadata to matching public audio did not yield an openable file: " + result.Error + " | " + string.Join(" | ", spotifyLogs.TakeLast(8)));
        if (spotifyFormat == "AIFF" && ToolLocator.Find("ffprobe.exe") is { } probeTool)
        {
            var probe = await new ProcessRunner(probeTool).CaptureJsonAsync(
                ["-v", "error", "-show_entries", "stream=codec_type:format_tags=title,artist", "-of", "json", "-i", result.OutputPath!],
                TimeSpan.FromSeconds(15), CancellationToken.None);
            using var probeDoc = JsonDocument.Parse(probe);
            Check(probeDoc.RootElement.GetProperty("streams").EnumerateArray().Any(x => x.GetProperty("codec_type").GetString() == "video") &&
                probeDoc.RootElement.GetProperty("format").GetProperty("tags").GetProperty("title").GetString() == spotifyTrack.Title,
                "AIFF deve conter capa e título.");
        }
        Console.WriteLine("Live Spotify matching " + spotifyFormat + " download OK: " + spotifyTrack.Artist + " - " + spotifyTrack.Title);
    }
    finally
    {
        var resolved = Path.GetFullPath(spotifyRoot);
        var tempRoot = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (resolved.StartsWith(tempRoot, StringComparison.OrdinalIgnoreCase) &&
            Path.GetFileName(resolved).StartsWith("monodrop-live-spotify-", StringComparison.Ordinal) && Directory.Exists(resolved))
            Directory.Delete(resolved, recursive: true);
    }
}
if (Environment.GetEnvironmentVariable("MONODROP_LIVE_CLIP_URL") is { Length: > 0 } clipUrl && ToolLocator.Find("yt-dlp.exe") is { } clipTool)
{
    var clipRoot = Path.Combine(Path.GetTempPath(), "monodrop-live-clip-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(clipRoot);
    try
    {
        using var manager = new DownloadManager(new ProcessRunner(clipTool), System.Windows.Threading.Dispatcher.CurrentDispatcher);
        var completed = new TaskCompletionSource<DownloadJob>(TaskCreationOptions.RunContinuationsAsynchronously);
        manager.Finished += job => completed.TrySetResult(job);
        var clipOptions = new DownloadOptions([clipUrl], true, "MP3", "128 kbps", clipRoot, "Título", false,
            SegmentStart: 30, SegmentEnd: 42, SegmentTitle: "Clip integration");
        var clipJob = new DownloadJob { Url = clipUrl, Title = "Clip integration", Options = clipOptions, SingleItem = true };
        manager.Enqueue([clipJob]);
        var result = await completed.Task.WaitAsync(TimeSpan.FromMinutes(2));
        Check(result.State == DownloadState.Completed && result.OutputPath is { } output && File.Exists(output),
            "Marked segment did not finish through the download queue: " + result.Error);
        if (ToolLocator.Find("ffprobe.exe") is { } ffprobe)
        {
            var probe = await new ProcessRunner(ffprobe).CaptureJsonAsync(
                ["-v", "error", "-show_entries", "format=duration", "-of", "json", "-i", result.OutputPath!],
                TimeSpan.FromSeconds(15), CancellationToken.None);
            using var probeDoc = JsonDocument.Parse(probe);
            var seconds = double.Parse(probeDoc.RootElement.GetProperty("format").GetProperty("duration").GetString()!, CultureInfo.InvariantCulture);
            Check(seconds is >= 11.8 and <= 12.2, "Marked segment did not match the requested 12-second duration.");
        }
        Console.WriteLine("Live marked segment OK: " + Path.GetFileName(result.OutputPath));
    }
    finally
    {
        var resolved = Path.GetFullPath(clipRoot);
        var tempRoot = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (resolved.StartsWith(tempRoot, StringComparison.OrdinalIgnoreCase) &&
            Path.GetFileName(resolved).StartsWith("monodrop-live-clip-", StringComparison.Ordinal) && Directory.Exists(resolved))
            Directory.Delete(resolved, recursive: true);
    }
}
if (Environment.GetEnvironmentVariable("MONODROP_LIVE_RECORDING") == "1" && ToolLocator.Find("yt-dlp.exe") is { } searchTool)
{
    using var lookupCancel = new CancellationTokenSource(TimeSpan.FromSeconds(65));
    var recording = await new SetRecordingLookup(new ProcessRunner(searchTool)).FindAsync(
        new SetTrack { Artist = "DJ Chosen Few", Title = "Name of the DJ (Extended Mixxx Remastered)" }, lookupCancel.Token);
    Check(recording is { Platform: "YouTube", MatchScore: >= 2.5, ThumbnailUrl: not null } &&
        recording.Url.StartsWith("https://www.youtube.com/watch?v=", StringComparison.Ordinal),
        "A verified public recording and thumbnail were not returned for a known track.");
    Console.WriteLine("Live recording lookup OK: " + recording!.Title);
}

Console.WriteLine("Checks OK: downloads, playlists, set tracklists, audio response, translations, settings, and cancellation");

sealed class StubHandler(Func<Uri, HttpResponseMessage> reply) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        Task.FromResult(reply(request.RequestUri!));
}
