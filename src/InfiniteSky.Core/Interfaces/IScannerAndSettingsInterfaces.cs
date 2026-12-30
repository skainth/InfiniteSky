using InfiniteSky.Core.Models;

namespace InfiniteSky.Core.Interfaces;

public class ScanProgress
{
    public int ScannedFiles { get; set; }
    public int TotalFiles { get; set; }
    public int AddedFiles { get; set; }
    public int UpdatedFiles { get; set; }
    public int SkippedUnchangedFiles { get; set; }
    public int RemovedFiles { get; set; }
    public string? CurrentFolder { get; set; }
}

public sealed class SubfolderInfo
{
    public string FolderPath { get; init; } = string.Empty;
    public string SourceFolderPath { get; init; } = string.Empty;
    public int DirectTrackCount { get; init; }
}

public sealed class SubfolderDiscoveryResult
{
    public int TotalTrackCount { get; init; }
    public List<SubfolderInfo> Subfolders { get; init; } = new();
}

public interface ILibraryScanner
{
    Task<ScanProgress> ScanAllFoldersAsync(IProgress<ScanProgress>? progress = null, CancellationToken ct = default, bool forceRescan = false);
    Task<ScanProgress> ScanFolderAsync(SourceFolderConfig folder, IProgress<ScanProgress>? progress = null, CancellationToken ct = default, bool forceRescan = false);
    Task<List<TrackItem>> QueryTracksAsync(string? searchQuery = null, string? sourceFolderFilter = null, AudioFormat? formatFilter = null, TrackSortOrder sortOrder = TrackSortOrder.DateAddedNewest, LyricsFilter lyricsFilter = LyricsFilter.All, CancellationToken ct = default, LibraryHealthFilter healthFilter = LibraryHealthFilter.All, QualityFilter qualityFilter = QualityFilter.All);
    Task<List<string>> GetSubfoldersAsync(string? sourceFolderFilter = null, CancellationToken ct = default);
    Task<SubfolderDiscoveryResult> GetSubfolderSummaryAsync(string? sourceFolderFilter = null, CancellationToken ct = default);
    Task<TrackItem?> GetTrackByPathAsync(string filePath, CancellationToken ct = default);
    Task<TrackItem?> RefreshTrackFromDiskAsync(string filePath, CancellationToken ct = default);
    Task<TrackItem?> AnalyzeTrackQualityAsync(string filePath, bool forceReanalyze = false, CancellationToken ct = default);
    Task<int> AnalyzeAllTracksQualityAsync(IProgress<ScanProgress>? progress = null, bool forceReanalyze = false, CancellationToken ct = default);
    Task RemoveTrackByPathAsync(string filePath, CancellationToken ct = default);
    Task<int> RemoveTracksForFolderAsync(string sourceFolderPath, CancellationToken ct = default);
    Task<List<TrackItem>> PruneMissingTracksAsync(CancellationToken ct = default);
    Task UpdateTrackAfterAppWriteAsync(string oldFilePath, string newFilePath, TrackMetadata writtenMetadata, CancellationToken ct = default);
    Task<List<string>> SuggestArtistsAsync(string activeToken, int limit = 15, CancellationToken ct = default);
    Task<List<string>> SuggestGenresAsync(string activeToken, int limit = 15, CancellationToken ct = default);
    Task AddSuggestionsAsync(IEnumerable<string> artists, IEnumerable<string> genres, CancellationToken ct = default);
}

public interface ISmartFolderRuleEvaluator
{
    /// <summary>
    /// Evaluates enabled smart folder rules against metadata using case-insensitive contains matching.
    /// Returns matching configured destination folders (deduplicated by label).
    /// </summary>
    List<DestinationFolderConfig> EvaluateMatches(
        TrackMetadata metadata,
        IEnumerable<SmartFolderRule> rules,
        IEnumerable<DestinationFolderConfig> destinationFolders);
}

public interface ISettingsService
{
    Task<AppSettings> LoadAsync(CancellationToken ct = default);
    Task SaveAsync(AppSettings settings, CancellationToken ct = default);
    Task<string> ExportSettingsJsonAsync(bool includeApiKeys = false, string? passphrase = null, CancellationToken ct = default);
    Task<AppSettings> ImportSettingsJsonAsync(string json, string? passphrase = null, CancellationToken ct = default);
}
