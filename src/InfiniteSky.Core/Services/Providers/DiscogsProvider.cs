using System.Text.Json;
using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Models;
using InfiniteSky.Core.Services.Security;

namespace InfiniteSky.Core.Services.Providers;

/// <summary>
/// Discogs provider (free Personal Access Token via ISecureKeyStore) for both
/// release metadata (year, genres, styles, tracklist, writer/composer credits) and album art.
/// </summary>
public sealed class DiscogsProvider : IAlbumArtProvider, IMetadataProvider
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
        var token = await _keyStore.GetKeyAsync(ProviderId).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(token))
        {
            return new List<TrackMatchCandidate>();
        }

        var urls = BuildSearchUrls(title, artist, album);
        foreach (var url in urls)
        {
            ct.ThrowIfCancellationRequested();
            var (ok, _, body) = await _http.GetStringAsync(
                url,
                rateLimitMusicBrainz: false,
                configureRequest: req => req.Headers.TryAddWithoutValidation("Authorization", $"Discogs token={token.Trim()}"),
                ct: ct).ConfigureAwait(false);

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

        var token = await _keyStore.GetKeyAsync(ProviderId).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(token))
        {
            return candidate;
        }

        var url = $"{BaseUrl}/releases/{Uri.EscapeDataString(candidate.ProviderTrackId.Trim())}";
        var (ok, _, body) = await _http.GetStringAsync(
            url,
            rateLimitMusicBrainz: false,
            configureRequest: req => req.Headers.TryAddWithoutValidation("Authorization", $"Discogs token={token.Trim()}"),
            ct: ct).ConfigureAwait(false);

        if (!ok || string.IsNullOrWhiteSpace(body))
        {
            return candidate;
        }

        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;

            if (root.TryGetProperty("year", out var yEl) && yEl.TryGetInt32(out var y) && y >= 1900 && y <= 2100)
                candidate.Year = y;

            var albTitle = GetString(root, "title");
            if (!string.IsNullOrWhiteSpace(albTitle))
                candidate.Album = albTitle.Trim();

            AppendStringArray(root, "genres", candidate.Genres, maxTotal: 3);
            AppendStringArray(root, "styles", candidate.Genres, maxTotal: 3);

            if (root.TryGetProperty("artists", out var artistsArr) && artistsArr.ValueKind == JsonValueKind.Array)
            {
                var names = new List<string>();
                foreach (var a in artistsArr.EnumerateArray())
                {
                    var name = CleanDiscogsArtistName(GetString(a, "name"));
                    if (!string.IsNullOrWhiteSpace(name) && !names.Contains(name, StringComparer.OrdinalIgnoreCase))
                        names.Add(name);
                }
                if (names.Count > 0)
                {
                    candidate.AlbumArtists = new List<string>(names);
                    if (candidate.Artists.Count == 0)
                        candidate.Artists = names;
                }
            }

            // Match the track in tracklist for exact track number, total, duration, and credits
            if (root.TryGetProperty("tracklist", out var tracklist) && tracklist.ValueKind == JsonValueKind.Array)
            {
                var audioTracks = tracklist.EnumerateArray()
                    .Where(t => !string.Equals(GetString(t, "type_"), "heading", StringComparison.OrdinalIgnoreCase))
                    .ToList();

                if (audioTracks.Count > 0)
                {
                    candidate.TrackTotal ??= audioTracks.Count;
                }

                int bestIdx = -1;
                double bestSim = 0.0;
                for (int i = 0; i < audioTracks.Count; i++)
                {
                    var tTitle = GetString(audioTracks[i], "title");
                    var sim = QueryNormalizationHelper.ComputeTokenSimilarity(tTitle, candidate.Title);
                    if (sim > bestSim)
                    {
                        bestSim = sim;
                        bestIdx = i;
                    }
                }

                if (bestIdx >= 0 && bestSim >= 0.45)
                {
                    var matched = audioTracks[bestIdx];
                    var matchedTitle = GetString(matched, "title");
                    if (!string.IsNullOrWhiteSpace(matchedTitle))
                        candidate.Title = matchedTitle.Trim();

                    candidate.TrackNumber = bestIdx + 1;

                    if (TryParseDuration(GetString(matched, "duration"), out var dur))
                        candidate.DurationSeconds = dur;

                    ExtractCredits(matched, candidate);
                }
            }

            ExtractCredits(root, candidate);
        }
        catch
        {
            // Return candidate as-is on parse error.
        }

        return candidate;
    }

    public async Task<List<AlbumArtCandidate>> SearchArtAsync(AlbumArtQuery query, CancellationToken ct = default)
    {
        var token = await _keyStore.GetKeyAsync(ProviderId).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(token))
        {
            return new List<AlbumArtCandidate>();
        }

        var urls = BuildSearchUrls(query.Title, query.Artist, query.Album);
        foreach (var url in urls)
        {
            ct.ThrowIfCancellationRequested();
            var (ok, _, body) = await _http.GetStringAsync(
                url,
                rateLimitMusicBrainz: false,
                configureRequest: req => req.Headers.TryAddWithoutValidation("Authorization", $"Discogs token={token.Trim()}"),
                ct: ct).ConfigureAwait(false);

            if (!ok || string.IsNullOrWhiteSpace(body))
            {
                continue;
            }

            var pending = new List<(string CoverUrl, string ThumbUrl)>();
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
                    var rawCoverUrl = GetString(item, "cover_image");
                    var rawThumbUrl = GetString(item, "thumb") ?? rawCoverUrl;

                    if (string.IsNullOrWhiteSpace(rawCoverUrl) ||
                        rawCoverUrl.Contains("spacer.gif", StringComparison.OrdinalIgnoreCase) ||
                        !UrlSecurityHelper.TryUpgradeTrustedProviderUrl(rawCoverUrl, out var coverUrl) ||
                        string.IsNullOrWhiteSpace(coverUrl) ||
                        !seenUrls.Add(coverUrl))
                    {
                        continue;
                    }

                    UrlSecurityHelper.TryUpgradeTrustedProviderUrl(rawThumbUrl, out var thumbUrl);
                    pending.Add((coverUrl, thumbUrl ?? coverUrl));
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

            // Probe all candidates in parallel
            var probeTasks = pending.Select(async item =>
            {
                var (contentLength, contentType) = await _http.ProbeHeadAsync(item.CoverUrl, ct).ConfigureAwait(false);
                var (format, mimeType) = CoverArtArchiveProvider.ResolveFormat(contentType, item.CoverUrl);
                return new AlbumArtCandidate
                {
                    ProviderName = DisplayName,
                    ImageUrl = item.CoverUrl,
                    ThumbnailUrl = item.ThumbUrl,
                    Width = 600,
                    Height = 600,
                    FileSizeBytes = contentLength,
                    Format = format,
                    MimeType = mimeType,
                    ProviderPriority = 4
                };
            });

            return (await Task.WhenAll(probeTasks).ConfigureAwait(false)).ToList();
        }

        return new List<AlbumArtCandidate>();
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
            return (false, $"Connection failed: {ErrorSanitizer.SanitizeMessage(ex.Message)}");
        }
    }

    private static List<string> BuildSearchUrls(string? title, string? artist, string? album)
    {
        var urls = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddUrl(List<string> queryParams)
        {
            if (queryParams.Count <= 2) return;
            var url = $"{BaseUrl}/database/search?{string.Join("&", queryParams)}";
            if (seen.Add(url)) urls.Add(url);
        }

        // 1. Structured search with artist + release_title/track
        var p1 = new List<string> { "type=release", "per_page=8" };
        if (!string.IsNullOrWhiteSpace(artist)) p1.Add($"artist={Uri.EscapeDataString(artist.Trim())}");
        if (!string.IsNullOrWhiteSpace(album)) p1.Add($"release_title={Uri.EscapeDataString(album.Trim())}");
        if (!string.IsNullOrWhiteSpace(title)) p1.Add($"track={Uri.EscapeDataString(title.Trim())}");
        AddUrl(p1);

        // 2. Fallback: primary artist + normalized track (without release_title)
        var normTitle = QueryNormalizationHelper.NormalizeTitle(title);
        var primaryArtist = QueryNormalizationHelper.ExtractPrimaryArtist(QueryNormalizationHelper.NormalizeArtist(artist));
        var p2 = new List<string> { "type=release", "per_page=8" };
        if (!string.IsNullOrWhiteSpace(primaryArtist)) p2.Add($"artist={Uri.EscapeDataString(primaryArtist)}");
        if (!string.IsNullOrWhiteSpace(normTitle)) p2.Add($"track={Uri.EscapeDataString(normTitle)}");
        AddUrl(p2);

        // 3. Broad free-text query fallback
        var freeText = string.Join(" ", new[] { primaryArtist, normTitle }.Where(s => !string.IsNullOrWhiteSpace(s)));
        if (!string.IsNullOrWhiteSpace(freeText))
        {
            var p3 = new List<string> { "type=release", "per_page=8", $"q={Uri.EscapeDataString(freeText)}" };
            AddUrl(p3);
        }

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
            if (!doc.RootElement.TryGetProperty("results", out var items) || items.ValueKind != JsonValueKind.Array)
            {
                return candidates;
            }

            foreach (var item in items.EnumerateArray().Take(8))
            {
                var rawTitle = GetString(item, "title") ?? string.Empty;
                if (string.IsNullOrWhiteSpace(rawTitle)) continue;

                // Discogs release titles are formatted as "Artist - Album"
                string parsedArtist = string.Empty;
                string parsedAlbum = rawTitle;
                var sepIdx = rawTitle.IndexOf(" - ", StringComparison.Ordinal);
                if (sepIdx > 0)
                {
                    parsedArtist = CleanDiscogsArtistName(rawTitle[..sepIdx]) ?? string.Empty;
                    parsedAlbum = rawTitle[(sepIdx + 3)..].Trim();
                }

                string? releaseId = null;
                if (item.TryGetProperty("id", out var idEl))
                    releaseId = idEl.ValueKind == JsonValueKind.Number ? idEl.GetInt64().ToString() : idEl.GetString();

                int? year = null;
                if (item.TryGetProperty("year", out var yEl))
                {
                    if (yEl.ValueKind == JsonValueKind.Number && yEl.TryGetInt32(out var yi) && yi >= 1900 && yi <= 2100)
                        year = yi;
                    else if (yEl.ValueKind == JsonValueKind.String && int.TryParse(yEl.GetString(), out var ys) && ys >= 1900 && ys <= 2100)
                        year = ys;
                }

                var trackTitle = !string.IsNullOrWhiteSpace(queryTitle) ? queryTitle.Trim() : parsedAlbum;
                var rawCoverUrl = GetString(item, "cover_image");
                string? coverUrl = null;
                if (!string.IsNullOrWhiteSpace(rawCoverUrl) &&
                    !rawCoverUrl.Contains("spacer.gif", StringComparison.OrdinalIgnoreCase) &&
                    UrlSecurityHelper.TryUpgradeTrustedProviderUrl(rawCoverUrl, out var safeCoverUrl))
                {
                    coverUrl = safeCoverUrl;
                }

                var confidence = QueryNormalizationHelper.ComputeMetadataConfidence(
                    trackTitle, parsedArtist, parsedAlbum, queryTitle, queryArtist, queryAlbum);
                // Slightly discount release-level Discogs matches compared to track-level matches until enriched
                confidence = Math.Round(confidence * 0.90, 4);

                var candidate = new TrackMatchCandidate
                {
                    ProviderId = "discogs",
                    ProviderTrackId = releaseId,
                    MatchSource = "Discogs",
                    Title = trackTitle,
                    Album = parsedAlbum,
                    Year = year,
                    CoverArtUrl = coverUrl,
                    ConfidenceScore = confidence
                };

                if (!string.IsNullOrWhiteSpace(parsedArtist))
                {
                    candidate.Artists.Add(parsedArtist);
                    candidate.AlbumArtists.Add(parsedArtist);
                }

                AppendStringArray(item, "genre", candidate.Genres, maxTotal: 3);
                AppendStringArray(item, "style", candidate.Genres, maxTotal: 3);

                candidates.Add(candidate);
            }
        }
        catch
        {
            // Return whatever parsed cleanly.
        }

        return candidates.OrderByDescending(c => c.ConfidenceScore).ToList();
    }

    private static void ExtractCredits(JsonElement element, TrackMatchCandidate candidate)
    {
        if (!element.TryGetProperty("extraartists", out var extras) || extras.ValueKind != JsonValueKind.Array)
            return;

        var lyricists = new List<string>();
        var composers = new List<string>();

        foreach (var ex in extras.EnumerateArray())
        {
            var role = GetString(ex, "role") ?? string.Empty;
            var name = CleanDiscogsArtistName(GetString(ex, "name"));
            if (string.IsNullOrWhiteSpace(name)) continue;

            if (role.Contains("Lyrics", StringComparison.OrdinalIgnoreCase) ||
                role.Contains("Written-By", StringComparison.OrdinalIgnoreCase))
            {
                if (!lyricists.Contains(name, StringComparer.OrdinalIgnoreCase))
                    lyricists.Add(name);
            }

            if (role.Contains("Music By", StringComparison.OrdinalIgnoreCase) ||
                role.Contains("Composed By", StringComparison.OrdinalIgnoreCase) ||
                role.Contains("Written-By", StringComparison.OrdinalIgnoreCase))
            {
                if (!composers.Contains(name, StringComparer.OrdinalIgnoreCase))
                    composers.Add(name);
            }
        }

        if (lyricists.Count > 0 && string.IsNullOrWhiteSpace(candidate.Lyricist))
            candidate.Lyricist = string.Join(", ", lyricists);
        if (composers.Count > 0 && string.IsNullOrWhiteSpace(candidate.Composer))
            candidate.Composer = string.Join(", ", composers);
    }

    private static void AppendStringArray(JsonElement obj, string propName, List<string> target, int maxTotal)
    {
        if (target.Count >= maxTotal) return;
        if (!obj.TryGetProperty(propName, out var arr) || arr.ValueKind != JsonValueKind.Array) return;

        foreach (var el in arr.EnumerateArray())
        {
            if (target.Count >= maxTotal) break;
            var val = el.ValueKind == JsonValueKind.String ? el.GetString()?.Trim() : null;
            if (!string.IsNullOrWhiteSpace(val) && !target.Contains(val, StringComparer.OrdinalIgnoreCase))
            {
                target.Add(val);
            }
        }
    }

    private static string? CleanDiscogsArtistName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        // Discogs appends disambiguation numbers like "Queen (2)" — strip trailing " (N)"
        var trimmed = name.Trim();
        var openIdx = trimmed.LastIndexOf(" (", StringComparison.Ordinal);
        if (openIdx > 0 && trimmed.EndsWith(')'))
        {
            var inner = trimmed.AsSpan(openIdx + 2, trimmed.Length - openIdx - 3);
            if (inner.Length > 0 && int.TryParse(inner, out _))
            {
                return trimmed[..openIdx].Trim();
            }
        }
        return trimmed;
    }

    private static bool TryParseDuration(string? mmss, out double seconds)
    {
        seconds = 0;
        if (string.IsNullOrWhiteSpace(mmss)) return false;
        var parts = mmss.Split(':');
        if (parts.Length == 2 &&
            int.TryParse(parts[0], out var min) &&
            int.TryParse(parts[1], out var sec) &&
            (min > 0 || sec > 0))
        {
            seconds = min * 60 + sec;
            return true;
        }
        return false;
    }

    private static string? GetString(JsonElement el, string prop)
    {
        return el.TryGetProperty(prop, out var p) && p.ValueKind == JsonValueKind.String
            ? p.GetString()
            : null;
    }
}
