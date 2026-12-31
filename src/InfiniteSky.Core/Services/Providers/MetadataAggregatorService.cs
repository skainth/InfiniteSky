using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Models;

namespace InfiniteSky.Core.Services.Providers;

/// <summary>
/// Multi-source metadata aggregator that orchestrates:
/// - Settings-aware enable/disable and priority ordering across all providers (AcoustID, MusicBrainz, Deezer, iTunes, Discogs, Last.fm)
/// - Acoustic fingerprint lookup first (AcoustID), with parallel multi-source text fallback
/// - Cross-source candidate merging &amp; deduplication (preserving MBID/ISRC while filling missing year, track#, genres)
/// - Duration-aware ranking and provider-specific + Last.fm genre enrichment
/// </summary>
public sealed class MetadataAggregatorService : IMetadataAggregator
{
    private readonly List<IMetadataProvider> _providers;
    private readonly ISecureKeyStore _keyStore;
    private readonly ISettingsService? _settingsService;

    private static readonly Dictionary<string, int> DefaultPriorities = new(StringComparer.OrdinalIgnoreCase)
    {
        ["acoustid"] = 1,
        ["musicbrainz"] = 1,
        ["deezer"] = 2,
        ["itunes"] = 3,
        ["discogs"] = 4,
        ["lastfm"] = 5
    };

    private static readonly HashSet<string> KeyRequiredProviderIds = new(StringComparer.OrdinalIgnoreCase)
    {
        "acoustid",
        "discogs",
        "lastfm"
    };

    public MetadataAggregatorService(
        IEnumerable<IMetadataProvider> providers,
        ISecureKeyStore keyStore,
        ISettingsService? settingsService = null)
    {
        _providers = providers.ToList();
        _keyStore = keyStore;
        _settingsService = settingsService;
    }

    public async Task<MetadataSearchResult> IdentifyAsync(
        FingerprintResult? fingerprint,
        string? title,
        string? artist,
        string? album,
        double localDurationSeconds = 0,
        CancellationToken ct = default)
    {
        var result = new MetadataSearchResult();
        var (enabledProviders, priorities, disabledIds) = await ResolveActiveProvidersAsync(ct).ConfigureAwait(false);

        // Step 1: Audio fingerprint lookup via AcoustID (if enabled, key present, and fingerprint provided)
        var acoustProvider = enabledProviders.FirstOrDefault(p =>
            string.Equals(p.ProviderId, "acoustid", StringComparison.OrdinalIgnoreCase));

        if (!disabledIds.Contains("acoustid"))
        {
            var hasAcoustKey = await _keyStore.HasKeyAsync("acoustid").ConfigureAwait(false);
            if (!hasAcoustKey)
            {
                result.AcoustIdNotice = AcoustIdMetadataProvider.MissingKeyNotice;
            }
            else if (acoustProvider != null && fingerprint != null && !string.IsNullOrWhiteSpace(fingerprint.Fingerprint))
            {
                result.QueriedProviders.Add(acoustProvider.DisplayName);
                try
                {
                    var fpMatches = await acoustProvider.LookupByFingerprintAsync(fingerprint, ct).ConfigureAwait(false);
                    CollectError(acoustProvider, result.DiagnosticErrors);

                    if (fpMatches.Count > 0)
                    {
                        result.UsedFingerprint = true;
                        result.Candidates = MergeAndRankCandidates(fpMatches, localDurationSeconds, priorities);
                        return result;
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    result.DiagnosticErrors.Add(FormatFriendlyError(acoustProvider.DisplayName, ex));
                }
            }
        }

        // Step 2: Parallel multi-source tag search fallback
        var tagResult = await SearchByTagsCoreAsync(enabledProviders, priorities, title, artist, album, localDurationSeconds, ct)
            .ConfigureAwait(false);

        result.UsedTagFallback = true;
        result.Candidates = tagResult.Candidates;
        foreach (var q in tagResult.QueriedProviders)
        {
            if (!result.QueriedProviders.Contains(q, StringComparer.OrdinalIgnoreCase))
                result.QueriedProviders.Add(q);
        }
        foreach (var e in tagResult.DiagnosticErrors)
        {
            if (!result.DiagnosticErrors.Contains(e, StringComparer.OrdinalIgnoreCase))
                result.DiagnosticErrors.Add(e);
        }

        return result;
    }

    public async Task<MetadataSearchResult> SearchByTagsAsync(
        string? title,
        string? artist,
        string? album,
        double localDurationSeconds = 0,
        CancellationToken ct = default)
    {
        var (enabledProviders, priorities, _) = await ResolveActiveProvidersAsync(ct).ConfigureAwait(false);
        return await SearchByTagsCoreAsync(enabledProviders, priorities, title, artist, album, localDurationSeconds, ct)
            .ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<string>> GetActiveSearchProvidersAsync(CancellationToken ct = default)
    {
        var (enabledProviders, _, _) = await ResolveActiveProvidersAsync(ct).ConfigureAwait(false);
        return enabledProviders
            .Where(p => !string.Equals(p.ProviderId, "acoustid", StringComparison.OrdinalIgnoreCase))
            .Select(p => p.DisplayName)
            .ToList();
    }

    public async Task<TrackMatchCandidate> EnrichCandidateAsync(
        TrackMatchCandidate candidate,
        CancellationToken ct = default)
    {
        if (candidate == null)
            throw new ArgumentNullException(nameof(candidate));

        var (enabledProviders, _, _) = await ResolveActiveProvidersAsync(ct).ConfigureAwait(false);

        // 1. Route to the candidate's originating provider (or MusicBrainz if it has an MBID)
        IMetadataProvider? primary = null;
        if (!string.IsNullOrWhiteSpace(candidate.MusicBrainzRecordingId))
        {
            primary = enabledProviders.FirstOrDefault(p =>
                string.Equals(p.ProviderId, "musicbrainz", StringComparison.OrdinalIgnoreCase))
                ?? _providers.FirstOrDefault(p =>
                string.Equals(p.ProviderId, "musicbrainz", StringComparison.OrdinalIgnoreCase));
        }

        if (primary == null && !string.IsNullOrWhiteSpace(candidate.ProviderId))
        {
            primary = enabledProviders.FirstOrDefault(p =>
                string.Equals(p.ProviderId, candidate.ProviderId, StringComparison.OrdinalIgnoreCase));
        }

        if (primary != null)
        {
            try
            {
                var enriched = await primary.EnrichCandidateAsync(candidate, ct).ConfigureAwait(false);
                if (enriched != null)
                {
                    candidate = enriched;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                // Keep base candidate if primary enrichment fails.
            }
        }

        // 2. If genres are still empty, enrich via Last.fm community tags when Last.fm is enabled & configured
        if (candidate.Genres.Count == 0 &&
            !string.IsNullOrWhiteSpace(candidate.Title) &&
            candidate.Artists.Count > 0)
        {
            var lastFm = enabledProviders.OfType<LastFmProvider>().FirstOrDefault();
            if (lastFm != null)
            {
                try
                {
                    var genres = await lastFm.FetchTopGenresAsync(candidate.Title, candidate.Artists[0], ct)
                        .ConfigureAwait(false);
                    foreach (var g in genres)
                    {
                        if (candidate.Genres.Count >= 3) break;
                        if (!candidate.Genres.Contains(g, StringComparer.OrdinalIgnoreCase))
                            candidate.Genres.Add(g);
                    }
                }
                catch
                {
                    // Genre enrichment is best-effort.
                }
            }
        }

        return candidate;
    }

    private async Task<MetadataSearchResult> SearchByTagsCoreAsync(
        List<IMetadataProvider> enabledProviders,
        Dictionary<string, int> priorities,
        string? title,
        string? artist,
        string? album,
        double localDurationSeconds,
        CancellationToken ct)
    {
        var result = new MetadataSearchResult();

        var searchProviders = enabledProviders
            .Where(p => !string.Equals(p.ProviderId, "acoustid", StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (searchProviders.Count == 0)
        {
            return result;
        }

        var errors = new System.Collections.Concurrent.ConcurrentBag<string>();

        var tasks = searchProviders.Select(async provider =>
        {
            try
            {
                var matches = await provider.SearchAsync(title, artist, album, ct).ConfigureAwait(false);
                var providerErrors = new List<string>();
                CollectError(provider, providerErrors);
                foreach (var err in providerErrors) errors.Add(err);
                return matches;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                errors.Add(FormatFriendlyError(provider.DisplayName, ex));
                return new List<TrackMatchCandidate>();
            }
        }).ToList();

        var batches = await Task.WhenAll(tasks).ConfigureAwait(false);

        result.QueriedProviders.AddRange(searchProviders.Select(p => p.DisplayName));
        result.DiagnosticErrors.AddRange(errors.Distinct(StringComparer.OrdinalIgnoreCase));

        var allMatches = batches.SelectMany(b => b).ToList();
        result.Candidates = MergeAndRankCandidates(allMatches, localDurationSeconds, priorities);
        return result;
    }

    private async Task<(List<IMetadataProvider> Enabled, Dictionary<string, int> Priorities, HashSet<string> DisabledIds)>
        ResolveActiveProvidersAsync(CancellationToken ct)
    {
        var priorities = new Dictionary<string, int>(DefaultPriorities, StringComparer.OrdinalIgnoreCase);
        var disabledIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (_settingsService != null)
        {
            try
            {
                var settings = await _settingsService.LoadAsync(ct).ConfigureAwait(false);
                // Look up by Id across ALL categories (Deezer/iTunes are in AlbumArt, Discogs/Last.fm in Metadata, AcoustID in Fingerprinting)
                foreach (var cfg in settings.Providers)
                {
                    if (string.IsNullOrWhiteSpace(cfg.Id)) continue;
                    priorities[cfg.Id] = cfg.Priority;
                    if (!cfg.IsEnabled)
                    {
                        disabledIds.Add(cfg.Id);
                    }
                }
            }
            catch
            {
                // Fall back to defaults.
            }
        }

        var enabled = new List<IMetadataProvider>();
        foreach (var provider in _providers.OrderBy(p => priorities.TryGetValue(p.ProviderId, out var pr) ? pr : 99))
        {
            if (disabledIds.Contains(provider.ProviderId))
            {
                continue;
            }

            if (KeyRequiredProviderIds.Contains(provider.ProviderId))
            {
                var hasKey = await _keyStore.HasKeyAsync(provider.ProviderId).ConfigureAwait(false);
                if (!hasKey)
                {
                    continue;
                }
            }

            enabled.Add(provider);
        }

        return (enabled, priorities, disabledIds);
    }

    internal static List<TrackMatchCandidate> MergeAndRankCandidates(
        List<TrackMatchCandidate> raw,
        double localDurationSeconds,
        Dictionary<string, int> priorities)
    {
        if (raw.Count == 0) return new List<TrackMatchCandidate>();

        int GetPriority(TrackMatchCandidate c) =>
            priorities.TryGetValue(c.ProviderId, out var pr) ? pr : 99;

        double ComputeRankScore(TrackMatchCandidate c)
        {
            var score = c.ConfidenceScore;
            if (localDurationSeconds > 0 && c.DurationSeconds.HasValue && c.DurationSeconds.Value > 0)
            {
                var delta = Math.Abs(c.DurationSeconds.Value - localDurationSeconds);
                if (delta <= 2.0) score += 0.08;
                else if (delta <= 5.0) score += 0.04;
                else if (delta > 10.0) score -= 0.15;
            }
            // Small bonus for candidates that already carry rich tags (year/genre/MBID)
            if (c.Year.HasValue) score += 0.01;
            if (c.Genres.Count > 0) score += 0.01;
            if (!string.IsNullOrWhiteSpace(c.MusicBrainzRecordingId)) score += 0.01;
            return score;
        }

        var ordered = raw
            .OrderByDescending(ComputeRankScore)
            .ThenBy(GetPriority)
            .ToList();

        var merged = new List<TrackMatchCandidate>();
        var byKey = new Dictionary<string, TrackMatchCandidate>(StringComparer.OrdinalIgnoreCase);

        foreach (var candidate in ordered)
        {
            var normTitle = QueryNormalizationHelper.NormalizeForComparison(
                QueryNormalizationHelper.NormalizeTitle(candidate.Title));
            var normArtist = QueryNormalizationHelper.NormalizeForComparison(
                QueryNormalizationHelper.ExtractPrimaryArtist(candidate.Artists.FirstOrDefault()));
            var normAlbum = QueryNormalizationHelper.NormalizeForComparison(
                QueryNormalizationHelper.NormalizeTitle(candidate.Album));
            var key = $"{normTitle}|{normArtist}|{normAlbum}";

            if (byKey.TryGetValue(key, out var existing))
            {
                MergeMissingFields(existing, candidate);
            }
            else
            {
                byKey[key] = candidate;
                merged.Add(candidate);
            }
        }

        return merged
            .OrderByDescending(ComputeRankScore)
            .ThenBy(GetPriority)
            .Take(15)
            .ToList();
    }

    private static void MergeMissingFields(TrackMatchCandidate target, TrackMatchCandidate donor)
    {
        if (string.IsNullOrWhiteSpace(target.Album) && !string.IsNullOrWhiteSpace(donor.Album))
            target.Album = donor.Album;
        if (target.AlbumArtists.Count == 0 && donor.AlbumArtists.Count > 0)
            target.AlbumArtists = new List<string>(donor.AlbumArtists);
        if (target.Year == null && donor.Year.HasValue)
            target.Year = donor.Year;
        if (target.TrackNumber == null && donor.TrackNumber.HasValue)
            target.TrackNumber = donor.TrackNumber;
        if (target.TrackTotal == null && donor.TrackTotal.HasValue)
            target.TrackTotal = donor.TrackTotal;
        if (!target.DurationSeconds.HasValue && donor.DurationSeconds.HasValue)
            target.DurationSeconds = donor.DurationSeconds;
        if (string.IsNullOrWhiteSpace(target.Lyricist) && !string.IsNullOrWhiteSpace(donor.Lyricist))
            target.Lyricist = donor.Lyricist;
        if (string.IsNullOrWhiteSpace(target.Composer) && !string.IsNullOrWhiteSpace(donor.Composer))
            target.Composer = donor.Composer;
        if (string.IsNullOrWhiteSpace(target.MusicBrainzRecordingId) && !string.IsNullOrWhiteSpace(donor.MusicBrainzRecordingId))
            target.MusicBrainzRecordingId = donor.MusicBrainzRecordingId;
        if (string.IsNullOrWhiteSpace(target.MusicBrainzReleaseId) && !string.IsNullOrWhiteSpace(donor.MusicBrainzReleaseId))
            target.MusicBrainzReleaseId = donor.MusicBrainzReleaseId;
        if (string.IsNullOrWhiteSpace(target.MusicBrainzReleaseGroupId) && !string.IsNullOrWhiteSpace(donor.MusicBrainzReleaseGroupId))
            target.MusicBrainzReleaseGroupId = donor.MusicBrainzReleaseGroupId;
        if (string.IsNullOrWhiteSpace(target.Isrc) && !string.IsNullOrWhiteSpace(donor.Isrc))
            target.Isrc = donor.Isrc;
        if (string.IsNullOrWhiteSpace(target.CoverArtUrl) && !string.IsNullOrWhiteSpace(donor.CoverArtUrl))
            target.CoverArtUrl = donor.CoverArtUrl;

        foreach (var g in donor.Genres)
        {
            if (target.Genres.Count >= 3) break;
            if (!target.Genres.Contains(g, StringComparer.OrdinalIgnoreCase))
                target.Genres.Add(g);
        }
    }

    private static void CollectError(IMetadataProvider provider, List<string> errors)
    {
        if (provider is AcoustIdMetadataProvider acoust && !string.IsNullOrWhiteSpace(acoust.LastError))
            errors.Add(acoust.LastError);
        else if (provider is MusicBrainzMetadataProvider mb && !string.IsNullOrWhiteSpace(mb.LastError))
            errors.Add(mb.LastError);
    }

    private static string FormatFriendlyError(string providerName, Exception ex)
    {
        if (ex is TaskCanceledException or TimeoutException)
            return $"{providerName} timed out — check your internet connection and retry.";
        if (ex is HttpRequestException)
            return $"Couldn't reach {providerName} — check your internet connection.";
        return $"{providerName} error: {ex.Message}";
    }
}
