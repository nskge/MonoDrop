using System.IO;
using System.Runtime.InteropServices;

namespace MonoDrop;

internal static class DownloadsFolder
{
    private static readonly Guid FolderId = new("374DE290-123F-4565-9164-39C4925E467B");

    internal static string LegacyPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");

    internal static string GetPath()
    {
        const int rpcChangedMode = unchecked((int)0x80010106);
        var initialized = CoInitializeEx(IntPtr.Zero, 0);
        try
        {
            if (initialized < 0 && initialized != rpcChangedMode) return LegacyPath;
            var id = FolderId;
            var result = SHGetKnownFolderPath(in id, 0, IntPtr.Zero, out var pointer);
            try
            {
                if (result == 0 && pointer != IntPtr.Zero)
                {
                    var path = Marshal.PtrToStringUni(pointer);
                    if (!string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path))
                        return Path.GetFullPath(path);
                }
            }
            finally
            {
                if (pointer != IntPtr.Zero) Marshal.FreeCoTaskMem(pointer);
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or ArgumentException or IOException)
        {
            // A manually selected folder remains available if Windows cannot resolve Downloads.
        }
        finally
        {
            if (initialized is 0 or 1) CoUninitialize();
        }
        return LegacyPath;
    }

    internal static bool SamePath(string? first, string? second)
    {
        if (string.IsNullOrWhiteSpace(first) || string.IsNullOrWhiteSpace(second)) return false;
        try
        {
            return string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(first)),
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(second)), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException) { return false; }
    }

    [DllImport("ole32.dll")]
    private static extern int CoInitializeEx(IntPtr reserved, uint coInit);

    [DllImport("ole32.dll")]
    private static extern void CoUninitialize();

    [DllImport("shell32.dll", ExactSpelling = true)]
    private static extern int SHGetKnownFolderPath(in Guid folderId, uint flags, IntPtr token, out IntPtr path);
}
