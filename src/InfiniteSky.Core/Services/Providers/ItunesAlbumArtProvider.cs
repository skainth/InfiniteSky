using System.Text.Json;
using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Models;
using InfiniteSky.Core.Services.Security;

namespace InfiniteSky.Core.Services.Providers;

/// <summary>
/// iTunes Search API zero-auth provider for both high-resolution album art (1200x1200)
/// and track metadata (title, artist, album, year, track number/total, genre, duration).
/// </summary>
public sealed class ItunesAlbumArtProvider : IAlbumArtProvider, IMetadataProvider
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

    public Task<List<TrackMatchCandidate>> LookupByFingerprintAsync(
        FingerprintResult fingerprint,
        CancellationToken ct = default)
        => Task.FromResult(new List<TrackMatchCandidate>());

    public async Task<List<TrackMatchCandidate>> SearchAsync(
        string? title,
        string? artist,
        string? album,
        CancellationToken ct = default)
    {
        var searchTerms = BuildSearchTerms(title, artist, album);
        foreach (var term in searchTerms)
        {
            ct.ThrowIfCancellationRequested();
            var url = $"{SearchUrl}?term={Uri.EscapeDataString(term)}&media=music&entity=song&limit=10";
            var (ok, _, body) = await _http.GetStringAsync(url, rateLimitMusicBrainz: false, ct: ct)
                .ConfigureAwait(false);
            if (!ok || string.IsNullOrWhiteSpace(body))
            {
                continue;
            }

            var candidates = ParseMetadataSearchResponse(body, title, artist, album);
            if (candidates.Count > 0)
            {
                return candidates;
            }
        }

        return new List<TrackMatchCandidate>();
    }

    public Task<TrackMatchCandidate?> EnrichCandidateAsync(
        TrackMatchCandidate candidate,
        CancellationToken ct = default)
    {
        // iTunes search responses already include year, genre, track number/total, and duration.
        return Task.FromResult<TrackMatchCandidate?>(candidate);
    }

    public async Task<List<AlbumArtCandidate>> SearchArtAsync(AlbumArtQuery query, CancellationToken ct = default)
    {
        var searchTerms = BuildSearchTerms(query.Title, query.Artist, query.Album);
        foreach (var term in searchTerms)
        {
            ct.ThrowIfCancellationRequested();
            var url = $"{SearchUrl}?term={Uri.EscapeDataString(term)}&media=music&entity=song&limit=10";

            var (ok, _, body) = await _http.GetStringAsync(url, rateLimitMusicBrainz: false, ct: ct)
                .ConfigureAwait(false);
            if (!ok || string.IsNullOrWhiteSpace(body))
            {
                continue;
            }

            var pending = new List<(string RawUrl, string HighResUrl, string Fallback600Url, string ThumbUrl)>();
            var seenUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            try
            {
                using var doc = JsonDocument.Parse(body);
                if (!doc.RootElement.TryGetProperty("results", out var items) || items.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                foreach (var item in items.EnumerateArray())
                {
                    var rawUrl = GetString(item, "artworkUrl100") ?? GetString(item, "artworkUrl60");
                    if (!UrlSecurityHelper.TryUpgradeTrustedProviderUrl(rawUrl, out var safeRawUrl) ||
                        string.IsNullOrWhiteSpace(safeRawUrl))
                    {
                        continue;
                    }

                    var highResUrl = UpgradeItunesArtworkUrl(safeRawUrl, 1200);
                    var fallback600Url = UpgradeItunesArtworkUrl(safeRawUrl, 600);
                    var thumbUrl = UpgradeItunesArtworkUrl(safeRawUrl, 400);

                    if (!seenUrls.Add(highResUrl))
                    {
                        continue;
                    }

                    pending.Add((safeRawUrl, highResUrl, fallback600Url, thumbUrl));
                    if (pending.Count >= 4)
                    {
                        break;
                    }
                }
            }
            catch
            {
                continue;
            }

            if (pending.Count == 0)
            {
                continue;
            }

            // Probe all candidates in parallel; if 1200x1200 doesn't exist, fall back cleanly to 600x600.
            var probeTasks = pending.Select(async item =>
            {
                var finalUrl = item.HighResUrl;
                var dim = 1200;
                var (contentLength, contentType) = await _http.ProbeHeadAsync(finalUrl, ct).ConfigureAwait(false);

                if (contentLength == null && contentType == null)
                {
                    var (len600, type600) = await _http.ProbeHeadAsync(item.Fallback600Url, ct).ConfigureAwait(false);
                    if (len600 != null || type600 != null)
                    {
                        finalUrl = item.Fallback600Url;
                        dim = 600;
                        contentLength = len600;
                        contentType = type600;
                    }
                }

                var (format, mimeType) = CoverArtArchiveProvider.ResolveFormat(contentType, finalUrl);
                return new AlbumArtCandidate
                {
                    ProviderName = DisplayName,
                    ImageUrl = finalUrl,
                    ThumbnailUrl = item.ThumbUrl,
                    Width = dim,
                    Height = dim,
                    FileSizeBytes = contentLength,
                    Format = format,
                    MimeType = mimeType,
                    ProviderPriority = 3
                };
            });

            return (await Task.WhenAll(probeTasks).ConfigureAwait(false)).ToList();
        }

        return new List<AlbumArtCandidate>();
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
            return (false, $"Connection failed: {ErrorSanitizer.SanitizeMessage(ex.Message)}");
        }
    }

    private static List<string> BuildSearchTerms(string? title, string? artist, string? album)
    {
        var terms = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddTerm(params string?[] parts)
        {
            var joined = string.Join(" ", parts.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!.Trim()));
            if (!string.IsNullOrWhiteSpace(joined) && seen.Add(joined))
            {
                terms.Add(joined);
            }
        }

        // 1. Artist + Title + Album (exact)
        AddTerm(artist, title, album);
        // 2. Normalized Primary Artist + Normalized Title (drops mismatched album / edition suffixes)
        var normTitle = QueryNormalizationHelper.NormalizeTitle(title);
        var primaryArtist = QueryNormalizationHelper.ExtractPrimaryArtist(QueryNormalizationHelper.NormalizeArtist(artist));
        AddTerm(primaryArtist, normTitle);
        // 3. Normalized Title only (if artist tag was wrong or missing)
        if (!string.IsNullOrWhiteSpace(normTitle) && !string.IsNullOrWhiteSpace(primaryArtist))
        {
            AddTerm(normTitle);
        }

        return terms;
    }

    private static List<TrackMatchCandidate> ParseMetadataSearchResponse(
        string json,
        string? queryTitle,
        string? queryArtist,
        string? queryAlbum)
    {
        var candidates = new List<TrackMatchCandidate>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("results", out var items) || items.ValueKind != JsonValueKind.Array)
            {
                return candidates;
            }

            foreach (var item in items.EnumerateArray().Take(10))
            {
                var trackName = GetString(item, "trackName") ?? string.Empty;
                if (string.IsNullOrWhiteSpace(trackName)) continue;

                var artistName = GetString(item, "artistName");
                var albumName = GetString(item, "collectionName") ?? string.Empty;
                var genreName = GetString(item, "primaryGenreName");
                var releaseDate = GetString(item, "releaseDate");
                var rawArt = GetString(item, "artworkUrl100") ?? GetString(item, "artworkUrl60");
                UrlSecurityHelper.TryUpgradeTrustedProviderUrl(rawArt, out var safeRawArt);

                string? trackId = null;
                if (item.TryGetProperty("trackId", out var idEl))
                    trackId = idEl.ValueKind == JsonValueKind.Number ? idEl.GetInt64().ToString() : idEl.GetString();

                double? duration = item.TryGetProperty("trackTimeMillis", out var msEl) && msEl.TryGetDouble(out var ms) && ms > 0
                    ? ms / 1000.0
                    : null;

                int? trackNum = item.TryGetProperty("trackNumber", out var tnEl) && tnEl.TryGetInt32(out var tn) && tn > 0
                    ? tn
                    : null;

                int? trackCount = item.TryGetProperty("trackCount", out var tcEl) && tcEl.TryGetInt32(out var tc) && tc > 0
                    ? tc
                    : null;

                int? year = null;
                if (!string.IsNullOrWhiteSpace(releaseDate) && releaseDate.Length >= 4 &&
                    int.TryParse(releaseDate.AsSpan(0, 4), out var y) && y >= 1900 && y <= 2100)
                {
                    year = y;
                }

                var confidence = QueryNormalizationHelper.ComputeMetadataConfidence(
                    trackName, artistName, albumName, queryTitle, queryArtist, queryAlbum);

                var candidate = new TrackMatchCandidate
                {
                    ProviderId = "itunes",
                    ProviderTrackId = trackId,
                    MatchSource = "iTunes",
                    Title = trackName,
                    Album = albumName,
                    Year = year,
                    TrackNumber = trackNum,
                    TrackTotal = trackCount,
                    DurationSeconds = duration,
                    CoverArtUrl = string.IsNullOrWhiteSpace(safeRawArt) ? null : UpgradeItunesArtworkUrl(safeRawArt, 1200),
                    ConfidenceScore = confidence
                };

                if (!string.IsNullOrWhiteSpace(artistName))
                {
                    candidate.Artists.Add(artistName.Trim());
                    candidate.AlbumArtists.Add(artistName.Trim());
                }

                if (!string.IsNullOrWhiteSpace(genreName))
                {
                    candidate.Genres.Add(genreName.Trim());
                }

                candidates.Add(candidate);
            }
        }
        catch
        {
            // Return whatever parsed cleanly.
        }

        return candidates.OrderByDescending(c => c.ConfidenceScore).ToList();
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
