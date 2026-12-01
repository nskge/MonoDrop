namespace MonoDrop;

public sealed record HistoryEntry(string Title, string DisplayUrl, string Result, DownloadJob? Job = null);
