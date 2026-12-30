using System.Net;
using System.Text;

namespace InfiniteSky.Core.Services.Security;

/// <summary>
/// Centralizes HTTPS-only validation, trusted provider URL upgrading, SSRF-safe public IP
/// resolution/redirect handling, and bounded HTTP response reads.
/// </summary>
public static class UrlSecurityHelper
{
    public const long DefaultMaxTextResponseBytes = 10L * 1024 * 1024;   // 10 MB
    public const long DefaultMaxImageResponseBytes = 25L * 1024 * 1024;  // 25 MB

    private static readonly string[] TrustedExactHosts =
    {
        "coverartarchive.org",
        "lastfm.freetls.fastly.net"
    };

    private static readonly string[] TrustedSuffixHosts =
    {
        ".archive.org",
        ".mzstatic.com",
        ".dzcdn.net",
        ".discogs.com",
        ".discogs-cdn.com"
    };

    /// <summary>
    /// Validates that <paramref name="url"/> is an absolute HTTPS URL with a valid host and no embedded userinfo.
    /// </summary>
    public static bool IsSafeHttpsUrl(string? url, out Uri? uri)
    {
        uri = null;
        if (string.IsNullOrWhiteSpace(url))
            return false;

        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var parsed))
            return false;

        if (!string.Equals(parsed.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            return false;

        if (string.IsNullOrWhiteSpace(parsed.DnsSafeHost))
            return false;

        if (!string.IsNullOrEmpty(parsed.UserInfo))
            return false;

        uri = parsed;
        return true;
    }

    /// <summary>
    /// Accepts an already-valid HTTPS URL, or upgrades an HTTP URL belonging to a known
    /// cover-art CDN host to HTTPS. Rejects all other HTTP or non-HTTPS URLs.
    /// </summary>
    public static bool TryUpgradeTrustedProviderUrl(string? url, out string? httpsUrl)
    {
        httpsUrl = null;
        if (string.IsNullOrWhiteSpace(url))
            return false;

        var trimmed = url.Trim();
        if (IsSafeHttpsUrl(trimmed, out var safeUri) && safeUri != null)
        {
            httpsUrl = safeUri.AbsoluteUri;
            return true;
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var parsed))
            return false;

        if (!string.Equals(parsed.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase))
            return false;

        if (string.IsNullOrWhiteSpace(parsed.DnsSafeHost) || !string.IsNullOrEmpty(parsed.UserInfo))
            return false;

        if (!IsTrustedProviderHost(parsed.DnsSafeHost))
            return false;

        var builder = new UriBuilder(parsed)
        {
            Scheme = Uri.UriSchemeHttps,
            Port = parsed.IsDefaultPort ? -1 : parsed.Port
        };

        if (!IsSafeHttpsUrl(builder.Uri.AbsoluteUri, out var upgraded) || upgraded == null)
            return false;

        httpsUrl = upgraded.AbsoluteUri;
        return true;
    }

    public static bool IsTrustedProviderHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host))
            return false;

        var normalized = host.Trim().TrimEnd('.').ToLowerInvariant();
        foreach (var exact in TrustedExactHosts)
        {
            if (string.Equals(normalized, exact, StringComparison.Ordinal))
                return true;
        }

        foreach (var suffix in TrustedSuffixHosts)
        {
            if (normalized.EndsWith(suffix, StringComparison.Ordinal) && normalized.Length > suffix.Length)
                return true;
        }

        return false;
    }

    /// <summary>
    /// Validates that <paramref name="uri"/> is an HTTPS URL whose host is not local/internal and
    /// resolves exclusively to public, globally routable IP addresses.
    /// </summary>
    public static async Task<bool> IsSafePublicHttpsUrlAsync(Uri? uri, CancellationToken ct = default)
    {
        if (uri == null || !uri.IsAbsoluteUri)
            return false;

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            return false;

        if (!string.IsNullOrEmpty(uri.UserInfo))
            return false;

        var host = uri.DnsSafeHost?.Trim().TrimEnd('.').ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(host))
            return false;

        if (IsDisallowedHostname(host))
            return false;

        if (IPAddress.TryParse(host, out var literalIp))
            return !IsDisallowedIpAddress(literalIp);

        IPAddress[] addresses;
        try
        {
            addresses = await Dns.GetHostAddressesAsync(host, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return false;
        }

        if (addresses.Length == 0)
            return false;

        foreach (var ip in addresses)
        {
            if (IsDisallowedIpAddress(ip))
                return false;
        }

        return true;
    }

    public static bool IsDisallowedIpAddress(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6)
            return IsDisallowedIpAddress(ip.MapToIPv4());

        if (IPAddress.IsLoopback(ip))
            return true;

        if (ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any) ||
            ip.Equals(IPAddress.None) || ip.Equals(IPAddress.IPv6None))
            return true;

        var bytes = ip.GetAddressBytes();
        if (bytes.Length == 4)
        {
            byte b0 = bytes[0];
            byte b1 = bytes[1];

            // 0.0.0.0/8 ("this host")
            if (b0 == 0) return true;
            // 10.0.0.0/8 (RFC1918)
            if (b0 == 10) return true;
            // 100.64.0.0/10 (CGNAT)
            if (b0 == 100 && b1 >= 64 && b1 <= 127) return true;
            // 127.0.0.0/8 (loopback)
            if (b0 == 127) return true;
            // 169.254.0.0/16 (link-local / cloud metadata)
            if (b0 == 169 && b1 == 254) return true;
            // 172.16.0.0/12 (RFC1918)
            if (b0 == 172 && b1 >= 16 && b1 <= 31) return true;
            // 192.0.0.0/24 (IETF protocol assignments)
            if (b0 == 192 && b1 == 0 && bytes[2] == 0) return true;
            // 192.168.0.0/16 (RFC1918)
            if (b0 == 192 && b1 == 168) return true;
            // 198.18.0.0/15 (benchmarking)
            if (b0 == 198 && (b1 == 18 || b1 == 19)) return true;
            // 224.0.0.0/4 (multicast) & 240.0.0.0/4 (reserved)
            if (b0 >= 224) return true;

            return false;
        }

        if (bytes.Length == 16)
        {
            if (ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6Multicast || ip.IsIPv6Teredo)
                return true;

            // fc00::/7 (Unique Local Address)
            if ((bytes[0] & 0xFE) == 0xFC)
                return true;

            // fe80::/10 (Link-local)
            if (bytes[0] == 0xFE && (bytes[1] & 0xC0) == 0x80)
                return true;

            return false;
        }

        return true;
    }

    public static async Task<byte[]> ReadBoundedBytesAsync(
        HttpContent content,
        long maxBytes,
        CancellationToken ct = default)
    {
        if (content.Headers.ContentLength is long contentLen && contentLen > maxBytes)
            throw new InvalidOperationException($"Response exceeds maximum allowed size ({maxBytes / (1024 * 1024)} MB).");

        await using var stream = await content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var ms = new MemoryStream();
        var buffer = new byte[81920];
        long totalRead = 0;

        int read;
        while ((read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            totalRead += read;
            if (totalRead > maxBytes)
                throw new InvalidOperationException($"Response exceeds maximum allowed size ({maxBytes / (1024 * 1024)} MB).");

            ms.Write(buffer, 0, read);
        }

        return ms.ToArray();
    }

    public static async Task<string> ReadBoundedStringAsync(
        HttpContent content,
        long maxBytes,
        CancellationToken ct = default)
    {
        var bytes = await ReadBoundedBytesAsync(content, maxBytes, ct).ConfigureAwait(false);
        var charset = content.Headers.ContentType?.CharSet;
        if (!string.IsNullOrWhiteSpace(charset))
        {
            try
            {
                var encoding = Encoding.GetEncoding(charset.Trim('"'));
                return encoding.GetString(bytes);
            }
            catch
            {
                // Fall back to UTF-8 if server sent an invalid charset.
            }
        }

        return Encoding.UTF8.GetString(bytes);
    }

    /// <summary>
    /// Downloads bytes from a validated public HTTPS URL using a client configured with AllowAutoRedirect=false.
    /// Every redirect hop (up to <paramref name="maxRedirects"/>) is re-validated to block HTTPS downgrades
    /// and redirects to private/loopback/link-local addresses.
    /// </summary>
    public static async Task<(bool Success, HttpStatusCode StatusCode, byte[]? Bytes, string? Error)>
        DownloadPublicHttpsBytesAsync(
            HttpClient noRedirectClient,
            Uri initialUri,
            long maxBytes,
            int maxRedirects = 3,
            Action<HttpRequestMessage>? configureRequest = null,
            CancellationToken ct = default)
    {
        var currentUri = initialUri;
        for (int hop = 0; hop <= maxRedirects; hop++)
        {
            ct.ThrowIfCancellationRequested();

            if (!await IsSafePublicHttpsUrlAsync(currentUri, ct).ConfigureAwait(false))
            {
                return (false, HttpStatusCode.BadRequest, null, "URL must use HTTPS and point to a public host.");
            }

            using var req = new HttpRequestMessage(HttpMethod.Get, currentUri);
            configureRequest?.Invoke(req);

            using var resp = await noRedirectClient
                .SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct)
                .ConfigureAwait(false);

            if (IsRedirectStatusCode(resp.StatusCode))
            {
                if (hop == maxRedirects)
                    return (false, resp.StatusCode, null, "Too many redirects while downloading image.");

                var location = resp.Headers.Location;
                if (location == null)
                    return (false, resp.StatusCode, null, "Redirect response missing Location header.");

                var nextUri = location.IsAbsoluteUri ? location : new Uri(currentUri, location);
                if (!string.Equals(nextUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
                    return (false, resp.StatusCode, null, "Blocked redirect to non-HTTPS URL.");

                currentUri = nextUri;
                continue;
            }

            if (!resp.IsSuccessStatusCode)
            {
                return (false, resp.StatusCode, null, $"Download failed (HTTP {(int)resp.StatusCode}).");
            }

            try
            {
                var bytes = await ReadBoundedBytesAsync(resp.Content, maxBytes, ct).ConfigureAwait(false);
                return (true, resp.StatusCode, bytes, null);
            }
            catch (InvalidOperationException ex)
            {
                return (false, resp.StatusCode, null, ex.Message);
            }
        }

        return (false, HttpStatusCode.BadGateway, null, "Too many redirects while downloading image.");
    }

    public static bool IsRedirectStatusCode(HttpStatusCode statusCode) =>
        statusCode is HttpStatusCode.MovedPermanently
            or HttpStatusCode.Found
            or HttpStatusCode.SeeOther
            or HttpStatusCode.TemporaryRedirect
            or HttpStatusCode.PermanentRedirect;

    private static bool IsDisallowedHostname(string normalizedHost) =>
        normalizedHost == "localhost" ||
        normalizedHost.EndsWith(".localhost", StringComparison.Ordinal) ||
        normalizedHost.EndsWith(".local", StringComparison.Ordinal) ||
        normalizedHost.EndsWith(".internal", StringComparison.Ordinal);
}
