using System.IO;

namespace MonoDrop;

public static class DownloadOutputResolver
{
    private static readonly HashSet<string> MediaExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".m4a", ".aac", ".opus", ".ogg", ".flac", ".wav",
        ".mp4", ".mkv", ".webm", ".mov", ".avi", ".gif", ".aiff", ".aif"
    };

    public static bool IsMediaFile(string path) => MediaExtensions.Contains(Path.GetExtension(path));

    public static IReadOnlySet<string>? Snapshot(string outputDirectory)
    {
        try
        {
            var root = Path.GetFullPath(outputDirectory);
            return Directory.Exists(root)
                ? Directory.EnumerateFiles(root).Where(IsMediaFile).ToHashSet(StringComparer.OrdinalIgnoreCase)
                : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    public static string? Resolve(string outputDirectory, IEnumerable<string> reportedPaths, IReadOnlySet<string>? before)
    {
        try
        {
            var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(outputDirectory));
            var prefix = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
            foreach (var reported in reportedPaths.Reverse())
            {
                try
                {
                    var candidate = reported.Trim().Trim('"');
                    var full = Path.GetFullPath(Path.IsPathFullyQualified(candidate) ? candidate : Path.Combine(root, candidate));
                    if (full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && IsMediaFile(full) && File.Exists(full))
                        return full;
                }
                catch (ArgumentException) { }
            }

            if (before is null || !Directory.Exists(root)) return null;
            var newFiles = Directory.EnumerateFiles(root)
                .Where(IsMediaFile)
                .Where(path => !before.Contains(path))
                .Take(2)
                .ToArray();
            return newFiles.Length == 1 ? newFiles[0] : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }
}
