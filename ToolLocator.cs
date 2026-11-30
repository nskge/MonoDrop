using System.IO;

namespace MonoDrop;

public static class ToolLocator
{
    public static string? Find(string executable)
    {
        var appDirectory = AppContext.BaseDirectory;
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        var candidates = new[] { appDirectory, desktop }
            .Concat((Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator));
        foreach (var directory in candidates)
        {
            if (string.IsNullOrWhiteSpace(directory)) continue;
            try
            {
                var path = Path.Combine(directory.Trim('"'), executable);
                if (File.Exists(path)) return path;
            }
            catch (ArgumentException) { }
        }
        return null;
    }
}
