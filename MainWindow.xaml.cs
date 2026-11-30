using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace MonoDrop;

public partial class MainWindow : Window
{
    private readonly AppSettings _settings;
    private readonly ObservableCollection<DownloadItem> _queue = [];
    private readonly ObservableCollection<HistoryEntry> _history = [];
    private CancellationTokenSource? _cancel;
    private DownloadItem? _activeItem;
    private bool _audioOnly;
    private string _mode = "single";
    private string? _analyzedUrl;
    private string? _analyzedTitle;
    private static readonly Regex PercentPattern = new(@"\[download\]\s+([0-9]+(?:[.,][0-9]+)?)%", RegexOptions.Compiled);

    public MainWindow()
    {
        InitializeComponent();
        _settings = AppSettings.Load();
        HomeQueueList.ItemsSource = _queue;
        QueueList.ItemsSource = _queue;
        HistoryList.ItemsSource = _history;
        _queue.CollectionChanged += (_, _) => UpdateQueueSummary();
        _history.CollectionChanged += (_, _) => EmptyHistoryText.Visibility = _history.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        OutputBox.Text = _settings.OutputDirectory;
        NameBox.ItemsSource = DownloadOptions.NameStyles;
        NameBox.SelectedItem = DownloadOptions.NameStyles.Contains(_settings.NameStyle) ? _settings.NameStyle : "Título";
        CoverBox.IsChecked = _settings.CoverArt;
        _audioOnly = _settings.AudioOnly;
        UpdateKind();
        SetMode(_settings.Playlist ? "playlist" : "single");
        Navigate("home");
        UpdateQueueSummary();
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
            button.Background = new SolidColorBrush(selected ? Color.FromRgb(42, 42, 42) : Colors.Transparent);
            button.BorderBrush = new SolidColorBrush(selected ? Color.FromRgb(102, 102, 102) : Colors.Transparent);
        }
    }

    private void ModeClicked(object sender, RoutedEventArgs e) => SetMode((string)((Button)sender).Tag);
    private void SwitchModeClicked(object sender, RoutedEventArgs e) => SetMode(_mode == "single" ? "playlist" : _mode == "playlist" ? "batch" : "single");

    private void SetMode(string mode)
    {
        _mode = mode;
        UrlsBox.Height = mode == "batch" ? 88 : 30;
        UrlsBox.AcceptsReturn = mode == "batch";
        UrlPlaceholder.Text = mode == "batch" ? "Cole vários links, um por linha..." : mode == "playlist" ? "Cole o link de uma playlist ou set..." : "Cole um link aqui...";
        ModeHelpTitle.Text = mode == "single" ? "Playlist / Lote" : mode == "playlist" ? "Playlist inteira" : "Links em massa";
        ModeHelpText.Text = mode == "single" ? "Mude para Playlist / Lote quando quiser baixar todos os itens de uma lista." : mode == "playlist" ? "O yt-dlp baixa os itens da playlist em sequência dentro de um único trabalho." : "Cole vários links, um por linha. Cada link aparece separadamente na fila.";
        foreach (var button in new[] { SingleModeButton, PlaylistModeButton, BatchModeButton })
        {
            var selected = (string)button.Tag == mode;
            button.Style = (Style)FindResource(selected ? "LightButton" : "OutlineButton");
            button.Background = new SolidColorBrush(selected ? Colors.White : Color.FromRgb(27, 27, 27));
            button.Foreground = new SolidColorBrush(selected ? Colors.Black : Colors.White);
            button.BorderBrush = new SolidColorBrush(selected ? Colors.White : Colors.Transparent);
        }
    }

    private void KindClicked(object sender, RoutedEventArgs e)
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
        _audioOnly = (string)((Button)sender).Tag == "audio";
        UpdateKind();
    }

    private void UpdateKind()
    {
        PageTitle.Text = _audioOnly ? "Baixar música" : "Baixar vídeo";
        DownloadButton.Content = _audioOnly ? "↓   Baixar música" : "↓   Baixar vídeo";
        FormatBox.ItemsSource = _audioOnly ? DownloadOptions.AudioFormats : DownloadOptions.VideoFormats;
        QualityBox.ItemsSource = _audioOnly ? DownloadOptions.AudioQualities : DownloadOptions.VideoQualities;
        var format = _audioOnly ? _settings.AudioFormat : _settings.VideoFormat;
        var quality = _audioOnly ? _settings.AudioQuality : _settings.VideoQuality;
        FormatBox.SelectedItem = FormatBox.Items.Contains(format) ? format : FormatBox.Items[0];
        QualityBox.SelectedItem = QualityBox.Items.Contains(quality) ? quality : QualityBox.Items[0];
        CoverBox.Visibility = _audioOnly ? Visibility.Visible : Visibility.Collapsed;
        AudioKindButton.Style = (Style)FindResource(_audioOnly ? "LightButton" : "OutlineButton");
        VideoKindButton.Style = (Style)FindResource(_audioOnly ? "OutlineButton" : "LightButton");
        AudioKindButton.Background = new SolidColorBrush(_audioOnly ? Colors.White : Color.FromRgb(22, 22, 22));
        AudioKindButton.Foreground = new SolidColorBrush(_audioOnly ? Colors.Black : Colors.White);
        VideoKindButton.Background = new SolidColorBrush(_audioOnly ? Color.FromRgb(22, 22, 22) : Colors.White);
        VideoKindButton.Foreground = new SolidColorBrush(_audioOnly ? Colors.White : Colors.Black);
    }

    private void UrlsChanged(object sender, TextChangedEventArgs e)
    {
        if (UrlPlaceholder is not null) UrlPlaceholder.Visibility = string.IsNullOrWhiteSpace(UrlsBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        if (_analyzedUrl != UrlsBox?.Text.Trim())
        {
            _analyzedUrl = null;
            _analyzedTitle = null;
        }
    }

    private void ClearUrlsClicked(object sender, RoutedEventArgs e) => UrlsBox.Clear();

    private DownloadOptions ReadOptions()
    {
        var urls = UrlsBox.Text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (_mode != "batch" && urls.Length > 1) throw new ArgumentException("Use Links em massa para colar vários links.");
        var options = new DownloadOptions(urls, _audioOnly,
            FormatBox.SelectedItem?.ToString() ?? "", QualityBox.SelectedItem?.ToString() ?? "",
            OutputBox.Text.Trim(), NameBox.SelectedItem?.ToString() ?? "", _mode == "playlist",
            _audioOnly && CoverBox.IsChecked == true);
        options.Validate();
        return options;
    }

    private async void AnalyzeClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            var options = ReadOptions();
            var executable = ToolLocator.Find("yt-dlp.exe") ?? throw new InvalidOperationException("yt-dlp.exe não encontrado.");
            AnalyzeButton.IsEnabled = false;
            PreviewBadge.Text = "Analisando link...";
            PreviewTitle.Text = "Buscando informações";
            PreviewSubtitle.Text = "Aguarde um momento";
            using var process = new Process();
            process.StartInfo = new ProcessStartInfo
            {
                FileName = executable, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8,
                StandardErrorEncoding = System.Text.Encoding.UTF8
            };
            foreach (var arg in new[] { "--ignore-config", "--skip-download", "--dump-single-json", _mode == "playlist" ? "--flat-playlist" : "--no-playlist", options.Urls[0] })
                process.StartInfo.ArgumentList.Add(arg);
            process.Start();
            var stdoutTask = process.StandardOutput.ReadToEndAsync();
            var stderrTask = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            var output = await stdoutTask;
            var error = await stderrTask;
            if (process.ExitCode != 0) throw new InvalidOperationException(error.Trim().Split('\n').LastOrDefault()?.Trim() ?? "Falha ao analisar o link.");
            using var doc = JsonDocument.Parse(output);
            var root = doc.RootElement;
            var title = ReadJsonString(root, "title") ?? "Mídia identificada";
            var uploader = ReadJsonString(root, "uploader") ?? ReadJsonString(root, "channel") ?? "Origem não informada";
            var source = ReadJsonString(root, "extractor_key") ?? "yt-dlp";
            var duration = root.TryGetProperty("duration", out var durationProperty) && durationProperty.ValueKind == JsonValueKind.Number
                ? TimeSpan.FromSeconds(durationProperty.GetDouble()).ToString(@"m\:ss") : "Duração variável";
            PreviewBadge.Text = "✓  Mídia identificada";
            PreviewTitle.Text = title;
            PreviewSubtitle.Text = uploader;
            PreviewMeta.Text = $"{source}  •  {duration}";
            _analyzedUrl = options.Urls[0];
            _analyzedTitle = title;
            var thumbnail = ReadJsonString(root, "thumbnail");
            if (Uri.TryCreate(thumbnail, UriKind.Absolute, out var imageUri))
            {
                try { PreviewImage.Source = new BitmapImage(imageUri); PreviewImage.Visibility = Visibility.Visible; }
                catch (Exception) { PreviewImage.Visibility = Visibility.Collapsed; }
            }
            else PreviewImage.Visibility = Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            PreviewBadge.Text = "Não foi possível analisar";
            PreviewTitle.Text = "Link sem prévia";
            PreviewSubtitle.Text = ex.Message;
            PreviewMeta.Text = "Confira o link e tente novamente";
            PreviewImage.Visibility = Visibility.Collapsed;
        }
        finally { AnalyzeButton.IsEnabled = true; }
    }

    private static string? ReadJsonString(JsonElement root, string name) => root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private async void DownloadClicked(object sender, RoutedEventArgs e)
    {
        DownloadOptions options;
        string executable;
        try
        {
            options = ReadOptions();
            executable = ToolLocator.Find("yt-dlp.exe") ?? throw new InvalidOperationException("yt-dlp.exe não encontrado. Coloque-o ao lado do app ou no PATH.");
            if (ToolLocator.Find("ffmpeg.exe") is null || ToolLocator.Find("ffprobe.exe") is null)
                throw new InvalidOperationException("FFmpeg e ffprobe não encontrados. Instale-os no PATH ou coloque os executáveis ao lado do app.");
            Directory.CreateDirectory(Path.GetFullPath(options.OutputDirectory));
            SaveSettings(options);
        }
        catch (Exception ex) { ShowError(ex.Message); return; }

        _cancel = new CancellationTokenSource();
        SetRunning(true);
        LogBox.Clear();
        var items = options.Urls.Select(url => new DownloadItem
        {
            Url = url,
            Title = url == _analyzedUrl && _analyzedTitle is not null ? _analyzedTitle : ShortUrl(url),
            Detail = $"{options.Format}  •  {options.Quality}",
            State = "Na fila"
        }).ToArray();
        foreach (var item in items) _queue.Add(item);
        try
        {
            foreach (var item in items)
            {
                _cancel.Token.ThrowIfCancellationRequested();
                _activeItem = item;
                item.State = "Baixando";
                StatusText.Text = $"Baixando {Array.IndexOf(items, item) + 1} de {items.Length}";
                AppendLog($"→ {item.Url}");
                var exit = await RunDownloadAsync(executable, options.BuildArguments(item.Url), _cancel.Token);
                item.State = exit == 0 ? "✓ Concluído" : "Falhou";
                item.Progress = exit == 0 ? 100 : item.Progress;
                _history.Insert(0, new HistoryEntry(item.Title, item.Url, exit == 0 ? "Concluído" : "Falhou"));
                if (exit != 0) AppendLog($"Falha neste link (código {exit}).");
            }
            StatusText.Text = items.All(x => x.State == "✓ Concluído") ? "Todos os downloads concluídos" : "Alguns downloads falharam";
        }
        catch (OperationCanceledException)
        {
            if (_activeItem is not null) _activeItem.State = "Cancelado";
            foreach (var pending in items.Where(x => x.State == "Na fila")) pending.State = "Cancelado";
            StatusText.Text = "Download cancelado";
            AppendLog("Download cancelado.");
        }
        catch (Exception ex)
        {
            if (_activeItem is not null) _activeItem.State = "Falhou";
            StatusText.Text = "Erro no download";
            AppendLog($"Erro: {ex.Message}");
        }
        finally
        {
            _activeItem = null;
            _cancel.Dispose();
            _cancel = null;
            SetRunning(false);
        }
    }

    private static string ShortUrl(string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return uri.Host.Replace("www.", "") + uri.AbsolutePath.TrimEnd('/');
        return url;
    }

    private async Task<int> RunDownloadAsync(string executable, IReadOnlyList<string> args, CancellationToken token)
    {
        using var process = new Process();
        process.StartInfo = new ProcessStartInfo
        {
            FileName = executable, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            StandardErrorEncoding = System.Text.Encoding.UTF8
        };
        foreach (var arg in args) process.StartInfo.ArgumentList.Add(arg);
        process.Start();
        using var registration = token.Register(() =>
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
        });
        await Task.WhenAll(ReadLinesAsync(process.StandardOutput), ReadLinesAsync(process.StandardError), process.WaitForExitAsync());
        token.ThrowIfCancellationRequested();
        return process.ExitCode;
    }

    private async Task ReadLinesAsync(StreamReader reader)
    {
        while (await reader.ReadLineAsync() is { } line)
        {
            await Dispatcher.InvokeAsync(() =>
            {
                var match = PercentPattern.Match(line);
                if (match.Success && double.TryParse(match.Groups[1].Value.Replace(',', '.'),
                    System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var percent) && _activeItem is not null)
                    _activeItem.Progress = Math.Clamp(percent, 0, 100);
                AppendLog(line);
            });
        }
    }

    private void AppendLog(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return;
        if (LogBox.Text.Length > 30_000) LogBox.Text = LogBox.Text[^20_000..];
        LogBox.AppendText(line + Environment.NewLine);
        LogBox.ScrollToEnd();
    }

    private void UpdateQueueSummary()
    {
        QueueHeading.Text = $"↓  Downloads ({_queue.Count})";
        EmptyQueueText.Visibility = _queue.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ClearCompletedClicked(object sender, RoutedEventArgs e)
    {
        foreach (var item in _queue.Where(x => x.State == "✓ Concluído").ToArray()) _queue.Remove(item);
    }

    private void CancelClicked(object sender, RoutedEventArgs e) => _cancel?.Cancel();

    private void SetRunning(bool running)
    {
        DownloadButton.IsEnabled = !running;
        AnalyzeButton.IsEnabled = !running;
        CancelButton.IsEnabled = running;
        UrlsBox.IsEnabled = !running;
        OutputBox.IsEnabled = !running;
        BrowseButton.IsEnabled = !running;
        FormatBox.IsEnabled = !running;
        QualityBox.IsEnabled = !running;
        NameBox.IsEnabled = !running;
        CoverBox.IsEnabled = !running;
        AudioKindButton.IsEnabled = !running;
        VideoKindButton.IsEnabled = !running;
        SingleModeButton.IsEnabled = !running;
        PlaylistModeButton.IsEnabled = !running;
        BatchModeButton.IsEnabled = !running;
    }

    private void BrowseClicked(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Escolha a pasta de saída" };
        if (Directory.Exists(OutputBox.Text)) dialog.InitialDirectory = OutputBox.Text;
        if (dialog.ShowDialog(this) == true) OutputBox.Text = dialog.FolderName;
    }

    private void OpenFolderClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            var folder = Path.GetFullPath(OutputBox.Text.Trim());
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo { FileName = folder, UseShellExecute = true });
        }
        catch (Exception ex) { ShowError($"Não foi possível abrir a pasta: {ex.Message}"); }
    }

    private void SaveSettings(DownloadOptions options)
    {
        _settings.OutputDirectory = options.OutputDirectory;
        _settings.AudioOnly = options.AudioOnly;
        if (options.AudioOnly) { _settings.AudioFormat = options.Format; _settings.AudioQuality = options.Quality; }
        else { _settings.VideoFormat = options.Format; _settings.VideoQuality = options.Quality; }
        _settings.NameStyle = options.NameStyle;
        _settings.Playlist = options.Playlist;
        _settings.CoverArt = options.CoverArt;
        _settings.Save();
    }

    private void ShowError(string message) => MessageBox.Show(this, message, "MonoDrop", MessageBoxButton.OK, MessageBoxImage.Warning);
    private void MinimizeClicked(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void MaximizeClicked(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void CloseClicked(object sender, RoutedEventArgs e) => Close();
    private void TitleBarMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2) MaximizeClicked(sender, e);
        else if (e.LeftButton == MouseButtonState.Pressed) DragMove();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        _cancel?.Cancel();
        _settings.OutputDirectory = OutputBox.Text.Trim();
        _settings.NameStyle = NameBox.SelectedItem?.ToString() ?? "Título";
        _settings.AudioOnly = _audioOnly;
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
        _settings.CoverArt = CoverBox.IsChecked == true;
        _settings.Playlist = _mode == "playlist";
        _settings.Save();
        base.OnClosing(e);
    }
}

public sealed class DownloadItem : INotifyPropertyChanged
{
    public required string Url { get; init; }
    public required string Title { get; init; }
    public required string Detail { get; init; }
    private string _state = "Na fila";
    private double _progress;
    public string State { get => _state; set { _state = value; Changed(); } }
    public double Progress { get => _progress; set { _progress = value; Changed(); } }
    public event PropertyChangedEventHandler? PropertyChanged;
    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed record HistoryEntry(string Title, string Url, string Result);
