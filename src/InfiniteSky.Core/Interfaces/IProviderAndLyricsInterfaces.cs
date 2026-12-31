using InfiniteSky.Core.Models;

namespace InfiniteSky.Core.Interfaces;

public interface IFingerprintService
{
    bool IsSupported { get; }
    Task<FingerprintResult?> GenerateFingerprintAsync(string filePath, int maxDurationSeconds = 120, CancellationToken ct = default);
}

public interface IMetadataProvider
{
    string ProviderId { get; }
    string DisplayName { get; }
    Task<List<TrackMatchCandidate>> LookupByFingerprintAsync(FingerprintResult fingerprint, CancellationToken ct = default);
    Task<List<TrackMatchCandidate>> SearchAsync(string? title, string? artist, string? album, CancellationToken ct = default);
    Task<TrackMatchCandidate?> EnrichCandidateAsync(TrackMatchCandidate candidate, CancellationToken ct = default);
    Task<(bool Success, string Message)> TestConnectionAsync(CancellationToken ct = default);
}

public class MetadataSearchResult
{
    public List<TrackMatchCandidate> Candidates { get; set; } = new();
    public List<string> QueriedProviders { get; set; } = new();
    public List<string> DiagnosticErrors { get; set; } = new();
    public bool UsedFingerprint { get; set; }
    public bool UsedTagFallback { get; set; }
    public string? AcoustIdNotice { get; set; }
}

public interface IMetadataAggregator
{
    Task<MetadataSearchResult> IdentifyAsync(
        FingerprintResult? fingerprint,
        string? title,
        string? artist,
        string? album,
        double localDurationSeconds = 0,
        CancellationToken ct = default);

    Task<MetadataSearchResult> SearchByTagsAsync(
        string? title,
        string? artist,
        string? album,
        double localDurationSeconds = 0,
        CancellationToken ct = default);

    Task<TrackMatchCandidate> EnrichCandidateAsync(TrackMatchCandidate candidate, CancellationToken ct = default);

    Task<IReadOnlyList<string>> GetActiveSearchProvidersAsync(CancellationToken ct = default);
}

public class LyricsQuery
{
    public string Title { get; set; } = string.Empty;
    public string Artist { get; set; } = string.Empty;
    public string? Album { get; set; }
    public double? DurationSeconds { get; set; }
    public string? MusicBrainzRecordingId { get; set; }
    public string? Isrc { get; set; }
    public bool BypassCache { get; set; }
}

public interface ILyricsProvider
{
    string ProviderId { get; }
    string DisplayName { get; }
    bool RequiresApiKey { get; }
    Task<List<LyricCandidate>> SearchLyricsAsync(LyricsQuery query, CancellationToken ct = default);
    Task<(bool Success, string Message)> TestConnectionAsync(CancellationToken ct = default);
}

public class LyricsAggregationResult
{
    public List<LyricCandidate> TimeSyncedCandidates { get; set; } = new();
    public List<LyricCandidate> RegularCandidates { get; set; } = new();
    public List<string> QueriedProviders { get; set; } = new();
    public List<string> SkippedProviderNotices { get; set; } = new();
    public bool ServedFromCache { get; set; }
    public DateTime? CachedAtUtc { get; set; }
}

public interface ILyricsAggregator
{
    Task<LyricsAggregationResult> SearchAllAsync(LyricsQuery query, string? existingEmbeddedLyrics = null, bool existingIsSynced = false, CancellationToken ct = default);
    string DetectLanguageCode(string lyricsText, string fallbackCode = "eng");
}

public interface ILrcParser
{
    LrcDocument Parse(string lrcText);
    string Serialize(LrcDocument document);
    /// <summary>
    /// Shifts all line and inline timestamps by offsetMs (+ = later, - = earlier),
    /// clamping any negative timestamp to 00:00.00. Never writes [offset:] headers.
    /// </summary>
    LrcDocument ApplyOffset(LrcDocument document, int offsetMs);
    bool IsTimeSynced(string? lyricsText);
    int GetActiveLineIndex(LrcDocument document, TimeSpan playbackPosition, int previewOffsetMs = 0);
}

public class AlbumArtQuery
{
    public string Title { get; set; } = string.Empty;
    public string Artist { get; set; } = string.Empty;
    public string? Album { get; set; }
    public string? MusicBrainzRecordingId { get; set; }
    public string? MusicBrainzReleaseId { get; set; }
    public string? MusicBrainzReleaseGroupId { get; set; }
}

public interface IAlbumArtProvider
{
    string ProviderId { get; }
    string DisplayName { get; }
    bool RequiresApiKey { get; }
    Task<List<AlbumArtCandidate>> SearchArtAsync(AlbumArtQuery query, CancellationToken ct = default);
    Task<(bool Success, string Message)> TestConnectionAsync(CancellationToken ct = default);
}

public interface ISecureKeyStore
{
    Task<string?> GetKeyAsync(string providerId);
    Task SetKeyAsync(string providerId, string apiKey);
    Task RemoveKeyAsync(string providerId);
    Task<bool> HasKeyAsync(string providerId);
}
