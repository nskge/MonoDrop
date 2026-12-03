using System.IO;
using System.Reflection;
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
        SetSessionStore.DirectoryPathOverride = Path.GetFullPath("dist/visual-set-sessions");
        var setUrl = "https://www.youtube.com/watch?v=visualset";
        SetSessionStore.Save(new SetSession { Url = setUrl, Title = "Set de verificação visual", Duration = 2400, Tracks =
        [
            new SetTrack { Start = 0, End = 180, Artist = "Artista A", Title = "Primeira música", Sources = ["Chapters", "Description"] },
            new SetTrack { Start = 200, End = 300, Artist = "Artista B", Title = "Segunda música", Sources = ["AudD audio"], AudioHits = 2 },
            new SetTrack { Start = 600, Artist = "Artista C", Title = "Terceira música", Sources = ["Comments"], Evidence = "10:00 Artista C - Terceira música" }
        ] });
        var setWindow = new SetWindow(setUrl, "Set de verificação visual", new ProcessRunner("yt-dlp.exe"))
        { WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000, ShowInTaskbar = false };
        setWindow.Show();
        if (((ListBox)setWindow.FindName("TracksList")).Items.Count != 3 ||
            ((StackPanel)setWindow.FindName("Timeline")).Children.Count < 3)
            throw new InvalidOperationException("Set review window did not render tracks and gaps.");
        CaptureWindow(setWindow, "24-set-review", 1050, 780);
        CaptureWindow(setWindow, "25-set-review-compact", 730, 560);
        ((ScrollViewer)setWindow.Content).ScrollToEnd();
        setWindow.UpdateLayout();
        CaptureWindow(setWindow, "26-set-review-compact-bottom", 730, 560);
        setWindow.Close();
        SetSessionStore.DirectoryPathOverride = null;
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
