using System.Diagnostics;
using System.IO;
using System.Text;

namespace MonoDrop;

public sealed class ProcessRunner
{
    private readonly string _executable;

    public ProcessRunner(string executable) => _executable = executable;

    public async Task<string> CaptureJsonAsync(IReadOnlyList<string> arguments, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        linked.CancelAfter(timeout);
        using var process = CreateProcess(arguments);
        process.Start();
        using var registration = linked.Token.Register(() => Kill(process));
        try
        {
            var stdout = ReadLimitedAsync(process.StandardOutput, 24 * 1024 * 1024, linked.Token);
            var stderr = ReadLimitedAsync(process.StandardError, 64 * 1024, linked.Token);
            var exit = process.WaitForExitAsync(linked.Token);
            var first = await Task.WhenAny(stdout, stderr, exit);
            if (first.IsFaulted) { Kill(process); await first; }
            await Task.WhenAll(stdout, stderr, exit);
            if (process.ExitCode != 0)
                throw new InvalidOperationException(SafeUrl.RedactInline(LastLine(await stderr) ?? "O yt-dlp não conseguiu analisar o link."));
            return await stdout;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            Kill(process);
            throw new TimeoutException("A análise excedeu o tempo limite.");
        }
        catch
        {
            Kill(process);
            throw;
        }
    }

    public async Task<int> RunLinesAsync(IReadOnlyList<string> arguments, Action<string> onLine, CancellationToken cancellationToken)
    {
        using var process = CreateProcess(arguments);
        process.Start();
        using var registration = cancellationToken.Register(() => Kill(process));
        try
        {
            var stdout = ReadLinesAsync(process.StandardOutput, onLine);
            var stderr = ReadLinesAsync(process.StandardError, onLine);
            var exit = process.WaitForExitAsync(cancellationToken);
            var first = await Task.WhenAny(stdout, stderr, exit);
            if (first.IsFaulted) { Kill(process); await first; }
            await Task.WhenAll(stdout, stderr, exit);
            cancellationToken.ThrowIfCancellationRequested();
            return process.ExitCode;
        }
        catch
        {
            Kill(process);
            throw;
        }
    }

    private Process CreateProcess(IReadOnlyList<string> arguments)
    {
        var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = _executable,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            }
        };
        foreach (var argument in arguments) process.StartInfo.ArgumentList.Add(argument);
        return process;
    }

    private static async Task<string> ReadLimitedAsync(StreamReader reader, int maxChars, CancellationToken token)
    {
        var buffer = new char[8192];
        var text = new StringBuilder();
        while (true)
        {
            var count = await reader.ReadAsync(buffer.AsMemory(), token);
            if (count == 0) return text.ToString();
            if (text.Length + count > maxChars) throw new InvalidDataException("Metadados maiores que o limite seguro de análise.");
            text.Append(buffer, 0, count);
        }
    }

    private static async Task ReadLinesAsync(StreamReader reader, Action<string> onLine)
    {
        while (await reader.ReadLineAsync() is { } line) onLine(line);
    }

    private static string? LastLine(string text) => text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).LastOrDefault()?.Trim();

    private static void Kill(Process process)
    {
        try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
        catch (InvalidOperationException) { }
        catch (System.ComponentModel.Win32Exception) { }
    }
}
