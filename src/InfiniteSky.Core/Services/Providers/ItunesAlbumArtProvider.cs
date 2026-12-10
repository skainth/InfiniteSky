using System.Text.Json;
using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Models;

namespace InfiniteSky.Core.Services.Providers;

/// <summary>
/// iTunes Search API album art provider (zero-auth, upgrades artworkUrl100 to 1200x1200 high-res cover).
/// </summary>
public sealed class ItunesAlbumArtProvider : IAlbumArtProvider
{
    private const string SearchUrl = "https://itunes.apple.com/search";
    private readonly RateLimitedHttpHelper _http;

    public ItunesAlbumArtProvider(RateLimitedHttpHelper http)
    {
        _http = http;
    }

    public string ProviderId => "itunes";
    public string DisplayName => "iTunes Search";
    public bool RequiresApiKey => false;

    public async Task<List<AlbumArtCandidate>> SearchArtAsync(AlbumArtQuery query, CancellationToken ct = default)
    {
        var results = new List<AlbumArtCandidate>();
        var parts = new[] { query.Artist, query.Album, query.Title }
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s!.Trim())
            .ToList();

        if (parts.Count == 0)
        {
            return results;
        }

        var term = Uri.EscapeDataString(string.Join(" ", parts));
        var url = $"{SearchUrl}?term={term}&media=music&entity=song&limit=10";

        var (ok, _, body) = await _http.GetStringAsync(url, rateLimitMusicBrainz: false, ct: ct)
            .ConfigureAwait(false);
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
                var rawUrl = GetString(item, "artworkUrl100") ?? GetString(item, "artworkUrl60");
                if (string.IsNullOrWhiteSpace(rawUrl))
                {
                    continue;
                }

                var highResUrl = UpgradeItunesArtworkUrl(rawUrl, 1200);
                var thumbUrl = UpgradeItunesArtworkUrl(rawUrl, 400);

                if (!seenUrls.Add(highResUrl))
                {
                    continue;
                }

                var (contentLength, contentType) = await _http.ProbeHeadAsync(highResUrl, ct).ConfigureAwait(false);
                var (format, mimeType) = CoverArtArchiveProvider.ResolveFormat(contentType, highResUrl);

                results.Add(new AlbumArtCandidate
                {
                    ProviderName = DisplayName,
                    ImageUrl = highResUrl,
                    ThumbnailUrl = thumbUrl,
                    Width = 1200,
                    Height = 1200,
                    FileSizeBytes = contentLength,
                    Format = format,
                    MimeType = mimeType,
                    ProviderPriority = 3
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
        try
        {
            var url = $"{SearchUrl}?term=Queen&media=music&entity=song&limit=1";
            var (success, statusCode, _) = await _http.GetStringAsync(url, rateLimitMusicBrainz: false, ct: ct)
                .ConfigureAwait(false);

            return success
                ? (true, "Connected to iTunes Search API.")
                : (false, $"iTunes Search API returned HTTP {(int)statusCode} ({statusCode}).");
        }
        catch (Exception ex)
        {
            return (false, $"Connection failed: {ex.Message}");
        }
    }

    private static string UpgradeItunesArtworkUrl(string url, int size)
    {
        return url
            .Replace("100x100bb", $"{size}x{size}bb", StringComparison.OrdinalIgnoreCase)
            .Replace("60x60bb", $"{size}x{size}bb", StringComparison.OrdinalIgnoreCase);
    }

    private static string? GetString(JsonElement el, string prop)
    {
        return el.TryGetProperty(prop, out var p) && p.ValueKind == JsonValueKind.String
            ? p.GetString()
            : null;
    }
}
