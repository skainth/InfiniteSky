using System.Text.Json;
using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Models;

namespace InfiniteSky.Core.Services.Providers;

/// <summary>
/// Cover Art Archive album art provider (zero-auth, uses MusicBrainz Release ID or Release Group ID).
/// </summary>
public sealed class CoverArtArchiveProvider : IAlbumArtProvider
{
    private const string BaseUrl = "https://coverartarchive.org";
    private readonly RateLimitedHttpHelper _http;

    public CoverArtArchiveProvider(RateLimitedHttpHelper http)
    {
        _http = http;
    }

    public string ProviderId => "coverartarchive";
    public string DisplayName => "Cover Art Archive";
    public bool RequiresApiKey => false;

    public async Task<List<AlbumArtCandidate>> SearchArtAsync(AlbumArtQuery query, CancellationToken ct = default)
    {
        var results = new List<AlbumArtCandidate>();
        var urlsToTry = new List<string>();

        if (!string.IsNullOrWhiteSpace(query.MusicBrainzReleaseId))
        {
            urlsToTry.Add($"{BaseUrl}/release/{Uri.EscapeDataString(query.MusicBrainzReleaseId.Trim())}");
        }

        if (!string.IsNullOrWhiteSpace(query.MusicBrainzReleaseGroupId))
        {
            urlsToTry.Add($"{BaseUrl}/release-group/{Uri.EscapeDataString(query.MusicBrainzReleaseGroupId.Trim())}");
        }

        if (urlsToTry.Count == 0)
        {
            return results;
        }

        var seenUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var endpoint in urlsToTry)
        {
            var (ok, _, body) = await _http.GetStringAsync(endpoint, rateLimitMusicBrainz: false, ct: ct)
                .ConfigureAwait(false);
            if (!ok || string.IsNullOrWhiteSpace(body))
            {
                continue;
            }

            try
            {
                using var doc = JsonDocument.Parse(body);
                if (!doc.RootElement.TryGetProperty("images", out var images) ||
                    images.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                // Prefer front covers first
                var orderedImages = images.EnumerateArray()
                    .OrderByDescending(img => img.TryGetProperty("front", out var f) && f.ValueKind == JsonValueKind.True)
                    .Take(4)
                    .ToList();

                foreach (var img in orderedImages)
                {
                    var fullUrl = GetString(img, "image");
                    if (string.IsNullOrWhiteSpace(fullUrl) || !seenUrls.Add(fullUrl))
                    {
                        continue;
                    }

                    string? thumbUrl = null;
                    int estimatedWidth = 0;
                    int estimatedHeight = 0;

                    if (img.TryGetProperty("thumbnails", out var thumbs) && thumbs.ValueKind == JsonValueKind.Object)
                    {
                        thumbUrl = GetString(thumbs, "500")
                            ?? GetString(thumbs, "large")
                            ?? GetString(thumbs, "250")
                            ?? GetString(thumbs, "small");

                        if (GetString(thumbs, "1200") != null)
                        {
                            estimatedWidth = 1200;
                            estimatedHeight = 1200;
                        }
                        else if (GetString(thumbs, "500") != null)
                        {
                            estimatedWidth = 500;
                            estimatedHeight = 500;
                        }
                    }

                    var (contentLength, contentType) = await _http.ProbeHeadAsync(fullUrl, ct).ConfigureAwait(false);
                    var (format, mimeType) = ResolveFormat(contentType, fullUrl);

                    results.Add(new AlbumArtCandidate
                    {
                        ProviderName = DisplayName,
                        ImageUrl = fullUrl,
                        ThumbnailUrl = thumbUrl ?? fullUrl,
                        Width = estimatedWidth,
                        Height = estimatedHeight,
                        FileSizeBytes = contentLength,
                        Format = format,
                        MimeType = mimeType,
                        ProviderPriority = 1
                    });
                }
            }
            catch
            {
                // Continue with any parsed results.
            }

            if (results.Count > 0)
            {
                break;
            }
        }

        return results;
    }

    public async Task<(bool Success, string Message)> TestConnectionAsync(CancellationToken ct = default)
    {
        try
        {
            // Well-known release (Queen - A Night at the Opera)
            var url = $"{BaseUrl}/release-group/7f99e3c6-5c5c-3e05-9f88-1c35b8a42731";
            using var response = await _http.SendAsync(
                () => new HttpRequestMessage(HttpMethod.Head, url),
                rateLimitMusicBrainz: false,
                ct: ct).ConfigureAwait(false);

            // Cover Art Archive returns 200 or 404 when reachable; network/5xx indicates outage
            if ((int)response.StatusCode < 500)
            {
                return (true, "Connected to Cover Art Archive.");
            }

            return (false, $"Cover Art Archive returned HTTP {(int)response.StatusCode}.");
        }
        catch (Exception ex)
        {
            return (false, $"Connection failed: {ex.Message}");
        }
    }

    internal static (string Format, string MimeType) ResolveFormat(string? contentType, string url)
    {
        if (!string.IsNullOrWhiteSpace(contentType))
        {
            if (contentType.Contains("png", StringComparison.OrdinalIgnoreCase))
                return ("PNG", "image/png");
            if (contentType.Contains("webp", StringComparison.OrdinalIgnoreCase))
                return ("WEBP", "image/webp");
            if (contentType.Contains("jpeg", StringComparison.OrdinalIgnoreCase) ||
                contentType.Contains("jpg", StringComparison.OrdinalIgnoreCase))
                return ("JPG", "image/jpeg");
        }

        if (url.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            return ("PNG", "image/png");
        if (url.EndsWith(".webp", StringComparison.OrdinalIgnoreCase))
            return ("WEBP", "image/webp");

        return ("JPG", "image/jpeg");
    }

    private static string? GetString(JsonElement el, string prop)
    {
        return el.TryGetProperty(prop, out var p) && p.ValueKind == JsonValueKind.String
            ? p.GetString()
            : null;
    }
}
