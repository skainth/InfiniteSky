using System.Text.Json;
using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Models;
using InfiniteSky.Core.Services.Security;

namespace InfiniteSky.Core.Services.Providers;

/// <summary>
/// MusicBrainz WS/2 metadata provider (1 req/sec rate limit, recording search, and full enrichment).
/// </summary>
public sealed class MusicBrainzMetadataProvider : IMetadataProvider
{
    private const string BaseUrl = "https://musicbrainz.org/ws/2";
    private readonly RateLimitedHttpHelper _http;

    public MusicBrainzMetadataProvider(RateLimitedHttpHelper http)
    {
        _http = http;
    }

    public string ProviderId => "musicbrainz";
    public string DisplayName => "MusicBrainz";
    public string? LastError { get; private set; }

    public Task<List<TrackMatchCandidate>> LookupByFingerprintAsync(
        FingerprintResult fingerprint,
        CancellationToken ct = default)
    {
        // MusicBrainz does not perform audio fingerprint lookups directly (AcoustID handles that).
        return Task.FromResult(new List<TrackMatchCandidate>());
    }

    public async Task<List<TrackMatchCandidate>> SearchAsync(
        string? title,
        string? artist,
        string? album,
        CancellationToken ct = default)
    {
        LastError = null;
        var attempts = QueryNormalizationHelper.BuildFallbackTriples(title, artist, album);
        if (attempts.Count == 0)
        {
            return new List<TrackMatchCandidate>();
        }

        // Try exact quoted Lucene first, then normalized, then primary artist without album.
        for (int i = 0; i < attempts.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var (t, a, al) = attempts[i];
            var queryParts = new List<string>();
            if (!string.IsNullOrWhiteSpace(t))
                queryParts.Add($"recording:\"{EscapeLucene(t)}\"");
            if (!string.IsNullOrWhiteSpace(a))
                queryParts.Add($"artist:\"{EscapeLucene(a)}\"");
            if (!string.IsNullOrWhiteSpace(al))
                queryParts.Add($"release:\"{EscapeLucene(al)}\"");

            if (queryParts.Count == 0) continue;

            var results = await ExecuteRecordingSearchAsync(string.Join(" AND ", queryParts), ct).ConfigureAwait(false);
            if (results.Count > 0)
            {
                return results;
            }
        }

        // Final unquoted broad fallback on normalized title + primary artist (handles punctuation/spelling variance)
        var (lastTitle, lastArtist, _) = attempts[^1];
        var broadParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(lastTitle))
            broadParts.Add($"recording:({EscapeLuceneUnquoted(lastTitle)})");
        if (!string.IsNullOrWhiteSpace(lastArtist))
            broadParts.Add($"artist:({EscapeLuceneUnquoted(lastArtist)})");

        if (broadParts.Count > 0)
        {
            return await ExecuteRecordingSearchAsync(string.Join(" AND ", broadParts), ct).ConfigureAwait(false);
        }

        return new List<TrackMatchCandidate>();
    }

    private async Task<List<TrackMatchCandidate>> ExecuteRecordingSearchAsync(string luceneQuery, CancellationToken ct)
    {
        var url = $"{BaseUrl}/recording/?query={Uri.EscapeDataString(luceneQuery)}&fmt=json&limit=10";

        var (success, statusCode, body) = await _http.GetStringAsync(url, rateLimitMusicBrainz: true, ct: ct)
            .ConfigureAwait(false);
        if (!success || string.IsNullOrWhiteSpace(body))
        {
            LastError = statusCode == System.Net.HttpStatusCode.ServiceUnavailable ||
                        statusCode == System.Net.HttpStatusCode.TooManyRequests
                ? "MusicBrainz is temporarily rate-limiting requests — wait a few seconds and retry."
                : $"MusicBrainz search failed (HTTP {(int)statusCode}).";
            return new List<TrackMatchCandidate>();
        }

        return ParseRecordingSearchResponse(body);
    }

    /// <summary>
    /// Resolves the best official Release ID and Release Group ID for an existing MusicBrainz Recording ID
    /// so Cover Art Archive can be queried on already-tagged files without running full Track Identification.
    /// </summary>
    public async Task<(string? ReleaseId, string? ReleaseGroupId)> ResolveReleaseIdsForRecordingAsync(
        string recordingId,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(recordingId))
            return (null, null);

        var temp = new TrackMatchCandidate { MusicBrainzRecordingId = recordingId.Trim() };
        var url = $"{BaseUrl}/recording/{Uri.EscapeDataString(recordingId.Trim())}?inc=releases+release-groups&fmt=json";
        var (success, _, body) = await _http.GetStringAsync(url, rateLimitMusicBrainz: true, ct: ct)
            .ConfigureAwait(false);
        if (!success || string.IsNullOrWhiteSpace(body))
            return (null, null);

        try
        {
            using var doc = JsonDocument.Parse(body);
            ExtractBestRelease(doc.RootElement, temp);
            return (temp.MusicBrainzReleaseId, temp.MusicBrainzReleaseGroupId);
        }
        catch
        {
            return (null, null);
        }
    }

    public async Task<TrackMatchCandidate?> EnrichCandidateAsync(
        TrackMatchCandidate candidate,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(candidate.MusicBrainzRecordingId))
        {
            return candidate;
        }

        var mbid = Uri.EscapeDataString(candidate.MusicBrainzRecordingId.Trim());
        var url = $"{BaseUrl}/recording/{mbid}?inc=artists+releases+release-groups+media+tags+genres+isrcs+artist-rels+work-rels+work-level-rels&fmt=json";

        var (success, _, body) = await _http.GetStringAsync(url, rateLimitMusicBrainz: true, ct: ct)
            .ConfigureAwait(false);
        if (!success || string.IsNullOrWhiteSpace(body))
        {
            return candidate;
        }

        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            ApplyRecordingDetails(root, candidate);
            return candidate;
        }
        catch
        {
            return candidate;
        }
    }

    public async Task<(bool Success, string Message)> TestConnectionAsync(CancellationToken ct = default)
    {
        try
        {
            var url = $"{BaseUrl}/recording/?query=recording:%22Bohemian%20Rhapsody%22%20AND%20artist:%22Queen%22&fmt=json&limit=1";
            var (success, statusCode, _) = await _http.GetStringAsync(url, rateLimitMusicBrainz: true, ct: ct)
                .ConfigureAwait(false);

            return success
                ? (true, "Connected to MusicBrainz API.")
                : (false, $"MusicBrainz returned HTTP {(int)statusCode} ({statusCode}).");
        }
        catch (Exception ex)
        {
            return (false, $"Connection failed: {ErrorSanitizer.SanitizeMessage(ex.Message)}");
        }
    }

    private static List<TrackMatchCandidate> ParseRecordingSearchResponse(string json)
    {
        var results = new List<TrackMatchCandidate>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("recordings", out var recordings) ||
                recordings.ValueKind != JsonValueKind.Array)
            {
                return results;
            }

            foreach (var rec in recordings.EnumerateArray())
            {
                var candidate = new TrackMatchCandidate
                {
                    ProviderId = "musicbrainz",
                    MatchSource = "MusicBrainz",
                    MusicBrainzRecordingId = GetString(rec, "id"),
                    Title = GetString(rec, "title") ?? string.Empty
                };

                if (rec.TryGetProperty("score", out var scoreEl) && scoreEl.TryGetDouble(out var score))
                {
                    candidate.ConfidenceScore = Math.Clamp(score / 100.0, 0.0, 1.0);
                }

                if (rec.TryGetProperty("length", out var lenEl) && lenEl.TryGetDouble(out var lenMs) && lenMs > 0)
                {
                    candidate.DurationSeconds = lenMs / 1000.0;
                }

                ExtractArtistCredits(rec, candidate.Artists);
                ExtractIsrc(rec, candidate);
                ExtractTagsAndGenres(rec, candidate);
                ExtractBestRelease(rec, candidate);

                if (!string.IsNullOrWhiteSpace(candidate.Title))
                {
                    results.Add(candidate);
                }
            }
        }
        catch
        {
            // Return whatever parsed cleanly.
        }

        return results;
    }

    private static void ApplyRecordingDetails(JsonElement root, TrackMatchCandidate candidate)
    {
        var title = GetString(root, "title");
        if (!string.IsNullOrWhiteSpace(title))
        {
            candidate.Title = title;
        }

        if (root.TryGetProperty("length", out var lenEl) && lenEl.TryGetDouble(out var lenMs) && lenMs > 0)
        {
            candidate.DurationSeconds = lenMs / 1000.0;
        }

        var artists = new List<string>();
        ExtractArtistCredits(root, artists);
        if (artists.Count > 0)
        {
            candidate.Artists = artists;
        }

        ExtractIsrc(root, candidate);
        ExtractTagsAndGenres(root, candidate);
        ExtractBestRelease(root, candidate);
        ExtractRelations(root, candidate);
    }

    private static void ExtractArtistCredits(JsonElement parent, List<string> target)
    {
        if (!parent.TryGetProperty("artist-credit", out var credits) || credits.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        foreach (var credit in credits.EnumerateArray())
        {
            string? name = GetString(credit, "name");
            if (string.IsNullOrWhiteSpace(name) && credit.TryGetProperty("artist", out var artistObj))
            {
                name = GetString(artistObj, "name");
            }

            if (!string.IsNullOrWhiteSpace(name) &&
                !target.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                target.Add(name);
            }
        }
    }

    private static void ExtractIsrc(JsonElement root, TrackMatchCandidate candidate)
    {
        if (root.TryGetProperty("isrcs", out var isrcs) && isrcs.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in isrcs.EnumerateArray())
            {
                var val = item.GetString();
                if (!string.IsNullOrWhiteSpace(val))
                {
                    candidate.Isrc = val.Trim();
                    break;
                }
            }
        }
    }

    private static void ExtractTagsAndGenres(JsonElement root, TrackMatchCandidate candidate)
    {
        var collected = new List<(string Name, int Count)>();

        void ReadTagArray(string propName)
        {
            if (!root.TryGetProperty(propName, out var arr) || arr.ValueKind != JsonValueKind.Array)
            {
                return;
            }

            foreach (var item in arr.EnumerateArray())
            {
                var name = GetString(item, "name");
                var count = item.TryGetProperty("count", out var cEl) && cEl.TryGetInt32(out var c) ? c : 1;
                if (!string.IsNullOrWhiteSpace(name))
                {
                    collected.Add((ToTitleCaseGenre(name.Trim()), count));
                }
            }
        }

        ReadTagArray("genres");
        if (collected.Count == 0)
        {
            ReadTagArray("tags");
        }

        foreach (var g in collected
                     .OrderByDescending(x => x.Count)
                     .Select(x => x.Name)
                     .Distinct(StringComparer.OrdinalIgnoreCase)
                     .Take(3))
        {
            if (!candidate.Genres.Contains(g, StringComparer.OrdinalIgnoreCase))
            {
                candidate.Genres.Add(g);
            }
        }
    }

    private static void ExtractBestRelease(JsonElement root, TrackMatchCandidate candidate)
    {
        if (!root.TryGetProperty("releases", out var releases) || releases.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        JsonElement? bestRelease = null;
        int bestScore = int.MinValue;

        foreach (var rel in releases.EnumerateArray())
        {
            int score = 0;
            var status = GetString(rel, "status");
            if (string.Equals(status, "Official", StringComparison.OrdinalIgnoreCase))
            {
                score += 10;
            }

            if (rel.TryGetProperty("release-group", out var rg))
            {
                var primaryType = GetString(rg, "primary-type");
                if (string.Equals(primaryType, "Album", StringComparison.OrdinalIgnoreCase)) score += 6;
                else if (string.Equals(primaryType, "Single", StringComparison.OrdinalIgnoreCase)) score += 3;
                else if (string.Equals(primaryType, "EP", StringComparison.OrdinalIgnoreCase)) score += 4;
            }

            if (!string.IsNullOrWhiteSpace(GetString(rel, "date")))
            {
                score += 2;
            }

            if (!string.IsNullOrWhiteSpace(candidate.MusicBrainzReleaseId) &&
                string.Equals(GetString(rel, "id"), candidate.MusicBrainzReleaseId, StringComparison.OrdinalIgnoreCase))
            {
                score += 50;
            }

            if (score > bestScore)
            {
                bestScore = score;
                bestRelease = rel;
            }
        }

        if (bestRelease is not JsonElement chosen)
        {
            return;
        }

        var releaseId = GetString(chosen, "id");
        if (!string.IsNullOrWhiteSpace(releaseId))
        {
            candidate.MusicBrainzReleaseId = releaseId;
        }

        var albumTitle = GetString(chosen, "title");
        if (!string.IsNullOrWhiteSpace(albumTitle))
        {
            candidate.Album = albumTitle;
        }

        var dateStr = GetString(chosen, "date");
        if (TryParseYear(dateStr, out var year))
        {
            candidate.Year = year;
        }

        if (chosen.TryGetProperty("release-group", out var chosenRg))
        {
            var rgId = GetString(chosenRg, "id");
            if (!string.IsNullOrWhiteSpace(rgId))
            {
                candidate.MusicBrainzReleaseGroupId = rgId;
            }

            if (candidate.Year == null && TryParseYear(GetString(chosenRg, "first-release-date"), out var rgYear))
            {
                candidate.Year = rgYear;
            }
        }

        var albumArtists = new List<string>();
        ExtractArtistCredits(chosen, albumArtists);
        if (albumArtists.Count > 0)
        {
            candidate.AlbumArtists = albumArtists;
        }
        else if (candidate.AlbumArtists.Count == 0 && candidate.Artists.Count > 0)
        {
            candidate.AlbumArtists = new List<string>(candidate.Artists);
        }

        if (chosen.TryGetProperty("media", out var mediaArr) && mediaArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var medium in mediaArr.EnumerateArray())
            {
                if (medium.TryGetProperty("track-count", out var tcEl) && tcEl.TryGetInt32(out var tc) && tc > 0)
                {
                    candidate.TrackTotal ??= tc;
                }

                if (medium.TryGetProperty("track", out var tracks) && tracks.ValueKind == JsonValueKind.Array)
                {
                    foreach (var tr in tracks.EnumerateArray())
                    {
                        var numStr = GetString(tr, "number");
                        if (int.TryParse(numStr, out var trackNum) && trackNum > 0)
                        {
                            candidate.TrackNumber = trackNum;
                            break;
                        }
                    }
                }

                if (candidate.TrackNumber.HasValue)
                {
                    break;
                }
            }
        }
    }

    private static void ExtractRelations(JsonElement root, TrackMatchCandidate candidate)
    {
        var lyricists = new List<string>();
        var composers = new List<string>();

        void ScanRelations(JsonElement element)
        {
            if (!element.TryGetProperty("relations", out var rels) || rels.ValueKind != JsonValueKind.Array)
            {
                return;
            }

            foreach (var rel in rels.EnumerateArray())
            {
                var relType = GetString(rel, "type") ?? string.Empty;
                if (rel.TryGetProperty("artist", out var artistObj))
                {
                    var name = GetString(artistObj, "name");
                    if (!string.IsNullOrWhiteSpace(name))
                    {
                        if (relType.Equals("lyricist", StringComparison.OrdinalIgnoreCase) ||
                            relType.Equals("writer", StringComparison.OrdinalIgnoreCase))
                        {
                            if (!lyricists.Contains(name, StringComparer.OrdinalIgnoreCase))
                                lyricists.Add(name);
                        }
                        if (relType.Equals("composer", StringComparison.OrdinalIgnoreCase) ||
                            relType.Equals("writer", StringComparison.OrdinalIgnoreCase))
                        {
                            if (!composers.Contains(name, StringComparer.OrdinalIgnoreCase))
                                composers.Add(name);
                        }
                    }
                }

                if (rel.TryGetProperty("work", out var workObj))
                {
                    ScanRelations(workObj);
                }
            }
        }

        ScanRelations(root);

        if (lyricists.Count > 0 && string.IsNullOrWhiteSpace(candidate.Lyricist))
        {
            candidate.Lyricist = string.Join(", ", lyricists);
        }

        if (composers.Count > 0 && string.IsNullOrWhiteSpace(candidate.Composer))
        {
            candidate.Composer = string.Join(", ", composers);
        }
    }

    private static string? GetString(JsonElement element, string propName)
    {
        return element.TryGetProperty(propName, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()
            : null;
    }

    private static bool TryParseYear(string? date, out int year)
    {
        year = 0;
        if (string.IsNullOrWhiteSpace(date) || date.Length < 4)
        {
            return false;
        }

        return int.TryParse(date.AsSpan(0, 4), out year) && year >= 1900 && year <= 2100;
    }

    private static string EscapeLucene(string input)
    {
        return input.Replace("\\", "\\\\").Replace("\"", "\\\"");
    }

    private static string EscapeLuceneUnquoted(string input)
    {
        var special = new[] { "\\", "+", "-", "&&", "||", "!", "(", ")", "{", "}", "[", "]", "^", "\"", "~", "*", "?", ":", "/" };
        var result = input;
        foreach (var s in special)
        {
            result = result.Replace(s, " ");
        }
        return result.Trim();
    }

    private static string ToTitleCaseGenre(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return value;
        var words = value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < words.Length; i++)
        {
            var w = words[i];
            if (w.Length == 1)
            {
                words[i] = w.ToUpperInvariant();
            }
            else if (w.All(char.IsLower))
            {
                words[i] = char.ToUpperInvariant(w[0]) + w[1..];
            }
        }
        return string.Join(' ', words);
    }
}
