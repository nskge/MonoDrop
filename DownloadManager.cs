using System.Collections.ObjectModel;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Windows.Threading;

namespace MonoDrop;

public enum DownloadState { Waiting, Downloading, Converting, Finalizing, Completed, Cancelled, Failed, Deleted }

public sealed class DownloadJob : INotifyPropertyChanged
{
    public required string Url { get; init; }
    public required string Title { get; init; }
    public string Artist { get; init; } = "";
    public required DownloadOptions Options { get; init; }
    public bool SingleItem { get; init; }
    public string? ThumbnailUrl { get; init; }
    public System.Windows.Media.Imaging.BitmapSource? Thumbnail { get; set; }
    private string? _outputPath;
    public string? OutputPath { get => _outputPath; set { _outputPath = value; Changed(); Changed(nameof(CanOpen)); Changed(nameof(CanDelete)); } }
    private string? _error;
    public string? Error { get => _error; set { _error = value; Changed(); } }
    private DownloadState _state = DownloadState.Waiting;
    private double? _progress;
    private string _speed = "";
    private string _eta = "";
    private string _size = "";
    public DownloadState State { get => _state; set { _state = value; Changed(); Changed(nameof(StateText)); Changed(nameof(IsFinished)); Changed(nameof(CanRetry)); Changed(nameof(CanCancel)); Changed(nameof(CanOpen)); Changed(nameof(CanOpenFolder)); Changed(nameof(CanDelete)); Changed(nameof(IsIndeterminate)); } }
    public double? Progress { get => _progress; set { _progress = value; Changed(); Changed(nameof(IsIndeterminate)); Changed(nameof(ProgressText)); } }
    public string Speed { get => _speed; set { _speed = value; Changed(); } }
    public string Eta { get => _eta; set { _eta = value; Changed(); } }
    public string Size { get => _size; set { _size = value; Changed(); } }
    public string FormatText => Localization.Translate(Options.Format) + " · " + Localization.Translate(Options.Quality);
    public string StateText => State switch
    {
        DownloadState.Waiting => "Aguardando",
        DownloadState.Downloading => "Baixando",
        DownloadState.Converting => "Convertendo",
        DownloadState.Finalizing => "Finalizando",
        DownloadState.Completed => "Concluído",
        DownloadState.Deleted => "Arquivo excluído",
        DownloadState.Cancelled => "Cancelado",
        _ => "Falhou"
    };
    public bool IsFinished => State is DownloadState.Completed or DownloadState.Cancelled or DownloadState.Failed or DownloadState.Deleted;
    public bool CanRetry => State is DownloadState.Cancelled or DownloadState.Failed or DownloadState.Deleted;
    public bool CanCancel => State is DownloadState.Waiting or DownloadState.Downloading or DownloadState.Converting or DownloadState.Finalizing;
    public bool CanOpen => State == DownloadState.Completed && OutputPath is not null;
    public bool CanOpenFolder => State == DownloadState.Completed && Directory.Exists(Options.OutputDirectory);
    public bool CanDelete => State == DownloadState.Completed;
    public bool IsIndeterminate => Progress is null && State is (DownloadState.Downloading or DownloadState.Converting or DownloadState.Finalizing);
    public string ProgressText => Progress is { } value ? value.ToString("0.#", Localization.CurrentCulture) + "%" : "—";
    public event PropertyChangedEventHandler? PropertyChanged;
    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class DownloadManager : IDisposable
{
    private static readonly Regex Percent = new(@"\[download\]\s+([0-9]+(?:[.,][0-9]+)?)%", RegexOptions.Compiled);
    private static readonly Regex Speed = new(@"\bat\s+([^\s]+/s)", RegexOptions.Compiled);
    private static readonly Regex Eta = new(@"\bETA\s+([^\s]+)", RegexOptions.Compiled);
    private static readonly Regex Size = new(@"\bof\s+([^\s]+)", RegexOptions.Compiled);
    private readonly ProcessRunner _runner;
    private readonly Dispatcher _dispatcher;
    private CancellationTokenSource? _activeCancel;
    private DownloadJob? _active;
    private Task? _pump;
    private bool _disposed;
    private long _lastUiProgress;
    public ObservableCollection<DownloadJob> Jobs { get; } = [];
    public bool IsRunning => _pump is { IsCompleted: false };
    public event Action<string>? Log;
    public event Action<DownloadJob>? Finished;

    public DownloadManager(ProcessRunner runner, Dispatcher dispatcher)
    {
        _runner = runner;
        _dispatcher = dispatcher;
    }

    public void Enqueue(IEnumerable<DownloadJob> jobs)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(DownloadManager));
        var pending = jobs.ToArray();
        foreach (var job in pending)
        {
            job.Options.Validate();
            SafeUrl.Parse(job.Url);
        }
        foreach (var job in pending) Jobs.Add(job);
        if (_pump is null || _pump.IsCompleted) _pump = PumpAsync();
    }

    public void Cancel(DownloadJob job)
    {
        if (job == _active) _activeCancel?.Cancel();
        else if (job.State == DownloadState.Waiting) job.State = DownloadState.Cancelled;
    }

    public void CancelCurrent() => _activeCancel?.Cancel();

    public void CancelAll()
    {
        _activeCancel?.Cancel();
        foreach (var job in Jobs.Where(x => x.State == DownloadState.Waiting)) job.State = DownloadState.Cancelled;
    }

    public async Task StopAsync()
    {
        CancelAll();
        if (_pump is { } pump)
            await Task.WhenAny(pump, Task.Delay(TimeSpan.FromSeconds(8)));
    }

    public void ClearFinished()
    {
        foreach (var job in Jobs.Where(x => x.IsFinished).ToArray()) Jobs.Remove(job);
    }

    private async Task PumpAsync()
    {
        while (!_disposed && Jobs.FirstOrDefault(x => x.State == DownloadState.Waiting) is { } job)
        {
            _active = job;
            using var cancel = new CancellationTokenSource();
            _activeCancel = cancel;
            job.State = DownloadState.Downloading;
            _lastUiProgress = 0;
            try
            {
                await SafeUrl.EnsurePublicHostAsync(SafeUrl.Parse(job.Url), cancel.Token);
                var spotify = SafeUrl.IsSpotifyMusic(SafeUrl.Parse(job.Url));
                var search = spotify ? $"{job.Artist} {job.Title} official audio" : null;
                var existingFiles = DownloadOutputResolver.Snapshot(job.Options.OutputDirectory);
                var reportedPaths = new ConcurrentQueue<string>();
                var failureLines = new ConcurrentQueue<string>();
                var ffmpegPath = ToolLocator.Find("ffmpeg.exe");
                var ffmpegDirectory = ffmpegPath is null ? null : Path.GetDirectoryName(ffmpegPath);
                var exit = await _runner.RunLinesAsync(job.Options.BuildArguments(job.Url, job.SingleItem, search, ffmpegDirectory),
                    line => { ProcessLine(job, line, reportedPaths); if (line.StartsWith("ERROR:", StringComparison.OrdinalIgnoreCase)) failureLines.Enqueue(SafeUrl.RedactInline(line)); }, cancel.Token);
                if (exit == 0)
                    job.OutputPath = DownloadOutputResolver.Resolve(job.Options.OutputDirectory, reportedPaths, existingFiles);
                if (spotify && job.OutputPath is null)
                {
                    Log?.Invoke("Tentando outra busca pública para a faixa do Spotify.");
                    var firstArtist = job.Artist.Split(',', StringSplitOptions.TrimEntries)[0];
                    exit = await _runner.RunLinesAsync(
                        job.Options.BuildArguments(job.Url, job.SingleItem, $"{job.Title} {firstArtist}", ffmpegDirectory),
                        line => { ProcessLine(job, line, reportedPaths); if (line.StartsWith("ERROR:", StringComparison.OrdinalIgnoreCase)) failureLines.Enqueue(SafeUrl.RedactInline(line)); }, cancel.Token);
                    if (exit == 0)
                        job.OutputPath = DownloadOutputResolver.Resolve(job.Options.OutputDirectory, reportedPaths, existingFiles);
                }
                if (exit == 0 && job.OutputPath is { } wavPath && job.Options.Format == "AIFF")
                    job.OutputPath = await ConvertAiffAsync(job, wavPath, ffmpegPath ?? throw new FileNotFoundException("FFmpeg não encontrado."),
                        existingFiles ?? throw new IOException("Não foi possível conferir os arquivos existentes na pasta."), cancel.Token);
                if (exit == 0 && job.OutputPath is not null)
                {
                    job.State = DownloadState.Completed;
                    job.Progress = 100;
                }
                else
                {
                    job.State = DownloadState.Failed;
                    job.Error = exit == 0
                        ? "O download terminou sem criar um arquivo de mídia. Verifique a pasta de destino e tente novamente."
                        : failureLines.LastOrDefault() ?? $"O yt-dlp terminou com código {exit}.";
                }
            }
            catch (OperationCanceledException)
            {
                job.State = DownloadState.Cancelled;
            }
            catch (Exception ex)
            {
                job.State = DownloadState.Failed;
                job.Error = SafeUrl.RedactInline(ex.Message);
                Log?.Invoke(job.Error);
            }
            finally
            {
                Finished?.Invoke(job);
                _active = null;
                _activeCancel = null;
            }
        }
    }

    private async Task<string> ConvertAiffAsync(DownloadJob job, string wavPath, string ffmpegPath,
        IReadOnlySet<string> existingFiles, CancellationToken token)
    {
        if (!Path.GetExtension(wavPath).Equals(".wav", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("A conversão para AIFF não recebeu um arquivo WAV.");
        if (existingFiles.Contains(wavPath))
            throw new IOException("Já existia um WAV com esse nome. O arquivo original foi preservado; escolha outro nome ou pasta.");
        var aiffPath = Path.ChangeExtension(wavPath, ".aiff");
        if (File.Exists(aiffPath)) throw new IOException("Já existe um arquivo AIFF com esse nome na pasta de destino.");
        var artworkPath = Path.ChangeExtension(wavPath, ".jpg");
        if (existingFiles.Contains(artworkPath))
            throw new IOException("Já existia uma capa JPG com esse nome. O arquivo foi preservado; escolha outro nome ou pasta.");
        var artwork = File.Exists(artworkPath);
        _ = _dispatcher.BeginInvoke(() => { if (!job.IsFinished) { job.State = DownloadState.Converting; job.Progress = null; } });
        var args = new List<string> { "-hide_banner", "-nostdin", "-n", "-i", wavPath };
        if (artwork) args.AddRange(["-i", artworkPath]);
        args.AddRange(["-map", "0:a:0"]);
        if (artwork) args.AddRange(["-map", "1:v:0"]);
        args.AddRange(["-map_metadata", "0", "-c:a", "pcm_s16be"]);
        if (artwork) args.AddRange(["-c:v", "mjpeg", "-disposition:v:0", "attached_pic"]);
        args.AddRange(["-metadata", "title=" + job.Title, "-metadata", "artist=" + job.Artist,
            "-write_id3v2", "1", aiffPath]);
        var code = await new ProcessRunner(ffmpegPath).RunLinesAsync(args,
            line => _dispatcher.BeginInvoke(() => Log?.Invoke(SafeUrl.RedactInline(line))), token);
        if (code != 0 || !File.Exists(aiffPath)) throw new InvalidOperationException("Falha ao converter para AIFF.");
        File.Delete(wavPath);
        if (artwork) File.Delete(artworkPath);
        return aiffPath;
    }

    private void ProcessLine(DownloadJob job, string line, ConcurrentQueue<string> reportedPaths)
    {
        if (line.StartsWith("MONODROP_FILE:", StringComparison.Ordinal))
        {
            reportedPaths.Enqueue(line["MONODROP_FILE:".Length..].Trim());
            return;
        }
        if (line.Contains("[ExtractAudio]", StringComparison.Ordinal) ||
            line.Contains("[VideoRemuxer]", StringComparison.Ordinal) ||
            line.Contains("[Merger]", StringComparison.Ordinal) ||
            line.Contains("[Metadata]", StringComparison.Ordinal) ||
            line.Contains("[EmbedThumbnail]", StringComparison.Ordinal) ||
            line.Contains("[ThumbnailsConvertor]", StringComparison.Ordinal) ||
            line.Contains("[VideoConvertor]", StringComparison.Ordinal))
            _dispatcher.BeginInvoke(() => { if (!job.IsFinished) { job.State = DownloadState.Converting; job.Progress = null; job.Speed = ""; job.Eta = ""; } });
        else if (line.Contains("[MoveFiles]", StringComparison.Ordinal))
            _dispatcher.BeginInvoke(() => { if (!job.IsFinished) job.State = DownloadState.Finalizing; });

        var percent = Percent.Match(line);
        if (percent.Success)
        {
            var now = Environment.TickCount64;
            if (now - Interlocked.Read(ref _lastUiProgress) >= 100 || line.Contains("100%", StringComparison.Ordinal))
            {
                Interlocked.Exchange(ref _lastUiProgress, now);
                if (double.TryParse(percent.Groups[1].Value.Replace(',', '.'),
                    System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var value))
                {
                    var speed = Speed.Match(line);
                    var eta = Eta.Match(line);
                    var size = Size.Match(line);
                    _dispatcher.BeginInvoke(() =>
                    {
                        if (job.IsFinished) return;
                        job.Progress = Math.Clamp(value, 0, 100);
                        if (speed.Success) job.Speed = speed.Groups[1].Value;
                        if (eta.Success) job.Eta = eta.Groups[1].Value;
                        if (size.Success) job.Size = size.Groups[1].Value;
                    });
                }
            }
        }
        // Keep technical logs bounded in the view and never expose query strings or tokens.
        if (!line.StartsWith("[download]", StringComparison.Ordinal) || line.Contains("100%", StringComparison.Ordinal))
            _dispatcher.BeginInvoke(() => Log?.Invoke(SafeUrl.RedactInline(line)));
    }

    public void Dispose()
    {
        _disposed = true;
        CancelAll();
    }
}
