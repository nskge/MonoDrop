using System.IO;
using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MonoDrop;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        Directory.CreateDirectory("dist/screenshots");
        AppSettings.SettingsPathOverride = Path.GetFullPath("dist/visual-settings.json");
        File.WriteAllText(AppSettings.SettingsPathOverride, """{"Language":"pt-BR","OutputDirectory":"C:\\Downloads"}""");
        var app = new App();
        app.InitializeComponent();
        var window = new MainWindow
        {
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -20000, Top = -20000, ShowInTaskbar = false
        };
        window.Show();
        window.UpdateLayout();
        var navigationScrollTop = ((ScrollViewer)window.FindName("MainScroll"))
            .TransformToAncestor(window).Transform(new Point(0, 0)).Y;
        if (navigationScrollTop < 38)
            throw new InvalidOperationException("The navigation scrollbar overlaps the window controls.");
        if (MonoDrop.Localization.CurrentLanguage != MonoDrop.Localization.English)
            throw new InvalidOperationException("Legacy settings should open the updated app in English.");
        var analysisCancelField = typeof(MainWindow).GetField("_analysisCancel", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var analysisAutomaticField = typeof(MainWindow).GetField("_analysisAutomatic", BindingFlags.NonPublic | BindingFlags.Instance)!;
        using (var pending = new CancellationTokenSource())
        {
            analysisCancelField.SetValue(window, pending);
            analysisAutomaticField.SetValue(window, true);
            Invoke(window, "AnalyzeClicked", window, new RoutedEventArgs());
            if (pending.IsCancellationRequested)
                throw new InvalidOperationException("Clique em Analisar cancelou a identificação automática.");
            analysisAutomaticField.SetValue(window, false);
            Invoke(window, "AnalyzeClicked", window, new RoutedEventArgs());
            if (!pending.IsCancellationRequested)
                throw new InvalidOperationException("Cancelamento manual da análise deixou de funcionar.");
            analysisCancelField.SetValue(window, null);
        }
        if (window.FindName("BatchModeButton") is not null)
            throw new InvalidOperationException("O modo Links em massa ainda está na interface.");
        if (((Border)window.FindName("ResultCard")).Visibility != Visibility.Collapsed ||
            ((Border)window.FindName("EmptyState")).Visibility != Visibility.Visible)
            throw new InvalidOperationException("O estado vazio deve permanecer compacto até haver mídia identificada.");
        var wave = (WaveBackdrop)window.FindName("BackgroundWave");
        var motionToggle = (CheckBox)window.FindName("AnimateBackgroundBox");
        ((Image)window.FindName("BrandLogo")).Opacity = 1;
        motionToggle.IsChecked = false;
        Invoke(window, "AnimateBackgroundChanged", motionToggle, new RoutedEventArgs());
        if (wave.IsAnimated || wave.Visibility != Visibility.Collapsed)
            throw new InvalidOperationException("A preferência de movimento não desativou a onda.");
        Capture(window, "22-ondas-desativadas", 1440, 850);
        motionToggle.IsChecked = true;
        Invoke(window, "AnimateBackgroundChanged", motionToggle, new RoutedEventArgs());
        if (!wave.IsAnimated || wave.Visibility != Visibility.Visible)
            throw new InvalidOperationException("A preferência de movimento não reativou a onda.");
        Capture(window, "01-inicial", 1440, 850);
        var sample = """
        {
          "_type":"playlist","title":"Playlist de verificação visual","uploader":"Autor de teste",
          "extractor_key":"YoutubeTab","playlist_count":5,
          "entries":[
            {"id":"alpha","ie_key":"Youtube","title":"Primeira faixa de exemplo","uploader":"Artista A","duration":212},
            {"id":"beta","ie_key":"Youtube","title":"Outra música da lista","uploader":"Artista B","duration":184},
            {"id":"gamma","ie_key":"Youtube","title":"Faixa com título maior para testar truncamento do layout","uploader":"Artista C","duration":260},
            {"id":"delta","ie_key":"Youtube","title":"Quarta faixa","uploader":"Artista D","duration":196},
            {"id":"epsilon","ie_key":"Youtube","title":"Quinta faixa","uploader":"Artista E","duration":225}
          ]
        }
        """;
        var playlist = MediaAnalysis.Parse(sample, "https://www.youtube.com/playlist?list=PLvisual");
        Invoke(window, "ApplyAnalysis", playlist);
        var playlistPanel = (Border)window.FindName("PlaylistPanel");
        var trackGrid = (ItemsControl)window.FindName("TrackGrid");
        if (playlistPanel.Visibility != Visibility.Visible || trackGrid.Items.Count != 5)
            throw new InvalidOperationException("Playlist analysis did not show all available tracks.");
        var quality = (ComboBox)window.FindName("QualityBox");
        quality.IsDropDownOpen = true;
        window.UpdateLayout();
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.Loaded);
        var popup = (Popup)quality.Template.FindName("PART_Popup", quality)!;
        if (popup.Child is FrameworkElement popupContent && popupContent.ActualWidth >= 100)
            CaptureElement(popupContent, "01b-qualidade-aberta");
        quality.IsDropDownOpen = false;
        Capture(window, "02-playlist-grid", 1440, 850);
        var scroll = (ScrollViewer)window.FindName("MainScroll");
        scroll.ScrollToVerticalOffset(570);
        Capture(window, "02b-playlist-grid-faixas", 1440, 850);
        scroll.ScrollToTop();
        Invoke(window, "ToggleTrackViewClicked", window, new RoutedEventArgs());
        Capture(window, "03-playlist-lista", 1440, 850);
        scroll.ScrollToVerticalOffset(570);
        Capture(window, "03b-playlist-lista-faixas", 1440, 850);
        scroll.ScrollToTop();
        Invoke(window, "ToggleTrackViewClicked", window, new RoutedEventArgs());

        Invoke(window, "SetMode", "single", false);
        var empty = (Border)window.FindName("EmptyState");
        var result = (Border)window.FindName("ResultCard");
        empty.Visibility = Visibility.Visible;
        result.Visibility = Visibility.Collapsed;
        ((TextBlock)window.FindName("EmptyStateTitle")).Text = "Identificando conteúdo";
        ((ProgressBar)window.FindName("AnalysisProgress")).Visibility = Visibility.Visible;
        Capture(window, "05-analisando-fixture", 1440, 850);
        ((ProgressBar)window.FindName("AnalysisProgress")).Visibility = Visibility.Collapsed;
        ((TextBlock)window.FindName("EmptyStateTitle")).Text = "Não foi possível identificar";
        Capture(window, "06-erro-fixture", 1440, 850);
        Invoke(window, "ApplyAnalysis", playlist);

        var manager = (DownloadManager)typeof(MainWindow).GetField("_downloads", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!;
        var options = new DownloadOptions(["https://example.org/media"], true, "MP3", "192 kbps", @"C:\Downloads", "Título", false);
        var job = new DownloadJob { Url = "https://example.org/media", Title = "Faixa de teste", Artist = "Autor de teste", Options = options, SingleItem = true,
            State = DownloadState.Downloading, Progress = 71.2, Speed = "1.2 MiB/s", Size = "22 / 31 MiB", Eta = "00:12" };
        manager.Jobs.Add(job);
        Capture(window, "07-download-fixture", 1440, 850);
        job.State = DownloadState.Completed;
        job.Progress = 100;
        Invoke(window, "DownloadFinished", job);
        Capture(window, "08-concluido-fixture", 1440, 850);
        Invoke(window, "Navigate", "queue");
        ((ListBox)window.FindName("QueueList")).SelectedIndex = 0;
        Capture(window, "15-fila", 1440, 850);
        Invoke(window, "Navigate", "history");
        ((ListBox)window.FindName("HistoryList")).SelectedIndex = 0;
        Capture(window, "16-historico", 1440, 850);
        Invoke(window, "Navigate", "settings");
        Capture(window, "17-configuracoes", 1440, 850);
        Invoke(window, "Navigate", "home");

        Invoke(window, "SetMode", "single", false);
        Capture(window, "09-compacto", 900, 720);
        Capture(window, "10-reduzido", 700, 720);
        Capture(window, "11-dpi-125", 900, 720, 120);
        Capture(window, "12-dpi-150", 900, 720, 144);
        Capture(window, "13-expandido", 1440, 850);
        Capture(window, "18-1280x720", 1280, 720);
        Capture(window, "19-1366x768", 1366, 768);
        Capture(window, "20-1920x1080", 1920, 1080);
        Capture(window, "21-2560x1440", 2560, 1440);
        Invoke(window, "SidebarToggleClicked", window, new RoutedEventArgs());
        Capture(window, "14-sidebar-recolhida", 1440, 850);
        var singleVideo = MediaAnalysis.Parse("""{"title":"Live mix","duration":1800,"webpage_url":"https://www.youtube.com/watch?v=visualmix"}""",
            "https://www.youtube.com/watch?v=visualmix");
        Invoke(window, "ApplyAnalysis", singleVideo);
        if (((Button)window.FindName("IdentifySetButton")).Visibility != Visibility.Visible ||
            ((Border)window.FindName("PlaylistPanel")).Visibility != Visibility.Collapsed)
            throw new InvalidOperationException("Set identification action should appear only for a single media item.");
        var setUrl = "https://www.youtube.com/watch?v=visualset01";
        var visualSet = new SetSession { Url = setUrl, Title = "Set de verificação visual", Duration = 2400, Tracks =
        [
            new SetTrack { Start = 0, End = 180, Artist = "Artista A", Title = "Primeira música", Sources = ["Chapters", "Description"] },
            new SetTrack { Start = 200, End = 300, Artist = "Artista B", Title = "Segunda música", Sources = ["Shazam audio"], AudioHits = 2, ReferenceUrl = "https://www.shazam.com/song/123" },
            new SetTrack { Start = 600, Artist = "Artista C", Title = "Terceira música", Sources = ["Comments"], Evidence = "10:00 Artista C - Terceira música" }
        ] };
        var setPanel = (SetAnalysisPanel)window.FindName("SetPanel");
        setPanel.ConfigureAsync(setUrl, "Set de verificação visual", new ProcessRunner("yt-dlp.exe")).GetAwaiter().GetResult();
        if (((Button)setPanel.FindName("MixesDbSearchButton")).Visibility != Visibility.Visible)
            throw new InvalidOperationException("MixesDB manual search should be available for supported set links.");
        typeof(SetAnalysisPanel).GetField("_session", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(setPanel, visualSet);
        typeof(SetAnalysisPanel).GetMethod("Refresh", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(setPanel, null);
        setPanel.Visibility = Visibility.Visible;
        if (((ListBox)setPanel.FindName("TracksList")).Items.Count != 3 ||
            ((StackPanel)setPanel.FindName("Timeline")).Children.Count < 3)
            throw new InvalidOperationException("Inline set panel did not render tracks and gaps.");
        ((TextBox)setPanel.FindName("TrackSearchBox")).Text = "Artista B";
        if (((ListBox)setPanel.FindName("TracksList")).Items.Count != 1)
            throw new InvalidOperationException("Set track search did not filter rows.");
        ((TextBox)setPanel.FindName("TrackSearchBox")).Text = "";
        scroll.ScrollToVerticalOffset(380);
        Capture(window, "24-set-inline", 1440, 850);
        scroll.ScrollToVerticalOffset(520);
        Capture(window, "25-set-inline-compact", 700, 720);
        if (Grid.GetRow((StackPanel)setPanel.FindName("AnalysisRight")) != 1)
            throw new InvalidOperationException("The set details should stack below the track list in a narrow window.");
        var resultCardForLayout = (Border)window.FindName("ResultCard");
        resultCardForLayout.Visibility = Visibility.Collapsed;
        window.Width = 1440; window.Height = 850; window.UpdateLayout();
        var panelTop = setPanel.TransformToAncestor((Visual)scroll.Content).Transform(new Point(0, 0)).Y;
        scroll.ScrollToVerticalOffset(panelTop);
        Capture(window, "29-set-reference-layout", 1440, 850);
        resultCardForLayout.Visibility = Visibility.Visible;
        ((ListBox)setPanel.FindName("TracksList")).SelectedIndex = 1;
        if (((MediaElement)setPanel.FindName("PreviewPlayer")).Source is not null)
            throw new InvalidOperationException("Selecting a track must not start playback automatically.");
        if (((Border)setPanel.FindName("RecordingCard")).Visibility != Visibility.Visible ||
            ((Button)setPanel.FindName("DownloadRecordingButton")).Visibility != Visibility.Collapsed)
            throw new InvalidOperationException("Audio reference should be visible without presenting it as a downloadable recording.");
        scroll.ScrollToVerticalOffset(1150);
        Capture(window, "26-set-preview-and-segment", 1440, 850);
        typeof(SetAnalysisPanel).GetField("_selectedTrack", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(setPanel,
            ((ListBox)setPanel.FindName("TracksList")).SelectedItem);
        typeof(SetAnalysisPanel).GetField("_selectedTime", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(setPanel, 250d);
        typeof(SetAnalysisPanel).GetMethod("RenderTimeline", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(setPanel, null);
        scroll.ScrollToVerticalOffset(380);
        Capture(window, "27-set-selected-segment", 1440, 850);
        if (ToolLocator.Find("ffmpeg.exe") is { } ffmpeg)
        {
            var previewWorkdir = Path.Combine(Path.GetTempPath(), "MonoDrop-set-visual-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(previewWorkdir);
            var sourceAudio = Path.Combine(previewWorkdir, "source.wav");
            var startInfo = new ProcessStartInfo(ffmpeg) { UseShellExecute = false, CreateNoWindow = true };
            foreach (var argument in new[] { "-nostdin", "-hide_banner", "-loglevel", "error", "-y", "-f", "lavfi", "-i", "sine=frequency=440:duration=20", sourceAudio })
                startInfo.ArgumentList.Add(argument);
            using (var process = Process.Start(startInfo)!) { process.WaitForExit(); if (process.ExitCode != 0) throw new InvalidOperationException("Could not prepare preview fixture."); }
            typeof(SetAnalysisPanel).GetField("_workdir", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(setPanel, previewWorkdir);
            ((TextBox)setPanel.FindName("EditTime")).Text = "0:00";
            typeof(SetAnalysisPanel).GetField("_selectedTime", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(setPanel, 0d);
            window.Dispatcher.BeginInvoke(() => setPanel.GetType().GetMethod("PreviewClicked", BindingFlags.NonPublic | BindingFlags.Instance)!
                .Invoke(setPanel, [setPanel, new RoutedEventArgs()]));
            Task? previewTask = null;
            var until = DateTime.UtcNow.AddSeconds(12);
            while (DateTime.UtcNow < until)
            {
                var frame = new DispatcherFrame();
                var tick = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(50) };
                tick.Tick += (_, _) => { tick.Stop(); frame.Continue = false; };
                tick.Start(); Dispatcher.PushFrame(frame);
                previewTask = (Task?)setPanel.GetType().GetField("_previewTask", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(setPanel);
                if (previewTask?.IsCompleted == true) break;
            }
            if (previewTask?.IsCompleted != true || !File.Exists(Path.Combine(previewWorkdir, "preview-0.mp3")) ||
                ((MediaElement)setPanel.FindName("PreviewPlayer")).Source is null)
                throw new InvalidOperationException("The WPF set preview did not generate and open its short audio file.");
            var recordingUrl = "https://www.youtube.com/watch?v=visualpreview";
            visualSet.Tracks[1].SuggestedRecording = new SetRecordingCandidate(recordingUrl, "Segunda música", "Artista B", 20, null, "YouTube", 3.2);
            setPanel.GetType().GetMethod("Refresh", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(setPanel, null);
            ((ListBox)setPanel.FindName("TracksList")).SelectedIndex = 0;
            ((ListBox)setPanel.FindName("TracksList")).SelectedIndex = 1;
            scroll.ScrollToVerticalOffset(1020);
            Capture(window, "28-set-row-actions", 1440, 850);
            MonoDrop.Localization.SetLanguage(MonoDrop.Localization.BrazilianPortuguese);
            setPanel.RefreshLanguage();
            MonoDrop.Localization.Apply(window);
            Capture(window, "30-set-reference-ptbr", 1440, 850);
            MonoDrop.Localization.SetLanguage(MonoDrop.Localization.English);
            setPanel.RefreshLanguage();
            MonoDrop.Localization.Apply(window);
            if (!((Button)setPanel.FindName("PlayRecordingPreviewButton")).IsEnabled)
                throw new InvalidOperationException("A matched recording should have an explicit preview action.");
            var recordingDir = Path.Combine(previewWorkdir, "recording-" +
                Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(recordingUrl)))[..16]);
            Directory.CreateDirectory(recordingDir);
            File.Copy(sourceAudio, Path.Combine(recordingDir, "source.wav"));
            window.Dispatcher.BeginInvoke(() => setPanel.GetType().GetMethod("PreviewRecordingClicked", BindingFlags.NonPublic | BindingFlags.Instance)!
                .Invoke(setPanel, [setPanel, new RoutedEventArgs()]));
            var recordingUntil = DateTime.UtcNow.AddSeconds(12);
            while (DateTime.UtcNow < recordingUntil)
            {
                var frame = new DispatcherFrame();
                var tick = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(50) };
                tick.Tick += (_, _) => { tick.Stop(); frame.Continue = false; };
                tick.Start(); Dispatcher.PushFrame(frame);
                previewTask = (Task?)setPanel.GetType().GetField("_previewTask", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(setPanel);
                if (previewTask?.IsCompleted == true) break;
            }
            if (previewTask?.IsCompleted != true || !File.Exists(Path.Combine(recordingDir, "preview-0.mp3")) ||
                ((MediaElement)setPanel.FindName("PreviewPlayer")).Source is null)
                throw new InvalidOperationException("The matched recording preview did not play on explicit request.");
            var mainPreviewWorkdir = Path.Combine(Path.GetTempPath(), "MonoDrop-preview-visual-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(mainPreviewWorkdir);
            File.Copy(sourceAudio, Path.Combine(mainPreviewWorkdir, "source.wav"));
            typeof(MainWindow).GetField("_mainPreviewWorkdir", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(window, mainPreviewWorkdir);
            window.Dispatcher.BeginInvoke(() => Invoke(window, "MainPreviewClicked", window, new RoutedEventArgs()));
            Task? mainPreviewTask = null;
            var mainUntil = DateTime.UtcNow.AddSeconds(12);
            while (DateTime.UtcNow < mainUntil)
            {
                var frame = new DispatcherFrame();
                var tick = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(50) };
                tick.Tick += (_, _) => { tick.Stop(); frame.Continue = false; };
                tick.Start(); Dispatcher.PushFrame(frame);
                mainPreviewTask = (Task?)typeof(MainWindow).GetField("_mainPreviewTask", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window);
                if (mainPreviewTask?.IsCompleted == true) break;
            }
            if (mainPreviewTask?.IsCompleted != true || !File.Exists(Path.Combine(mainPreviewWorkdir, "preview-0.mp3")) ||
                ((MediaElement)window.FindName("MainPreviewPlayer")).Source is null)
                throw new InvalidOperationException("The main download page did not play its source preview.");
            Invoke(window, "MainPreviewStopClicked", window, new RoutedEventArgs());
            Invoke(window, "CleanMainPreviewWorkdir", (object)null!);
            if (Directory.Exists(mainPreviewWorkdir)) throw new InvalidOperationException("Main preview temporary files were not removed.");
            setPanel.GetType().GetMethod("StopPreviewClicked", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(setPanel, [setPanel, new RoutedEventArgs()]);
            setPanel.CleanWorkdir();
            if (Directory.Exists(previewWorkdir)) throw new InvalidOperationException("Temporary preview files were not removed.");
        }
        setPanel.CleanWorkdir();
        var batchPanel = new SetAnalysisPanel();
        batchPanel.ConfigureAsync("https://www.youtube.com/watch?v=visualbatch", "Batch fixture", new ProcessRunner("yt-dlp.exe"))
            .GetAwaiter().GetResult();
        var chapterTrack = new SetTrack { Start = 10, End = 180, Artist = "Artist A", Title = "Known chapter", Sources = ["Chapters"] };
        var recordingTrack = new SetTrack { Start = 180, Artist = "Artist B", Title = "Known recording", Sources = ["Shazam audio"],
            SuggestedRecording = new SetRecordingCandidate("https://www.youtube.com/watch?v=knownsong", "Known recording", "Artist B", 180, null,
                "YouTube", 3.2) };
        typeof(SetAnalysisPanel).GetField("_session", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(batchPanel,
            new SetSession { Title = "Batch fixture", Duration = 400, Tracks = [chapterTrack, recordingTrack] });
        typeof(SetAnalysisPanel).GetField("_lookupReady", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(batchPanel, true);
        batchPanel.GetType().GetMethod("Refresh", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(batchPanel, null);
        IReadOnlyList<SetDownloadSelection>? batch = null;
        batchPanel.DownloadAllRequested += choices => batch = choices;
        batchPanel.GetType().GetMethod("DownloadAllTracksClicked", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(batchPanel, [batchPanel, new RoutedEventArgs()]);
        if (batch is not { Count: 2 } || batch.Count(x => x.Recording is not null) != 1 || batch.Count(x => x.Start is not null) != 1)
            throw new InvalidOperationException("Batch selection must prefer a verified recording and clip only the unmatched track.");
        SetRecordingCandidate? directRecording = null;
        batchPanel.DownloadRecordingRequested += candidate => directRecording = candidate;
        batchPanel.GetType().GetMethod("DownloadFullTrackClicked", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(batchPanel, [new Button { Tag = recordingTrack }, new RoutedEventArgs()]);
        if (directRecording != recordingTrack.SuggestedRecording || ((ListBox)batchPanel.FindName("TracksList")).SelectedItem is not null)
            throw new InvalidOperationException("A full track must download from its own row without selecting it first.");
        var fullSetRequested = false;
        batchPanel.DownloadFullSetRequested += () => fullSetRequested = true;
        batchPanel.GetType().GetMethod("DownloadFullSetClicked", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(batchPanel, [batchPanel, new RoutedEventArgs()]);
        if (!fullSetRequested) throw new InvalidOperationException("The full set action must be independent of track selection.");
        ((TextBox)batchPanel.FindName("EditTime")).Text = "0:10";
        batchPanel.GetType().GetMethod("MarkStartClicked", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(batchPanel, [batchPanel, new RoutedEventArgs()]);
        ((TextBox)batchPanel.FindName("EditTime")).Text = "0:20";
        batchPanel.GetType().GetMethod("MarkEndClicked", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(batchPanel, [batchPanel, new RoutedEventArgs()]);
        if (((TextBox)batchPanel.FindName("ClipStart")).Text != "0:00:10" ||
            ((TextBox)batchPanel.FindName("ClipEnd")).Text != "0:00:20")
            throw new InvalidOperationException("Clip markers must survive changes to the track editor time.");
        batchPanel.Shutdown();
        setPanel.GetType().GetMethod("BackToMediaClicked", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(setPanel, [setPanel, new RoutedEventArgs()]);
        if (setPanel.Visibility != Visibility.Collapsed || ((Border)window.FindName("ResultCard")).Visibility != Visibility.Visible)
            throw new InvalidOperationException("Back to media should restore the normal download card.");
        window.Close();
        if (File.Exists(AppSettings.SettingsPathOverride)) File.Delete(AppSettings.SettingsPathOverride);
        Console.WriteLine("WPF screenshots generated in dist/screenshots (fixture states are synthetic).");
    }

    private static void Invoke(MainWindow window, string method, params object[] args) =>
        typeof(MainWindow).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(window, args);

    private static void Capture(MainWindow window, string name, int width, int height, int dpi = 96)
    {
        window.Width = width;
        window.Height = height;
        window.UpdateLayout();
        if (window.ActualWidth < width - 1 || window.ActualHeight < height - 1)
        {
            Console.WriteLine($"Limite gráfico em {name}: solicitado {width}x{height}, janela {window.ActualWidth:0}x{window.ActualHeight:0}.");
            return;
        }
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Background)
        { Interval = TimeSpan.FromMilliseconds(330) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
        var scale = dpi / 96.0;
        var bitmap = new RenderTargetBitmap((int)(width * scale), (int)(height * scale), dpi, dpi, PixelFormats.Pbgra32);
        bitmap.Render(window);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(Path.Combine("dist/screenshots", name + ".png"));
        encoder.Save(stream);
    }

    private static void CaptureElement(FrameworkElement element, string name)
    {
        element.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth),
            (int)Math.Ceiling(element.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(element);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(Path.Combine("dist/screenshots", name + ".png"));
        encoder.Save(stream);
    }

    private static void CaptureWindow(Window window, string name, int width, int height)
    {
        window.Width = width;
        window.Height = height;
        window.UpdateLayout();
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(window);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(Path.Combine("dist/screenshots", name + ".png"));
        encoder.Save(stream);
    }
}
