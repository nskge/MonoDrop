using MonoDrop;

static void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}

var video = new DownloadOptions(["https://www.youtube.com/watch?v=abc"], false, "MP4", "1080p", @"C:\Downloads", "Título [ID]", false);
var videoArgs = video.BuildArguments(video.Urls[0]);
Check(videoArgs.Contains("bv[height<=1080]+ba/b[height<=1080]"), "Limite de resolução não aplicado.");
Check(videoArgs.Contains("--remux-video") && videoArgs.Contains("mp4"), "Formato MP4 não aplicado.");
Check(videoArgs.Contains("--no-playlist"), "Playlist deveria estar desativada.");
Check(videoArgs[^1] == video.Urls[0], "Link deve ser passado como argumento literal final.");

var audio = new DownloadOptions(["https://example.org/media"], true, "MP3", "192 kbps", @"C:\Downloads", "Título", true);
var audioArgs = audio.BuildArguments(audio.Urls[0]);
Check(audioArgs.Contains("-x") && audioArgs.Contains("mp3") && audioArgs.Contains("192K"), "Conversão de áudio incorreta.");
Check(audioArgs.Contains("--yes-playlist"), "Playlist deveria estar ativada.");
Check((audio with { CoverArt = true }).BuildArguments(audio.Urls[0]).Contains("--write-thumbnail"), "Download de capa não ativado.");

var flac = audio with { Format = "FLAC", Quality = "Melhor" };
Check(!flac.BuildArguments(flac.Urls[0]).Contains("--audio-quality"), "FLAC não deve receber bitrate.");

foreach (var badUrl in new[] { "file:///C:/private.txt", "https://open.spotify.com/track/abc" })
{
    try
    {
        (audio with { Urls = [badUrl] }).Validate();
        throw new Exception($"Link inválido aceito: {badUrl}");
    }
    catch (ArgumentException) { }
}

Console.WriteLine("Checks OK");
