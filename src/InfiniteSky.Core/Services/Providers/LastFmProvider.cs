using System.Text.Json;
using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Models;
using InfiniteSky.Core.Services.Security;

namespace InfiniteSky.Core.Services.Providers;

/// <summary>
/// Last.fm provider (free API key via ISecureKeyStore) for track metadata,
/// community genre tags enrichment, and album art (with album.getinfo -> track.getInfo fallback).
/// </summary>
public sealed class LastFmProvider : IAlbumArtProvider, IMetadataProvider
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
        var apiKey = await _keyStore.GetKeyAsync(ProviderId).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(apiKey) || string.IsNullOrWhiteSpace(title))
        {
            return new List<TrackMatchCandidate>();
        }

        var results = new List<TrackMatchCandidate>();
        var normTitle = QueryNormalizationHelper.NormalizeTitle(title);
        var primaryArtist = QueryNormalizationHelper.ExtractPrimaryArtist(QueryNormalizationHelper.NormalizeArtist(artist));

        // 1. Exact track.getInfo when artist is available (returns album, duration, MBID, and toptags genres)
        if (!string.IsNullOrWhiteSpace(primaryArtist))
        {
            var infoCandidate = await FetchTrackInfoAsync(apiKey.Trim(), normTitle, primaryArtist, title, artist, album, ct)
                .ConfigureAwait(false);
            if (infoCandidate != null)
            {
                results.Add(infoCandidate);
                return results;
            }
        }

        // 2. Fallback to track.search
        var searchParams = new List<string>
        {
            "method=track.search",
            $"api_key={Uri.EscapeDataString(apiKey.Trim())}",
            $"track={Uri.EscapeDataString(normTitle)}",
            "limit=6",
            "format=json"
        };
        if (!string.IsNullOrWhiteSpace(primaryArtist))
        {
            searchParams.Add($"artist={Uri.EscapeDataString(primaryArtist)}");
        }

        var searchUrl = $"{BaseUrl}?{string.Join("&", searchParams)}";
        var (ok, _, body) = await _http.GetStringAsync(searchUrl, rateLimitMusicBrainz: false, ct: ct)
            .ConfigureAwait(false);
        if (!ok || string.IsNullOrWhiteSpace(body))
        {
            return results;
        }

        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("results", out var resObj) &&
                resObj.TryGetProperty("trackmatches", out var matchesObj) &&
                matchesObj.TryGetProperty("track", out var trackArr) &&
                trackArr.ValueKind == JsonValueKind.Array)
            {
                foreach (var tr in trackArr.EnumerateArray().Take(6))
                {
                    var name = GetString(tr, "name") ?? string.Empty;
                    var art = GetString(tr, "artist") ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(name)) continue;

                    var mbid = GetString(tr, "mbid");
                    var confidence = QueryNormalizationHelper.ComputeMetadataConfidence(
                        name, art, null, title, artist, album);

                    var candidate = new TrackMatchCandidate
                    {
                        ProviderId = "lastfm",
                        MatchSource = "Last.fm",
                        Title = name.Trim(),
                        MusicBrainzRecordingId = string.IsNullOrWhiteSpace(mbid) ? null : mbid.Trim(),
                        ConfidenceScore = Math.Round(confidence * 0.92, 4)
                    };

                    if (!string.IsNullOrWhiteSpace(art))
                        candidate.Artists.Add(art.Trim());

                    results.Add(candidate);
                }
            }
        }
        catch
        {
            // Return whatever parsed cleanly.
        }

        return results.OrderByDescending(c => c.ConfidenceScore).ToList();
    }

    public async Task<TrackMatchCandidate?> EnrichCandidateAsync(
        TrackMatchCandidate candidate,
        CancellationToken ct = default)
    {
        var apiKey = await _keyStore.GetKeyAsync(ProviderId).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(apiKey) ||
            string.IsNullOrWhiteSpace(candidate.Title) ||
            candidate.Artists.Count == 0)
        {
            return candidate;
        }

        var info = await FetchTrackInfoAsync(
            apiKey.Trim(),
            QueryNormalizationHelper.NormalizeTitle(candidate.Title),
            QueryNormalizationHelper.ExtractPrimaryArtist(candidate.Artists[0]),
            candidate.Title,
            candidate.Artists[0],
            candidate.Album,
            ct).ConfigureAwait(false);

        if (info == null) return candidate;

        if (string.IsNullOrWhiteSpace(candidate.Album) && !string.IsNullOrWhiteSpace(info.Album))
            candidate.Album = info.Album;
        if (!candidate.DurationSeconds.HasValue && info.DurationSeconds.HasValue)
            candidate.DurationSeconds = info.DurationSeconds;
        if (string.IsNullOrWhiteSpace(candidate.MusicBrainzRecordingId) && !string.IsNullOrWhiteSpace(info.MusicBrainzRecordingId))
            candidate.MusicBrainzRecordingId = info.MusicBrainzRecordingId;

        foreach (var g in info.Genres)
        {
            if (candidate.Genres.Count >= 3) break;
            if (!candidate.Genres.Contains(g, StringComparer.OrdinalIgnoreCase))
                candidate.Genres.Add(g);
        }

        return candidate;
    }

    /// <summary>
    /// Lightweight community genre tag lookup used to enrich candidates from other providers
    /// (e.g., AcoustID/MusicBrainz/Deezer) when genres are missing.
    /// </summary>
    public async Task<List<string>> FetchTopGenresAsync(string? title, string? artist, CancellationToken ct = default)
    {
        var genres = new List<string>();
        var apiKey = await _keyStore.GetKeyAsync(ProviderId).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(apiKey) || string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(artist))
        {
            return genres;
        }

        var info = await FetchTrackInfoAsync(
            apiKey.Trim(),
            QueryNormalizationHelper.NormalizeTitle(title),
            QueryNormalizationHelper.ExtractPrimaryArtist(artist),
            title,
            artist,
            null,
            ct).ConfigureAwait(false);

        if (info != null)
        {
            genres.AddRange(info.Genres);
        }

        return genres;
    }

    public async Task<List<AlbumArtCandidate>> SearchArtAsync(AlbumArtQuery query, CancellationToken ct = default)
    {
        var results = new List<AlbumArtCandidate>();
        var apiKey = await _keyStore.GetKeyAsync(ProviderId).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(apiKey) || string.IsNullOrWhiteSpace(query.Artist))
        {
            return results;
        }

        var primaryArtist = QueryNormalizationHelper.ExtractPrimaryArtist(QueryNormalizationHelper.NormalizeArtist(query.Artist));
        var normTitle = QueryNormalizationHelper.NormalizeTitle(query.Title);
        var urlsToTry = new List<string>();

        if (!string.IsNullOrWhiteSpace(query.Album))
        {
            urlsToTry.Add(
                $"{BaseUrl}?method=album.getinfo&api_key={Uri.EscapeDataString(apiKey.Trim())}" +
                $"&artist={Uri.EscapeDataString(primaryArtist)}" +
                $"&album={Uri.EscapeDataString(query.Album.Trim())}&autocorrect=1&format=json");
        }

        // Always allow fallback to track.getInfo when album.getinfo misses or returns a placeholder
        if (!string.IsNullOrWhiteSpace(normTitle))
        {
            urlsToTry.Add(
                $"{BaseUrl}?method=track.getInfo&api_key={Uri.EscapeDataString(apiKey.Trim())}" +
                $"&artist={Uri.EscapeDataString(primaryArtist)}" +
                $"&track={Uri.EscapeDataString(normTitle)}&autocorrect=1&format=json");
        }

        foreach (var url in urlsToTry)
        {
            ct.ThrowIfCancellationRequested();
            var (ok, _, body) = await _http.GetStringAsync(url, rateLimitMusicBrainz: false, ct: ct)
                .ConfigureAwait(false);
            if (!ok || string.IsNullOrWhiteSpace(body))
            {
                continue;
            }

            var candidate = await ParseAlbumArtFromResponseAsync(body, ct).ConfigureAwait(false);
            if (candidate != null)
            {
                results.Add(candidate);
                return results;
            }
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
            return (false, $"Connection failed: {ErrorSanitizer.SanitizeMessage(ex.Message)}");
        }
    }

    private async Task<TrackMatchCandidate?> FetchTrackInfoAsync(
        string apiKey,
        string searchTitle,
        string searchArtist,
        string? origTitle,
        string? origArtist,
        string? origAlbum,
        CancellationToken ct)
    {
        var url = $"{BaseUrl}?method=track.getInfo&api_key={Uri.EscapeDataString(apiKey)}" +
                  $"&artist={Uri.EscapeDataString(searchArtist)}" +
                  $"&track={Uri.EscapeDataString(searchTitle)}&autocorrect=1&format=json";

        var (ok, _, body) = await _http.GetStringAsync(url, rateLimitMusicBrainz: false, ct: ct)
            .ConfigureAwait(false);
        if (!ok || string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(body);
            if (!doc.RootElement.TryGetProperty("track", out var trackEl) ||
                trackEl.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var name = GetString(trackEl, "name") ?? string.Empty;
            if (string.IsNullOrWhiteSpace(name)) return null;

            string? artistName = null;
            if (trackEl.TryGetProperty("artist", out var artObj) && artObj.ValueKind == JsonValueKind.Object)
                artistName = GetString(artObj, "name");

            string albumTitle = string.Empty;
            if (trackEl.TryGetProperty("album", out var albObj) && albObj.ValueKind == JsonValueKind.Object)
                albumTitle = GetString(albObj, "title") ?? string.Empty;

            double? duration = null;
            if (trackEl.TryGetProperty("duration", out var durEl))
            {
                if (durEl.ValueKind == JsonValueKind.String && double.TryParse(durEl.GetString(), out var dMs) && dMs > 0)
                    duration = dMs / 1000.0;
                else if (durEl.ValueKind == JsonValueKind.Number && durEl.TryGetDouble(out var dNum) && dNum > 0)
                    duration = dNum / 1000.0;
            }

            var mbid = GetString(trackEl, "mbid");
            var confidence = QueryNormalizationHelper.ComputeMetadataConfidence(
                name, artistName, albumTitle, origTitle, origArtist, origAlbum);

            var candidate = new TrackMatchCandidate
            {
                ProviderId = "lastfm",
                MatchSource = "Last.fm",
                Title = name.Trim(),
                Album = albumTitle.Trim(),
                DurationSeconds = duration,
                MusicBrainzRecordingId = string.IsNullOrWhiteSpace(mbid) ? null : mbid.Trim(),
                ConfidenceScore = confidence
            };

            if (!string.IsNullOrWhiteSpace(artistName))
                candidate.Artists.Add(artistName.Trim());

            if (trackEl.TryGetProperty("toptags", out var tagsObj) &&
                tagsObj.TryGetProperty("tag", out var tagArr) &&
                tagArr.ValueKind == JsonValueKind.Array)
            {
                foreach (var tag in tagArr.EnumerateArray())
                {
                    if (candidate.Genres.Count >= 3) break;
                    var tagName = GetString(tag, "name")?.Trim();
                    if (!string.IsNullOrWhiteSpace(tagName) &&
                        !IsJunkLastFmTag(tagName) &&
                        !candidate.Genres.Contains(tagName, StringComparer.OrdinalIgnoreCase))
                    {
                        candidate.Genres.Add(ToTitleCase(tagName));
                    }
                }
            }

            return candidate;
        }
        catch
        {
            return null;
        }
    }

    private async Task<AlbumArtCandidate?> ParseAlbumArtFromResponseAsync(string body, CancellationToken ct)
    {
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
                return null;
            }

            string? bestUrl = null;
            string? thumbUrl = null;
            int width = 300;
            int height = 300;

            foreach (var img in images.EnumerateArray())
            {
                var size = GetString(img, "size") ?? string.Empty;
                var rawImgUrl = GetString(img, "#text");
                if (string.IsNullOrWhiteSpace(rawImgUrl) ||
                    rawImgUrl.Contains(PlaceholderHash, StringComparison.OrdinalIgnoreCase) ||
                    !UrlSecurityHelper.TryUpgradeTrustedProviderUrl(rawImgUrl, out var imgUrl) ||
                    string.IsNullOrWhiteSpace(imgUrl))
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

            if (string.IsNullOrWhiteSpace(bestUrl))
            {
                return null;
            }

            var (contentLength, contentType) = await _http.ProbeHeadAsync(bestUrl, ct).ConfigureAwait(false);
            var (format, mimeType) = CoverArtArchiveProvider.ResolveFormat(contentType, bestUrl);

            return new AlbumArtCandidate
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
            };
        }
        catch
        {
            return null;
        }
    }

    private static bool IsJunkLastFmTag(string tag)
    {
        return tag.Length > 28 ||
               tag.Equals("seen live", StringComparison.OrdinalIgnoreCase) ||
               tag.Equals("favorites", StringComparison.OrdinalIgnoreCase) ||
               tag.Equals("favourites", StringComparison.OrdinalIgnoreCase) ||
               tag.Equals("my favorite", StringComparison.OrdinalIgnoreCase) ||
               tag.All(char.IsDigit);
    }

    private static string ToTitleCase(string value)
    {
        var words = value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < words.Length; i++)
        {
            var w = words[i];
            if (w.Length == 1) words[i] = w.ToUpperInvariant();
            else if (w.All(char.IsLower)) words[i] = char.ToUpperInvariant(w[0]) + w[1..];
        }
        return string.Join(' ', words);
    }

    private static string? GetString(JsonElement el, string prop)
    {
        return el.TryGetProperty(prop, out var p) && p.ValueKind == JsonValueKind.String
            ? p.GetString()
            : null;
    }
}
