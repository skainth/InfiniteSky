using System.Text.Json;
using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Models;

namespace InfiniteSky.Core.Services.Providers;

/// <summary>
/// Last.fm album art provider (uses API key from ISecureKeyStore).
/// </summary>
public sealed class LastFmProvider : IAlbumArtProvider
{
    private const string BaseUrl = "https://ws.audioscrobbler.com/2.0/";
    private const string PlaceholderHash = "2a96cbd8b46e442fc41c2b86b821562f";

    private readonly RateLimitedHttpHelper _http;
    private readonly ISecureKeyStore _keyStore;

    public LastFmProvider(RateLimitedHttpHelper http, ISecureKeyStore keyStore)
    {
        _http = http;
        _keyStore = keyStore;
    }

    public string ProviderId => "lastfm";
    public string DisplayName => "Last.fm";
    public bool RequiresApiKey => true;

    public async Task<List<AlbumArtCandidate>> SearchArtAsync(AlbumArtQuery query, CancellationToken ct = default)
    {
        var results = new List<AlbumArtCandidate>();
        var apiKey = await _keyStore.GetKeyAsync(ProviderId).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(apiKey) || string.IsNullOrWhiteSpace(query.Artist))
        {
            return results;
        }

        string url;
        if (!string.IsNullOrWhiteSpace(query.Album))
        {
            url = $"{BaseUrl}?method=album.getinfo&api_key={Uri.EscapeDataString(apiKey.Trim())}" +
                  $"&artist={Uri.EscapeDataString(query.Artist.Trim())}" +
                  $"&album={Uri.EscapeDataString(query.Album.Trim())}&format=json";
        }
        else if (!string.IsNullOrWhiteSpace(query.Title))
        {
            url = $"{BaseUrl}?method=track.getInfo&api_key={Uri.EscapeDataString(apiKey.Trim())}" +
                  $"&artist={Uri.EscapeDataString(query.Artist.Trim())}" +
                  $"&track={Uri.EscapeDataString(query.Title.Trim())}&format=json";
        }
        else
        {
            return results;
        }

        var (ok, _, body) = await _http.GetStringAsync(url, rateLimitMusicBrainz: false, ct: ct)
            .ConfigureAwait(false);
        if (!ok || string.IsNullOrWhiteSpace(body))
        {
            return results;
        }

        try
        {
            using var doc = JsonDocument.Parse(body);
            JsonElement albumEl = default;
            bool hasAlbum = false;

            if (doc.RootElement.TryGetProperty("album", out albumEl) && albumEl.ValueKind == JsonValueKind.Object)
            {
                hasAlbum = true;
            }
            else if (doc.RootElement.TryGetProperty("track", out var trackEl) &&
                     trackEl.TryGetProperty("album", out albumEl) &&
                     albumEl.ValueKind == JsonValueKind.Object)
            {
                hasAlbum = true;
            }

            if (!hasAlbum ||
                !albumEl.TryGetProperty("image", out var images) ||
                images.ValueKind != JsonValueKind.Array)
            {
                return results;
            }

            string? bestUrl = null;
            string? thumbUrl = null;
            int width = 300;
            int height = 300;

            foreach (var img in images.EnumerateArray())
            {
                var size = GetString(img, "size") ?? string.Empty;
                var imgUrl = GetString(img, "#text");
                if (string.IsNullOrWhiteSpace(imgUrl) ||
                    imgUrl.Contains(PlaceholderHash, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (size.Equals("mega", StringComparison.OrdinalIgnoreCase))
                {
                    bestUrl = imgUrl;
                    width = 600;
                    height = 600;
                }
                else if (size.Equals("extralarge", StringComparison.OrdinalIgnoreCase) && bestUrl == null)
                {
                    bestUrl = imgUrl;
                    width = 300;
                    height = 300;
                }
                else if (size.Equals("large", StringComparison.OrdinalIgnoreCase))
                {
                    thumbUrl = imgUrl;
                }
            }

            if (!string.IsNullOrWhiteSpace(bestUrl))
            {
                var (contentLength, contentType) = await _http.ProbeHeadAsync(bestUrl, ct).ConfigureAwait(false);
                var (format, mimeType) = CoverArtArchiveProvider.ResolveFormat(contentType, bestUrl);

                results.Add(new AlbumArtCandidate
                {
                    ProviderName = DisplayName,
                    ImageUrl = bestUrl,
                    ThumbnailUrl = thumbUrl ?? bestUrl,
                    Width = width,
                    Height = height,
                    FileSizeBytes = contentLength,
                    Format = format,
                    MimeType = mimeType,
                    ProviderPriority = 5
                });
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
        var apiKey = await _keyStore.GetKeyAsync(ProviderId).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return (false, "Last.fm API key is not set.");
        }

        try
        {
            var url = $"{BaseUrl}?method=artist.getinfo&artist=Queen&api_key={Uri.EscapeDataString(apiKey.Trim())}&format=json";
            var (ok, statusCode, body) = await _http.GetStringAsync(url, rateLimitMusicBrainz: false, ct: ct)
                .ConfigureAwait(false);

            if (!ok || string.IsNullOrWhiteSpace(body))
            {
                return (false, $"Last.fm returned HTTP {(int)statusCode}.");
            }

            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("error", out var errCode))
            {
                var msg = GetString(doc.RootElement, "message") ?? "Invalid Last.fm API key.";
                return (false, $"Last.fm error ({errCode}): {msg}");
            }

            return (true, "Last.fm API key is valid.");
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
