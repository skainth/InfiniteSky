using System.Text;
using System.Text.RegularExpressions;
using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Models;

namespace InfiniteSky.Core.Services.Providers;

/// <summary>
/// Multi-source lyrics aggregator implementing:
/// - 7-day SQLite caching (bypassable via LyricsQuery.BypassCache)
/// - Automatic query normalization fallbacks (stripping feat/remastered/live/radio edit, then primary artist only)
/// - Duration tolerance bands (&lt;=2s Good, 2-5s Warning, &gt;5s Mismatch)
/// - De-duplication with AlsoFoundOn attribution
/// - Strict separation of TimeSyncedCandidates first and RegularCandidates below
/// - Ranking: non-partial -&gt; duration band/delta -&gt; match quality -&gt; completeness -&gt; provider priority
/// - Pre-selection of top non-partial synced (or top non-partial regular) candidate as IsBestMatch=true
/// - ISO 639-2 language detection (eng, hin, pan, jpn, kor, ara, etc.)
/// </summary>
public sealed partial class LyricsAggregatorService : ILyricsAggregator
{
    private readonly List<ILyricsProvider> _providers;
    private readonly LyricsCacheStore _cacheStore;
    private readonly ISecureKeyStore _keyStore;
    private readonly ISettingsService? _settingsService;

    public LyricsAggregatorService(
        IEnumerable<ILyricsProvider> providers,
        LyricsCacheStore cacheStore,
        ISecureKeyStore keyStore,
        ISettingsService? settingsService = null)
    {
        _providers = providers.ToList();
        _cacheStore = cacheStore;
        _keyStore = keyStore;
        _settingsService = settingsService;
    }

    public async Task<LyricsAggregationResult> SearchAllAsync(
        LyricsQuery query,
        string? existingEmbeddedLyrics = null,
        bool existingIsSynced = false,
        CancellationToken ct = default)
    {
        // Resolve active providers first so the cache key reflects the enabled/configured provider set
        var (enabledProviders, priorityMap, skippedNotices) = await ResolveActiveProvidersAsync(ct).ConfigureAwait(false);
        var activeProviderIds = enabledProviders.Select(p => p.ProviderId).ToList();
        var cacheKey = LyricsCacheStore.BuildCacheKey(query, activeProviderIds);

        if (!query.BypassCache)
        {
            var cached = await _cacheStore.TryGetAsync(cacheKey, ct).ConfigureAwait(false);
            if (cached != null)
            {
                foreach (var c in cached.TimeSyncedCandidates)
                {
                    ApplyDurationTolerance(c, query.DurationSeconds);
                }
                foreach (var c in cached.RegularCandidates)
                {
                    ApplyDurationTolerance(c, query.DurationSeconds);
                }
                AttachExistingEmbeddedIfNeeded(cached, existingEmbeddedLyrics, existingIsSynced, query);
                return cached;
            }
        }

        var queriedProviders = enabledProviders.Select(p => p.DisplayName).ToList();

        // Build ordered query attempts: exact -> normalized title -> primary artist only
        var queryAttempts = BuildFallbackQueries(query);
        var rawCandidates = new List<LyricCandidate>();

        foreach (var attempt in queryAttempts)
        {
            ct.ThrowIfCancellationRequested();

            var tasks = enabledProviders.Select(async provider =>
            {
                try
                {
                    var found = await provider.SearchLyricsAsync(attempt, ct).ConfigureAwait(false);
                    var priority = priorityMap.TryGetValue(provider.ProviderId, out var prio) ? prio : 100;
                    foreach (var c in found)
                    {
                        c.ProviderPriority = priority;
                        if (string.IsNullOrWhiteSpace(c.ProviderName))
                        {
                            c.ProviderName = provider.DisplayName;
                        }
                    }
                    return found;
                }
                catch
                {
                    return new List<LyricCandidate>();
                }
            });

            var batchResults = await Task.WhenAll(tasks).ConfigureAwait(false);
            foreach (var list in batchResults)
            {
                rawCandidates.AddRange(list);
            }

            // Stop early ONLY when we already have a strong non-partial time-synced match
            // (prevents a partial Musixmatch snippet or mismatched plain lyric from blocking normalized LRCLIB fallbacks).
            if (HasStrongSyncedCandidate(rawCandidates, query))
            {
                break;
            }
        }

        // Score, annotate duration tolerance, and detect language on every candidate
        foreach (var candidate in rawCandidates)
        {
            ApplyDurationTolerance(candidate, query.DurationSeconds);
            candidate.MatchScore = ComputeMatchQuality(candidate, query);
            candidate.LanguageCode = DetectLanguageCode(candidate.Content);
        }

        // Separate strictly into Time-Synced vs Regular, de-duplicate each group, and rank
        var synced = RankCandidates(
            DeduplicateCandidates(rawCandidates.Where(c => c.IsTimeSynced)),
            query.DurationSeconds);

        var regular = RankCandidates(
            DeduplicateCandidates(rawCandidates.Where(c => !c.IsTimeSynced)),
            query.DurationSeconds);

        // Pre-select top non-partial synced, or top non-partial regular; NEVER pre-select IsPartial
        ApplyBestMatchSelection(synced, regular);

        var result = new LyricsAggregationResult
        {
            TimeSyncedCandidates = synced,
            RegularCandidates = regular,
            QueriedProviders = queriedProviders,
            SkippedProviderNotices = skippedNotices,
            ServedFromCache = false,
            CachedAtUtc = DateTime.UtcNow
        };

        // Persist non-empty online results to 7-day SQLite cache (avoid caching transient offline empty results)
        if (synced.Count > 0 || regular.Count > 0)
        {
            await _cacheStore.SetAsync(cacheKey, result, ct).ConfigureAwait(false);
        }

        AttachExistingEmbeddedIfNeeded(result, existingEmbeddedLyrics, existingIsSynced, query);
        return result;
    }

    public string DetectLanguageCode(string lyricsText, string fallbackCode = "eng")
    {
        if (string.IsNullOrWhiteSpace(lyricsText))
        {
            return fallbackCode;
        }

        // Strip LRC timestamps before script/word analysis
        var plain = LrcTimestampRegex().Replace(lyricsText, " ");

        int devanagari = 0, gurmukhi = 0, kana = 0, hangul = 0, arabic = 0,
            cyrillic = 0, cjk = 0, thai = 0, greek = 0, hebrew = 0, latin = 0;

        foreach (var ch in plain)
        {
            if (ch is >= '\u0900' and <= '\u097F') devanagari++;
            else if (ch is >= '\u0A00' and <= '\u0A7F') gurmukhi++;
            else if (ch is (>= '\u3040' and <= '\u309F') or (>= '\u30A0' and <= '\u30FF')) kana++;
            else if (ch is (>= '\uAC00' and <= '\uD7AF') or (>= '\u1100' and <= '\u11FF')) hangul++;
            else if (ch is >= '\u0600' and <= '\u06FF') arabic++;
            else if (ch is >= '\u0400' and <= '\u04FF') cyrillic++;
            else if (ch is >= '\u4E00' and <= '\u9FFF') cjk++;
            else if (ch is >= '\u0E00' and <= '\u0E7F') thai++;
            else if (ch is >= '\u0370' and <= '\u03FF') greek++;
            else if (ch is >= '\u0590' and <= '\u05FF') hebrew++;
            else if (char.IsLetter(ch) && ch <= '\u024F') latin++;
        }

        int totalNonLatin = devanagari + gurmukhi + kana + hangul + arabic + cyrillic + cjk + thai + greek + hebrew;
        if (totalNonLatin > 10 && totalNonLatin >= latin * 0.25)
        {
            if (kana >= 5) return "jpn";
            if (hangul >= 5 && hangul >= devanagari && hangul >= cjk) return "kor";
            if (gurmukhi >= 5 && gurmukhi >= devanagari) return "pan";
            if (devanagari >= 5) return "hin";
            if (arabic >= 5) return "ara";
            if (cyrillic >= 5) return "rus";
            if (thai >= 5) return "tha";
            if (greek >= 5) return "ell";
            if (hebrew >= 5) return "heb";
            if (cjk >= 5) return "zho";
        }

        if (latin < 5)
        {
            return fallbackCode;
        }

        return DetectLatinLanguage(plain, fallbackCode);
    }

    private async Task<(List<ILyricsProvider> Enabled, Dictionary<string, int> Priorities, List<string> SkippedNotices)>
        ResolveActiveProvidersAsync(CancellationToken ct)
    {
        var priorities = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["lrclib"] = 1,
            ["musixmatch"] = 2
        };

        var disabledIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (_settingsService != null)
        {
            try
            {
                var settings = await _settingsService.LoadAsync(ct).ConfigureAwait(false);
                foreach (var cfg in settings.Providers.Where(p => p.Category == ProviderCategory.Lyrics))
                {
                    priorities[cfg.Id] = cfg.Priority;
                    if (!cfg.IsEnabled)
                    {
                        disabledIds.Add(cfg.Id);
                    }
                }
            }
            catch
            {
                // Fall back to default provider priority.
            }
        }

        var enabled = new List<ILyricsProvider>();
        var skippedNotices = new List<string>();

        foreach (var provider in _providers.OrderBy(p => priorities.TryGetValue(p.ProviderId, out var pr) ? pr : 100))
        {
            if (disabledIds.Contains(provider.ProviderId))
            {
                skippedNotices.Add($"{provider.DisplayName} is disabled in Sources & API Keys.");
                continue;
            }

            if (provider.RequiresApiKey)
            {
                var hasKey = await _keyStore.HasKeyAsync(provider.ProviderId).ConfigureAwait(false);
                if (!hasKey)
                {
                    skippedNotices.Add($"{provider.DisplayName} skipped — API key not set in Sources & API Keys.");
                    continue;
                }
            }

            enabled.Add(provider);
        }

        return (enabled, priorities, skippedNotices);
    }

    private static List<LyricsQuery> BuildFallbackQueries(LyricsQuery original)
    {
        var attempts = new List<LyricsQuery> { original };

        var normalizedTitle = NormalizeTitle(original.Title);
        var normalizedArtist = NormalizeArtist(original.Artist);
        var normalizedAlbum = string.IsNullOrWhiteSpace(original.Album) ? null : NormalizeTitle(original.Album);

        if (!string.Equals(normalizedTitle, original.Title, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(normalizedArtist, original.Artist, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(normalizedAlbum, original.Album, StringComparison.OrdinalIgnoreCase))
        {
            attempts.Add(new LyricsQuery
            {
                Title = normalizedTitle,
                Artist = normalizedArtist,
                Album = normalizedAlbum,
                DurationSeconds = original.DurationSeconds,
                MusicBrainzRecordingId = original.MusicBrainzRecordingId,
                Isrc = original.Isrc,
                BypassCache = original.BypassCache
            });
        }

        var primaryArtist = ExtractPrimaryArtist(normalizedArtist);
        if (!string.Equals(primaryArtist, normalizedArtist, StringComparison.OrdinalIgnoreCase) ||
            !string.IsNullOrWhiteSpace(normalizedAlbum))
        {
            attempts.Add(new LyricsQuery
            {
                Title = normalizedTitle,
                Artist = primaryArtist,
                Album = null,
                DurationSeconds = original.DurationSeconds,
                MusicBrainzRecordingId = original.MusicBrainzRecordingId,
                Isrc = original.Isrc,
                BypassCache = original.BypassCache
            });
        }

        return attempts;
    }

    public static string NormalizeTitle(string title)
        => QueryNormalizationHelper.NormalizeTitle(title);

    private static string NormalizeArtist(string artist)
        => QueryNormalizationHelper.NormalizeArtist(artist);

    public static string ExtractPrimaryArtist(string artist)
        => QueryNormalizationHelper.ExtractPrimaryArtist(artist);

    private static bool HasStrongSyncedCandidate(List<LyricCandidate> candidates, LyricsQuery query)
    {
        foreach (var c in candidates)
        {
            if (!c.IsTimeSynced || c.IsPartial || string.IsNullOrWhiteSpace(c.Content))
                continue;

            if (query.DurationSeconds.HasValue && query.DurationSeconds.Value > 0 &&
                c.DurationSeconds.HasValue && c.DurationSeconds.Value > 0 &&
                Math.Abs(c.DurationSeconds.Value - query.DurationSeconds.Value) > 5.0)
            {
                continue;
            }

            if (ComputeMatchQuality(c, query) >= 0.55)
            {
                return true;
            }
        }

        return false;
    }

    private static void ApplyDurationTolerance(LyricCandidate candidate, double? localDurationSeconds)
    {
        if (!localDurationSeconds.HasValue || localDurationSeconds.Value <= 0 ||
            !candidate.DurationSeconds.HasValue || candidate.DurationSeconds.Value <= 0)
        {
            candidate.DurationDeltaSeconds = null;
            candidate.SignedDurationDeltaSeconds = null;
            candidate.SuggestedOffsetMs = null;
            candidate.DurationBand = DurationToleranceBand.Unknown;
            return;
        }

        var signedDelta = candidate.DurationSeconds.Value - localDurationSeconds.Value;
        var absDelta = Math.Abs(signedDelta);
        candidate.DurationDeltaSeconds = Math.Round(absDelta, 2);
        candidate.SignedDurationDeltaSeconds = Math.Round(signedDelta, 2);
        // Suggested offset = local - candidate (if local is 5s longer, shift lyrics +5000 ms later)
        candidate.SuggestedOffsetMs = candidate.IsTimeSynced && absDelta >= 0.5
            ? (int)Math.Round(-signedDelta * 1000.0)
            : null;
        candidate.DurationBand = absDelta switch
        {
            <= 2.0 => DurationToleranceBand.Good,
            <= 5.0 => DurationToleranceBand.Warning,
            _ => DurationToleranceBand.Mismatch
        };
    }

    private static double ComputeMatchQuality(LyricCandidate candidate, LyricsQuery query)
    {
        var titleScore = ComputeTokenSimilarity(candidate.TrackTitle, query.Title);
        var artistScore = ComputeTokenSimilarity(candidate.ArtistName, query.Artist);
        return Math.Round((titleScore * 0.55) + (artistScore * 0.45), 4);
    }

    private static double ComputeTokenSimilarity(string? a, string? b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b))
        {
            return 0.0;
        }

        var normA = NormalizeForComparison(a);
        var normB = NormalizeForComparison(b);
        if (normA == normB) return 1.0;

        var tokensA = normA.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        var tokensB = normB.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        if (tokensA.Count == 0 || tokensB.Count == 0) return 0.0;

        int overlap = tokensA.Intersect(tokensB).Count();
        int union = tokensA.Union(tokensB).Count();
        return union == 0 ? 0.0 : (double)overlap / union;
    }

    private static double ComputeCompletenessScore(LyricCandidate candidate, double? localDurationSeconds)
    {
        if (string.IsNullOrWhiteSpace(candidate.Content)) return 0.0;

        var lines = candidate.Content
            .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Where(l => !string.IsNullOrWhiteSpace(LrcTimestampRegex().Replace(l, string.Empty)))
            .ToList();

        double lineScore = Math.Min(1.0, lines.Count / 30.0);

        if (candidate.IsTimeSynced && localDurationSeconds.HasValue && localDurationSeconds.Value > 10)
        {
            double maxTimestampSeconds = 0;
            foreach (Match m in LrcTimestampRegex().Matches(candidate.Content))
            {
                if (int.TryParse(m.Groups[1].Value, out var min) &&
                    double.TryParse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture, out var sec))
                {
                    var total = min * 60 + sec;
                    if (total > maxTimestampSeconds) maxTimestampSeconds = total;
                }
            }

            if (maxTimestampSeconds > 0)
            {
                double coverage = Math.Min(1.0, maxTimestampSeconds / (localDurationSeconds.Value * 0.85));
                return (lineScore * 0.5) + (coverage * 0.5);
            }
        }

        return lineScore;
    }

    private static List<LyricCandidate> DeduplicateCandidates(IEnumerable<LyricCandidate> candidates)
    {
        var grouped = new Dictionary<string, LyricCandidate>(StringComparer.Ordinal);
        var ordered = new List<LyricCandidate>();

        foreach (var candidate in candidates)
        {
            var fingerprint = BuildLyricsContentKey(candidate.Content);
            if (string.IsNullOrEmpty(fingerprint))
            {
                continue;
            }

            if (grouped.TryGetValue(fingerprint, out var existing))
            {
                if (!string.Equals(existing.ProviderName, candidate.ProviderName, StringComparison.OrdinalIgnoreCase) &&
                    !existing.AlsoFoundOn.Contains(candidate.ProviderName, StringComparer.OrdinalIgnoreCase))
                {
                    existing.AlsoFoundOn.Add(candidate.ProviderName);
                }

                // Preserve credits and better duration info when merging duplicates
                if (string.IsNullOrWhiteSpace(existing.LyricistCredit) && !string.IsNullOrWhiteSpace(candidate.LyricistCredit))
                    existing.LyricistCredit = candidate.LyricistCredit;
                if (string.IsNullOrWhiteSpace(existing.ComposerCredit) && !string.IsNullOrWhiteSpace(candidate.ComposerCredit))
                    existing.ComposerCredit = candidate.ComposerCredit;
                if (!existing.DurationSeconds.HasValue && candidate.DurationSeconds.HasValue)
                {
                    existing.DurationSeconds = candidate.DurationSeconds;
                    existing.DurationDeltaSeconds = candidate.DurationDeltaSeconds;
                    existing.SignedDurationDeltaSeconds = candidate.SignedDurationDeltaSeconds;
                    existing.SuggestedOffsetMs = candidate.SuggestedOffsetMs;
                    existing.DurationBand = candidate.DurationBand;
                }
                if (existing.IsPartial && !candidate.IsPartial)
                {
                    existing.IsPartial = false;
                    existing.Content = candidate.Content;
                }
            }
            else
            {
                grouped[fingerprint] = candidate;
                ordered.Add(candidate);
            }
        }

        return ordered;
    }

    private static List<LyricCandidate> RankCandidates(List<LyricCandidate> candidates, double? localDurationSeconds)
    {
        static int BandOrder(DurationToleranceBand band) => band switch
        {
            DurationToleranceBand.Good => 0,
            DurationToleranceBand.Warning => 1,
            DurationToleranceBand.Unknown => 2,
            DurationToleranceBand.Mismatch => 3,
            _ => 4
        };

        return candidates
            .OrderBy(c => c.IsPartial ? 1 : 0) // Partial lyrics ALWAYS last
            .ThenBy(c => BandOrder(c.DurationBand))
            .ThenBy(c => c.DurationDeltaSeconds ?? double.MaxValue)
            .ThenByDescending(c => c.MatchScore)
            .ThenByDescending(c => ComputeCompletenessScore(c, localDurationSeconds))
            .ThenBy(c => c.ProviderPriority)
            .ToList();
    }

    private static void ApplyBestMatchSelection(List<LyricCandidate> synced, List<LyricCandidate> regular)
    {
        foreach (var c in synced) c.IsBestMatch = false;
        foreach (var c in regular) c.IsBestMatch = false;

        var topSynced = synced.FirstOrDefault(c => !c.IsPartial);
        if (topSynced != null)
        {
            topSynced.IsBestMatch = true;
            return;
        }

        var topRegular = regular.FirstOrDefault(c => !c.IsPartial);
        if (topRegular != null)
        {
            topRegular.IsBestMatch = true;
        }
    }

    private void AttachExistingEmbeddedIfNeeded(
        LyricsAggregationResult result,
        string? existingEmbeddedLyrics,
        bool existingIsSynced,
        LyricsQuery query)
    {
        if (string.IsNullOrWhiteSpace(existingEmbeddedLyrics))
        {
            return;
        }

        var targetList = existingIsSynced ? result.TimeSyncedCandidates : result.RegularCandidates;
        if (targetList.Any(c => c.IsExistingEmbedded))
        {
            return;
        }

        var existingCandidate = new LyricCandidate
        {
            ProviderName = "Embedded in File",
            TrackTitle = query.Title,
            ArtistName = query.Artist,
            AlbumName = query.Album ?? string.Empty,
            DurationSeconds = query.DurationSeconds,
            DurationDeltaSeconds = query.DurationSeconds.HasValue ? 0 : null,
            DurationBand = query.DurationSeconds.HasValue ? DurationToleranceBand.Good : DurationToleranceBand.Unknown,
            IsTimeSynced = existingIsSynced,
            IsPartial = false,
            IsExistingEmbedded = true,
            Content = existingEmbeddedLyrics,
            LanguageCode = DetectLanguageCode(existingEmbeddedLyrics),
            ProviderPriority = int.MaxValue
        };

        bool anyBestAlready = result.TimeSyncedCandidates.Any(c => c.IsBestMatch) ||
                              result.RegularCandidates.Any(c => c.IsBestMatch);
        if (!anyBestAlready)
        {
            existingCandidate.IsBestMatch = true;
        }

        targetList.Add(existingCandidate);
    }

    private static string BuildLyricsContentKey(string content)
    {
        if (string.IsNullOrWhiteSpace(content)) return string.Empty;
        var stripped = LrcTimestampRegex().Replace(content, string.Empty);
        var sb = new StringBuilder(stripped.Length);
        foreach (var ch in stripped)
        {
            if (char.IsLetterOrDigit(ch))
            {
                sb.Append(char.ToLowerInvariant(ch));
            }
        }
        return sb.ToString();
    }

    private static string NormalizeForComparison(string input)
    {
        var sb = new StringBuilder(input.Length);
        foreach (var ch in input)
        {
            if (char.IsLetterOrDigit(ch)) sb.Append(char.ToLowerInvariant(ch));
            else if (char.IsWhiteSpace(ch)) sb.Append(' ');
        }
        return MultiSpaceRegex().Replace(sb.ToString(), " ").Trim();
    }

    private static string DetectLatinLanguage(string text, string fallbackCode)
    {
        var words = WordRegex().Matches(text.ToLowerInvariant())
            .Select(m => m.Value)
            .ToList();

        if (words.Count < 4)
        {
            return fallbackCode;
        }

        var langStopwords = new Dictionary<string, HashSet<string>>
        {
            ["eng"] = new() { "the", "and", "you", "that", "this", "with", "for", "your", "have", "from", "they", "what", "when", "just", "love", "know", "like" },
            ["spa"] = new() { "que", "los", "las", "por", "para", "con", "una", "pero", "como", "todo", "esta", "este", "cuando", "quiero", "eres", "amor", "corazon" },
            ["fra"] = new() { "les", "des", "une", "que", "dans", "pour", "pas", "plus", "avec", "tout", "mais", "comme", "moi", "toi", "nous", "vous", "suis" },
            ["deu"] = new() { "und", "die", "der", "das", "ich", "nicht", "mit", "ist", "ein", "eine", "dich", "mich", "wir", "aber", "wenn", "doch", "auch" },
            ["ita"] = new() { "che", "non", "per", "una", "con", "sono", "come", "tutto", "piu", "quando", "questo", "quella", "senza", "sempre", "amore", "cuore" },
            ["por"] = new() { "que", "nao", "uma", "com", "para", "por", "voce", "mais", "como", "tudo", "esta", "isso", "meu", "minha", "quando", "agora" }
        };

        string bestLang = fallbackCode;
        int bestHits = 0;

        foreach (var (code, stopSet) in langStopwords)
        {
            int hits = words.Count(w => stopSet.Contains(w));
            if (hits > bestHits)
            {
                bestHits = hits;
                bestLang = code;
            }
        }

        return bestHits >= 2 ? bestLang : fallbackCode;
    }

    [GeneratedRegex(@"\[(\d{1,2}):(\d{2}(?:\.\d{1,3})?)\]")]
    private static partial Regex LrcTimestampRegex();

    [GeneratedRegex(@"\s*[\(\[]\s*(?:feat\.?|ft\.?|featuring)\s+[^\)\]]+[\)\]]|\s+(?:feat\.?|ft\.?|featuring)\s+.+$", RegexOptions.IgnoreCase)]
    private static partial Regex FeatSuffixRegex();

    [GeneratedRegex(@"\s*(?:-\s*(?:Remastered(?:\s+\d{4})?|Radio Edit|Single Version|Live(?:\s+at\s+.+)?|Acoustic|Deluxe Edition|Bonus Track)|[\(\[]\s*(?:Remastered(?:\s+\d{4})?|\d{4}\s+Remaster(?:ed)?|Live(?:\s+at\s+[^\)\]]+)?|Radio Edit|Single Version|Deluxe(?:\s+Edition)?|Explicit|Clean|Album Version|Bonus Track)\s*[\)\]])", RegexOptions.IgnoreCase)]
    private static partial Regex RemasterOrEditionSuffixRegex();

    [GeneratedRegex(@"\s*(?:,|/|;|&|\bfeat\.?\b|\bft\.?\b|\bfeaturing\b|\bx\b)\s*", RegexOptions.IgnoreCase)]
    private static partial Regex PrimaryArtistSplitRegex();

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex MultiSpaceRegex();

    [GeneratedRegex(@"[a-z]{2,}")]
    private static partial Regex WordRegex();
}
