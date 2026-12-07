using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;

namespace MonoDrop;

public partial class MainWindow : Window
{
    private readonly AppSettings _settings;
    private readonly ProcessRunner _runner;
    private readonly MediaAnalyzer _analyzer;
    private readonly DownloadManager _downloads;
    private readonly ThumbnailService _thumbnails = new();
    private readonly SemaphoreSlim _metadataGate = new(3);
    private readonly HashSet<TrackInfo> _enrichingTracks = [];
    private readonly ObservableCollection<DownloadJob> _recentJobs = [];
    private readonly ObservableCollection<TrackInfo> _visibleTracks = [];
    private readonly ObservableCollection<HistoryEntry> _history = [];
    private DispatcherTimer? _debounce;
    private DispatcherTimer? _toastTimer;
    private CancellationTokenSource? _analysisCancel;
    private CancellationTokenSource? _mainPreviewCancel;
    private CancellationTokenSource? _imageCancel;
    private Task? _analysisTask;
    private Task? _mainPreviewTask;
    private MediaAnalysis? _analysis;
    private bool _audioOnly;
    private bool _sidebarCollapsed;
    private bool _sidebarManuallyCollapsed;
    private bool _trackListMode;
    private bool _shutdownReady;
    private string _mode = "single";
    private string _outputDirectory = "";
    private string _analysisInput = "";
    private string _mainPreviewWorkdir = "";
    private bool _analysisAutomatic;
    private int _toastVersion;
    private int _gridShown = 60;

    public MainWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => WindowWorkArea.Attach(this);
        _settings = AppSettings.Load();
        Localization.SetLanguage(_settings.Language);
        LegacyCookieArtifactCleanup.CleanupStaleLeases();
        _outputDirectory = _settings.OutputDirectory;
        var executable = ToolLocator.Find("yt-dlp.exe") ?? "yt-dlp.exe";
        _runner = new ProcessRunner(executable);
        _analyzer = new MediaAnalyzer(_runner);
        _downloads = new DownloadManager(_runner, Dispatcher);
        SetPanel.DownloadSegmentRequested += QueueSetSegment;
        SetPanel.DownloadRecordingRequested += QueueSetRecording;
        SetPanel.DownloadAllRequested += QueueSetBatch;
        SetPanel.DownloadFullSetRequested += () => DownloadClicked(this, new RoutedEventArgs());
        SetPanel.BackRequested += () =>
        {
            SetPanel.Cancel();
            SetPanel.Visibility = Visibility.Collapsed;
            ResultCard.Visibility = Visibility.Visible;
            MainScroll.ScrollToTop();
        };
        _downloads.Log += AppendLog;
        _downloads.Finished += DownloadFinished;
        _downloads.Jobs.CollectionChanged += (_, _) => RefreshQueue();
        HomeQueueList.ItemsSource = _recentJobs;
        QueueList.ItemsSource = _downloads.Jobs;
        TrackGrid.ItemsSource = _visibleTracks;
        TrackList.ItemsSource = _visibleTracks;
        HistoryList.ItemsSource = _history;
        HomeNav.ToolTip = "Início";
        QueueNav.ToolTip = "Fila de downloads";
        HistoryNav.ToolTip = "Histórico";
        SettingsNav.ToolTip = "Configurações";
        _history.CollectionChanged += (_, _) => EmptyHistoryPanel.Visibility = _history.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        OutputBox.Text = _outputDirectory;
        NameBox.ItemsSource = DownloadOptions.NameStyles;
        NameBox.SelectedItem = DownloadOptions.NameStyles.Contains(_settings.NameStyle) ? _settings.NameStyle : "Título";
        LanguageBox.SelectedValue = _settings.Language;
        CoverBox.IsChecked = _settings.CoverArt;
        AnimateBackgroundBox.IsChecked = _settings.AnimateBackground;
        BackgroundWave.IsAnimated = _settings.AnimateBackground;
        BackgroundWave.Visibility = _settings.AnimateBackground ? Visibility.Visible : Visibility.Collapsed;
        _audioOnly = _settings.AudioOnly;
        UpdateKind();
        SetMode("single");
        Navigate("home");
        UpdateOutputDisplay();
        RefreshQueue();
        if (AppSettings.LastWarning is { } warning) StatusText.Text = warning;
        _debounce = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(750) };
        _debounce.Tick += async (_, _) =>
        {
            _debounce.Stop();
            if (_analysisCancel is not null) return;
            var text = UrlsBox.Text.Trim();
            if (text.Length < 12 || text.Contains('\n') || _analysis?.SourceUrl == text) return;
            try { SafeUrl.Parse(text); }
            catch (ArgumentException) { return; }
            await BeginAnalysisAsync(automatic: true);
        };
        Loaded += (_, _) =>
        {
            UpdateResponsive();
            if (SystemParameters.ClientAreaAnimation)
                BrandLogo.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(450)));
            else BrandLogo.Opacity = 1;
        };
        Localization.Attach(this);
    }

    private void NavigateClicked(object sender, RoutedEventArgs e) => Navigate((string)((Button)sender).Tag);

    private void Navigate(string page)
    {
        HomeView.Visibility = page == "home" ? Visibility.Visible : Visibility.Collapsed;
        QueueView.Visibility = page == "queue" ? Visibility.Visible : Visibility.Collapsed;
        HistoryView.Visibility = page == "history" ? Visibility.Visible : Visibility.Collapsed;
        SettingsView.Visibility = page == "settings" ? Visibility.Visible : Visibility.Collapsed;
        foreach (var button in new[] { HomeNav, QueueNav, HistoryNav, SettingsNav })
        {
            var selected = (string)button.Tag == page;
            button.Background = selected ? (Brush)FindResource("HoverBrush") : Brushes.Transparent;
            button.BorderBrush = selected ? (Brush)FindResource("BorderBrush") : Brushes.Transparent;
        }
        SlideY(ActiveNavRail, page switch { "queue" => 44, "history" => 88, "settings" => 132, _ => 0 });
        var view = page switch { "queue" => QueueView, "history" => HistoryView, "settings" => SettingsView, _ => HomeView };
        if (IsLoaded) Enter(view);
    }

    private void SetMode(string mode, bool animate = false)
    {
        _mode = mode;
        // Keep the input size stable when switching between one item and a playlist.
        UrlPlaceholder.Text = mode switch
        {
            "playlist" => "Cole o link de uma playlist, álbum ou set...",
            _ => "Cole um link aqui..."
        };
        UpdateInputSummary();
        PlaylistPanel.Visibility = _analysis?.IsCollection == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void KindClicked(object sender, RoutedEventArgs e)
    {
        SaveCurrentFormat();
        _audioOnly = (string)((Button)sender).Tag == "audio";
        UpdateKind();
    }

    private void SaveCurrentFormat()
    {
        if (_audioOnly)
        {
            _settings.AudioFormat = FormatBox.SelectedItem?.ToString() ?? _settings.AudioFormat;
            _settings.AudioQuality = QualityBox.SelectedItem?.ToString() ?? _settings.AudioQuality;
        }
        else
        {
            _settings.VideoFormat = FormatBox.SelectedItem?.ToString() ?? _settings.VideoFormat;
            _settings.VideoQuality = QualityBox.SelectedItem?.ToString() ?? _settings.VideoQuality;
        }
    }

    private void UpdateKind()
    {
        PageTitle.Text = _audioOnly ? "Sua próxima faixa." : "Seu próximo vídeo.";
        DownloadButtonText.Text = _audioOnly ? "Baixar música" : "Baixar vídeo";
        FormatBox.ItemsSource = _audioOnly ? DownloadOptions.AudioFormats : DownloadOptions.VideoFormats;
        QualityBox.ItemsSource = _audioOnly ? DownloadOptions.AudioQualities : DownloadOptions.VideoQualities;
        var format = _audioOnly ? _settings.AudioFormat : _settings.VideoFormat;
        var quality = _audioOnly ? _settings.AudioQuality : _settings.VideoQuality;
        FormatBox.SelectedItem = FormatBox.Items.Contains(format) ? format : FormatBox.Items[0];
        QualityBox.SelectedItem = QualityBox.Items.Contains(quality) ? quality : QualityBox.Items[0];
        CoverBox.Visibility = _audioOnly ? Visibility.Visible : Visibility.Collapsed;
        AudioKindButton.Background = Brushes.Transparent;
        AudioKindButton.Foreground = _audioOnly ? (Brush)FindResource("InkBrush") : (Brush)FindResource("PrimaryBrush");
        VideoKindButton.Background = Brushes.Transparent;
        VideoKindButton.Foreground = _audioOnly ? (Brush)FindResource("PrimaryBrush") : (Brush)FindResource("InkBrush");
        Slide(KindIndicator, _audioOnly ? 0 : 100);
    }

    private void UrlsChanged(object sender, TextChangedEventArgs e)
    {
        if (UrlPlaceholder is null || UrlsBox is null) return;
        if (_analysisCancel is not null && _analysisInput != UrlsBox.Text) _analysisCancel.Cancel();
        UrlPlaceholder.Visibility = string.IsNullOrWhiteSpace(UrlsBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        if (_analysis is not null && _analysis.SourceUrl != UrlsBox.Text.Trim())
        {
            _analysis = null;
            ResetPreview();
        }
        UpdateInputSummary();
        UpdatePlatformHint();
        _debounce?.Stop();
        _debounce?.Start();
    }

    private void UpdateInputSummary()
    {
        if (InputSummary is null || UrlsBox is null) return;
        InputSummary.Text = _mode == "playlist"
            ? "A lista será identificada antes de qualquer download."
            : "A análise não inicia o download.";
    }

    private void UpdatePlatformHint()
    {
        if (PlatformHint is null) return;
        var input = UrlsBox.Text.Trim();
        if (input.Length == 0) { PlatformHint.Text = ""; PlatformHint.ToolTip = null; return; }
        try
        {
            var uri = SafeUrl.Parse(input);
            PlatformHint.Text = uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase)
                ? uri.Host[4..] : uri.Host;
            PlatformHint.ToolTip = uri.Host;
        }
        catch (ArgumentException) { PlatformHint.Text = "Verifique o link"; PlatformHint.ToolTip = null; }
    }

    private string[] Lines() => UrlsBox.Text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    private void ClearUrlsClicked(object sender, RoutedEventArgs e) => UrlsBox.Clear();
    private void PasteClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            if (Clipboard.ContainsText()) UrlsBox.Text = Clipboard.GetText().Trim();
        }
        catch (System.Runtime.InteropServices.ExternalException) { ShowError("Não foi possível ler a área de transferência."); }
    }

    private async void AnalyzeClicked(object sender, RoutedEventArgs e)
    {
        if (_analysisCancel is not null)
        {
            if (!_analysisAutomatic) _analysisCancel.Cancel();
            return;
        }
        if (_analysis?.SourceUrl == UrlsBox.Text.Trim()) return;
        await BeginAnalysisAsync(automatic: false);
    }

    private void CancelAnalysisClicked(object sender, RoutedEventArgs e) => _analysisCancel?.Cancel();

    private async Task BeginAnalysisAsync(bool automatic)
    {
        if (_analysisCancel is not null) return;
        var urls = Lines();
        if (urls.Length == 0) { if (!automatic) ShowError("Cole pelo menos um link."); return; }
        if (urls.Length > 1) { if (!automatic) ShowError("Cole apenas um link por vez."); return; }
        if (ToolLocator.Find("yt-dlp.exe") is null) { if (!automatic) ShowError("yt-dlp.exe não encontrado ao lado do app ou no PATH."); return; }
        _debounce?.Stop();
        _analysisCancel = new CancellationTokenSource();
        _analysisAutomatic = automatic;
        _analysisInput = UrlsBox.Text;
        _imageCancel?.Cancel();
        _imageCancel?.Dispose();
        _imageCancel = new CancellationTokenSource();
        AnalyzeButton.IsEnabled = true;
        AnalyzeButton.ToolTip = automatic ? "Identificação automática em andamento" : "Cancelar análise";
        AnalyzeIcon.Kind = automatic ? "Search" : "X";
        AnalyzeButtonText.Text = automatic ? "Analisando" : "Cancelar";
        ResultCard.Visibility = Visibility.Collapsed;
        EmptyState.Visibility = Visibility.Visible;
        EmptyStateTitle.Text = "Identificando conteúdo";
        EmptyStateSubtitle.Text = "Buscando metadados; o download ainda não começou.";
        AnalysisProgress.Visibility = Visibility.Visible;
        PreviewBadge.Text = "Analisando...";
        PreviewTitle.Text = "Identificando conteúdo";
        PreviewSubtitle.Text = "A análise pode ser cancelada";
        StatusText.Text = "Analisando links";
        _analysisTask = AnalyzeCoreAsync(urls, _analysisCancel.Token);
        try { await _analysisTask; }
        catch (OperationCanceledException)
        {
            PreviewBadge.Text = "Análise cancelada";
            StatusText.Text = "Análise cancelada";
            EmptyStateTitle.Text = "Análise cancelada";
            EmptyStateSubtitle.Text = "Você pode tentar novamente quando quiser.";
        }
        catch (Exception ex)
        {
            PreviewBadge.Text = "Falha na análise";
            PreviewTitle.Text = "Não foi possível identificar";
            PreviewSubtitle.Text = SanitizeDiagnostic(ex.Message);
            PreviewMeta.Text = "Verifique o endereço ou tente novamente.";
            StatusText.Text = "Análise falhou";
            EmptyStateTitle.Text = "Não foi possível identificar";
            EmptyStateSubtitle.Text = FriendlyAnalysisError(ex.Message, urls[0]);
            AppendLog(ex.Message);
        }
        finally
        {
            _analysisCancel.Dispose();
            _analysisCancel = null;
            _analysisAutomatic = false;
            _analysisTask = null;
            AnalyzeButton.ToolTip = "Identificar conteúdo";
            AnalyzeIcon.Kind = "Search";
            AnalyzeButtonText.Text = "Analisar";
            AnalysisProgress.Visibility = Visibility.Collapsed;
        }
    }

    private async Task AnalyzeCoreAsync(string[] urls, CancellationToken token)
    {
        var url = urls[0];
        var uri = SafeUrl.Parse(url);
        var spotify = SafeUrl.IsSpotifyMusic(uri);
        var analysis = spotify
            ? await SpotifySource.AnalyzeAsync(url, token)
            : await _analyzer.AnalyzeAsync(url, token);
        token.ThrowIfCancellationRequested();
        if (!string.Equals(url, UrlsBox.Text.Trim(), StringComparison.Ordinal)) return;
        if (spotify && !_audioOnly)
        {
            SaveCurrentFormat();
            _audioOnly = true;
            UpdateKind();
        }
        ApplyAnalysis(analysis);
        StatusText.Text = analysis.IsCollection ? "Playlist identificada; escolha as faixas." : "Mídia identificada; revise as opções.";
        RequestTrackDetails();
        _ = LoadImagesAsync(analysis, _imageCancel!.Token);
    }

    private void ApplyAnalysis(MediaAnalysis analysis)
    {
        StopMainPreview();
        CleanMainPreviewWorkdir();
        _analysis = analysis;
        EmptyState.Visibility = Visibility.Collapsed;
        ResultCard.Visibility = Visibility.Visible;
        Enter(ResultCard);
        PreviewBadge.Text = analysis.Kind switch
        {
            MediaKind.Album => "Álbum identificado",
            MediaKind.Set => "Set identificado",
            MediaKind.Playlist => "Playlist identificada",
            MediaKind.Video => "Vídeo identificado",
            _ => "Música identificada"
        };
        PreviewTitle.Text = analysis.Title;
        PreviewSubtitle.Text = analysis.Artist;
        var duration = analysis.Duration?.ToString(@"h\:mm\:ss") ?? "duração não informada";
        PreviewMeta.Text = $"{analysis.Platform}  ·  {duration}" +
                           (analysis.OriginalQuality is { } quality ? $"  ·  {quality}" : "");
        PreviewImage.Source = null;
        OpenSourceButton.IsEnabled = true;
        MainPreviewButton.Visibility = MainPreviewStopButton.Visibility = MainPreviewStatus.Visibility =
            analysis.IsCollection ? Visibility.Collapsed : Visibility.Visible;
        MainPreviewStatus.Text = Localization.Translate("Preview starts only when you press Play.");
        SetPanel.Cancel();
        SetPanel.Visibility = Visibility.Collapsed;
        IdentifySetButton.Visibility = analysis.IsCollection || SafeUrl.IsSpotifyMusic(SafeUrl.Parse(analysis.SourceUrl)) ? Visibility.Collapsed : Visibility.Visible;
        if (analysis.IsCollection)
        {
            PlaylistPanel.Visibility = Visibility.Visible;
            PlaylistCount.Text = Localization.Format("{0} faixas encontradas", analysis.ReportedCount ?? analysis.Tracks.Count) +
                (analysis.Duration is { } total ? "  ·  " + total.ToString(@"hh\:mm\:ss", Localization.CurrentCulture) : "");
            PlaylistNotice.Text = analysis.Truncated ?
                (analysis.Platform == "Spotify" ? "O Spotify limitou a lista pública; apenas as faixas exibidas podem ser selecionadas." : "A lista excede 2.000 itens; esta análise mostra os primeiros 2.000.") : "";
            _gridShown = 60;
            foreach (var track in analysis.Tracks) track.PropertyChanged += TrackPropertyChanged;
            RefreshTracks();
            if (_mode != "playlist") SetMode("playlist");
        }
        else PlaylistPanel.Visibility = Visibility.Collapsed;
    }

    private async Task LoadImagesAsync(MediaAnalysis analysis, CancellationToken token)
    {
        try
        {
            var image = await _thumbnails.FirstAvailableAsync(analysis.ThumbnailCandidates, token);
            if (token.IsCancellationRequested || _analysis != analysis) return;
            PreviewImage.Source = image;
            SetPanel.Artwork = image;
            if (image is not null && SystemParameters.ClientAreaAnimation)
                PreviewImage.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(300)));
            await LoadVisibleTrackImagesAsync(token);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { AppendLog("Não foi possível carregar a capa: " + SafeUrl.RedactInline(ex.Message)); }
    }

    private async Task LoadVisibleTrackImagesAsync(CancellationToken token)
    {
        var tracks = _visibleTracks.Where(x => x.Thumbnail is null && x.ThumbnailUrl is not null).Take(60).ToArray();
        var tasks = tracks.Select(async track =>
        {
            var image = await _thumbnails.GetAsync(track.ThumbnailUrl!, token);
            if (!token.IsCancellationRequested) track.Thumbnail = image;
        });
        try { await Task.WhenAll(tasks); }
        catch (OperationCanceledException) { }
        catch (Exception ex) { AppendLog("Não foi possível carregar uma miniatura: " + SafeUrl.RedactInline(ex.Message)); }
    }

    private void TrackPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TrackInfo.Selected)) UpdateSelectedCount();
    }

    private void TrackSearchChanged(object sender, TextChangedEventArgs e)
    {
        if (TrackGrid is not null)
        {
            RefreshTracks();
            RequestVisibleTrackImages();
            RequestTrackDetails();
        }
    }

    private void RequestTrackDetails()
    {
        if (_imageCancel is not { IsCancellationRequested: false } imageCancel) return;
        foreach (var track in _visibleTracks.Where(x => x.NeedsEnrichment && x.Url is not null).Take(60))
        {
            if (!_enrichingTracks.Add(track)) continue;
            _ = EnrichTrackAsync(track, imageCancel.Token);
        }
        UpdateTrackNotice();
    }

    private async Task EnrichTrackAsync(TrackInfo track, CancellationToken token)
    {
        var entered = false;
        try
        {
            await _metadataGate.WaitAsync(token);
            entered = true;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            var details = await _analyzer.AnalyzeAsync(track.Url!, timeout.Token, singleItem: true);
            if (token.IsCancellationRequested) return;
            if (details.Title is not ("Mídia sem título" or "Playlist sem título")) track.Title = details.Title;
            if (details.Artist is not "Autor não informado") track.Artist = details.Artist;
            track.Duration ??= details.Duration;
            track.ThumbnailUrl ??= details.ThumbnailCandidates.FirstOrDefault();
            if (track.Thumbnail is null && track.ThumbnailUrl is not null)
                track.Thumbnail = await _thumbnails.GetAsync(track.ThumbnailUrl, token);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            AppendLog("Metadados de uma faixa indisponíveis: " + SafeUrl.RedactInline(ex.Message));
        }
        finally
        {
            if (entered) _metadataGate.Release();
            if (!token.IsCancellationRequested)
            {
                if (track.Title == "Identificando faixa…") track.Title = "Título indisponível";
                track.NeedsEnrichment = false;
            }
            _enrichingTracks.Remove(track);
            UpdateTrackNotice();
        }
    }

    private void UpdateTrackNotice()
    {
        if (_analysis is not { IsCollection: true } analysis) return;
        var pending = analysis.Tracks.Count(x => _enrichingTracks.Contains(x));
        var truncatedNotice = !analysis.Truncated ? "" : analysis.Platform == "Spotify"
            ? Localization.Translate("O Spotify limitou a lista pública. ")
            : Localization.Translate("A lista mostra os primeiros 2.000 itens. ");
        var pendingNotice = pending > 0
            ? Localization.Format("Identificando detalhes de {0} faixa(s) em segundo plano…", pending)
            : "";
        PlaylistNotice.Text = truncatedNotice + pendingNotice;
    }
    private void RequestVisibleTrackImages()
    {
        if (_imageCancel is { IsCancellationRequested: false }) _ = LoadVisibleTrackImagesAsync(_imageCancel.Token);
    }

    private void RefreshTracks()
    {
        _visibleTracks.Clear();
        if (_analysis is null) return;
        var query = TrackSearchBox.Text.Trim();
        var filtered = _analysis.Tracks.Where(x => query.Length == 0 ||
            x.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            x.Artist.Contains(query, StringComparison.OrdinalIgnoreCase));
        var matching = filtered.ToArray();
        foreach (var track in _trackListMode ? matching : matching.Take(_gridShown)) _visibleTracks.Add(track);
        MoreTracksButton.Visibility = !_trackListMode && matching.Length > _gridShown ? Visibility.Visible : Visibility.Collapsed;
        UpdateSelectedCount();
    }

    private void UpdateSelectedCount()
    {
        if (_analysis is null) return;
        var available = _analysis.Tracks.Count(x => x.IsAvailable);
        var selected = _analysis.Tracks.Count(x => x.Selected && x.IsAvailable);
        SelectedCount.Text = Localization.Format("{0} de {1} selecionadas", selected, available);
        if (DownloadSelectedButton.Content is StackPanel panel && panel.Children.OfType<TextBlock>().FirstOrDefault() is { } label)
            label.Text = selected == available && available > 0 ? "Baixar todas" : "Baixar selecionadas";
    }

    private void SelectAllTracksClicked(object sender, RoutedEventArgs e)
    {
        if (_analysis is null) return;
        foreach (var track in _analysis.Tracks.Where(x => x.IsAvailable)) track.Selected = true;
    }

    private void SelectNoTracksClicked(object sender, RoutedEventArgs e)
    {
        if (_analysis is null) return;
        foreach (var track in _analysis.Tracks) track.Selected = false;
    }

    private void ToggleTrackViewClicked(object sender, RoutedEventArgs e)
    {
        _trackListMode = !_trackListMode;
        TrackGrid.Visibility = _trackListMode ? Visibility.Collapsed : Visibility.Visible;
        TrackList.Visibility = _trackListMode ? Visibility.Visible : Visibility.Collapsed;
        TrackViewIcon.Kind = _trackListMode ? "Grid" : "List";
        RefreshTracks();
        RequestVisibleTrackImages();
        RequestTrackDetails();
    }

    private void MoreTracksClicked(object sender, RoutedEventArgs e)
    {
        _gridShown += 60;
        RefreshTracks();
        RequestVisibleTrackImages();
        RequestTrackDetails();
    }

    private void ResetPreview()
    {
        StopMainPreview();
        CleanMainPreviewWorkdir();
        ResultCard.Visibility = Visibility.Collapsed;
        EmptyState.Visibility = Visibility.Visible;
        EmptyStateTitle.Text = "O que vamos salvar?";
        EmptyStateSubtitle.Text = "Cole uma música, vídeo ou playlist para ver detalhes antes de baixar.";
        AnalysisProgress.Visibility = Visibility.Collapsed;
        PreviewBadge.Text = "Pronto para analisar";
        PreviewTitle.Text = "Sua mídia aparece aqui";
        PreviewSubtitle.Text = "Cole um link para começar";
        PreviewMeta.Text = "Metadados e formatos serão identificados";
        PreviewImage.Source = null;
        PlaylistPanel.Visibility = Visibility.Collapsed;
        SetPanel.Cancel();
        SetPanel.Visibility = Visibility.Collapsed;
        OpenSourceButton.IsEnabled = false;
        MainPreviewButton.Visibility = MainPreviewStopButton.Visibility = MainPreviewStatus.Visibility = Visibility.Collapsed;
        _imageCancel?.Cancel();
    }

    private void OpenSourceClicked(object sender, RoutedEventArgs e)
    {
        if (_analysis is null) return;
        try
        {
            var url = SafeUrl.Parse(_analysis.CanonicalUrl);
            Process.Start(new ProcessStartInfo { FileName = url.AbsoluteUri, UseShellExecute = true });
        }
        catch (Exception ex) { ShowError(SafeUrl.RedactInline(ex.Message)); }
    }

    private void StopMainPreview()
    {
        _mainPreviewCancel?.Cancel();
        MainPreviewPlayer.Stop();
        MainPreviewPlayer.Source = null;
        MainPreviewStatus.Text = Localization.Translate("Preview stopped");
    }

    private void MainPreviewStopClicked(object sender, RoutedEventArgs e) => StopMainPreview();
    private void MainPreviewEnded(object sender, RoutedEventArgs e) => StopMainPreview();
    private void MainPreviewFailed(object sender, ExceptionRoutedEventArgs e)
    {
        StopMainPreview();
        MainPreviewStatus.Text = Localization.Translate("Could not play this preview.");
    }

    private async void MainPreviewClicked(object sender, RoutedEventArgs e)
    {
        _mainPreviewTask = MainPreviewCoreAsync();
        await _mainPreviewTask;
    }

    private async Task MainPreviewCoreAsync()
    {
        if (_analysis is not { IsCollection: false } analysis) return;
        StopMainPreview();
        var cancel = new CancellationTokenSource();
        _mainPreviewCancel = cancel;
        MainPreviewButton.IsEnabled = false;
        MainPreviewProgress.Visibility = Visibility.Visible;
        MainPreviewStatus.Text = Localization.Translate("Preparing a short preview...");
        _mainPreviewWorkdir = _mainPreviewWorkdir.Length > 0 ? _mainPreviewWorkdir :
            Path.Combine(Path.GetTempPath(), "MonoDrop-preview-" + Guid.NewGuid().ToString("N"));
        var workdir = _mainPreviewWorkdir;
        try
        {
            var source = analysis.CanonicalUrl;
            var suggested = false;
            if (SafeUrl.IsSpotifyMusic(SafeUrl.Parse(source)))
            {
                var match = await new SetRecordingLookup(_runner).FindAsync(new SetTrack
                    { Artist = analysis.Artist, Title = analysis.Title }, cancel.Token);
                if (match is null) throw new InvalidDataException(Localization.Translate("No suggested recording found."));
                source = match.Url;
                suggested = true;
            }
            var path = await PreviewAudio.CreateAsync(source, 0, analysis.Duration?.TotalSeconds, workdir, cancel.Token);
            cancel.Token.ThrowIfCancellationRequested();
            if (_analysis != analysis) return;
            MainPreviewPlayer.Source = new Uri(path);
            MainPreviewPlayer.Volume = 0.7;
            MainPreviewPlayer.Play();
            MainPreviewStatus.Text = Localization.Translate(suggested ? "Playing a suggested recording preview." : "Playing a preview from the source.");
        }
        catch (OperationCanceledException)
        {
            if (!cancel.IsCancellationRequested) MainPreviewStatus.Text = Localization.Translate("Preview timed out.");
        }
        catch (Exception ex) { MainPreviewStatus.Text = SafeUrl.RedactInline(ex.Message); }
        finally
        {
            MainPreviewProgress.Visibility = Visibility.Collapsed;
            MainPreviewButton.IsEnabled = true;
            if (_mainPreviewCancel == cancel) _mainPreviewCancel = null;
            if (cancel.IsCancellationRequested) CleanMainPreviewWorkdir(workdir);
            cancel.Dispose();
        }
    }

    private void CleanMainPreviewWorkdir(string? path = null)
    {
        path ??= _mainPreviewWorkdir;
        if (path.Length == 0) return;
        var resolved = Path.GetFullPath(path);
        var temp = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!resolved.StartsWith(temp, StringComparison.OrdinalIgnoreCase) ||
            !Path.GetFileName(resolved).StartsWith("MonoDrop-preview-", StringComparison.Ordinal)) return;
        if (Directory.Exists(resolved))
            try { Directory.Delete(resolved, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        if (!Directory.Exists(resolved) && _mainPreviewWorkdir == path) _mainPreviewWorkdir = "";
    }

    private async void IdentifySetClicked(object sender, RoutedEventArgs e)
    {
        if (_analysis is null || _analysis.IsCollection) return;
        var analysis = _analysis;
        SetPanel.Visibility = Visibility.Visible;
        SetPanel.Artwork = PreviewImage.Source;
        ResultCard.Visibility = Visibility.Collapsed;
        try
        {
            await SetPanel.ConfigureAsync(analysis.CanonicalUrl, analysis.Title, _runner, analysis.Duration?.TotalSeconds, analysis.SetMetadata);
            if (_analysis != analysis) return;
            SetPanel.BringIntoView();
            await SetPanel.StartAsync();
        }
        catch (Exception ex) { ShowError(SafeUrl.RedactInline(ex.Message)); }
    }

    private void QueueSetSegment(string title, string artist, double start, double end)
    {
        if (_analysis is not { IsCollection: false } analysis) return;
        try
        {
            var url = analysis.CanonicalUrl;
            var format = _audioOnly && DownloadOptions.AudioFormats.Contains(FormatBox.SelectedItem?.ToString() ?? "")
                ? FormatBox.SelectedItem!.ToString()! : "MP3";
            var quality = _audioOnly && DownloadOptions.AudioQualities.Contains(QualityBox.SelectedItem?.ToString() ?? "")
                ? QualityBox.SelectedItem!.ToString()! : "192 kbps";
            var options = new DownloadOptions([url], true, format, quality, _outputDirectory.Trim(),
                NameBox.SelectedItem?.ToString() ?? "Título", false, false, start, end,
                string.IsNullOrWhiteSpace(artist) ? title : artist + " - " + title);
            Enqueue([CreateJob(url, title, artist, options, true)]);
        }
        catch (Exception ex) { ShowError(SafeUrl.RedactInline(ex.Message)); }
    }

    private void QueueSetRecording(SetRecordingCandidate candidate)
    {
        try
        {
            var format = _audioOnly && DownloadOptions.AudioFormats.Contains(FormatBox.SelectedItem?.ToString() ?? "")
                ? FormatBox.SelectedItem!.ToString()! : "MP3";
            var quality = _audioOnly && DownloadOptions.AudioQualities.Contains(QualityBox.SelectedItem?.ToString() ?? "")
                ? QualityBox.SelectedItem!.ToString()! : "192 kbps";
            var options = new DownloadOptions([candidate.Url], true, format, quality, _outputDirectory.Trim(),
                NameBox.SelectedItem?.ToString() ?? "Título", false);
            Enqueue([CreateJob(candidate.Url, candidate.Title, candidate.Artist, options, true, candidate.ThumbnailUrl)]);
        }
        catch (Exception ex) { ShowError(SafeUrl.RedactInline(ex.Message)); }
    }

    private void QueueSetBatch(IReadOnlyList<SetDownloadSelection> choices)
    {
        if (_analysis is not { IsCollection: false } analysis || choices.Count is 0 or > 500) return;
        try
        {
            var format = _audioOnly && DownloadOptions.AudioFormats.Contains(FormatBox.SelectedItem?.ToString() ?? "")
                ? FormatBox.SelectedItem!.ToString()! : "MP3";
            var quality = _audioOnly && DownloadOptions.AudioQualities.Contains(QualityBox.SelectedItem?.ToString() ?? "")
                ? QualityBox.SelectedItem!.ToString()! : "192 kbps";
            var nameStyle = NameBox.SelectedItem?.ToString() ?? "Título";
            var jobs = new List<DownloadJob>(choices.Count);
            foreach (var choice in choices)
            {
                var track = choice.Track;
                if (choice.Recording is { } recording)
                {
                    var options = new DownloadOptions([recording.Url], true, format, quality, _outputDirectory.Trim(), nameStyle, false);
                    jobs.Add(CreateJob(recording.Url, track.Title, track.Artist, options, true, recording.ThumbnailUrl));
                }
                else if (choice.Start is { } start && choice.End is { } end)
                {
                    var source = analysis.CanonicalUrl;
                    var options = new DownloadOptions([source], true, format, quality, _outputDirectory.Trim(), nameStyle, false,
                        SegmentStart: start, SegmentEnd: end, SegmentTitle: track.Name);
                    jobs.Add(CreateJob(source, track.Title, track.Artist, options, true));
                }
                else throw new InvalidOperationException("Track has no verified download source or clip bounds.");
            }
            Enqueue(jobs);
        }
        catch (Exception ex) { ShowError(SafeUrl.RedactInline(ex.Message)); }
    }

    private DownloadOptions CurrentOptions(IReadOnlyList<string> urls, bool playlist)
    {
        var options = new DownloadOptions(urls, _audioOnly,
            FormatBox.SelectedItem?.ToString() ?? "",
            QualityBox.SelectedItem?.ToString() ?? "",
            _outputDirectory.Trim(),
            NameBox.SelectedItem?.ToString() ?? "",
            playlist,
            _audioOnly && CoverBox.IsChecked == true);
        options.Validate();
        return options;
    }

    private void DownloadClicked(object sender, RoutedEventArgs e)
    {
        if (_analysis is null || _analysis.SourceUrl != UrlsBox.Text.Trim())
        {
            ShowError("Analise e revise o conteúdo antes de baixar.");
            return;
        }
        if (_analysis?.IsCollection == true) { DownloadSelectedTracksClicked(sender, e); return; }
        var urls = Lines();
        if (urls.Length != 1) { ShowError("Cole um link válido."); return; }
        try
        {
            var options = CurrentOptions(urls, false);
            Enqueue([CreateJob(urls[0], _analysis?.Title ?? SafeUrl.Redact(urls[0]), _analysis?.Artist ?? "", options, true)]);
        }
        catch (Exception ex) { ShowError(SafeUrl.RedactInline(ex.Message)); }
    }

    private void DownloadTrackClicked(object sender, RoutedEventArgs e)
    {
        if (((Button)sender).Tag is not TrackInfo { Url: { } url } track) return;
        try
        {
            var options = CurrentOptions([url], false);
            Enqueue([CreateJob(url, track.Title, track.Artist, options, true, track.ThumbnailUrl, track.Thumbnail)]);
        }
        catch (Exception ex) { ShowError(SafeUrl.RedactInline(ex.Message)); }
    }

    private void DownloadSelectedTracksClicked(object sender, RoutedEventArgs e)
    {
        if (_analysis is null) return;
        var selected = _analysis.Tracks.Where(x => x.Selected && x.Url is not null).ToArray();
        if (selected.Length == 0) { ShowError("Selecione ao menos uma faixa disponível."); return; }
        try
        {
            var jobs = selected.Select(track =>
            {
                var options = CurrentOptions([track.Url!], false);
                return CreateJob(track.Url!, track.Title, track.Artist, options, true, track.ThumbnailUrl, track.Thumbnail);
            }).ToArray();
            Enqueue(jobs);
        }
        catch (Exception ex) { ShowError(SafeUrl.RedactInline(ex.Message)); }
    }

    private static DownloadJob CreateJob(string url, string title, string artist, DownloadOptions options,
        bool singleItem, string? thumbnailUrl = null, System.Windows.Media.Imaging.BitmapSource? thumbnail = null) =>
        new() { Url = url, Title = title, Artist = artist, Options = options, SingleItem = singleItem, ThumbnailUrl = thumbnailUrl, Thumbnail = thumbnail };

    private void Enqueue(IReadOnlyList<DownloadJob> jobs)
    {
        if (ToolLocator.Find("yt-dlp.exe") is null) throw new InvalidOperationException("yt-dlp.exe não encontrado.");
        if (jobs.Any(x => !x.Options.AudioOnly || x.Options.Format != "Original" || x.Options.SegmentStart is not null) &&
            (ToolLocator.Find("ffmpeg.exe") is null || ToolLocator.Find("ffprobe.exe") is null))
            throw new InvalidOperationException("FFmpeg e ffprobe não encontrados.");
        Directory.CreateDirectory(_outputDirectory);
        SaveSettings();
        _downloads.Enqueue(jobs);
        StatusText.Text = Localization.Format("{0} download(s) adicionado(s) à fila", jobs.Count);
        ShowToast(jobs.Count == 1 ? "Download adicionado à fila" : Localization.Format("{0} downloads adicionados à fila", jobs.Count), "Download");
    }

    private void DownloadFinished(DownloadJob job)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(() => DownloadFinished(job)); return; }
        _history.Insert(0, new HistoryEntry(job.Title, SafeUrl.Redact(job.Url), job.StateText, job));
        StatusText.Text = Localization.Format("{0}: {1}", job.Title, Localization.Translate(job.StateText));
        if (job.State == DownloadState.Completed) ShowToast(Localization.Format("Baixado: {0}", job.Title), "CircleCheck");
        RefreshQueue();
    }

    private void RefreshQueue()
    {
        _recentJobs.Clear();
        foreach (var job in _downloads.Jobs.TakeLast(4).Reverse()) _recentJobs.Add(job);
        QueueHeading.Text = Localization.Format("Downloads ({0})", _downloads.Jobs.Count);
        EmptyQueuePanel.Visibility = _downloads.Jobs.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyQueuePagePanel.Visibility = _downloads.Jobs.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ClearCompletedClicked(object sender, RoutedEventArgs e) => _downloads.ClearFinished();
    private void CancelCurrentClicked(object sender, RoutedEventArgs e) => _downloads.CancelCurrent();
    private void CancelJobClicked(object sender, RoutedEventArgs e) { if (((Button)sender).Tag is DownloadJob job) _downloads.Cancel(job); }
    private void RetryJobClicked(object sender, RoutedEventArgs e)
    {
        if (((Button)sender).Tag is not DownloadJob { CanRetry: true } job) return;
        try { Enqueue([CreateJob(job.Url, job.Title, job.Artist, job.Options, job.SingleItem, job.ThumbnailUrl, job.Thumbnail)]); }
        catch (Exception ex) { ShowError(SafeUrl.RedactInline(ex.Message)); }
    }

    private void DeleteDownloadedFileClicked(object sender, RoutedEventArgs e)
    {
        if (((Button)sender).Tag is not DownloadJob { State: DownloadState.Completed } job) return;
        if (job.OutputPath is not { } path)
        {
            ShowToast("Não encontrei o caminho do arquivo; abra a pasta de saída para conferir", "Trash2");
            return;
        }
        if (!File.Exists(path))
        {
            job.OutputPath = null;
            ShowToast("O arquivo não está mais na pasta de saída", "Trash2");
            return;
        }
        var fileName = Path.GetFileName(job.OutputPath);
        if (MessageBox.Show(this, Localization.Format("Excluir o arquivo baixado?\\n\\n{0}", fileName), "MonoDrop",
            MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        try
        {
            DownloadFileActions.DeleteCompleted(job);
            job.OutputPath = null;
            job.State = DownloadState.Deleted;
            var index = _history.ToList().FindIndex(entry => ReferenceEquals(entry.Job, job));
            if (index >= 0) _history[index] = _history[index] with { Result = job.StateText };
            StatusText.Text = Localization.Format("Arquivo excluído: {0}", job.Title);
            ShowToast("Arquivo excluído", "Trash2");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            ShowError(SafeUrl.RedactInline(ex.Message));
        }
    }

    private static bool SafeMediaPath(string? path)
    {
        if (path is null) return false;
        var ext = Path.GetExtension(path).ToLowerInvariant();
        return ext is ".mp3" or ".m4a" or ".aac" or ".opus" or ".ogg" or ".flac" or ".wav" or ".mp4" or ".mkv" or ".webm" or ".mov" or ".avi" or ".gif";
    }

    private void OpenDownloadedFileClicked(object sender, RoutedEventArgs e)
    {
        if (((Button)sender).Tag is not DownloadJob job || !SafeMediaPath(job.OutputPath)) return;
        if (!File.Exists(job.OutputPath)) { job.OutputPath = null; ShowToast("O arquivo não está mais na pasta de saída", "FolderOpen"); return; }
        try { Process.Start(new ProcessStartInfo { FileName = job.OutputPath!, UseShellExecute = true }); }
        catch (Exception ex) { ShowError(SafeUrl.RedactInline(ex.Message)); }
    }

    private void OpenJobFolderClicked(object sender, RoutedEventArgs e)
    {
        if (((Button)sender).Tag is not DownloadJob job) return;
        var folder = job.OutputPath is { } path ? Path.GetDirectoryName(path)! : job.Options.OutputDirectory;
        try { Process.Start(new ProcessStartInfo { FileName = folder, UseShellExecute = true }); }
        catch (Exception ex) { ShowError(SafeUrl.RedactInline(ex.Message)); }
    }

    private void ToggleLogsClicked(object sender, RoutedEventArgs e) => LogPanel.Visibility =
        LogPanel.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;

    private void AppendLog(string line)
    {
        if (string.IsNullOrWhiteSpace(line) || !Dispatcher.CheckAccess()) return;
        var safe = SanitizeDiagnostic(line);
        if (LogBox.Text.Length > 35_000) LogBox.Text = LogBox.Text[^20_000..];
        LogBox.AppendText(Localization.Translate(safe) + Environment.NewLine);
        if (LogPanel.IsVisible) LogBox.ScrollToEnd();
    }

    private void BrowseClicked(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = Localization.Translate("Escolha a pasta de saída") };
        if (Directory.Exists(_outputDirectory)) dialog.InitialDirectory = _outputDirectory;
        if (dialog.ShowDialog(this) == true)
        {
            _outputDirectory = dialog.FolderName;
            _settings.UseSystemDownloads = false;
            OutputBox.Text = _outputDirectory;
            UpdateOutputDisplay();
            SaveSettings();
        }
    }

    private void SettingsOutputChanged(object sender, TextChangedEventArgs e)
    {
        if (OutputBox is null) return;
        _outputDirectory = OutputBox.Text.Trim();
        if (CurrentOutputText is not null) UpdateOutputDisplay();
    }

    private void LanguageSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        Localization.SetLanguage(LanguageBox.SelectedValue?.ToString());
        _settings.Language = Localization.CurrentLanguage;
        SaveSettings();
        SetPanel.RefreshLanguage();
        Localization.Apply(this);
        FormatBox.Items.Refresh();
        QualityBox.Items.Refresh();
        NameBox.Items.Refresh();
    }

    private void UpdateOutputDisplay()
    {
        CurrentOutputText.Text = string.IsNullOrWhiteSpace(_outputDirectory) ? "Escolha uma pasta" : _outputDirectory;
        CurrentOutputText.ToolTip = _outputDirectory;
    }

    private void OpenFolderClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!Path.IsPathFullyQualified(_outputDirectory)) throw new ArgumentException("Escolha uma pasta de saída válida.");
            Directory.CreateDirectory(_outputDirectory);
            Process.Start(new ProcessStartInfo { FileName = _outputDirectory, UseShellExecute = true });
        }
        catch (Exception ex) { ShowError(SafeUrl.RedactInline(ex.Message)); }
    }

    private void SaveSettings()
    {
        if (!DownloadsFolder.SamePath(_settings.OutputDirectory, _outputDirectory))
            _settings.UseSystemDownloads = false;
        _settings.OutputDirectory = _outputDirectory;
        _settings.AudioOnly = _audioOnly;
        SaveCurrentFormat();
        _settings.NameStyle = NameBox.SelectedItem?.ToString() ?? "Título";
        _settings.Playlist = _mode == "playlist";
        _settings.CoverArt = CoverBox.IsChecked == true;
        _settings.AnimateBackground = AnimateBackgroundBox.IsChecked == true;
        _settings.Language = Localization.CurrentLanguage;
        _settings.Playlist = false;
        _settings.Save();
        if (AppSettings.LastWarning is { } warning) StatusText.Text = warning;
    }

    private void ShowError(string message) => MessageBox.Show(this, Localization.Translate(SanitizeDiagnostic(message)), "MonoDrop", MessageBoxButton.OK, MessageBoxImage.Warning);

    private string SanitizeDiagnostic(string message)
    {
        var safe = SafeUrl.RedactInline(message);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(local)) safe = safe.Replace(local, "%LOCALAPPDATA%", StringComparison.OrdinalIgnoreCase);
        var temporary = Path.GetTempPath();
        if (!string.IsNullOrWhiteSpace(temporary)) safe = safe.Replace(temporary, "%TEMP%\\", StringComparison.OrdinalIgnoreCase);
        return safe;
    }

    private static string FriendlyAnalysisError(string message, string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && SafeUrl.IsSpotifyMusic(uri))
            return "Não foi possível ler os metadados públicos do Spotify. Verifique se o link está disponível.";

        var text = message.ToLowerInvariant();
        if (text.Contains("401") || text.Contains("403") || text.Contains("cookie") ||
            text.Contains("login") || text.Contains("sign in") || text.Contains("private") ||
            text.Contains("members only") || text.Contains("authentication"))
            return "Esta mídia exige autenticação ou não está disponível publicamente. O MONODROP só acessa conteúdo sem login.";

        return "Não foi possível identificar esta mídia. Verifique o link, a conexão e se o conteúdo está disponível publicamente.";
    }

    private void ShowToast(string message, string icon)
    {
        _toastTimer?.Stop();
        var version = ++_toastVersion;
        ToastText.Text = message;
        ToastIcon.Kind = icon;
        ToastPanel.BeginAnimation(OpacityProperty, null);
        ToastPanel.Opacity = 1;
        ToastPanel.Visibility = Visibility.Visible;
        if (SystemParameters.ClientAreaAnimation)
            ToastPanel.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));
        _toastTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(1700) };
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer?.Stop();
            if (version != _toastVersion || !IsLoaded) return;
            if (!SystemParameters.ClientAreaAnimation) { ToastPanel.Visibility = Visibility.Collapsed; return; }
            var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(360));
            fade.Completed += (_, _) =>
            {
                if (version == _toastVersion) ToastPanel.Visibility = Visibility.Collapsed;
            };
            ToastPanel.BeginAnimation(OpacityProperty, fade);
        };
        _toastTimer.Start();
    }

    private void AnimateBackgroundChanged(object sender, RoutedEventArgs e)
    {
        if (BackgroundWave is null) return;
        var enabled = AnimateBackgroundBox.IsChecked == true;
        BackgroundWave.IsAnimated = enabled;
        BackgroundWave.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        SaveSettings();
    }

    private static void Slide(FrameworkElement element, double target, bool animate = true)
    {
        if (element.RenderTransform is not TranslateTransform transform) return;
        if (!animate || !element.IsLoaded || !SystemParameters.ClientAreaAnimation)
        {
            transform.BeginAnimation(TranslateTransform.XProperty, null);
            transform.X = target;
            return;
        }
        transform.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(target, TimeSpan.FromMilliseconds(210))
            { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    private static void Enter(UIElement element)
    {
        if (!SystemParameters.ClientAreaAnimation) { element.Opacity = 1; return; }
        element.RenderTransform = new TranslateTransform();
        ((TranslateTransform)element.RenderTransform).BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(8, 0, TimeSpan.FromMilliseconds(240))
            { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        element.BeginAnimation(OpacityProperty,
            new DoubleAnimation(.82, 1, TimeSpan.FromMilliseconds(240))
            { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    private static void SlideY(FrameworkElement element, double target)
    {
        if (element.RenderTransform is not TranslateTransform transform) return;
        if (!element.IsLoaded || !SystemParameters.ClientAreaAnimation)
        {
            transform.BeginAnimation(TranslateTransform.YProperty, null);
            transform.Y = target;
            return;
        }
        transform.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(target, TimeSpan.FromMilliseconds(230))
            { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    private void WindowSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (SidebarColumn is not null && ContentRoot is not null) UpdateResponsive();
    }

    private void MainScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (TitleBar is not null)
            TitleBar.Background = e.VerticalOffset > 2 ? (Brush)FindResource("SidebarBrush") : Brushes.Transparent;
    }

    private void SidebarToggleClicked(object sender, RoutedEventArgs e)
    {
        _sidebarManuallyCollapsed = !_sidebarManuallyCollapsed;
        UpdateResponsive();
    }

    private void UpdateResponsive()
    {
        var compact = ActualWidth < 1200 || _sidebarManuallyCollapsed;
        if (compact != _sidebarCollapsed)
        {
            _sidebarCollapsed = compact;
            SidebarColumn.Width = new GridLength(compact ? 68 : 256);
            foreach (var text in new[] { BrandTitle, NavSectionLabel, HomeNavText, QueueNavText, HistoryNavText, SettingsNavText })
                text.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
            BrandLogo.Width = compact ? 30 : 34;
            BrandLogo.Height = compact ? 36 : 40;
            SidebarToggleIcon.Kind = compact ? "PanelLeftOpen" : "PanelLeftClose";
            foreach (var button in new[] { HomeNav, QueueNav, HistoryNav, SettingsNav })
            {
                button.Margin = compact ? new Thickness(8, 2, 8, 2) : new Thickness(12, 2, 12, 2);
                button.Padding = compact ? new Thickness(12, 10, 5, 10) : new Thickness(15, 11, 15, 11);
            }
        }
        ContentRoot.Margin = ActualWidth < 900
            ? new Thickness(62, 18, 18, 18)
            : new Thickness(64, 32, 32, 32);
        var stackSettings = ActualWidth < 1000;
        SettingsColumn.Width = new GridLength(stackSettings ? 0 : 290);
        SettingsGap.Width = new GridLength(stackSettings ? 0 : 20);
        Grid.SetRow(ResultSettings, stackSettings ? 1 : 0);
        Grid.SetColumn(ResultSettings, stackSettings ? 0 : 4);
        Grid.SetColumnSpan(ResultSettings, stackSettings ? 5 : 1);
        ResultSettings.Margin = stackSettings ? new Thickness(0, 16, 0, 0) : new Thickness(0);
        CoverColumn.Width = new GridLength(ActualWidth < 900 ? 116 : 192);
        CoverGap.Width = new GridLength(ActualWidth < 900 ? 14 : 20);
        PreviewCover.Width = PreviewCover.Height = ActualWidth < 900 ? 116 : 192;
        if (ContentRoot.ActualWidth > 0) TrackGrid.Width = Math.Max(300, ContentRoot.ActualWidth - 48);
    }

    private void MinimizeClicked(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void MaximizeClicked(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void CloseClicked(object sender, RoutedEventArgs e) => Close();
    private void TitleBarMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2) MaximizeClicked(sender, e);
        else if (e.LeftButton == MouseButtonState.Pressed) DragMove();
    }

    protected override async void OnClosing(CancelEventArgs e)
    {
        if (!_shutdownReady && (_downloads.IsRunning || _analysisTask is { IsCompleted: false } ||
            _mainPreviewTask is { IsCompleted: false } || SetPanel.IsRunning))
        {
            e.Cancel = true;
            _analysisCancel?.Cancel();
            _imageCancel?.Cancel();
            StopMainPreview();
            SetPanel.Cancel();
            await _downloads.StopAsync();
            await SetPanel.StopAsync();
            if (_analysisTask is { } task)
                try { await task; } catch (Exception) { }
            if (_mainPreviewTask is { } preview)
                try { await preview; } catch (Exception) { }
            _shutdownReady = true;
            Close();
            return;
        }
        _debounce?.Stop();
        _toastTimer?.Stop();
        _toastVersion++;
        _imageCancel?.Cancel();
        _imageCancel?.Dispose();
        StopMainPreview();
        CleanMainPreviewWorkdir();
        _downloads.Dispose();
        _thumbnails.Dispose();
        SetPanel.Shutdown();
        SaveSettings();
        base.OnClosing(e);
    }
}
