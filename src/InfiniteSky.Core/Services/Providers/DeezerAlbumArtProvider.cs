using System.Text.Json;
using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Models;

namespace InfiniteSky.Core.Services.Providers;

/// <summary>
/// Deezer album art provider (zero-auth, high-resolution 1000x1000 cover_xl images).
/// </summary>
public sealed class DeezerAlbumArtProvider : IAlbumArtProvider
{
    private const string SearchUrl = "https://api.deezer.com/search";
    private readonly RateLimitedHttpHelper _http;

    public DeezerAlbumArtProvider(RateLimitedHttpHelper http)
    {
        _http = http;
    }

    public string ProviderId => "deezer";
    public string DisplayName => "Deezer";
    public bool RequiresApiKey => false;

    public async Task<List<AlbumArtCandidate>> SearchArtAsync(AlbumArtQuery query, CancellationToken ct = default)
    {
        var results = new List<AlbumArtCandidate>();
        var terms = new List<string>();

        if (!string.IsNullOrWhiteSpace(query.Artist))
            terms.Add($"artist:\"{query.Artist.Trim()}\"");
        if (!string.IsNullOrWhiteSpace(query.Album))
            terms.Add($"album:\"{query.Album.Trim()}\"");
        if (!string.IsNullOrWhiteSpace(query.Title))
            terms.Add($"track:\"{query.Title.Trim()}\"");

        if (terms.Count == 0)
        {
            return results;
        }

        var url = $"{SearchUrl}?q={Uri.EscapeDataString(string.Join(" ", terms))}&limit=10";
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
            if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
            {
                return results;
            }

            foreach (var item in data.EnumerateArray())
            {
                if (!item.TryGetProperty("album", out var album) || album.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var coverXl = GetString(album, "cover_xl") ?? GetString(album, "cover_big");
                var coverThumb = GetString(album, "cover_medium") ?? GetString(album, "cover_small") ?? coverXl;

                if (string.IsNullOrWhiteSpace(coverXl) || !seenUrls.Add(coverXl))
                {
                    continue;
                }

                int dim = coverXl.Contains("1000x1000", StringComparison.OrdinalIgnoreCase) ? 1000 : 500;
                var (contentLength, contentType) = await _http.ProbeHeadAsync(coverXl, ct).ConfigureAwait(false);
                var (format, mimeType) = CoverArtArchiveProvider.ResolveFormat(contentType, coverXl);

                results.Add(new AlbumArtCandidate
                {
                    ProviderName = DisplayName,
                    ImageUrl = coverXl,
                    ThumbnailUrl = coverThumb ?? coverXl,
                    Width = dim,
                    Height = dim,
                    FileSizeBytes = contentLength,
                    Format = format,
                    MimeType = mimeType,
                    ProviderPriority = 2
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
            var url = $"{SearchUrl}?q=Queen&limit=1";
            var (success, statusCode, _) = await _http.GetStringAsync(url, rateLimitMusicBrainz: false, ct: ct)
                .ConfigureAwait(false);

            return success
                ? (true, "Connected to Deezer API.")
                : (false, $"Deezer API returned HTTP {(int)statusCode} ({statusCode}).");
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
