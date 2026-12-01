using System.IO;

namespace MonoDrop;

public static class DownloadFileActions
{
    private static readonly HashSet<string> MediaExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".m4a", ".aac", ".opus", ".ogg", ".flac", ".wav",
        ".mp4", ".mkv", ".webm", ".mov", ".avi", ".gif"
    };

    /// <summary>Deletes only a completed media file inside the output folder chosen for its job.</summary>
    public static void DeleteCompleted(DownloadJob job)
    {
        if (job.State != DownloadState.Completed || job.OutputPath is null)
            throw new InvalidOperationException("Este download não possui arquivo concluído para excluir.");

        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(job.Options.OutputDirectory));
        var rootPrefix = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
        var path = Path.GetFullPath(job.OutputPath);
        if (!path.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase) ||
            !MediaExtensions.Contains(Path.GetExtension(path)))
            throw new InvalidOperationException("O arquivo não pertence à pasta de saída deste download.");

        var parent = Path.GetDirectoryName(path);
        while (parent is not null && !string.Equals(parent, root, StringComparison.OrdinalIgnoreCase))
        {
            if ((File.GetAttributes(parent) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException("A pasta do arquivo contém um redirecionamento não permitido.");
            parent = Path.GetDirectoryName(parent);
        }
        if (parent is null || (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidOperationException("Não foi possível validar o arquivo para exclusão.");

        File.Delete(path);
    }
}
