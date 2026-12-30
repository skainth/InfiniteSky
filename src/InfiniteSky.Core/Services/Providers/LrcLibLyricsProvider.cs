using System.Text.Json;
using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Models;
using InfiniteSky.Core.Services.Security;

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

        // Run exact /api/get and broader /api/search in parallel to cut live lookup latency in half.
        Task<(bool Ok, string Body)>? getTask = null;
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
            getTask = FetchSafeAsync(getUrl, ct);
        }

        // Keep /api/search focused on track_name + artist_name (omitting album_name avoids missing
        // matches due to Deluxe/Remastered album suffixes on the first round-trip).
        Task<(bool Ok, string Body)>? searchTask = null;
        var searchParams = new List<string>();
        if (!string.IsNullOrWhiteSpace(query.Title))
        {
            searchParams.Add($"track_name={Uri.EscapeDataString(query.Title.Trim())}");
        }
        if (!string.IsNullOrWhiteSpace(query.Artist))
        {
            searchParams.Add($"artist_name={Uri.EscapeDataString(query.Artist.Trim())}");
        }

        if (searchParams.Count > 0)
        {
            var searchUrl = $"{BaseUrl}/search?{string.Join("&", searchParams)}";
            searchTask = FetchSafeAsync(searchUrl, ct);
        }

        var pending = new List<Task>();
        if (getTask != null) pending.Add(getTask);
        if (searchTask != null) pending.Add(searchTask);
        if (pending.Count > 0)
        {
            await Task.WhenAll(pending).ConfigureAwait(false);
        }

        if (getTask != null)
        {
            var (ok, body) = await getTask.ConfigureAwait(false);
            if (ok && !string.IsNullOrWhiteSpace(body))
            {
                try
                {
                    using var doc = JsonDocument.Parse(body);
                    AddCandidatesFromItem(doc.RootElement, results, seenIds);
                }
                catch
                {
                    // Ignore malformed response and use /api/search results.
                }
            }
        }

        if (searchTask != null)
        {
            var (ok, body) = await searchTask.ConfigureAwait(false);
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

    private async Task<(bool Ok, string Body)> FetchSafeAsync(string url, CancellationToken ct)
    {
        try
        {
            var (ok, _, body) = await _http.GetStringAsync(url, rateLimitMusicBrainz: false, ct: ct)
                .ConfigureAwait(false);
            return (ok, body);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return (false, string.Empty);
        }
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
            return (false, $"Connection failed: {ErrorSanitizer.SanitizeMessage(ex.Message)}");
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
