using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace MonoDrop;

public sealed record SetDownloadSelection(SetTrack Track, SetRecordingCandidate? Recording, double? Start, double? End);

public partial class SetAnalysisPanel : UserControl
{
    private SetAnalyzer? _analyzer;
    private ProcessRunner? _runner;
    private readonly ThumbnailService _thumbnails = new();
    private CancellationTokenSource? _previewCancel;
    private CancellationTokenSource? _lookupCancel;
    private CancellationTokenSource? _autoLookupCancel;
    private Task? _previewTask;
    private Task? _lookupTask;
    private Task? _autoLookupTask;
    private Task? _transitionTask;
    private CancellationTokenSource? _transitionCancel;
    private List<SetTransition> _transitions = [];
    private SetRecordingCandidate? _recording;
    private double _previewAt;
    private bool _previewIsRecording;
    private readonly DispatcherTimer _playbackTimer = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private int _scanGeneration;
    private int _lookupGeneration;
    private bool _lookupReady;
    private SetTrack? _selectedTrack;
    private bool _restoringSelection;
    private double _selectedTime = -1;
    private static readonly Color[] TrackColors =
    [
        Color.FromRgb(37, 88, 125), Color.FromRgb(90, 61, 124), Color.FromRgb(43, 110, 87),
        Color.FromRgb(131, 75, 43), Color.FromRgb(123, 54, 89), Color.FromRgb(36, 103, 112)
    ];
    private string _url = "";
    private string _workdir = "";
    private SetSession _session = new();
    private SetSession? _initialMetadata;
    private CancellationTokenSource? _work;
    private Task? _runningTask;

    public bool IsRunning => _work is not null || _transitionTask is { IsCompleted: false } || _previewTask is { IsCompleted: false } ||
        _lookupTask is { IsCompleted: false } || _autoLookupTask is { IsCompleted: false };
    public event Action<string, string, double, double>? DownloadSegmentRequested;
    public event Action<SetRecordingCandidate>? DownloadRecordingRequested;
    public event Action<IReadOnlyList<SetDownloadSelection>>? DownloadAllRequested;
    public event Action? DownloadFullSetRequested;
    public event Action? BackRequested;

    public ImageSource? Artwork { get => SetArtwork.Source; set => SetArtwork.Source = value; }
    public void RefreshLanguage() { Refresh(); RenderTransitions(); }

    private void PanelSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (AnalysisGrid is null || AnalysisLeft is null || AnalysisRight is null) return;
        var narrow = e.NewSize.Width < 950;
        AnalysisGrid.ColumnDefinitions[0].Width = narrow ? new GridLength(1, GridUnitType.Star) : new GridLength(3, GridUnitType.Star);
        AnalysisGrid.ColumnDefinitions[1].Width = narrow ? new GridLength(0) : new GridLength(2, GridUnitType.Star);
        Grid.SetRow(AnalysisRight, narrow ? 1 : 0);
        Grid.SetColumn(AnalysisRight, narrow ? 0 : 1);
        Grid.SetColumnSpan(AnalysisRight, narrow ? 2 : 1);
        AnalysisLeft.Margin = narrow ? new Thickness(0, 0, 0, 11) : new Thickness(0, 0, 10, 0);
    }

    private void TrackSearchChanged(object sender, TextChangedEventArgs e)
    {
        if (TracksList is not null) Refresh();
    }

    private void BackToMediaClicked(object sender, RoutedEventArgs e) => BackRequested?.Invoke();

    private void OpenMixesDbSearchClicked(object sender, RoutedEventArgs e)
    {
        if (_url.Length == 0 || MixesDbLookup.SearchPageUrl(_url) is not { } url) return;
        try { Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true }); }
        catch (Exception ex) { StatusText.Text = SafeUrl.RedactInline(ex.Message); }
    }

    public SetAnalysisPanel()
    {
        InitializeComponent();
        _playbackTimer.Tick += (_, _) => PlaybackProgress.Value = Math.Clamp(PreviewPlayer.Position.TotalSeconds, 0, 15);
    }

    public async Task ConfigureAsync(string url, string title, ProcessRunner runner, double? duration = null, SetSession? initialMetadata = null)
    {
        var canonical = SafeUrl.Parse(url).AbsoluteUri;
        if (_url == canonical && _analyzer is not null) return;
        await StopAsync();
        StopPreview();
        _lookupCancel?.Cancel();
        CleanWorkdir();
        _url = canonical;
        _analyzer = new SetAnalyzer(runner);
        _runner = runner;
        _session = new SetSession { Url = _url, Title = title, Duration = duration is > 0 and <= 14400 ? duration.Value : 0 };
        _transitions.Clear(); RenderTransitions();
        MixesDbSearchButton.Visibility = MixesDbLookup.SearchPageUrl(_url) is null ? Visibility.Collapsed : Visibility.Visible;
        _initialMetadata = initialMetadata;
        TrackSearchBox.Text = "";
        AnalysisBadge.Text = Localization.Translate("Ready");
        _lookupReady = false;
        _selectedTrack = null; _selectedTime = -1;
        PlayRecordingPreviewButton.IsEnabled = false;
        _workdir = Path.Combine(Path.GetTempPath(), "MonoDrop-set-" + Guid.NewGuid().ToString("N"));
        Refresh();
    }

    public Task StartAsync(bool force = false)
    {
        if (_analyzer is null || _work is not null || _transitionTask is { IsCompleted: false } ||
            _previewTask is { IsCompleted: false } || _lookupTask is { IsCompleted: false }) return Task.CompletedTask;
        if (!force && _session.Tracks.Count > 0 && _session.AudioAnalyzed)
        {
            StatusText.Text = Localization.Translate("Tracklist already analyzed in this session. Use Analyze tracks again to refresh.");
            Refresh();
            return Task.CompletedTask;
        }
        _runningTask = RunAsync(async token =>
        {
            var warnings = new List<string>();
            var mixesUnavailable = false;
            StatusText.Text = Localization.Translate("Reading video chapters and description...");
            var metadataTask = !force && _initialMetadata is { } cachedMetadata
                ? Task.FromResult(cachedMetadata) : _analyzer.AnalyzeAsync(_url, false, token);
            var commentsTask = _analyzer.AnalyzeAsync(_url, true, token);
            var mixesTask = new MixesDbLookup().FindAsync(_url, _session.Duration, token);
            Task<SetRecognitionResult>? audioTask = null;
            try
            {
                var metadata = await metadataTask;
                _session.Title = metadata.Title;
                if (metadata.Duration > 0) _session.Duration = metadata.Duration;
                _session.Tracks = Reconcile(_session.Tracks.Concat(metadata.Tracks));
                Refresh();
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { warnings.Add(SafeUrl.RedactInline(ex.Message)); }

            if (_session.Duration > 0)
                audioTask = ScanAudioAsync(null, null, token);
            StatusText.Text = Localization.Translate("Checking timestamped comments...");
            try
            {
                var comments = await commentsTask;
                if (_session.Duration <= 0 && comments.Duration > 0) _session.Duration = comments.Duration;
                _session.Tracks = Reconcile(_session.Tracks.Concat(comments.Tracks));
                Refresh();
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception) { warnings.Add(Localization.Translate("Comments unavailable.")); }

            try
            {
                var mixes = await mixesTask;
                mixesUnavailable = mixes.Unavailable;
                _session.Tracks = Reconcile(_session.Tracks.Concat(mixes.Tracks.Where(track =>
                    _session.Duration <= 0 || track.Start < _session.Duration)));
                Refresh();
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception) { mixesUnavailable = true; }

            BeginAutomaticLookups();

            if (_session.Duration > 0)
            {
                audioTask ??= ScanAudioAsync(null, null, token);
                var audioComplete = true;
                var audioServiceUnavailable = false;
                StatusText.Text = Localization.Translate("Checking audio to confirm tracks and fill gaps...");
                try
                {
                    var audioResult = await audioTask;
                    if (audioResult.FailedSamples > 0 || audioResult.RateLimited) audioComplete = false;
                    audioServiceUnavailable = audioResult.RateLimited;
                    if (audioResult.RateLimited) warnings.Add(Localization.Translate("Audio recognition service is rate limited. Try again later."));
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    audioComplete = false;
                    audioServiceUnavailable = ex.Message.Contains("service is unavailable", StringComparison.OrdinalIgnoreCase) ||
                        ex.Message.Contains("rate limited", StringComparison.OrdinalIgnoreCase);
                    warnings.Add(ex.Message.Contains("rate limited", StringComparison.OrdinalIgnoreCase)
                        ? Localization.Translate("Audio recognition service is rate limited. Try again later.")
                        : SafeUrl.RedactInline(ex.Message));
                }
                var gaps = audioServiceUnavailable ? [] : Gaps().Where(x => x.End - x.Start >= 45)
                    .OrderByDescending(x => x.End - x.Start).Take(2).ToArray();
                foreach (var gap in gaps)
                {
                    token.ThrowIfCancellationRequested();
                    StatusText.Text = Localization.Translate("Checking unresolved sections...");
                    try
                    {
                        var gapResult = await ScanAudioAsync(gap.Start, gap.End, token);
                        if (gapResult.FailedSamples > 0 || gapResult.RateLimited) audioComplete = false;
                        if (gapResult.RateLimited)
                        {
                            warnings.Add(Localization.Translate("Audio recognition service is rate limited. Try again later."));
                            break;
                        }
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex) { warnings.Add(SafeUrl.RedactInline(ex.Message)); audioComplete = false; }
                }
                _session.AudioAnalyzed = audioComplete;
                if (!audioComplete && warnings.Count == 0)
                    warnings.Add(Localization.Translate("Some audio samples could not be checked. Try again later."));
            }
            else if (_session.Duration <= 0)
                StatusText.Text = Localization.Translate("Duration unavailable; audio recognition could not run.");

            Refresh();
            if (_session.Tracks.Count == 0)
                StatusText.Text = Localization.Translate("No songs identified. Unknown intervals remain visible for review.") +
                    (_session.Duration <= 0 ? " · " + Localization.Translate("Duration unavailable; audio recognition could not run.") : "");
            else if (_session.Duration > 0)
                StatusText.Text = Localization.Format("{0} tracks found · {1}", _session.Tracks.Count, _session.CoverageText);
            if (mixesUnavailable && warnings.Count < 2)
                warnings.Add(Localization.Translate("MixesDB is unavailable; other sources were still checked."));
            if (warnings.Count > 0) StatusText.Text += " · " + string.Join(" · ", warnings.Take(2));
            BeginAutomaticLookups(_session.Tracks.Where(x => !x.LookupCompleted));
        });
        return _runningTask;
    }

    private async Task<SetRecognitionResult> ScanAudioAsync(double? start, double? end, CancellationToken token)
    {
        var executable = ToolLocator.Find("set-recognizer.exe");
        var ytDlp = ToolLocator.Find("yt-dlp.exe");
        var ffmpeg = ToolLocator.Find("ffmpeg.exe");
        if (executable is null || ytDlp is null || ffmpeg is null)
            throw new InvalidOperationException(Localization.Translate("Free audio recognizer or media tools are missing. Text results are still available."));
        if (_session.Duration > 14400)
            throw new InvalidOperationException(Localization.Translate("Audio recognition supports sets up to 4 hours."));
        var recognizer = new SetFreeRecognition(executable);
        var generation = ++_scanGeneration;
        var streamedHits = 0;
        var knownSpans = start is null && end is null ? KnownSpansForScan() : null;
        SetRecognitionResult result;
        try
        {
            result = await recognizer.ScanAsync(_url, _session.Duration, _workdir, ytDlp, ffmpeg, start, end, knownSpans,
                (done, total, stage) => Dispatcher.BeginInvoke(() =>
                {
                    if (token.IsCancellationRequested || generation != _scanGeneration) return;
                    StatusText.Text = stage switch
                    {
                        "downloading-audio" => Localization.Translate("Getting audio for optional track recognition..."),
                        "cached-audio" => Localization.Translate("Using audio from this analysis..."),
                        _ when total > 0 => Localization.Format("Recognizing audio: {0} of {1} samples", done, total),
                        _ => Localization.Translate("Recognizing audio...")
                    };
                }), track =>
                {
                    if (token.IsCancellationRequested || Dispatcher.HasShutdownStarted) return;
                    Dispatcher.Invoke(() =>
                    {
                        if (token.IsCancellationRequested || generation != _scanGeneration) return;
                        var previousCount = _session.Tracks.Count;
                        _session.Tracks = Reconcile(_session.Tracks.Append(track));
                        if (_session.Tracks.Count != previousCount || ++streamedHits % 4 == 0) Refresh();
                    });
                }, token);
        }
        finally { ++_scanGeneration; }
        token.ThrowIfCancellationRequested();
        Refresh();
        return result;
    }

    private async Task RunAsync(Func<CancellationToken, Task> action)
    {
        _work = new CancellationTokenSource();
        var completed = false;
        RefreshButton.IsEnabled = GapButton.IsEnabled = false;
        CancelButton.IsEnabled = true;
        CancelButton.Visibility = Visibility.Visible;
        AnalysisBadge.Text = Localization.Translate("Analyzing tracks...");
        AnalysisProgress.Visibility = Visibility.Visible;
        try { await action(_work.Token); completed = true; }
        catch (OperationCanceledException) when (_work.IsCancellationRequested) { StatusText.Text = Localization.Translate("Canceled"); }
        catch (Exception ex) { StatusText.Text = Localization.Translate("Track analysis failed") + ": " + SafeUrl.RedactInline(ex.Message); }
        finally
        {
            _work.Dispose(); _work = null;
            RefreshDownloadChoices();
            RefreshButton.IsEnabled = GapButton.IsEnabled = true;
            CancelButton.IsEnabled = false;
            CancelButton.Visibility = Visibility.Collapsed;
            AnalysisBadge.Text = Localization.Translate(completed ? _session.Tracks.Count > 0 ? "Analysis complete" : "Review needed" : "Analysis incomplete");
            AnalysisProgress.Visibility = Visibility.Collapsed;
        }
    }

    public void Cancel() { _work?.Cancel(); _transitionCancel?.Cancel(); }
    public async Task StopAsync()
    {
        Cancel();
        StopPreview();
        _lookupCancel?.Cancel();
        _autoLookupCancel?.Cancel();
        if (_runningTask is { } task)
            try { await task; } catch (OperationCanceledException) { }
        if (_transitionTask is { } transitions)
            try { await transitions; } catch (OperationCanceledException) { }
        if (_previewTask is { } preview)
            try { await preview; } catch (OperationCanceledException) { }
        if (_lookupTask is { } lookup)
            try { await lookup; } catch (OperationCanceledException) { }
        if (_autoLookupTask is { } autoLookup)
            try { await autoLookup; } catch (OperationCanceledException) { }
        _runningTask = null;
        _autoLookupTask = null;
    }
    public void CleanWorkdir()
    {
        StopPreview();
        _lookupCancel?.Cancel();
        if (_workdir.Length == 0 || !Directory.Exists(_workdir)) return;
        var resolved = Path.GetFullPath(_workdir);
        var temp = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!resolved.StartsWith(temp, StringComparison.OrdinalIgnoreCase) ||
            !Path.GetFileName(resolved).StartsWith("MonoDrop-set-", StringComparison.Ordinal)) return;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            try { Directory.Delete(resolved, recursive: true); return; }
            catch (DirectoryNotFoundException) { return; }
            catch (UnauthorizedAccessException) { return; }
            catch (IOException) when (attempt < 2) { Thread.Sleep(100); }
            catch (IOException) { return; }
        }
    }
    public void Shutdown()
    {
        CleanWorkdir();
        _thumbnails.Dispose();
    }

    private async void RefreshClicked(object sender, RoutedEventArgs e) => await StartAsync(force: true);
    private async void GapClicked(object sender, RoutedEventArgs e)
    {
        var gap = Gaps().FirstOrDefault(x => _selectedTrack is null && _selectedTime >= x.Start && _selectedTime < x.End);
        if (gap.End - gap.Start < 12) { StatusText.Text = Localization.Translate("Select a dark unknown section first."); return; }
        _runningTask = RunAsync(async token =>
        {
            StatusText.Text = Localization.Translate("Checking the selected section...");
            var result = await ScanAudioAsync(Math.Max(gap.Start, _selectedTime - 90), Math.Min(gap.End, _selectedTime + 90), token);
            StatusText.Text = result.RateLimited ? Localization.Translate("Audio recognition service is rate limited. Try again later.") :
                result.FailedSamples > 0 ? Localization.Translate("Some audio samples could not be checked. Try again later.") :
                Localization.Format("{0} tracks found · {1}", _session.Tracks.Count, _session.CoverageText);
        });
        await _runningTask;
    }

    private void BeginAutomaticLookups(IEnumerable<SetTrack>? requested = null)
    {
        _autoLookupCancel?.Cancel();
        var tracks = (requested ?? _session.Tracks).Where(x => !x.LookupCompleted && !string.IsNullOrWhiteSpace(x.Title)).ToArray();
        _lookupReady = tracks.Length == 0;
        RefreshDownloadChoices();
        if (tracks.Length == 0)
        {
            LookupProgress.Visibility = Visibility.Collapsed;
            LookupStatusText.Text = _session.Tracks.Count == 0 ? Localization.Translate("No identified tracks to search.") :
                Localization.Format("{0} matched recordings; {1} tracks need a clip or review.",
                    _session.Tracks.Count(x => x.SuggestedRecording is not null), _session.Tracks.Count(x => !x.CanDownloadChoice));
            return;
        }
        var cancel = new CancellationTokenSource();
        _autoLookupCancel = cancel;
        var generation = ++_lookupGeneration;
        LookupProgress.Visibility = Visibility.Visible;
        LookupStatusText.Text = Localization.Format("Finding recordings: {0} of {1}", 0, tracks.Length);
        _autoLookupTask = LookupAllAsync(tracks, cancel, generation);
    }

    private async Task LookupAllAsync(SetTrack[] tracks, CancellationTokenSource cancel, int generation)
    {
        var next = -1;
        var completed = 0;
        async Task Worker()
        {
            while (!cancel.IsCancellationRequested)
            {
                var index = Interlocked.Increment(ref next);
                if (index >= tracks.Length) return;
                var track = tracks[index];
                SetRecordingCandidate? candidate = null;
                try { candidate = await new SetRecordingLookup(_runner!).FindAsync(track, cancel.Token); }
                catch (OperationCanceledException) { return; }
                catch (Exception) { }
                if (cancel.IsCancellationRequested || generation != _lookupGeneration) return;
                track.SuggestedRecording = candidate;
                track.LookupCompleted = true;
                var count = Interlocked.Increment(ref completed);
                if (count % 3 == 0 || count == tracks.Length) Refresh();
                else RefreshDownloadChoices();
                if (TracksList.SelectedItem == track && candidate is not null)
                {
                    _recording = candidate;
                    PlayRecordingPreviewButton.IsEnabled = true;
                    FindRecordingButton.Content = Localization.Translate("Find another recording");
                    RecordingHeading.Text = Localization.Translate("Suggested recording · review before downloading");
                    RecordingTitle.Text = candidate.Title;
                    RecordingMeta.Text = candidate.Platform;
                    OpenRecordingButton.Content = Localization.Translate("Open link");
                    DownloadRecordingButton.Visibility = Visibility.Visible;
                    RecordingImage.Source = null;
                    RecordingImage.Visibility = Visibility.Collapsed;
                    RecordingCard.Visibility = Visibility.Visible;
                    if (candidate.ThumbnailUrl is { } thumbnail)
                    {
                        try
                        {
                            var image = await _thumbnails.GetAsync(thumbnail, cancel.Token);
                            if (TracksList.SelectedItem == track && track.SuggestedRecording == candidate)
                            { RecordingImage.Source = image; RecordingImage.Visibility = image is null ? Visibility.Collapsed : Visibility.Visible; }
                        }
                        catch (OperationCanceledException) { }
                    }
                }
                LookupStatusText.Text = Localization.Format("Finding recordings: {0} of {1}", count, tracks.Length);
            }
        }
        try { await Task.WhenAll(Worker(), Worker(), Worker()); }
        finally
        {
            if (generation == _lookupGeneration)
            {
                _lookupReady = !cancel.IsCancellationRequested;
                LookupProgress.Visibility = Visibility.Collapsed;
                Refresh();
                LookupStatusText.Text = cancel.IsCancellationRequested ? Localization.Translate("Recording search canceled.") :
                    Localization.Format("{0} matched recordings; {1} tracks need a clip or review.",
                        _session.Tracks.Count(x => x.SuggestedRecording is not null), _session.Tracks.Count(x => !x.CanDownloadChoice));
            }
            if (_autoLookupCancel == cancel) _autoLookupCancel = null;
            cancel.Dispose();
        }
    }

    private static bool TryGetClipBounds(SetTrack track, out double start, out double end)
    {
        start = track.Start;
        end = track.End ?? 0;
        return !track.NeedsReview && (track.ManuallyEdited ||
            track.Sources.Any(x => x is "Chapters" or "Description" or "Comments")) &&
            double.IsFinite(start) && double.IsFinite(end) && start >= 0 && end - start is >= 2 and <= 900;
    }

    private static bool HasReliableRecording(SetTrack track) => track.SuggestedRecording is { MatchScore: >= 3 } &&
        !string.IsNullOrWhiteSpace(track.Artist) && !track.NeedsReview;

    private void RefreshDownloadChoices()
    {
        foreach (var track in _session.Tracks)
        {
            var clip = TryGetClipBounds(track, out var start, out var end);
            var recording = HasReliableRecording(track);
            track.CanDownloadFullTrack = recording;
            track.CanDownloadClip = clip && !recording;
            track.CanPreviewRecording = track.SuggestedRecording is not null;
            track.CanOpenTrackLink = track.SuggestedRecording is not null || track.ReferenceUrl is not null;
            track.CanDownloadChoice = recording || clip;
            track.DownloadChoice = recording ? Localization.Format("Matched recording on {0}", track.SuggestedRecording!.Platform) :
                clip ? Localization.Format("Clip from set: {0}–{1}", TimeSpan.FromSeconds(start).ToString(@"h\:mm\:ss"),
                    TimeSpan.FromSeconds(end).ToString(@"h\:mm\:ss")) :
                track.SuggestedRecording is not null ? Localization.Translate("Recording suggestion needs review; mark clip times if needed.") :
                Localization.Translate("No verified recording or clip bounds yet.");
        }
        DownloadAllTracksButton.IsEnabled = _lookupReady && _work is null && _session.Tracks.Count > 0;
    }

    private void DownloadIdentifiedClicked(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: SetTrack track }) return;
        if (HasReliableRecording(track)) DownloadRecordingRequested?.Invoke(track.SuggestedRecording!);
        else if (TryGetClipBounds(track, out var start, out var end))
            DownloadSegmentRequested?.Invoke(track.Title, track.Artist, start, end);
    }

    private void DownloadFullSetClicked(object sender, RoutedEventArgs e) => DownloadFullSetRequested?.Invoke();

    private void ToggleTrackDetailsClicked(object sender, RoutedEventArgs e) =>
        SelectedTrackDetails.Visibility = SelectedTrackDetails.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;

    private async void PreviewTrackClicked(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: SetTrack track }) return;
        TracksList.SelectedItem = track;
        _selectedTime = track.Start;
        _previewTask = PreviewCoreAsync(false);
        await _previewTask;
    }

    private async void PreviewTrackRecordingClicked(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: SetTrack track } || track.SuggestedRecording is null) return;
        TracksList.SelectedItem = track;
        _recording = track.SuggestedRecording;
        _previewTask = PreviewCoreAsync(true);
        await _previewTask;
    }

    private void DownloadFullTrackClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: SetTrack track } && HasReliableRecording(track))
            DownloadRecordingRequested?.Invoke(track.SuggestedRecording!);
    }

    private void DownloadTrackClipClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: SetTrack track } && TryGetClipBounds(track, out var start, out var end))
            DownloadSegmentRequested?.Invoke(track.Title, track.Artist, start, end);
    }

    private void OpenTrackLinkClicked(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: SetTrack track }) return;
        var url = track.SuggestedRecording?.Url ?? track.ReferenceUrl;
        if (url is null) return;
        try { Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true }); }
        catch (Exception ex) { StatusText.Text = SafeUrl.RedactInline(ex.Message); }
    }

    private void DownloadAllTracksClicked(object sender, RoutedEventArgs e)
    {
        if (!_lookupReady) return;
        if (_session.Tracks.Count > 500)
        { StatusText.Text = Localization.Translate("The batch limit is 500 tracks."); return; }
        var choices = new List<SetDownloadSelection>();
        foreach (var track in _session.Tracks)
        {
            if (HasReliableRecording(track)) choices.Add(new SetDownloadSelection(track, track.SuggestedRecording, null, null));
            else if (TryGetClipBounds(track, out var start, out var end)) choices.Add(new SetDownloadSelection(track, null, start, end));
            else
            {
                TracksList.SelectedItem = track;
                TracksList.ScrollIntoView(track);
                StatusText.Text = Localization.Translate("Review this track or mark its clip bounds before downloading all.");
                return;
            }
        }
        if (choices.Count > 0) DownloadAllRequested?.Invoke(choices);
    }

    private static List<SetTrack> Reconcile(IEnumerable<SetTrack> input)
    {
        var result = new List<SetTrack>();
        foreach (var track in input.OrderBy(x => x.Start))
        {
            if (!track.ManuallyEdited && result.Any(x => x.ManuallyEdited && Math.Abs(x.Start - track.Start) <= 15)) continue;
            var existing = result.FirstOrDefault(x => !x.ManuallyEdited && !track.ManuallyEdited &&
                (Math.Abs(x.Start - track.Start) <= (x.Sources.Contains("MixesDB") || track.Sources.Contains("MixesDB") ? 25 :
                    x.Sources.Contains("Shazam audio") || track.Sources.Contains("Shazam audio") ? 90 : 15) ||
                 !x.Sources.Contains("MixesDB") && !track.Sources.Contains("MixesDB") &&
                 x.Sources.Contains("Shazam audio") && Math.Abs((x.End ?? x.Start) - track.Start) <= 90) &&
                string.Equals(x.Title.Trim(), track.Title.Trim(), StringComparison.OrdinalIgnoreCase) &&
                (string.IsNullOrWhiteSpace(x.Artist) || string.IsNullOrWhiteSpace(track.Artist) || string.Equals(x.Artist.Trim(), track.Artist.Trim(), StringComparison.OrdinalIgnoreCase)));
            if (existing is null) { result.Add(track); continue; }
            foreach (var source in track.Sources) if (!existing.Sources.Contains(source)) existing.Sources.Add(source);
            existing.End = Math.Max(existing.End ?? existing.Start, track.End ?? track.Start + 12);
            existing.AudioHits += track.AudioHits;
            existing.ReferenceUrl ??= track.ReferenceUrl;
            existing.ArtworkUrl ??= track.ArtworkUrl;
            if (existing.Artist.Length == 0) existing.Artist = track.Artist;
            if (existing.Evidence.Length == 0) existing.Evidence = track.Evidence;
            else if (track.Evidence.Length > 0 && !existing.Evidence.Contains(track.Evidence, StringComparison.Ordinal))
            {
                var evidence = existing.Evidence + " | " + track.Evidence;
                existing.Evidence = evidence[..Math.Min(evidence.Length, 500)];
            }
        }
        result = result.OrderBy(x => x.Start).Take(2000).ToList();
        foreach (var track in result) track.NeedsReview = false;
        for (var i = 0; i < result.Count; i++)
            for (var j = i + 1; j < result.Count &&
                (result[j].Start - result[i].Start < 12 || result[i].End is { } end && result[j].Start + 12 < end); j++)
                if (!result[i].ManuallyEdited && !result[j].ManuallyEdited &&
                    !string.Equals(result[i].Title, result[j].Title, StringComparison.OrdinalIgnoreCase))
                    result[i].NeedsReview = result[j].NeedsReview = true;
        return result;
    }

    private void Refresh()
    {
        SetTitle.Text = _session.Title;
        TransitionButton.IsEnabled = _session.Duration >= 30 && _work is null && _transitionTask is not { IsCompleted: false };
        DetectedTrackCount.Text = Localization.Format("{0} tracks", _session.Tracks.Count);
        RefreshDownloadChoices();
        var selected = TracksList.SelectedItem as SetTrack;
        SelectedTrackName.Text = selected?.Name ?? Localization.Translate("Choose a track to see its details.");
        _restoringSelection = true;
        try
        {
            TracksList.ItemsSource = null;
            var query = TrackSearchBox?.Text.Trim();
            TracksList.ItemsSource = string.IsNullOrWhiteSpace(query) ? _session.Tracks :
                _session.Tracks.Where(track => track.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase)).ToArray();
            if (selected is not null && _session.Tracks.Contains(selected)) TracksList.SelectedItem = selected;
        }
        finally { _restoringSelection = false; }
        CoverageText.Text = _session.CoverageText;
        RenderTimeline();
        GapsText.Text = "";
        if (_session.Duration <= 0) return;
        var gaps = Gaps();
        GapsText.Text = gaps.Count == 0 ? Localization.Translate("No unmapped gaps.") :
            Localization.Translate("Unknown intervals") + ": " + string.Join(" · ", gaps.Take(5).Select(x =>
                TimeSpan.FromSeconds(x.Start).ToString(@"h\:mm\:ss") + "–" + TimeSpan.FromSeconds(x.End).ToString(@"h\:mm\:ss"))) +
                (gaps.Count > 5 ? " …" : "");
    }

    private void RenderTimeline()
    {
        Timeline.Children.Clear();
        if (_session.Duration <= 0) return;
        var position = 0.0;
        var ordered = _session.Tracks.OrderBy(x => x.Start).ToArray();
        for (var index = 0; index < ordered.Length; index++)
        {
            var track = ordered[index];
            if (track.Start > position) AddBar(position, track.Start, null, index);
            var next = index + 1 < ordered.Length ? ordered[index + 1].Start : _session.Duration;
            var end = Math.Min(track.End ?? track.Start + 30, next);
            end = Math.Min(_session.Duration, Math.Max(track.Start + 1, end));
            if (end > position) AddBar(Math.Max(position, track.Start), end, track, index);
            position = Math.Max(position, end);
        }
        if (position < _session.Duration) AddBar(position, _session.Duration, null, ordered.Length);
    }

    private async void DetectTransitionsClicked(object sender, RoutedEventArgs e)
    {
        if (_work is not null || _transitionTask is { IsCompleted: false } || _session.Duration < 30) return;
        var task = DetectTransitionsCoreAsync();
        _transitionTask = task;
        await task;
    }

    private async Task DetectTransitionsCoreAsync()
    {
        var executable = ToolLocator.Find("set-recognizer.exe");
        var ytDlp = ToolLocator.Find("yt-dlp.exe");
        var ffmpeg = ToolLocator.Find("ffmpeg.exe");
        if (executable is null || ytDlp is null || ffmpeg is null)
        { StatusText.Text = Localization.Translate("Free audio recognizer or media tools are missing. Text results are still available."); return; }
        using var cancel = new CancellationTokenSource();
        _transitionCancel = cancel;
        TransitionButton.IsEnabled = RefreshButton.IsEnabled = GapButton.IsEnabled = false;
        CancelButton.IsEnabled = true; CancelButton.Visibility = Visibility.Visible;
        AnalysisProgress.Visibility = Visibility.Visible;
        StatusText.Text = Localization.Translate("Checking local audio for possible cut points...");
        try
        {
            var scan = new SetFreeRecognition(executable).FindTransitionsAsync(_url, _session.Duration,
                _workdir, ytDlp, ffmpeg, cancel.Token);
            _transitions = (await scan).ToList();
            RenderTransitions();
            StatusText.Text = _transitions.Count == 0 ? Localization.Translate("No clear cut points found. You can still mark them manually.") :
                Localization.Format("{0} possible cut points to review", _transitions.Count);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        { StatusText.Text = Localization.Translate("Canceled"); }
        catch (Exception ex)
        { StatusText.Text = SafeUrl.RedactInline(ex.Message); }
        finally
        {
            _transitionTask = null; _transitionCancel = null;
            TransitionButton.IsEnabled = RefreshButton.IsEnabled = GapButton.IsEnabled = true;
            CancelButton.IsEnabled = false; CancelButton.Visibility = Visibility.Collapsed;
            AnalysisProgress.Visibility = Visibility.Collapsed;
        }
    }

    private void RenderTransitions()
    {
        if (TransitionRows is null || TransitionHint is null) return;
        TransitionRows.Children.Clear();
        TransitionHint.Visibility = _transitions.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var candidate in _transitions)
        {
            var row = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
            var time = TimeSpan.FromSeconds(candidate.Time).ToString(@"h\:mm\:ss");
            var reason = candidate.Reason == "brief-silence" ? "Brief silence" : "Sound change";
            row.Children.Add(new TextBlock { Text = time + " · " + Localization.Translate(reason),
                Foreground = (Brush)FindResource("SecondaryBrush"), FontSize = 10, MinWidth = 110,
                VerticalAlignment = VerticalAlignment.Center });
            foreach (var (label, target) in new[] { ("Mark clip start", ClipStart), ("Mark clip end", ClipEnd) })
            {
                var button = new Button { Content = Localization.Translate(label), Style = (Style)FindResource("OutlineButton"),
                    Padding = new Thickness(6, 3, 6, 3), Margin = new Thickness(0, 0, 4, 0), FontSize = 10 };
                button.Click += (_, _) =>
                {
                    target.Text = time;
                    TracksList.SelectedItem = null;
                    _selectedTrack = null;
                    _selectedTime = candidate.Time;
                    SelectedTrackName.Text = Localization.Translate("Choose a track to see its details.");
                    SelectedTrackDetails.Visibility = Visibility.Visible;
                    TimelineSelectionText.Text = time + " · " + Localization.Translate("Possible cut point");
                    RenderTimeline();
                };
                row.Children.Add(button);
            }
            var dismiss = new Button { Content = Localization.Translate("Dismiss"), Style = (Style)FindResource("OutlineButton"),
                Padding = new Thickness(6, 3, 6, 3), FontSize = 10 };
            dismiss.Click += (_, _) => { _transitions.Remove(candidate); RenderTransitions(); };
            row.Children.Add(dismiss);
            TransitionRows.Children.Add(row);
        }
    }

    private List<(double Start, double End)> KnownSpansForScan()
    {
        var tracks = _session.Tracks.Where(x => x.Sources.Any(source => source is "Chapters" or "Description" or "Comments" or "MixesDB"))
            .OrderBy(x => x.Start).Take(80).ToArray();
        var spans = new List<(double Start, double End)>();
        for (var index = 0; index < tracks.Length; index++)
        {
            var track = tracks[index];
            var next = index + 1 < tracks.Length ? tracks[index + 1].Start : _session.Duration;
            var end = Math.Min(_session.Duration, Math.Min(track.End ?? track.Start + 180, next));
            if (end - track.Start >= 12) spans.Add((track.Start, end));
        }
        return spans;
    }

    private List<(double Start, double End)> KnownSpans()
    {
        var result = new List<(double Start, double End)>();
        foreach (var track in _session.Tracks.Where(x => !x.NeedsReview).OrderBy(x => x.Start))
        {
            var end = Math.Min(_session.Duration, track.End ?? track.Start + 30);
            if (end <= track.Start) continue;
            if (result.Count > 0 && track.Start <= result[^1].End) result[^1] = (result[^1].Start, Math.Max(result[^1].End, end));
            else result.Add((track.Start, end));
        }
        return result;
    }
    private List<(double Start, double End)> Gaps()
    {
        var gaps = new List<(double Start, double End)>();
        var position = 0.0;
        foreach (var span in KnownSpans()) { if (span.Start - position >= 12) gaps.Add((position, span.Start)); position = Math.Max(position, span.End); }
        if (_session.Duration - position >= 12) gaps.Add((position, _session.Duration));
        return gaps;
    }
    private void AddBar(double start, double end, SetTrack? track, int colorIndex)
    {
        if (end <= start) return;
        var width = Math.Max(track is null ? 55 : 90, 1100 * (end - start) / _session.Duration);
        var selected = _selectedTime >= start && _selectedTime < end && _selectedTrack == track;
        var background = selected ? new SolidColorBrush(Color.FromRgb(244, 196, 82)) : track is null
            ? (Brush)FindResource("HoverBrush") : new SolidColorBrush(TrackColors[colorIndex % TrackColors.Length]);
        var bar = new Border { Width = width, Height = 46, CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 0, 4, 0),
            Background = background,
            BorderBrush = selected ? Brushes.White : (Brush)FindResource("BorderBrush"), BorderThickness = new Thickness(selected ? 2 : 1),
            ToolTip = (track?.Name ?? Localization.Translate("Unknown")) + "\n" +
                TimeSpan.FromSeconds(start).ToString(@"hh\:mm\:ss") + "–" + TimeSpan.FromSeconds(end).ToString(@"hh\:mm\:ss") +
                (track is null ? "" : "\n" + track.SourcesText + " · " + track.Confidence),
            Cursor = System.Windows.Input.Cursors.Hand };
        bar.Child = new StackPanel { Margin = new Thickness(7, 4, 7, 2), Children =
        {
            new TextBlock { Text = TimeSpan.FromSeconds(start).ToString(@"h\:mm\:ss"), FontSize = 10,
                Foreground = selected ? (Brush)FindResource("InkBrush") : track is null ? (Brush)FindResource("SecondaryBrush") : Brushes.White },
            new TextBlock { Text = track?.Name ?? Localization.Translate("Unknown"), FontSize = 10, FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis, Foreground = selected ? (Brush)FindResource("InkBrush") : track is null ? (Brush)FindResource("SecondaryBrush") : Brushes.White }
        } };
        bar.MouseLeftButtonUp += (_, e) =>
        {
            var clicked = start + Math.Clamp(e.GetPosition(bar).X / Math.Max(1, width), 0, 1) * (end - start);
            if (track is not null) TracksList.SelectedItem = track;
            else
            {
                TracksList.SelectedItem = null;
                EditArtist.Text = EditTitle.Text = EditEnd.Text = "";
                EvidenceText.Text = Localization.Translate("Unknown section. Add a track after listening.");
            }
            _selectedTrack = track; _selectedTime = clicked;
            EditTime.Text = TimeSpan.FromSeconds(clicked).ToString(@"h\:mm\:ss");
            TimelineSelectionText.Text = TimeSpan.FromSeconds(clicked).ToString(@"h\:mm\:ss") + " · " + (track?.Name ?? Localization.Translate("Unknown"));
            RenderTimeline();
            PreviewStatusText.Text = Localization.Translate("Press Play to hear the selected time.");
        };
        Timeline.Children.Add(bar);
    }

    private async void TrackSelected(object sender, SelectionChangedEventArgs e)
    {
        if (_restoringSelection) return;
        if (TracksList.SelectedItem is not SetTrack track) return;
        _selectedTrack = track; _selectedTime = track.Start;
        SelectedTrackName.Text = track.Name;
        TimelineSelectionText.Text = track.TimeText + " · " + track.Name;
        RenderTimeline();
        StopPreview(); _lookupCancel?.Cancel(); _recording = null; RecordingCard.Visibility = Visibility.Collapsed;
        PlayRecordingPreviewButton.IsEnabled = false;
        FindRecordingButton.Content = Localization.Translate("Find a recording");
        EditTime.Text = track.TimeText; EditArtist.Text = track.Artist; EditTitle.Text = track.Title;
        var suggestedEnd = track.Sources.Contains("Shazam audio") ? null : track.End;
        EditEnd.Text = suggestedEnd > track.Start ? TimeSpan.FromSeconds(suggestedEnd.Value).ToString(@"h\:mm\:ss") : "";
        EvidenceText.Text = track.SourcesText + (track.Evidence.Length > 0 ? "\n" + track.Evidence : "");
        if (track.SuggestedRecording is { } suggestion)
        {
            _recording = suggestion;
            PlayRecordingPreviewButton.IsEnabled = true;
            FindRecordingButton.Content = Localization.Translate("Find another recording");
            RecordingHeading.Text = Localization.Translate("Suggested recording · review before downloading");
            RecordingTitle.Text = suggestion.Title;
            RecordingMeta.Text = suggestion.Platform + (suggestion.Duration is { } duration ? " · " +
                TimeSpan.FromSeconds(duration).ToString(@"h\:mm\:ss") : "");
            OpenRecordingButton.Content = Localization.Translate("Open link");
            DownloadRecordingButton.Visibility = Visibility.Visible;
            RecordingImage.Source = null; RecordingImage.Visibility = Visibility.Collapsed;
            RecordingCard.Visibility = Visibility.Visible;
            if (suggestion.ThumbnailUrl is { } thumbnail)
            {
                using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(12));
                try
                {
                    var image = await _thumbnails.GetAsync(thumbnail, cancel.Token);
                    if (TracksList.SelectedItem == track && track.SuggestedRecording == suggestion)
                    { RecordingImage.Source = image; RecordingImage.Visibility = image is null ? Visibility.Collapsed : Visibility.Visible; }
                }
                catch (OperationCanceledException) { }
            }
            return;
        }
        if (track.ReferenceUrl is { } reference)
        {
            RecordingTitle.Text = track.Name;
            RecordingHeading.Text = Localization.Translate("Identification reference");
            RecordingMeta.Text = Localization.Translate("Identification reference; search separately for a downloadable recording.");
            RecordingImage.Source = null; RecordingImage.Visibility = Visibility.Collapsed;
            OpenRecordingButton.Content = Localization.Translate("Open identification reference");
            DownloadRecordingButton.Visibility = Visibility.Collapsed;
            RecordingCard.Visibility = Visibility.Visible;
            if (track.ArtworkUrl is { } artwork)
            {
                using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(12));
                try
                {
                    var image = await _thumbnails.GetAsync(artwork, cancel.Token);
                    if (TracksList.SelectedItem == track && track.ReferenceUrl == reference)
                    { RecordingImage.Source = image; RecordingImage.Visibility = image is null ? Visibility.Collapsed : Visibility.Visible; }
                }
                catch (OperationCanceledException) { }
            }
        }
    }
    private void SaveTrackClicked(object sender, RoutedEventArgs e)
    {
        if (!TryReadEditor(out var seconds)) return;
        if (EditEnd.Text.Trim().Length > 0 && ReadEnd(seconds) is null) { StatusText.Text = Localization.Translate("Choose a valid start and end time."); return; }
        if (TracksList.SelectedItem is not SetTrack track) { StatusText.Text = Localization.Translate("Select a track or add a new one."); return; }
        var artist = EditArtist.Text.Trim(); var title = EditTitle.Text.Trim();
        var changedIdentity = !string.Equals(track.Artist, artist, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(track.Title, title, StringComparison.OrdinalIgnoreCase);
        track.Start = seconds; track.End = ReadEnd(seconds); track.Artist = artist; track.Title = title;
        if (changedIdentity) { track.SuggestedRecording = null; track.LookupCompleted = false; }
        track.ManuallyEdited = true; track.NeedsReview = false; if (!track.Sources.Contains("Manual review")) track.Sources.Add("Manual review");
        _session.Tracks = Reconcile(_session.Tracks); Refresh();
        if (changedIdentity && _work is null) BeginAutomaticLookups([track]);
    }
    private void AddTrackClicked(object sender, RoutedEventArgs e)
    {
        if (!TryReadEditor(out var seconds)) return;
        if (EditEnd.Text.Trim().Length > 0 && ReadEnd(seconds) is null) { StatusText.Text = Localization.Translate("Choose a valid start and end time."); return; }
        if (_session.Tracks.Count >= 2000) { StatusText.Text = Localization.Translate("Track limit reached."); return; }
        var added = new SetTrack { Start = seconds, End = ReadEnd(seconds), Artist = EditArtist.Text.Trim(), Title = EditTitle.Text.Trim(), Sources = ["Manual review"], ManuallyEdited = true };
        _session.Tracks.Add(added);
        _session.Tracks = Reconcile(_session.Tracks); Refresh();
        if (_work is null) BeginAutomaticLookups([added]);
    }
    private void RemoveTrackClicked(object sender, RoutedEventArgs e)
    {
        if (TracksList.SelectedItem is not SetTrack track) return;
        _session.Tracks.Remove(track); _session.Tracks = Reconcile(_session.Tracks);
        _selectedTrack = null; _selectedTime = -1; TimelineSelectionText.Text = Localization.Translate("Select a part, then press Play preview");
        Refresh();
        if (_work is null && _autoLookupTask is { IsCompleted: false }) BeginAutomaticLookups();
    }
    private bool TryReadEditor(out double seconds)
    {
        seconds = 0;
        if (!SetTrackParser.TryParseTime(EditTime.Text.Trim(), out var value) ||
            (_session.Duration > 0 && value >= _session.Duration) ||
            string.IsNullOrWhiteSpace(EditTitle.Text) || EditTitle.Text.Length > 200 || EditArtist.Text.Length > 200)
        { StatusText.Text = Localization.Translate("Enter a valid time and title."); return false; }
        seconds = value; return true;
    }
    private double? ReadEnd(double start) => SetTrackParser.TryParseTime(EditEnd.Text.Trim(), out var end) && end > start &&
        (_session.Duration <= 0 || end <= _session.Duration) ? end : null;

    private void MarkStartClicked(object sender, RoutedEventArgs e) => ClipStart.Text = MarkerTime();
    private void MarkEndClicked(object sender, RoutedEventArgs e) => ClipEnd.Text = MarkerTime();
    private string MarkerTime()
    {
        var seconds = PreviewPlayer.Source is not null && !_previewIsRecording ? _previewAt + PreviewPlayer.Position.TotalSeconds :
            _selectedTime >= 0 ? _selectedTime :
            SetTrackParser.TryParseTime(EditTime.Text.Trim(), out var parsed) ? parsed : 0;
        return TimeSpan.FromSeconds(Math.Max(0, seconds)).ToString(@"h\:mm\:ss");
    }

    private void DownloadPartClicked(object sender, RoutedEventArgs e)
    {
        if (!SetTrackParser.TryParseTime(ClipStart.Text.Trim(), out var start) ||
            !SetTrackParser.TryParseTime(ClipEnd.Text.Trim(), out var end) || end - start is < 2 or > 14400 ||
            (_session.Duration > 0 && end > _session.Duration))
        { StatusText.Text = Localization.Translate("Choose a valid start and end time."); return; }
        var track = TracksList.SelectedItem as SetTrack;
        DownloadSegmentRequested?.Invoke(track?.Title ?? Localization.Translate("Set clip"), track?.Artist ?? "", start, end);
    }

    private void StopPreview()
    {
        _previewCancel?.Cancel();
        _playbackTimer.Stop();
        PlaybackProgress.Value = 0;
        PreviewPlayer.Stop(); PreviewPlayer.Source = null;
        _previewIsRecording = false;
        PreviewStatusText.Text = Localization.Translate("Preview stopped");
    }
    private void StopPreviewClicked(object sender, RoutedEventArgs e) => StopPreview();
    private void PreviewFailed(object sender, ExceptionRoutedEventArgs e)
    {
        StopPreview();
        StatusText.Text = Localization.Translate("Could not play this preview.");
    }
    private void PreviewEnded(object sender, RoutedEventArgs e) => StopPreview();
    private async void PreviewClicked(object sender, RoutedEventArgs e)
    {
        _previewTask = PreviewCoreAsync(false);
        await _previewTask;
    }
    private async void PreviewRecordingClicked(object sender, RoutedEventArgs e)
    {
        _previewTask = PreviewCoreAsync(true);
        await _previewTask;
    }
    private async Task PreviewCoreAsync(bool useRecording)
    {
        var recording = useRecording ? _recording : null;
        if (useRecording && recording is null) return;
        if (!useRecording && _selectedTime < 0 && !SetTrackParser.TryParseTime(EditTime.Text.Trim(), out _)) return;
        var at = useRecording ? 0 : _selectedTime >= 0 ? _selectedTime :
            SetTrackParser.TryParseTime(EditTime.Text.Trim(), out var parsed) ? parsed : 0;
        StopPreview();
        PlayPreviewButton.IsEnabled = false;
        PlayRecordingPreviewButton.IsEnabled = false;
        PreviewProgress.Visibility = Visibility.Visible;
        var cancel = new CancellationTokenSource(); _previewCancel = cancel;
        try
        {
            StatusText.Text = Localization.Translate("Preparing a short preview...");
            var previewUrl = recording?.Url ?? _url;
            var previewDir = recording is null ? _workdir : Path.Combine(_workdir, "recording-" +
                Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(previewUrl)))[..16]);
            var target = await PreviewAudio.CreateAsync(previewUrl, at,
                recording?.Duration ?? (_session.Duration > 0 ? _session.Duration : null), previewDir, cancel.Token);
            cancel.Token.ThrowIfCancellationRequested();
            _previewAt = at;
            _previewIsRecording = useRecording;
            PreviewPlayer.Source = new Uri(target);
            PreviewPlayer.Volume = 0.7;
            PreviewPlayer.Play();
            _playbackTimer.Start();
            PreviewStatusText.Text = useRecording ? Localization.Translate("Playing a suggested recording preview.") :
                Localization.Format("Playing 15s from {0}", TimeSpan.FromSeconds(at).ToString(@"h\:mm\:ss"));
            StatusText.Text = useRecording ? Localization.Translate("Playing a suggested recording preview.") :
                Localization.Translate("Playing 15 seconds from the set.");
        }
        catch (OperationCanceledException)
        {
            if (!cancel.IsCancellationRequested) StatusText.Text = Localization.Translate("Preview timed out.");
        }
        catch (Exception ex) { StatusText.Text = SafeUrl.RedactInline(ex.Message); }
        finally
        {
            PreviewProgress.Visibility = Visibility.Collapsed;
            PlayPreviewButton.IsEnabled = true;
            PlayRecordingPreviewButton.IsEnabled = _recording is not null;
            if (_previewCancel == cancel) _previewCancel = null;
            cancel.Dispose();
        }
    }
    private void OpenAtTimeClicked(object sender, RoutedEventArgs e)
    {
        if (_selectedTime >= 0) OpenAtTime(_selectedTime);
        else if (TracksList.SelectedItem is SetTrack track) OpenAtTime(track.Start);
    }
    private void OpenAtTime(double seconds)
    {
        try
        {
            var uri = SafeUrl.Parse(_url);
            var youtube = uri.Host.Equals("youtube.com", StringComparison.OrdinalIgnoreCase) || uri.Host.EndsWith(".youtube.com", StringComparison.OrdinalIgnoreCase) || uri.Host.Equals("youtu.be", StringComparison.OrdinalIgnoreCase);
            var separator = uri.Query.Length == 0 ? "?" : "&";
            var link = youtube ? uri.AbsoluteUri + separator + "t=" + (int)seconds : uri.GetLeftPart(UriPartial.Path) + uri.Query + "#t=" + (int)seconds;
            Process.Start(new ProcessStartInfo { FileName = link, UseShellExecute = true });
        }
        catch (Exception ex) { StatusText.Text = SafeUrl.RedactInline(ex.Message); }
    }
    private async void FindRecordingClicked(object sender, RoutedEventArgs e)
    {
        _lookupTask = FindRecordingCoreAsync();
        await _lookupTask;
    }
    private async Task FindRecordingCoreAsync()
    {
        if (TracksList.SelectedItem is not SetTrack track || _runner is null) return;
        _lookupCancel?.Cancel();
        var cancel = new CancellationTokenSource(); _lookupCancel = cancel;
        StatusText.Text = Localization.Translate("Searching for a recording to review...");
        try
        {
            var result = await new SetRecordingLookup(_runner).FindAsync(track, cancel.Token);
            cancel.Token.ThrowIfCancellationRequested();
            if (TracksList.SelectedItem != track) return;
            if (result is null) { StatusText.Text = Localization.Translate("No suggested recording found."); return; }
            _recording = result;
            PlayRecordingPreviewButton.IsEnabled = true;
            FindRecordingButton.Content = Localization.Translate("Find another recording");
            track.SuggestedRecording = result;
            Refresh();
            RecordingHeading.Text = Localization.Translate("Suggested recording · review before downloading");
            OpenRecordingButton.Content = Localization.Translate("Open link");
            DownloadRecordingButton.Visibility = Visibility.Visible;
            RecordingTitle.Text = result.Title;
            RecordingMeta.Text = result.Platform + (result.Duration is { } duration ? " · " + TimeSpan.FromSeconds(duration).ToString(@"h\:mm\:ss") : "");
            RecordingImage.Source = null; RecordingImage.Visibility = Visibility.Collapsed;
            RecordingCard.Visibility = Visibility.Visible;
            if (result.ThumbnailUrl is { } thumbnail)
            {
                var image = await _thumbnails.GetAsync(thumbnail, cancel.Token);
                if (TracksList.SelectedItem == track)
                { RecordingImage.Source = image; RecordingImage.Visibility = image is null ? Visibility.Collapsed : Visibility.Visible; }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { StatusText.Text = SafeUrl.RedactInline(ex.Message); }
        finally { if (_lookupCancel == cancel) _lookupCancel = null; cancel.Dispose(); }
    }
    private void OpenRecordingClicked(object sender, RoutedEventArgs e)
    {
        var url = _recording?.Url ?? (TracksList.SelectedItem as SetTrack)?.ReferenceUrl;
        if (url is null) return;
        try { Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true }); }
        catch (Exception ex) { StatusText.Text = SafeUrl.RedactInline(ex.Message); }
    }
    private void DownloadRecordingClicked(object sender, RoutedEventArgs e)
    {
        if (_recording is { } candidate) DownloadRecordingRequested?.Invoke(candidate);
    }
    private void CopyClicked(object sender, RoutedEventArgs e)
    {
        try { Clipboard.SetText(TextExport()); StatusText.Text = Localization.Translate("Tracklist copied."); }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException or InvalidOperationException) { StatusText.Text = Localization.Translate("Clipboard unavailable."); }
    }
    private void ExportClicked(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Filter = "Text (*.txt)|*.txt|CSV (*.csv)|*.csv", FileName = "set-tracklist" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            var csv = Path.GetExtension(dialog.FileName).Equals(".csv", StringComparison.OrdinalIgnoreCase);
            File.WriteAllText(dialog.FileName, csv ? CsvExport() : TextExport(), new UTF8Encoding(true));
            StatusText.Text = Localization.Translate("Tracklist exported.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { StatusText.Text = SafeUrl.RedactInline(ex.Message); }
    }
    private string TextExport() => string.Join(Environment.NewLine, _session.Tracks.OrderBy(x => x.Start).Select(x => $"{x.TimeText}  {x.Name}  [{x.SourcesText}; {x.Confidence}]"));
    private string CsvExport()
    {
        static string Q(string text)
        {
            if (text.Length > 0 && "=+-@\t\r".Contains(text[0])) text = "'" + text;
            return "\"" + text.Replace("\"", "\"\"") + "\"";
        }
        return "time,artist,title,sources,confidence" + Environment.NewLine + string.Join(Environment.NewLine,
            _session.Tracks.OrderBy(x => x.Start).Select(x => string.Join(",", Q(x.TimeText), Q(x.Artist), Q(x.Title), Q(x.SourcesText), Q(x.Confidence))));
    }
    private void CancelClicked(object sender, RoutedEventArgs e) => Cancel();
}
