using System.Text.Json;
using System.Text.RegularExpressions;
using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Models;
using InfiniteSky.Core.Services.Security;

namespace InfiniteSky.Core.Services.Providers;

/// <summary>
/// Musixmatch lyrics provider. Supports API key auth via ISecureKeyStore,
/// detects free-tier partial lyrics, and extracts writer/composer credits when present.
/// </summary>
public sealed partial class MusixmatchLyricsProvider : ILyricsProvider
{
    private const string BaseUrl = "https://api.musixmatch.com/ws/1.1";
    private const string CommercialNoticeMarker = "This Lyrics is NOT for Commercial use";

    private readonly RateLimitedHttpHelper _http;
    private readonly ISecureKeyStore _keyStore;

    public MusixmatchLyricsProvider(RateLimitedHttpHelper http, ISecureKeyStore keyStore)
    {
        _http = http;
        _keyStore = keyStore;
    }

    public string ProviderId => "musixmatch";
    public string DisplayName => "Musixmatch";
    public bool RequiresApiKey => true;

    public async Task<List<LyricCandidate>> SearchLyricsAsync(LyricsQuery query, CancellationToken ct = default)
    {
        var results = new List<LyricCandidate>();
        var apiKey = await _keyStore.GetKeyAsync(ProviderId).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return results;
        }

        // 1. Match the track to obtain Musixmatch track_id, duration, and flags.
        // If matcher.track.get misses with album included, retry once without q_album.
        var (trackId, matchedTitle, matchedArtist, matchedAlbum, durationSeconds, hasSubtitles, hasLyrics) =
            await MatchTrackAsync(apiKey.Trim(), query, includeAlbum: !string.IsNullOrWhiteSpace(query.Album), ct)
                .ConfigureAwait(false);

        if (trackId <= 0 && !string.IsNullOrWhiteSpace(query.Album))
        {
            (trackId, matchedTitle, matchedArtist, matchedAlbum, durationSeconds, hasSubtitles, hasLyrics) =
                await MatchTrackAsync(apiKey.Trim(), query, includeAlbum: false, ct)
                    .ConfigureAwait(false);
        }

        if (trackId <= 0)
        {
            return results;
        }

        // 2 & 3. Fetch synced subtitles and regular lyrics in parallel to cut latency in half
        Task<LyricCandidate?>? subTask = hasSubtitles
            ? FetchSubtitleCandidateAsync(apiKey.Trim(), trackId, matchedTitle, matchedArtist, matchedAlbum, durationSeconds, ct)
            : null;
        Task<LyricCandidate?>? lyrTask = (hasLyrics || !hasSubtitles)
            ? FetchPlainLyricsCandidateAsync(apiKey.Trim(), trackId, matchedTitle, matchedArtist, matchedAlbum, durationSeconds, ct)
            : null;

        var fetchTasks = new List<Task<LyricCandidate?>>();
        if (subTask != null) fetchTasks.Add(subTask);
        if (lyrTask != null) fetchTasks.Add(lyrTask);

        if (fetchTasks.Count > 0)
        {
            var fetched = await Task.WhenAll(fetchTasks).ConfigureAwait(false);
            foreach (var c in fetched)
            {
                if (c != null) results.Add(c);
            }
        }

        return results;
    }

    private async Task<(long TrackId, string Title, string Artist, string Album, double? Duration, bool HasSubtitles, bool HasLyrics)>
        MatchTrackAsync(string apiKey, LyricsQuery query, bool includeAlbum, CancellationToken ct)
    {
        var matchParams = new List<string>
        {
            $"apikey={Uri.EscapeDataString(apiKey)}"
        };

        if (!string.IsNullOrWhiteSpace(query.Title))
            matchParams.Add($"q_track={Uri.EscapeDataString(query.Title.Trim())}");
        if (!string.IsNullOrWhiteSpace(query.Artist))
            matchParams.Add($"q_artist={Uri.EscapeDataString(query.Artist.Trim())}");
        if (includeAlbum && !string.IsNullOrWhiteSpace(query.Album))
            matchParams.Add($"q_album={Uri.EscapeDataString(query.Album.Trim())}");
        if (!string.IsNullOrWhiteSpace(query.Isrc))
            matchParams.Add($"track_isrc={Uri.EscapeDataString(query.Isrc.Trim())}");

        var matchUrl = $"{BaseUrl}/matcher.track.get?{string.Join("&", matchParams)}";
        var (ok, _, body) = await _http.GetStringAsync(matchUrl, rateLimitMusicBrainz: false, ct: ct)
            .ConfigureAwait(false);

        if (!ok || string.IsNullOrWhiteSpace(body))
        {
            return (0, query.Title, query.Artist, query.Album ?? string.Empty, null, false, false);
        }

        long trackId = 0;
        string matchedTitle = query.Title;
        string matchedArtist = query.Artist;
        string matchedAlbum = query.Album ?? string.Empty;
        double? durationSeconds = null;
        bool hasSubtitles = false;
        bool hasLyrics = false;

        try
        {
            using var doc = JsonDocument.Parse(body);
            if (!TryGetSuccessBody(doc.RootElement, out var msgBody) ||
                !msgBody.TryGetProperty("track", out var trackEl))
            {
                return (0, matchedTitle, matchedArtist, matchedAlbum, null, false, false);
            }

            if (trackEl.TryGetProperty("track_id", out var idEl) && idEl.TryGetInt64(out var id))
                trackId = id;
            matchedTitle = GetString(trackEl, "track_name") ?? matchedTitle;
            matchedArtist = GetString(trackEl, "artist_name") ?? matchedArtist;
            matchedAlbum = GetString(trackEl, "album_name") ?? matchedAlbum;

            if (trackEl.TryGetProperty("track_length", out var lenEl) && lenEl.TryGetDouble(out var len) && len > 0)
                durationSeconds = len;
            if (trackEl.TryGetProperty("has_subtitles", out var subEl) && subEl.TryGetInt32(out var hs))
                hasSubtitles = hs == 1;
            if (trackEl.TryGetProperty("has_lyrics", out var lyrEl) && lyrEl.TryGetInt32(out var hl))
                hasLyrics = hl == 1;
        }
        catch
        {
            return (0, matchedTitle, matchedArtist, matchedAlbum, null, false, false);
        }

        return (trackId, matchedTitle, matchedArtist, matchedAlbum, durationSeconds, hasSubtitles, hasLyrics);
    }

    private async Task<LyricCandidate?> FetchSubtitleCandidateAsync(
        string apiKey,
        long trackId,
        string matchedTitle,
        string matchedArtist,
        string matchedAlbum,
        double? durationSeconds,
        CancellationToken ct)
    {
        var subUrl = $"{BaseUrl}/track.subtitle.get?apikey={Uri.EscapeDataString(apiKey)}&track_id={trackId}&subtitle_format=lrc";
        var (subOk, _, subBody) = await _http.GetStringAsync(subUrl, rateLimitMusicBrainz: false, ct: ct)
            .ConfigureAwait(false);

        if (!subOk || string.IsNullOrWhiteSpace(subBody)) return null;

        try
        {
            using var doc = JsonDocument.Parse(subBody);
            if (TryGetSuccessBody(doc.RootElement, out var msgBody) &&
                msgBody.TryGetProperty("subtitle", out var subObj))
            {
                var lrcBody = GetString(subObj, "subtitle_body")?.Trim();
                var copyright = GetString(subObj, "lyrics_copyright") ?? GetString(subObj, "subtitle_copyright");
                var restricted = subObj.TryGetProperty("restricted", out var rEl) && rEl.TryGetInt32(out var rv) && rv == 1;

                if (!string.IsNullOrWhiteSpace(lrcBody))
                {
                    var isPartial = restricted || IsPartialLyricsText(lrcBody);
                    var (lyricist, composer) = ExtractCredits(copyright);

                    return new LyricCandidate
                    {
                        ProviderName = DisplayName,
                        TrackTitle = matchedTitle,
                        ArtistName = matchedArtist,
                        AlbumName = matchedAlbum,
                        DurationSeconds = durationSeconds,
                        IsTimeSynced = true,
                        IsPartial = isPartial,
                        Content = lrcBody,
                        LyricistCredit = lyricist,
                        ComposerCredit = composer
                    };
                }
            }
        }
        catch
        {
            // Ignore malformed subtitle payload.
        }

        return null;
    }

    private async Task<LyricCandidate?> FetchPlainLyricsCandidateAsync(
        string apiKey,
        long trackId,
        string matchedTitle,
        string matchedArtist,
        string matchedAlbum,
        double? durationSeconds,
        CancellationToken ct)
    {
        var lyrUrl = $"{BaseUrl}/track.lyrics.get?apikey={Uri.EscapeDataString(apiKey)}&track_id={trackId}";
        var (lyrOk, _, lyrBody) = await _http.GetStringAsync(lyrUrl, rateLimitMusicBrainz: false, ct: ct)
            .ConfigureAwait(false);

        if (!lyrOk || string.IsNullOrWhiteSpace(lyrBody)) return null;

        try
        {
            using var doc = JsonDocument.Parse(lyrBody);
            if (TryGetSuccessBody(doc.RootElement, out var msgBody) &&
                msgBody.TryGetProperty("lyrics", out var lyrObj))
            {
                var text = GetString(lyrObj, "lyrics_body")?.Trim();
                var copyright = GetString(lyrObj, "lyrics_copyright");
                var restricted = lyrObj.TryGetProperty("restricted", out var rEl) && rEl.TryGetInt32(out var rv) && rv == 1;

                if (!string.IsNullOrWhiteSpace(text))
                {
                    var isPartial = restricted || IsPartialLyricsText(text);
                    var (lyricist, composer) = ExtractCredits(copyright);

                    return new LyricCandidate
                    {
                        ProviderName = DisplayName,
                        TrackTitle = matchedTitle,
                        ArtistName = matchedArtist,
                        AlbumName = matchedAlbum,
                        DurationSeconds = durationSeconds,
                        IsTimeSynced = false,
                        IsPartial = isPartial,
                        Content = text,
                        PlainContent = text,
                        LyricistCredit = lyricist,
                        ComposerCredit = composer
                    };
                }
            }
        }
        catch
        {
            // Ignore malformed lyrics payload.
        }

        return null;
    }

    public async Task<(bool Success, string Message)> TestConnectionAsync(CancellationToken ct = default)
    {
        var apiKey = await _keyStore.GetKeyAsync(ProviderId).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return (false, "Musixmatch API key is not set.");
        }

        try
        {
            var url = $"{BaseUrl}/chart.tracks.get?apikey={Uri.EscapeDataString(apiKey.Trim())}&page=1&page_size=1&country=us";
            var (ok, statusCode, body) = await _http.GetStringAsync(url, rateLimitMusicBrainz: false, ct: ct)
                .ConfigureAwait(false);

            if (!ok || string.IsNullOrWhiteSpace(body))
            {
                return (false, $"Musixmatch returned HTTP {(int)statusCode}.");
            }

            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("message", out var msg) &&
                msg.TryGetProperty("header", out var hdr) &&
                hdr.TryGetProperty("status_code", out var codeEl) &&
                codeEl.TryGetInt32(out var apiCode))
            {
                return apiCode switch
                {
                    200 => (true, "Musixmatch API key is valid."),
                    401 => (false, "Invalid Musixmatch API key."),
                    402 => (false, "Musixmatch daily API usage limit reached."),
                    403 => (false, "Musixmatch API key lacks permission for this endpoint."),
                    _ => (false, $"Musixmatch API returned status code {apiCode}.")
                };
            }

            return (false, "Unexpected response format from Musixmatch.");
        }
        catch (Exception ex)
        {
            return (false, $"Connection failed: {ErrorSanitizer.SanitizeMessage(ex.Message)}");
        }
    }

    private static bool IsPartialLyricsText(string lyricsBody)
    {
        return lyricsBody.Contains(CommercialNoticeMarker, StringComparison.OrdinalIgnoreCase) ||
               lyricsBody.Contains("*******", StringComparison.Ordinal);
    }

    private static (string? Lyricist, string? Composer) ExtractCredits(string? copyright)
    {
        if (string.IsNullOrWhiteSpace(copyright))
        {
            return (null, null);
        }

        string? lyricist = null;
        string? composer = null;

        var writerMatch = WriterRegex().Match(copyright);
        if (writerMatch.Success)
        {
            var names = CleanCreditNames(writerMatch.Groups[1].Value);
            if (!string.IsNullOrWhiteSpace(names))
            {
                lyricist = names;
                composer = names;
            }
        }

        var lyricistMatch = LyricistRegex().Match(copyright);
        if (lyricistMatch.Success)
        {
            var names = CleanCreditNames(lyricistMatch.Groups[1].Value);
            if (!string.IsNullOrWhiteSpace(names))
            {
                lyricist = names;
            }
        }

        var composerMatch = ComposerRegex().Match(copyright);
        if (composerMatch.Success)
        {
            var names = CleanCreditNames(composerMatch.Groups[1].Value);
            if (!string.IsNullOrWhiteSpace(names))
            {
                composer = names;
            }
        }

        return (lyricist, composer);
    }

    private static string CleanCreditNames(string raw)
    {
        var cleaned = raw.Trim().TrimEnd('.', ';', ',');
        var poweredIdx = cleaned.IndexOf("Lyrics powered by", StringComparison.OrdinalIgnoreCase);
        if (poweredIdx >= 0)
        {
            cleaned = cleaned[..poweredIdx].Trim().TrimEnd('.', ';', ',');
        }
        return cleaned;
    }

    private static bool TryGetSuccessBody(JsonElement root, out JsonElement body)
    {
        body = default;
        if (!root.TryGetProperty("message", out var msg)) return false;
        if (!msg.TryGetProperty("header", out var hdr)) return false;
        if (!hdr.TryGetProperty("status_code", out var codeEl) || !codeEl.TryGetInt32(out var code) || code != 200)
            return false;

        return msg.TryGetProperty("body", out body) && body.ValueKind == JsonValueKind.Object;
    }

    private static string? GetString(JsonElement el, string prop)
    {
        return el.TryGetProperty(prop, out var p) && p.ValueKind == JsonValueKind.String
            ? p.GetString()
            : null;
    }

    [GeneratedRegex(@"Writer\(s\):\s*([^\r\n]+)", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 500)]
    private static partial Regex WriterRegex();

    [GeneratedRegex(@"Lyricist\(s\):\s*([^\r\n]+)", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 500)]
    private static partial Regex LyricistRegex();

    [GeneratedRegex(@"Composer\(s\):\s*([^\r\n]+)", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 500)]
    private static partial Regex ComposerRegex();
}
