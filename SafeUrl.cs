using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace MonoDrop;

/// <summary>Conservative validation for URLs supplied to yt-dlp and thumbnail requests.</summary>
public static class SafeUrl
{
    public const int MaxLength = 4096;

    public static Uri Parse(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > MaxLength ||
            !Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("http" or "https") ||
            string.IsNullOrWhiteSpace(uri.Host) ||
            !string.IsNullOrEmpty(uri.UserInfo))
            throw new ArgumentException("Use um link HTTP ou HTTPS válido, sem credenciais embutidas.");

        var host = uri.IdnHost.TrimEnd('.');
        if (uri.IsLoopback || host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
            host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase) ||
            host.EndsWith(".local", StringComparison.OrdinalIgnoreCase) ||
            (IPAddress.TryParse(host, out var ip) && !IsPublicAddress(ip)))
            throw new ArgumentException("Endereços locais ou privados não são aceitos.");

        return uri;
    }

    public static bool IsSpotifyMusic(Uri uri)
    {
        var host = uri.IdnHost;
        if (!(host.Equals("spotify.com", StringComparison.OrdinalIgnoreCase) ||
              host.EndsWith(".spotify.com", StringComparison.OrdinalIgnoreCase))) return false;
        var parts = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts.Any(part => part.Equals("track", StringComparison.OrdinalIgnoreCase) ||
                                 part.Equals("album", StringComparison.OrdinalIgnoreCase) ||
                                 part.Equals("playlist", StringComparison.OrdinalIgnoreCase));
    }

    public static string Redact(string value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)) return "[link]";
        return $"{uri.Scheme}://{uri.Host}{uri.AbsolutePath}";
    }

    private static readonly Regex UrlPattern = new(@"https?://[^\s\]<>\""']+", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static string RedactInline(string text) => UrlPattern.Replace(text, match => Redact(match.Value.TrimEnd('.', ',', ')')));

    public static async Task EnsurePublicHostAsync(Uri uri, CancellationToken token)
    {
        if (IPAddress.TryParse(uri.IdnHost, out var literal))
        {
            if (!IsPublicAddress(literal)) throw new ArgumentException("O endereço não é público.");
            return;
        }
        IPAddress[] addresses;
        try { addresses = await Dns.GetHostAddressesAsync(uri.IdnHost, token); }
        catch (SocketException) { throw new InvalidOperationException("Não foi possível resolver o endereço do servidor."); }
        if (addresses.Length == 0 || addresses.Any(address => !IsPublicAddress(address)))
            throw new ArgumentException("O servidor aponta para um endereço local ou privado.");
    }

    private static bool IsPublicAddress(IPAddress ip)
    {
        if (IPAddress.IsLoopback(ip)) return false;
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
        {
            var b = ip.GetAddressBytes();
            return !ip.IsIPv6LinkLocal && !ip.IsIPv6SiteLocal && !ip.IsIPv6Multicast &&
                   (b[0] & 0xFE) != 0xFC && !ip.Equals(IPAddress.IPv6Any) &&
                   !ip.Equals(IPAddress.IPv6None);
        }
        if (ip.AddressFamily != AddressFamily.InterNetwork) return false;
        var v = ip.GetAddressBytes();
        return v[0] is not (0 or 10 or 127) && v[0] < 224 &&
               !(v[0] == 169 && v[1] == 254) &&
               !(v[0] == 172 && v[1] is >= 16 and <= 31) &&
               !(v[0] == 192 && v[1] == 168) &&
               !(v[0] == 100 && v[1] is >= 64 and <= 127) &&
               !(v[0] == 198 && v[1] is 18 or 19);
    }
}
