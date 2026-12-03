using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using Microsoft.Win32;

namespace MonoDrop;

public partial class SetWindow : Window
{
    private readonly SetAnalyzer _analyzer;
    private readonly string _url;
    private SetSession _session;
    private CancellationTokenSource? _work;

    public SetWindow(string url, string title, ProcessRunner runner)
    {
        InitializeComponent();
        _url = SafeUrl.Parse(url).AbsoluteUri;
        _analyzer = new SetAnalyzer(runner);
        _session = SetSessionStore.Load(_url) ?? new SetSession { Url = _url, Title = title };
        SetTitle.Text = _session.Title;
        Refresh();
        Localization.Attach(this);
        Loaded += async (_, _) => { if (_session.Tracks.Count == 0) await ReadMetadataAsync(); };
        Closing += (_, _) => _work?.Cancel();
    }

    private async Task RunAsync(Func<CancellationToken, Task> action, string message)
    {
        if (_work is not null) return;
        _work = new CancellationTokenSource();
        MetadataButton.IsEnabled = CommentsButton.IsEnabled = AudioButton.IsEnabled = GapButton.IsEnabled = false;
        CancelButton.IsEnabled = true;
        StatusText.Text = Localization.Translate(message);
        try { await action(_work.Token); }
        catch (OperationCanceledException) when (_work.IsCancellationRequested) { StatusText.Text = Localization.Translate("Canceled"); }
        catch (OperationCanceledException) { StatusText.Text = Localization.Translate("Service timed out."); }
        catch (Exception ex)
        {
            StatusText.Text = Localization.Translate("Analysis failed") + ": " + SafeUrl.RedactInline(ex.Message);
        }
        finally
        {
            _work.Dispose(); _work = null;
            MetadataButton.IsEnabled = CommentsButton.IsEnabled = AudioButton.IsEnabled = GapButton.IsEnabled = true;
            CancelButton.IsEnabled = false;
            Refresh();
        }
    }

    private async Task ReadMetadataAsync() => await RunAsync(async token =>
    {
        var result = await _analyzer.AnalyzeAsync(_url, false, token);
        _session.Title = result.Title;
        if (result.Duration > 0) _session.Duration = result.Duration;
        _session.Tracks = Reconcile(_session.Tracks.Concat(result.Tracks));
        Persist();
        if (_session.Tracks.Count == 0)
        {
            StatusText.Text = Localization.Translate("No metadata tracklist. Checking comments...");
            try
            {
                var comments = await _analyzer.AnalyzeAsync(_url, true, token);
                _session.Tracks = Reconcile(comments.Tracks);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception) { StatusText.Text = Localization.Translate("Comments unavailable. Try audio recognition or add tracks manually."); }
        }
        Persist();
        StatusText.Text = _session.Tracks.Count == 0 ? Localization.Translate("No tracks found. Try audio recognition or add tracks manually.") :
            Localization.Format("{0} tracks found", _session.Tracks.Count);
    }, "Reading chapters and description...");

    private async void MetadataClicked(object sender, RoutedEventArgs e) => await ReadMetadataAsync();
    private async void CommentsClicked(object sender, RoutedEventArgs e) => await RunAsync(async token =>
    {
        var result = await _analyzer.AnalyzeAsync(_url, true, token);
        if (_session.Duration <= 0 && result.Duration > 0) _session.Duration = result.Duration;
        _session.Tracks = Reconcile(_session.Tracks.Concat(result.Tracks));
        Persist();
        StatusText.Text = result.Tracks.Count == 0 ? Localization.Translate("No timestamped comments found. Try audio recognition or add tracks manually.") :
            Localization.Format("{0} community suggestions found", result.Tracks.Count(x => x.Sources.Contains("Comments")));
    }, "Checking comments...");

    private async void AudioClicked(object sender, RoutedEventArgs e) => await ScanAudioAsync(null);
    private async void GapClicked(object sender, RoutedEventArgs e)
    {
        var gap = Gaps().OrderByDescending(x => x.End - x.Start).FirstOrDefault();
        if (gap.End - gap.Start < 12) { StatusText.Text = Localization.Translate("No gap large enough to rescan."); return; }
        await ScanAudioAsync(gap.Start + (gap.End - gap.Start) / 2 - 6);
    }

    private async Task ScanAudioAsync(double? gapStart)
    {
        var token = TokenBox.Password;
        if (string.IsNullOrWhiteSpace(token)) { StatusText.Text = Localization.Translate("Enter your AudD token first."); return; }
        if (_session.Duration <= 0) { StatusText.Text = Localization.Translate("Read metadata to determine the set duration first."); return; }
        var requests = gapStart is null ? SetAudioRecognition.EstimateRequests(_session.Duration) : 1;
        var prompt = Localization.Format("Send this public link to AudD? Up to {0} audio chunks may be billed. Your token is used only for this session.", requests);
        if (MessageBox.Show(this, prompt, "AudD", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        await RunAsync(async cancellationToken =>
        {
            var results = await SetAudioRecognition.ScanAsync(_url, token, _session.Duration, gapStart, cancellationToken);
            _session.Tracks = Reconcile(_session.Tracks.Concat(results));
            Persist();
            StatusText.Text = Localization.Format("{0} audio matches found", results.Count);
        }, "Recognizing audio with AudD...");
    }

    private static List<SetTrack> Reconcile(IEnumerable<SetTrack> input)
    {
        var result = new List<SetTrack>();
        foreach (var track in input.OrderBy(x => x.Start))
        {
            if (!track.ManuallyEdited && result.Any(x => x.ManuallyEdited && Math.Abs(x.Start - track.Start) <= 15)) continue;
            var existing = result.FirstOrDefault(x => !x.ManuallyEdited && !track.ManuallyEdited &&
                (Math.Abs(x.Start - track.Start) <= (x.Sources.Contains("AudD audio") || track.Sources.Contains("AudD audio") ? 90 : 15) ||
                 x.Sources.Contains("AudD audio") && Math.Abs((x.End ?? x.Start) - track.Start) <= 90) &&
                string.Equals(x.Title.Trim(), track.Title.Trim(), StringComparison.OrdinalIgnoreCase) &&
                (string.IsNullOrWhiteSpace(x.Artist) || string.IsNullOrWhiteSpace(track.Artist) || string.Equals(x.Artist.Trim(), track.Artist.Trim(), StringComparison.OrdinalIgnoreCase)));
            if (existing is null) { result.Add(track); continue; }
            foreach (var source in track.Sources) if (!existing.Sources.Contains(source)) existing.Sources.Add(source);
            existing.End = Math.Max(existing.End ?? existing.Start, track.End ?? track.Start + 12);
            if (track.ProviderScore is { } score) existing.ProviderScore = Math.Max(existing.ProviderScore ?? 0, score);
            existing.AudioHits += track.AudioHits;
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
            for (var j = i + 1; j < result.Count && result[j].Start - result[i].Start < 12; j++)
                if (!result[i].ManuallyEdited && !result[j].ManuallyEdited &&
                    !string.Equals(result[i].Title, result[j].Title, StringComparison.OrdinalIgnoreCase))
                    result[i].NeedsReview = result[j].NeedsReview = true;
        return result;
    }

    private void Refresh()
    {
        SetTitle.Text = _session.Title;
        TracksList.ItemsSource = null;
        TracksList.ItemsSource = _session.Tracks;
        CoverageText.Text = _session.CoverageText;
        AudioNotice.Text = _session.Duration > 0
            ? Localization.Format("Public link sent only after confirmation. Initial scan: up to {0} chunks; a gap rescan: 1 chunk. AudD may charge per chunk.", SetAudioRecognition.EstimateRequests(_session.Duration))
            : Localization.Translate("Read metadata for an audio usage estimate. AudD requires a personal token.");
        if (_session.Duration > 43200)
        {
            AudioNotice.Text = Localization.Translate("Audio scan is limited to sets of 12 hours. Text tracklists remain available.");
            AudioButton.IsEnabled = GapButton.IsEnabled = false;
        }
        Timeline.Children.Clear();
        GapsText.Text = "";
        if (_session.Duration <= 0) return;
        var spans = KnownSpans();
        var position = 0.0;
        foreach (var span in spans)
        {
            if (span.Start > position) AddBar(position, span.Start, false);
            AddBar(Math.Max(position, span.Start), span.End, true);
            position = Math.Max(position, span.End);
        }
        if (position < _session.Duration) AddBar(position, _session.Duration, false);
        var gaps = Gaps();
        GapsText.Text = gaps.Count == 0 ? Localization.Translate("No unmapped gaps.") :
            Localization.Translate("Unknown intervals") + ": " + string.Join(" · ", gaps.Take(5).Select(x =>
                TimeSpan.FromSeconds(x.Start).ToString(@"h\:mm\:ss") + "–" + TimeSpan.FromSeconds(x.End).ToString(@"h\:mm\:ss"))) +
                (gaps.Count > 5 ? " …" : "");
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

    private void AddBar(double start, double end, bool known)
    {
        if (end <= start) return;
        var bar = new Border { Width = Math.Max(3, 850 * (end - start) / _session.Duration), Height = 25,
            Background = (Brush)FindResource(known ? "PrimaryBrush" : "HoverBrush"),
            BorderBrush = (Brush)FindResource("BorderBrush"), BorderThickness = new Thickness(1),
            ToolTip = (known ? Localization.Translate("Identified") : Localization.Translate("Unknown")) + ": " +
                TimeSpan.FromSeconds(start).ToString(@"hh\:mm\:ss") + "–" + TimeSpan.FromSeconds(end).ToString(@"hh\:mm\:ss"),
            Cursor = System.Windows.Input.Cursors.Hand };
        bar.MouseLeftButtonUp += (_, _) => OpenAtTime(start);
        Timeline.Children.Add(bar);
    }

    private void TrackSelected(object sender, SelectionChangedEventArgs e)
    {
        if (TracksList.SelectedItem is not SetTrack track) return;
        EditTime.Text = track.TimeText; EditArtist.Text = track.Artist; EditTitle.Text = track.Title;
        EvidenceText.Text = track.SourcesText + (track.Evidence.Length > 0 ? "\n" + track.Evidence : "");
    }
    private void SaveTrackClicked(object sender, RoutedEventArgs e)
    {
        if (!TryReadEditor(out var seconds)) return;
        if (TracksList.SelectedItem is not SetTrack track) { StatusText.Text = Localization.Translate("Select a track or add a new one."); return; }
        track.Start = seconds; track.End = null; track.Artist = EditArtist.Text.Trim(); track.Title = EditTitle.Text.Trim();
        track.ManuallyEdited = true; track.NeedsReview = false; if (!track.Sources.Contains("Manual review")) track.Sources.Add("Manual review");
        _session.Tracks = _session.Tracks.OrderBy(x => x.Start).ToList(); Persist(); Refresh();
    }
    private void AddTrackClicked(object sender, RoutedEventArgs e)
    {
        if (!TryReadEditor(out var seconds)) return;
        if (_session.Tracks.Count >= 2000) { StatusText.Text = Localization.Translate("Track limit reached."); return; }
        _session.Tracks.Add(new SetTrack { Start = seconds, Artist = EditArtist.Text.Trim(), Title = EditTitle.Text.Trim(), Sources = ["Manual review"], ManuallyEdited = true });
        _session.Tracks = _session.Tracks.OrderBy(x => x.Start).ToList(); Persist(); Refresh();
    }
    private void RemoveTrackClicked(object sender, RoutedEventArgs e)
    {
        if (TracksList.SelectedItem is not SetTrack track) return;
        _session.Tracks.Remove(track); Persist(); Refresh();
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
    private void OpenAtTimeClicked(object sender, RoutedEventArgs e)
    {
        if (TracksList.SelectedItem is not SetTrack track) return;
        OpenAtTime(track.Start);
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
    private void CopyClicked(object sender, RoutedEventArgs e)
    {
        try { Clipboard.SetText(TextExport()); StatusText.Text = Localization.Translate("Tracklist copied."); }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException or InvalidOperationException) { StatusText.Text = Localization.Translate("Clipboard unavailable."); }
    }
    private void ExportClicked(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Filter = "Text (*.txt)|*.txt|CSV (*.csv)|*.csv", FileName = "set-tracklist" };
        if (dialog.ShowDialog(this) != true) return;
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
    private void Persist()
    {
        try { SetSessionStore.Save(_session); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { StatusText.Text = Localization.Translate("Could not save this tracklist locally."); }
    }
    private void CancelClicked(object sender, RoutedEventArgs e) => _work?.Cancel();
    private void CloseClicked(object sender, RoutedEventArgs e) => Close();
    private void HeaderMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed && e.OriginalSource is not Button) DragMove();
    }
}
