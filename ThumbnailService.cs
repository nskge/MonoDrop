using System.IO;
using System.Net;
using System.Net.Http;
using System.Windows.Media.Imaging;

namespace MonoDrop;

public sealed class ThumbnailService : IDisposable
{
    private const int MaxBytes = 4 * 1024 * 1024;
    private readonly HttpClient _client = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
    {
        Timeout = TimeSpan.FromSeconds(10)
    };
    private readonly SemaphoreSlim _gate = new(4);
    private readonly Dictionary<string, BitmapSource> _cache = new(StringComparer.Ordinal);
    private readonly Queue<string> _order = new();
    private readonly object _sync = new();

    public async Task<BitmapSource?> FirstAvailableAsync(IEnumerable<string> candidates, CancellationToken token)
    {
        foreach (var candidate in candidates.Take(12))
        {
            var bitmap = await GetAsync(candidate, token);
            if (bitmap is not null) return bitmap;
        }
        return null;
    }

    public async Task<BitmapSource?> GetAsync(string url, CancellationToken token)
    {
        Uri uri;
        try { uri = SafeUrl.Parse(url); }
        catch (ArgumentException) { return null; }
        var cacheKey = uri.AbsoluteUri;
        lock (_sync) if (_cache.TryGetValue(cacheKey, out var cached)) return cached;
        await _gate.WaitAsync(token);
        try
        {
            lock (_sync) if (_cache.TryGetValue(cacheKey, out var cached)) return cached;
            for (var redirects = 0; redirects < 4; redirects++)
            {
                await SafeUrl.EnsurePublicHostAsync(uri, token);
                using var response = await _client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, token);
                if ((int)response.StatusCode is >= 300 and < 400)
                {
                    if (response.Headers.Location is not { } location) return null;
                    uri = SafeUrl.Parse(new Uri(uri, location).AbsoluteUri);
                    continue;
                }
                if (response.StatusCode != HttpStatusCode.OK ||
                    response.Content.Headers.ContentLength is > MaxBytes ||
                    response.Content.Headers.ContentType?.MediaType?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) != true)
                    return null;
                await using var input = await response.Content.ReadAsStreamAsync(token);
                using var memory = new MemoryStream();
                var buffer = new byte[32 * 1024];
                while (true)
                {
                    var count = await input.ReadAsync(buffer, token);
                    if (count == 0) break;
                    if (memory.Length + count > MaxBytes) return null;
                    memory.Write(buffer, 0, count);
                }
                var bytes = memory.ToArray();
                var bitmap = await Task.Run(() => Decode(bytes), token);
                if (bitmap is null) return null;
                lock (_sync)
                {
                    _cache[cacheKey] = bitmap;
                    _order.Enqueue(cacheKey);
                    while (_order.Count > 40) _cache.Remove(_order.Dequeue());
                }
                return bitmap;
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or NotSupportedException or ArgumentException or InvalidOperationException or ObjectDisposedException or TimeoutException or System.Runtime.InteropServices.COMException)
        {
            return null;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return null; }
        finally { _gate.Release(); }
        return null;
    }

    private static BitmapSource? Decode(byte[] bytes)
    {
        try
        {
            using var stream = new MemoryStream(bytes);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 384;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or FileFormatException or IOException)
        {
            return null;
        }
    }

    public void Dispose()
    {
        _client.Dispose();
    }
}
