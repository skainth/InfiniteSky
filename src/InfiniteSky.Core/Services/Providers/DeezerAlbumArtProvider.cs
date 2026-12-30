using System.Text.Json;
using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Models;
using InfiniteSky.Core.Services.Security;

namespace InfiniteSky.Core.Services.Providers;

/// <summary>
/// Deezer zero-auth provider for both high-resolution album art (1000x1000 cover_xl)
/// and rich track metadata (title, artists, album, duration, track number, ISRC, year, genres).
/// </summary>
public sealed class DeezerAlbumArtProvider : IAlbumArtProvider, IMetadataProvider
{
    private const string BaseUrl = "https://api.deezer.com";
    private const string SearchUrl = $"{BaseUrl}/search";
    private readonly RateLimitedHttpHelper _http;

    public DeezerAlbumArtProvider(RateLimitedHttpHelper http)
    {
        _http = http;
    }

    public string ProviderId => "deezer";
    public string DisplayName => "Deezer";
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
        var queryUrls = BuildSearchQueryUrls(title, artist, album);
        foreach (var url in queryUrls)
        {
            ct.ThrowIfCancellationRequested();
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

    public async Task<TrackMatchCandidate?> EnrichCandidateAsync(
        TrackMatchCandidate candidate,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(candidate.ProviderTrackId))
        {
            return candidate;
        }

        var trackUrl = $"{BaseUrl}/track/{Uri.EscapeDataString(candidate.ProviderTrackId.Trim())}";
        var (ok, _, body) = await _http.GetStringAsync(trackUrl, rateLimitMusicBrainz: false, ct: ct)
            .ConfigureAwait(false);
        if (!ok || string.IsNullOrWhiteSpace(body))
        {
            return candidate;
        }

        string? albumId = null;
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;

            var isrc = GetString(root, "isrc");
            if (!string.IsNullOrWhiteSpace(isrc))
                candidate.Isrc = isrc.Trim();

            if (root.TryGetProperty("track_position", out var tpEl) && tpEl.TryGetInt32(out var tp) && tp > 0)
                candidate.TrackNumber = tp;

            if (root.TryGetProperty("duration", out var durEl) && durEl.TryGetDouble(out var dur) && dur > 0)
                candidate.DurationSeconds = dur;

            if (TryParseYear(GetString(root, "release_date"), out var yr))
                candidate.Year = yr;

            if (root.TryGetProperty("contributors", out var contribs) && contribs.ValueKind == JsonValueKind.Array)
            {
                var names = new List<string>();
                foreach (var c in contribs.EnumerateArray())
                {
                    var name = GetString(c, "name");
                    if (!string.IsNullOrWhiteSpace(name) && !names.Contains(name, StringComparer.OrdinalIgnoreCase))
                        names.Add(name);
                }
                if (names.Count > 0)
                    candidate.Artists = names;
            }

            if (root.TryGetProperty("album", out var albumObj) && albumObj.ValueKind == JsonValueKind.Object)
            {
                if (albumObj.TryGetProperty("id", out var aidEl))
                    albumId = aidEl.ValueKind == JsonValueKind.Number ? aidEl.GetInt64().ToString() : aidEl.GetString();

                var albTitle = GetString(albumObj, "title");
                if (!string.IsNullOrWhiteSpace(albTitle))
                    candidate.Album = albTitle;

                if (candidate.Year == null && TryParseYear(GetString(albumObj, "release_date"), out var albYr))
                    candidate.Year = albYr;
            }
        }
        catch
        {
            return candidate;
        }

        // Fetch album details for track_total, album artist, and genres
        if (!string.IsNullOrWhiteSpace(albumId))
        {
            var albumUrl = $"{BaseUrl}/album/{Uri.EscapeDataString(albumId)}";
            var (albOk, _, albBody) = await _http.GetStringAsync(albumUrl, rateLimitMusicBrainz: false, ct: ct)
                .ConfigureAwait(false);
            if (albOk && !string.IsNullOrWhiteSpace(albBody))
            {
                try
                {
                    using var albDoc = JsonDocument.Parse(albBody);
                    var albRoot = albDoc.RootElement;

                    if (albRoot.TryGetProperty("nb_tracks", out var nbEl) && nbEl.TryGetInt32(out var nb) && nb > 0)
                        candidate.TrackTotal ??= nb;

                    if (candidate.Year == null && TryParseYear(GetString(albRoot, "release_date"), out var aYr))
                        candidate.Year = aYr;

                    if (albRoot.TryGetProperty("artist", out var albArtist) && albArtist.ValueKind == JsonValueKind.Object)
                    {
                        var aaName = GetString(albArtist, "name");
                        if (!string.IsNullOrWhiteSpace(aaName) &&
                            !candidate.AlbumArtists.Contains(aaName, StringComparer.OrdinalIgnoreCase))
                        {
                            candidate.AlbumArtists.Add(aaName);
                        }
                    }

                    if (albRoot.TryGetProperty("genres", out var genresObj) &&
                        genresObj.TryGetProperty("data", out var genreArr) &&
                        genreArr.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var g in genreArr.EnumerateArray())
                        {
                            var gName = GetString(g, "name");
                            if (!string.IsNullOrWhiteSpace(gName) &&
                                !candidate.Genres.Contains(gName, StringComparer.OrdinalIgnoreCase))
                            {
                                candidate.Genres.Add(gName.Trim());
                            }
                        }
                    }
                }
                catch
                {
                    // Return candidate with track-level enrichment.
                }
            }
        }

        return candidate;
    }

    public async Task<List<AlbumArtCandidate>> SearchArtAsync(AlbumArtQuery query, CancellationToken ct = default)
    {
        var queryUrls = BuildSearchQueryUrls(query.Title, query.Artist, query.Album);
        foreach (var url in queryUrls)
        {
            ct.ThrowIfCancellationRequested();
            var (ok, _, body) = await _http.GetStringAsync(url, rateLimitMusicBrainz: false, ct: ct)
                .ConfigureAwait(false);

            if (!ok || string.IsNullOrWhiteSpace(body))
            {
                continue;
            }

            var pending = new List<(string CoverXl, string ThumbUrl, int Dim)>();
            var seenUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            try
            {
                using var doc = JsonDocument.Parse(body);
                if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                foreach (var item in data.EnumerateArray())
                {
                    if (!item.TryGetProperty("album", out var album) || album.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    var rawCoverXl = GetString(album, "cover_xl") ?? GetString(album, "cover_big");
                    var rawCoverThumb = GetString(album, "cover_medium") ?? GetString(album, "cover_small") ?? rawCoverXl;

                    if (!UrlSecurityHelper.TryUpgradeTrustedProviderUrl(rawCoverXl, out var coverXl) ||
                        string.IsNullOrWhiteSpace(coverXl) ||
                        !seenUrls.Add(coverXl))
                    {
                        continue;
                    }

                    UrlSecurityHelper.TryUpgradeTrustedProviderUrl(rawCoverThumb, out var coverThumb);

                    int dim = coverXl.Contains("1000x1000", StringComparison.OrdinalIgnoreCase) ? 1000 : 500;
                    pending.Add((coverXl, coverThumb ?? coverXl, dim));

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

            // Probe all art candidates in parallel
            var probeTasks = pending.Select(async item =>
            {
                var (contentLength, contentType) = await _http.ProbeHeadAsync(item.CoverXl, ct).ConfigureAwait(false);
                var (format, mimeType) = CoverArtArchiveProvider.ResolveFormat(contentType, item.CoverXl);
                return new AlbumArtCandidate
                {
                    ProviderName = DisplayName,
                    ImageUrl = item.CoverXl,
                    ThumbnailUrl = item.ThumbUrl,
                    Width = item.Dim,
                    Height = item.Dim,
                    FileSizeBytes = contentLength,
                    Format = format,
                    MimeType = mimeType,
                    ProviderPriority = 2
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
            var url = $"{SearchUrl}?q=Queen&limit=1";
            var (success, statusCode, _) = await _http.GetStringAsync(url, rateLimitMusicBrainz: false, ct: ct)
                .ConfigureAwait(false);

            return success
                ? (true, "Connected to Deezer API.")
                : (false, $"Deezer API returned HTTP {(int)statusCode} ({statusCode}).");
        }
        catch (Exception ex)
        {
            return (false, $"Connection failed: {ErrorSanitizer.SanitizeMessage(ex.Message)}");
        }
    }

    private static List<string> BuildSearchQueryUrls(string? title, string? artist, string? album)
    {
        var urls = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddQuery(string rawQuery)
        {
            if (string.IsNullOrWhiteSpace(rawQuery) || !seen.Add(rawQuery)) return;
            urls.Add($"{SearchUrl}?q={Uri.EscapeDataString(rawQuery)}&limit=10");
        }

        // 1. Structured query with all available fields
        var exactTerms = new List<string>();
        if (!string.IsNullOrWhiteSpace(artist)) exactTerms.Add($"artist:\"{artist.Trim()}\"");
        if (!string.IsNullOrWhiteSpace(album)) exactTerms.Add($"album:\"{album.Trim()}\"");
        if (!string.IsNullOrWhiteSpace(title)) exactTerms.Add($"track:\"{title.Trim()}\"");
        if (exactTerms.Count > 0) AddQuery(string.Join(" ", exactTerms));

        // 2. Normalized structured query without album (avoids Deluxe/compilation album mismatches)
        var normTitle = QueryNormalizationHelper.NormalizeTitle(title);
        var primaryArtist = QueryNormalizationHelper.ExtractPrimaryArtist(QueryNormalizationHelper.NormalizeArtist(artist));
        var normTerms = new List<string>();
        if (!string.IsNullOrWhiteSpace(primaryArtist)) normTerms.Add($"artist:\"{primaryArtist}\"");
        if (!string.IsNullOrWhiteSpace(normTitle)) normTerms.Add($"track:\"{normTitle}\"");
        if (normTerms.Count > 0) AddQuery(string.Join(" ", normTerms));

        // 3. Free-text fallback (handles multi-artist credits, transliteration, or punctuation variance)
        var freeParts = new[] { normTitle, primaryArtist }
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .ToList();
        if (freeParts.Count > 0) AddQuery(string.Join(" ", freeParts));

        return urls;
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
            if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
            {
                return candidates;
            }

            foreach (var item in data.EnumerateArray().Take(10))
            {
                var trackTitle = GetString(item, "title") ?? GetString(item, "title_short") ?? string.Empty;
                if (string.IsNullOrWhiteSpace(trackTitle)) continue;

                string? trackId = null;
                if (item.TryGetProperty("id", out var idEl))
                    trackId = idEl.ValueKind == JsonValueKind.Number ? idEl.GetInt64().ToString() : idEl.GetString();

                var artistName = item.TryGetProperty("artist", out var artistObj) && artistObj.ValueKind == JsonValueKind.Object
                    ? GetString(artistObj, "name")
                    : null;

                string albumTitle = string.Empty;
                string? coverUrl = null;
                if (item.TryGetProperty("album", out var albumObj) && albumObj.ValueKind == JsonValueKind.Object)
                {
                    albumTitle = GetString(albumObj, "title") ?? string.Empty;
                    var rawCover = GetString(albumObj, "cover_xl") ?? GetString(albumObj, "cover_big");
                    if (UrlSecurityHelper.TryUpgradeTrustedProviderUrl(rawCover, out var safeCover))
                        coverUrl = safeCover;
                }

                double? duration = item.TryGetProperty("duration", out var durEl) && durEl.TryGetDouble(out var d) && d > 0
                    ? d
                    : null;

                var confidence = QueryNormalizationHelper.ComputeMetadataConfidence(
                    trackTitle, artistName, albumTitle, queryTitle, queryArtist, queryAlbum);

                var candidate = new TrackMatchCandidate
                {
                    ProviderId = "deezer",
                    ProviderTrackId = trackId,
                    MatchSource = "Deezer",
                    Title = trackTitle,
                    Album = albumTitle,
                    DurationSeconds = duration,
                    CoverArtUrl = coverUrl,
                    ConfidenceScore = confidence
                };

                if (!string.IsNullOrWhiteSpace(artistName))
                {
                    candidate.Artists.Add(artistName.Trim());
                    candidate.AlbumArtists.Add(artistName.Trim());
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

    private static bool TryParseYear(string? date, out int year)
    {
        year = 0;
        if (string.IsNullOrWhiteSpace(date) || date.Length < 4) return false;
        return int.TryParse(date.AsSpan(0, 4), out year) && year >= 1900 && year <= 2100;
    }

    private static string? GetString(JsonElement el, string prop)
    {
        return el.TryGetProperty(prop, out var p) && p.ValueKind == JsonValueKind.String
            ? p.GetString()
            : null;
    }
}
