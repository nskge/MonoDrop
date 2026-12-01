using System;
using System.IO;

namespace MonoDrop;

/// <summary>Removes stale temporary files left by older builds that supported cookie imports.</summary>
internal static class LegacyCookieArtifactCleanup
{
    public static void CleanupStaleLeases()
    {
        var root = Path.Combine(Path.GetTempPath(), "MonoDrop", "CookieSessions");
        try
        {
            if (!Directory.Exists(root)) return;
            foreach (var file in Directory.EnumerateFiles(root, "monodrop-cookies-*.txt", SearchOption.TopDirectoryOnly))
            {
                try
                {
                    if (DateTime.UtcNow - File.GetLastWriteTimeUtc(file) > TimeSpan.FromHours(24))
                        File.Delete(file);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
