using System.Text.Json;
using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Models;
using InfiniteSky.Core.Services.Security;

namespace InfiniteSky.Core.Services.Providers;

/// <summary>
/// AcoustID audio fingerprint lookup provider. Uses ISecureKeyStore for the AcoustID API key,
/// skips cleanly with a user-facing notice when the key is missing, and enriches matches via MusicBrainz.
/// </summary>
public sealed class AcoustIdMetadataProvider : IMetadataProvider
{
    private const string LookupEndpoint = "https://api.acoustid.org/v2/lookup";
    public const string MissingKeyNotice = "Fingerprinting is off — add an AcoustID key in Sources & API Keys.";

    private readonly RateLimitedHttpHelper _http;
    private readonly ISecureKeyStore _keyStore;
    private readonly MusicBrainzMetadataProvider _musicBrainz;

    public AcoustIdMetadataProvider(
        RateLimitedHttpHelper http,
        ISecureKeyStore keyStore,
        MusicBrainzMetadataProvider musicBrainz)
    {
        _http = http;
        _keyStore = keyStore;
        _musicBrainz = musicBrainz;
    }

    public string ProviderId => "acoustid";
    public string DisplayName => "AcoustID";

    /// <summary>
    /// Populated when a lookup is skipped (e.g. missing API key) so the UI can display the exact notice.
    /// </summary>
    public string? LastNotice { get; private set; }

    /// <summary>
    /// Populated when the last AcoustID lookup failed due to an invalid API key or HTTP/network error.
    /// </summary>
    public string? LastError { get; private set; }

    public async Task<List<TrackMatchCandidate>> LookupByFingerprintAsync(
        FingerprintResult fingerprint,
        CancellationToken ct = default)
    {
        LastNotice = null;
        LastError = null;

        if (fingerprint == null || string.IsNullOrWhiteSpace(fingerprint.Fingerprint))
        {
            return new List<TrackMatchCandidate>();
        }

        var apiKey = await _keyStore.GetKeyAsync(ProviderId).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            LastNotice = MissingKeyNotice;
            return new List<TrackMatchCandidate>();
        }

        var durationInt = Math.Max(1, (int)Math.Round(fingerprint.DurationSeconds));
        var form = new Dictionary<string, string>
        {
            ["client"] = apiKey.Trim(),
            ["duration"] = durationInt.ToString(),
            ["fingerprint"] = fingerprint.Fingerprint.Trim(),
            ["meta"] = "recordings releasegroups releases tracks compress"
        };

        var (success, statusCode, body) = await _http.PostFormAsync(LookupEndpoint, form, rateLimitMusicBrainz: false, ct: ct)
            .ConfigureAwait(false);

        if (!string.IsNullOrWhiteSpace(body))
        {
            var apiError = TryExtractAcoustIdError(body);
            if (!string.IsNullOrWhiteSpace(apiError))
            {
                LastError = apiError;
                return new List<TrackMatchCandidate>();
            }
        }

        if (!success || string.IsNullOrWhiteSpace(body))
        {
            LastError = $"AcoustID lookup failed (HTTP {(int)statusCode}).";
            return new List<TrackMatchCandidate>();
        }

        return ParseAcoustIdResponse(body);
    }

    public Task<List<TrackMatchCandidate>> SearchAsync(
        string? title,
        string? artist,
        string? album,
        CancellationToken ct = default)
    {
        // AcoustID only supports fingerprint lookup; text search is handled by MusicBrainzMetadataProvider.
        return Task.FromResult(new List<TrackMatchCandidate>());
    }

    public Task<TrackMatchCandidate?> EnrichCandidateAsync(
        TrackMatchCandidate candidate,
        CancellationToken ct = default)
    {
        return _musicBrainz.EnrichCandidateAsync(candidate, ct);
    }

    public async Task<(bool Success, string Message)> TestConnectionAsync(CancellationToken ct = default)
    {
        var apiKey = await _keyStore.GetKeyAsync(ProviderId).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return (false, MissingKeyNotice);
        }

        try
        {
            // Lightweight lookup with a dummy fingerprint: AcoustID validates the API key first
            // (returns error code 4 "invalid API key" if invalid, or error code 3 "invalid fingerprint" / ok if key is valid).
            var form = new Dictionary<string, string>
            {
                ["client"] = apiKey.Trim(),
                ["duration"] = "180",
                ["fingerprint"] = "AQAA"
            };

            var (_, statusCode, body) = await _http.PostFormAsync(LookupEndpoint, form, rateLimitMusicBrainz: false, ct: ct)
                .ConfigureAwait(false);

            if (!string.IsNullOrWhiteSpace(body))
            {
                using var doc = JsonDocument.Parse(body);
                var status = doc.RootElement.TryGetProperty("status", out var sEl) ? sEl.GetString() : null;
                if (string.Equals(status, "ok", StringComparison.OrdinalIgnoreCase))
                {
                    return (true, "AcoustID API key is valid.");
                }

                if (doc.RootElement.TryGetProperty("error", out var errObj))
                {
                    var code = errObj.TryGetProperty("code", out var cEl) && cEl.TryGetInt32(out var c) ? c : 0;
                    var msg = errObj.TryGetProperty("message", out var mEl) ? mEl.GetString() : "Unknown error";

                    // Code 4 = invalid API key; Code 3 = invalid fingerprint (means API key itself passed authentication)
                    if (code == 4)
                    {
                        return (false, "Invalid AcoustID API key.");
                    }

                    if (code == 3)
                    {
                        return (true, "AcoustID API key is valid.");
                    }

                    return (false, $"AcoustID error ({code}): {msg}");
                }
            }

            return (false, $"AcoustID returned HTTP {(int)statusCode}.");
        }
        catch (Exception ex)
        {
            return (false, $"Connection failed: {ErrorSanitizer.SanitizeMessage(ex.Message)}");
        }
    }

    private static List<TrackMatchCandidate> ParseAcoustIdResponse(string json)
    {
        var candidates = new List<TrackMatchCandidate>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("status", out var statusEl) ||
                !string.Equals(statusEl.GetString(), "ok", StringComparison.OrdinalIgnoreCase))
            {
                return candidates;
            }

            if (!doc.RootElement.TryGetProperty("results", out var results) ||
                results.ValueKind != JsonValueKind.Array)
            {
                return candidates;
            }

            var seenRecordingIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var result in results.EnumerateArray())
            {
                var acoustId = GetString(result, "id");
                var score = result.TryGetProperty("score", out var sEl) && sEl.TryGetDouble(out var sc) ? sc : 0.0;

                if (!result.TryGetProperty("recordings", out var recordings) ||
                    recordings.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                foreach (var rec in recordings.EnumerateArray())
                {
                    var mbid = GetString(rec, "id");
                    if (!string.IsNullOrWhiteSpace(mbid) && !seenRecordingIds.Add(mbid))
                    {
                        continue;
                    }

                    var title = GetString(rec, "title") ?? string.Empty;
                    var candidate = new TrackMatchCandidate
                    {
                        ProviderId = "acoustid",
                        MatchSource = "Audio Fingerprint",
                        AcoustId = acoustId,
                        MusicBrainzRecordingId = mbid,
                        ConfidenceScore = Math.Clamp(score, 0.0, 1.0),
                        Title = title
                    };

                    if (rec.TryGetProperty("duration", out var durEl) && durEl.TryGetDouble(out var dur) && dur > 0)
                    {
                        candidate.DurationSeconds = dur;
                    }

                    if (rec.TryGetProperty("artists", out var artistsArr) && artistsArr.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var a in artistsArr.EnumerateArray())
                        {
                            var name = GetString(a, "name");
                            if (!string.IsNullOrWhiteSpace(name) &&
                                !candidate.Artists.Contains(name, StringComparer.OrdinalIgnoreCase))
                            {
                                candidate.Artists.Add(name);
                            }
                        }
                    }

                    if (rec.TryGetProperty("releasegroups", out var rgArr) && rgArr.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var rg in rgArr.EnumerateArray())
                        {
                            var rgTitle = GetString(rg, "title");
                            var rgId = GetString(rg, "id");

                            if (string.IsNullOrWhiteSpace(candidate.Album) && !string.IsNullOrWhiteSpace(rgTitle))
                            {
                                candidate.Album = rgTitle;
                                candidate.MusicBrainzReleaseGroupId = rgId;
                            }

                            if (rg.TryGetProperty("releases", out var relArr) && relArr.ValueKind == JsonValueKind.Array)
                            {
                                foreach (var rel in relArr.EnumerateArray())
                                {
                                    var relId = GetString(rel, "id");
                                    if (string.IsNullOrWhiteSpace(candidate.MusicBrainzReleaseId) && !string.IsNullOrWhiteSpace(relId))
                                    {
                                        candidate.MusicBrainzReleaseId = relId;
                                    }

                                    if (candidate.Year == null &&
                                        rel.TryGetProperty("date", out var dateObj) &&
                                        dateObj.ValueKind == JsonValueKind.Object &&
                                        dateObj.TryGetProperty("year", out var yEl) &&
                                        yEl.TryGetInt32(out var y))
                                    {
                                        candidate.Year = y;
                                    }

                                    if (rel.TryGetProperty("mediums", out var mediums) && mediums.ValueKind == JsonValueKind.Array)
                                    {
                                        foreach (var med in mediums.EnumerateArray())
                                        {
                                            if (med.TryGetProperty("track_count", out var tcEl) && tcEl.TryGetInt32(out var tc))
                                            {
                                                candidate.TrackTotal ??= tc;
                                            }
                                            if (med.TryGetProperty("tracks", out var trArr) && trArr.ValueKind == JsonValueKind.Array)
                                            {
                                                foreach (var tr in trArr.EnumerateArray())
                                                {
                                                    if (tr.TryGetProperty("position", out var posEl) && posEl.TryGetInt32(out var pos))
                                                    {
                                                        candidate.TrackNumber ??= pos;
                                                        break;
                                                    }
                                                }
                                            }
                                        }
                                    }

                                    if (!string.IsNullOrWhiteSpace(candidate.MusicBrainzReleaseId) && candidate.Year.HasValue)
                                    {
                                        break;
                                    }
                                }
                            }
                        }
                    }

                    if (!string.IsNullOrWhiteSpace(candidate.Title) || !string.IsNullOrWhiteSpace(candidate.MusicBrainzRecordingId))
                    {
                        candidates.Add(candidate);
                    }
                }
            }
        }
        catch
        {
            // Return whatever parsed cleanly.
        }

        return candidates.OrderByDescending(c => c.ConfidenceScore).ToList();
    }

    private static string? TryExtractAcoustIdError(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("error", out var errObj))
            {
                var code = errObj.TryGetProperty("code", out var cEl) && cEl.TryGetInt32(out var c) ? c : 0;
                var msg = errObj.TryGetProperty("message", out var mEl) ? mEl.GetString() : null;
                if (code == 4)
                    return "AcoustID API key was rejected — check or replace it in Sources & API Keys.";
                return string.IsNullOrWhiteSpace(msg) ? $"AcoustID error ({code})." : $"AcoustID error: {msg}";
            }
        }
        catch { }

        return null;
    }

    private static string? GetString(JsonElement element, string propName)
    {
        return element.TryGetProperty(propName, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()
            : null;
    }
}
