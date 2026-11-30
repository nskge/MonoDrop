using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace MonoDrop;

public partial class MainWindow : Window
{
    private CancellationTokenSource? _cancel;
    private readonly AppSettings _settings;
    private bool _initializing = true;
    private static readonly Regex PercentPattern = new(@"\[download\]\s+([0-9]+(?:[.,][0-9]+)?)%", RegexOptions.Compiled);

    public MainWindow()
    {
        InitializeComponent();
        _settings = AppSettings.Load();
        OutputBox.Text = _settings.OutputDirectory;
        NameBox.ItemsSource = DownloadOptions.NameStyles;
        NameBox.SelectedItem = DownloadOptions.NameStyles.Contains(_settings.NameStyle) ? _settings.NameStyle : "Título";
        PlaylistBox.IsChecked = _settings.Playlist;
        AudioRadio.IsChecked = _settings.AudioOnly;
        VideoRadio.IsChecked = !_settings.AudioOnly;
        _initializing = false;
        UpdateMode();
    }

    private void ModeChanged(object sender, RoutedEventArgs e)
    {
        if (!_initializing && FormatBox is not null && QualityBox is not null)
        {
            if (ReferenceEquals(FormatBox.ItemsSource, DownloadOptions.AudioFormats))
            {
                _settings.AudioFormat = FormatBox.SelectedItem?.ToString() ?? _settings.AudioFormat;
                _settings.AudioQuality = QualityBox.SelectedItem?.ToString() ?? _settings.AudioQuality;
            }
            else if (ReferenceEquals(FormatBox.ItemsSource, DownloadOptions.VideoFormats))
            {
                _settings.VideoFormat = FormatBox.SelectedItem?.ToString() ?? _settings.VideoFormat;
                _settings.VideoQuality = QualityBox.SelectedItem?.ToString() ?? _settings.VideoQuality;
            }
            UpdateMode();
        }
    }

    private void UpdateMode()
    {
        var audio = AudioRadio.IsChecked == true;
        FormatLabel.Text = audio ? "FORMATO DE ÁUDIO" : "CONTÊINER";
        QualityLabel.Text = audio ? "QUALIDADE DO ÁUDIO" : "RESOLUÇÃO MÁXIMA";
        FormatBox.ItemsSource = audio ? DownloadOptions.AudioFormats : DownloadOptions.VideoFormats;
        QualityBox.ItemsSource = audio ? DownloadOptions.AudioQualities : DownloadOptions.VideoQualities;
        var format = audio ? _settings.AudioFormat : _settings.VideoFormat;
        var quality = audio ? _settings.AudioQuality : _settings.VideoQuality;
        FormatBox.SelectedItem = FormatBox.Items.Contains(format) ? format : FormatBox.Items[0];
        QualityBox.SelectedItem = QualityBox.Items.Contains(quality) ? quality : QualityBox.Items[0];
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

    private DownloadOptions ReadOptions()
    {
        var urls = UrlsBox.Text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var options = new DownloadOptions(
            urls, AudioRadio.IsChecked == true,
            FormatBox.SelectedItem?.ToString() ?? "",
            QualityBox.SelectedItem?.ToString() ?? "",
            OutputBox.Text.Trim(),
            NameBox.SelectedItem?.ToString() ?? "",
            PlaylistBox.IsChecked == true);
        options.Validate();
        return options;
    }

    private async void DownloadClicked(object sender, RoutedEventArgs e)
    {
        DownloadOptions options;
        string ytDlp;
        try
        {
            options = ReadOptions();
            ytDlp = ToolLocator.Find("yt-dlp.exe") ?? throw new InvalidOperationException("yt-dlp.exe não encontrado. Coloque-o ao lado do app ou no PATH.");
            if (ToolLocator.Find("ffmpeg.exe") is null || ToolLocator.Find("ffprobe.exe") is null)
                throw new InvalidOperationException("FFmpeg e ffprobe não encontrados. Instale-os no PATH ou coloque os executáveis ao lado do app.");
            Directory.CreateDirectory(Path.GetFullPath(options.OutputDirectory));
            SaveSettings(options);
        }
        catch (Exception ex) { ShowError(ex.Message); return; }

        _cancel = new CancellationTokenSource();
        SetRunning(true);
        Progress.Value = 0;
        LogBox.Clear();
        var completed = 0;
        try
        {
            foreach (var url in options.Urls)
            {
                _cancel.Token.ThrowIfCancellationRequested();
                StatusText.Text = $"Baixando {completed + 1} de {options.Urls.Count}";
                AppendLog($"→ {url}");
                var exitCode = await RunDownloadAsync(ytDlp, options.BuildArguments(url), _cancel.Token);
                if (exitCode == 0) completed++;
                else AppendLog($"Falha neste link (código {exitCode}).");
                Progress.Value = 0;
            }
            StatusText.Text = completed == options.Urls.Count ? "Concluído" : $"{completed}/{options.Urls.Count} concluídos";
            AppendLog($"Finalizado: {completed} de {options.Urls.Count} link(s).");
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "Cancelado";
            AppendLog("Download cancelado.");
        }
        catch (Exception ex)
        {
            StatusText.Text = "Erro";
            AppendLog($"Erro: {ex.Message}");
        }
        finally
        {
            _cancel.Dispose();
            _cancel = null;
            SetRunning(false);
        }
    }

    private async Task<int> RunDownloadAsync(string executable, IReadOnlyList<string> args, CancellationToken token)
    {
        using var process = new Process();
        process.StartInfo = new ProcessStartInfo
        {
            FileName = executable,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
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
        var stdout = ReadLinesAsync(process.StandardOutput);
        var stderr = ReadLinesAsync(process.StandardError);
        await Task.WhenAll(stdout, stderr, process.WaitForExitAsync());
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
                    System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var percent))
                    Progress.Value = Math.Clamp(percent, 0, 100);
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

    private void CancelClicked(object sender, RoutedEventArgs e) => _cancel?.Cancel();

    private void SetRunning(bool running)
    {
        DownloadButton.IsEnabled = !running;
        CancelButton.IsEnabled = running;
        UrlsBox.IsEnabled = !running;
        OutputBox.IsEnabled = !running;
        BrowseButton.IsEnabled = !running;
        FormatBox.IsEnabled = !running;
        QualityBox.IsEnabled = !running;
        NameBox.IsEnabled = !running;
        AudioRadio.IsEnabled = !running;
        VideoRadio.IsEnabled = !running;
        PlaylistBox.IsEnabled = !running;
    }

    private void SaveSettings(DownloadOptions options)
    {
        _settings.OutputDirectory = options.OutputDirectory;
        _settings.AudioOnly = options.AudioOnly;
        if (options.AudioOnly)
        {
            _settings.AudioFormat = options.Format;
            _settings.AudioQuality = options.Quality;
        }
        else
        {
            _settings.VideoFormat = options.Format;
            _settings.VideoQuality = options.Quality;
        }
        _settings.NameStyle = options.NameStyle;
        _settings.Playlist = options.Playlist;
        _settings.Save();
    }

    private void ShowError(string message) => MessageBox.Show(this, message, "MonoDrop", MessageBoxButton.OK, MessageBoxImage.Warning);

    protected override void OnClosing(CancelEventArgs e)
    {
        _cancel?.Cancel();
        base.OnClosing(e);
    }
}
