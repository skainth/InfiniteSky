using System.Text.Json;
using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Models;

namespace InfiniteSky.Core.Services.Providers;

/// <summary>
/// LRCLIB lyrics provider (zero-auth, returns both time-synced and plain lyrics candidates).
/// </summary>
public sealed class LrcLibLyricsProvider : ILyricsProvider
{
    private const string BaseUrl = "https://lrclib.net/api";
    private readonly RateLimitedHttpHelper _http;

    public LrcLibLyricsProvider(RateLimitedHttpHelper http)
    {
        _http = http;
    }

    public string ProviderId => "lrclib";
    public string DisplayName => "LRCLIB";
    public bool RequiresApiKey => false;

    public async Task<List<LyricCandidate>> SearchLyricsAsync(LyricsQuery query, CancellationToken ct = default)
    {
        var results = new List<LyricCandidate>();
        var seenIds = new HashSet<int>();

        // 1. Exact /api/get lookup when title and artist are present
        if (!string.IsNullOrWhiteSpace(query.Title) && !string.IsNullOrWhiteSpace(query.Artist))
        {
            var getParams = new List<string>
            {
                $"track_name={Uri.EscapeDataString(query.Title.Trim())}",
                $"artist_name={Uri.EscapeDataString(query.Artist.Trim())}"
            };

            if (!string.IsNullOrWhiteSpace(query.Album))
            {
                getParams.Add($"album_name={Uri.EscapeDataString(query.Album.Trim())}");
            }

            if (query.DurationSeconds.HasValue && query.DurationSeconds.Value > 0)
            {
                getParams.Add($"duration={(int)Math.Round(query.DurationSeconds.Value)}");
            }

            var getUrl = $"{BaseUrl}/get?{string.Join("&", getParams)}";
            var (ok, _, body) = await _http.GetStringAsync(getUrl, rateLimitMusicBrainz: false, ct: ct)
                .ConfigureAwait(false);

            if (ok && !string.IsNullOrWhiteSpace(body))
            {
                try
                {
                    using var doc = JsonDocument.Parse(body);
                    AddCandidatesFromItem(doc.RootElement, results, seenIds);
                }
                catch
                {
                    // Ignore malformed response and continue to /api/search.
                }
            }
        }

        // 2. Broader /api/search lookup to surface all candidate versions
        var searchParams = new List<string>();
        if (!string.IsNullOrWhiteSpace(query.Title))
        {
            searchParams.Add($"track_name={Uri.EscapeDataString(query.Title.Trim())}");
        }
        if (!string.IsNullOrWhiteSpace(query.Artist))
        {
            searchParams.Add($"artist_name={Uri.EscapeDataString(query.Artist.Trim())}");
        }
        if (!string.IsNullOrWhiteSpace(query.Album))
        {
            searchParams.Add($"album_name={Uri.EscapeDataString(query.Album.Trim())}");
        }

        if (searchParams.Count > 0)
        {
            var searchUrl = $"{BaseUrl}/search?{string.Join("&", searchParams)}";
            var (ok, _, body) = await _http.GetStringAsync(searchUrl, rateLimitMusicBrainz: false, ct: ct)
                .ConfigureAwait(false);

            if (ok && !string.IsNullOrWhiteSpace(body))
            {
                try
                {
                    using var doc = JsonDocument.Parse(body);
                    if (doc.RootElement.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var item in doc.RootElement.EnumerateArray().Take(15))
                        {
                            AddCandidatesFromItem(item, results, seenIds);
                        }
                    }
                }
                catch
                {
                    // Return what we have.
                }
            }
        }

        return results;
    }

    public async Task<(bool Success, string Message)> TestConnectionAsync(CancellationToken ct = default)
    {
        try
        {
            var url = $"{BaseUrl}/search?track_name=Bohemian%20Rhapsody&artist_name=Queen";
            var (success, statusCode, _) = await _http.GetStringAsync(url, rateLimitMusicBrainz: false, ct: ct)
                .ConfigureAwait(false);

            return success
                ? (true, "Connected to LRCLIB.")
                : (false, $"LRCLIB returned HTTP {(int)statusCode} ({statusCode}).");
        }
        catch (Exception ex)
        {
            return (false, $"Connection failed: {ex.Message}");
        }
    }

    private void AddCandidatesFromItem(JsonElement item, List<LyricCandidate> target, HashSet<int> seenIds)
    {
        if (item.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        if (item.TryGetProperty("id", out var idEl) && idEl.TryGetInt32(out var id))
        {
            if (!seenIds.Add(id))
            {
                return;
            }
        }

        var trackName = GetString(item, "trackName") ?? GetString(item, "name") ?? string.Empty;
        var artistName = GetString(item, "artistName") ?? string.Empty;
        var albumName = GetString(item, "albumName") ?? string.Empty;
        double? duration = item.TryGetProperty("duration", out var dEl) && dEl.TryGetDouble(out var d) && d > 0
            ? d
            : null;

        var syncedLyrics = GetString(item, "syncedLyrics")?.Trim();
        var plainLyrics = GetString(item, "plainLyrics")?.Trim();

        if (!string.IsNullOrWhiteSpace(syncedLyrics))
        {
            target.Add(new LyricCandidate
            {
                ProviderName = DisplayName,
                TrackTitle = trackName,
                ArtistName = artistName,
                AlbumName = albumName,
                DurationSeconds = duration,
                IsTimeSynced = true,
                IsPartial = false,
                Content = syncedLyrics,
                PlainContent = plainLyrics
            });
        }

        if (!string.IsNullOrWhiteSpace(plainLyrics))
        {
            target.Add(new LyricCandidate
            {
                ProviderName = DisplayName,
                TrackTitle = trackName,
                ArtistName = artistName,
                AlbumName = albumName,
                DurationSeconds = duration,
                IsTimeSynced = false,
                IsPartial = false,
                Content = plainLyrics,
                PlainContent = plainLyrics
            });
        }
    }

    private static string? GetString(JsonElement el, string prop)
    {
        return el.TryGetProperty(prop, out var p) && p.ValueKind == JsonValueKind.String
            ? p.GetString()
            : null;
    }
}
