using System.Text.Json;
using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Models;

namespace InfiniteSky.Core.Services.Providers;

/// <summary>
/// Discogs album art provider (uses Personal Access Token from ISecureKeyStore).
/// </summary>
public sealed class DiscogsProvider : IAlbumArtProvider
{
    private const string BaseUrl = "https://api.discogs.com";
    private readonly RateLimitedHttpHelper _http;
    private readonly ISecureKeyStore _keyStore;

    public DiscogsProvider(RateLimitedHttpHelper http, ISecureKeyStore keyStore)
    {
        _http = http;
        _keyStore = keyStore;
    }

    public string ProviderId => "discogs";
    public string DisplayName => "Discogs";
    public bool RequiresApiKey => true;

    public async Task<List<AlbumArtCandidate>> SearchArtAsync(AlbumArtQuery query, CancellationToken ct = default)
    {
        var results = new List<AlbumArtCandidate>();
        var token = await _keyStore.GetKeyAsync(ProviderId).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(token))
        {
            return results;
        }

        var queryParams = new List<string> { "type=release", "per_page=8" };
        if (!string.IsNullOrWhiteSpace(query.Artist))
            queryParams.Add($"artist={Uri.EscapeDataString(query.Artist.Trim())}");
        if (!string.IsNullOrWhiteSpace(query.Album))
            queryParams.Add($"release_title={Uri.EscapeDataString(query.Album.Trim())}");
        else if (!string.IsNullOrWhiteSpace(query.Title))
            queryParams.Add($"track={Uri.EscapeDataString(query.Title.Trim())}");

        var url = $"{BaseUrl}/database/search?{string.Join("&", queryParams)}";
        var (ok, _, body) = await _http.GetStringAsync(
            url,
            rateLimitMusicBrainz: false,
            configureRequest: req => req.Headers.TryAddWithoutValidation("Authorization", $"Discogs token={token.Trim()}"),
            ct: ct).ConfigureAwait(false);

        if (!ok || string.IsNullOrWhiteSpace(body))
        {
            return results;
        }

        var seenUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            using var doc = JsonDocument.Parse(body);
            if (!doc.RootElement.TryGetProperty("results", out var items) || items.ValueKind != JsonValueKind.Array)
            {
                return results;
            }

            foreach (var item in items.EnumerateArray())
            {
                var coverUrl = GetString(item, "cover_image");
                var thumbUrl = GetString(item, "thumb") ?? coverUrl;

                if (string.IsNullOrWhiteSpace(coverUrl) ||
                    coverUrl.Contains("spacer.gif", StringComparison.OrdinalIgnoreCase) ||
                    !seenUrls.Add(coverUrl))
                {
                    continue;
                }

                var (contentLength, contentType) = await _http.ProbeHeadAsync(coverUrl, ct).ConfigureAwait(false);
                var (format, mimeType) = CoverArtArchiveProvider.ResolveFormat(contentType, coverUrl);

                results.Add(new AlbumArtCandidate
                {
                    ProviderName = DisplayName,
                    ImageUrl = coverUrl,
                    ThumbnailUrl = thumbUrl ?? coverUrl,
                    Width = 600,
                    Height = 600,
                    FileSizeBytes = contentLength,
                    Format = format,
                    MimeType = mimeType,
                    ProviderPriority = 4
                });

                if (results.Count >= 4)
                {
                    break;
                }
            }
        }
        catch
        {
            // Return whatever parsed cleanly.
        }

        return results;
    }

    public async Task<(bool Success, string Message)> TestConnectionAsync(CancellationToken ct = default)
    {
        var token = await _keyStore.GetKeyAsync(ProviderId).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(token))
        {
            return (false, "Discogs personal access token is not set.");
        }

        try
        {
            var url = $"{BaseUrl}/oauth/identity";
            var (success, statusCode, _) = await _http.GetStringAsync(
                url,
                rateLimitMusicBrainz: false,
                configureRequest: req => req.Headers.TryAddWithoutValidation("Authorization", $"Discogs token={token.Trim()}"),
                ct: ct).ConfigureAwait(false);

            return success
                ? (true, "Discogs personal access token is valid.")
                : (false, $"Discogs returned HTTP {(int)statusCode} ({statusCode}).");
        }
        catch (Exception ex)
        {
            return (false, $"Connection failed: {ex.Message}");
        }
    }

    private static string? GetString(JsonElement el, string prop)
    {
        return el.TryGetProperty(prop, out var p) && p.ValueKind == JsonValueKind.String
            ? p.GetString()
            : null;
    }
}
