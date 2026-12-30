using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Models;
using TagLib;
using TagLib.Id3v2;
using TagLib.Ogg;

namespace InfiniteSky.Core.Services.Scanner;

/// <summary>
/// Recursively scans configured source folders for .mp3 and .flac files, maintains an
/// incremental SQLite index with preserved DateAddedUtc, powers fast search/sort queries,
/// and populates the local artist &amp; genre auto-suggest cache.
/// </summary>
public class LibraryScannerService : ILibraryScanner
{
    private const string ArtistCategory = "artist";
    private const string GenreCategory = "genre";
    private const int ScanBatchFlushSize = 50;

    /// <summary>
    /// Hard wall-clock timeout per file for spectral quality analysis so a hung native
    /// decoder or stalled cloud-backed file can never freeze a library scan.
    /// </summary>
    public TimeSpan QualityAnalysisFileTimeout { get; set; } = TimeSpan.FromSeconds(15);

    private static readonly char[] MultiValueSeparators = ['/', ',', ';'];
    private const int MaxScanRecursionDepth = 32;
    private static readonly Regex LrcTimestampRegex = new(
        @"\[\d{1,2}:\d{2}(?:\.\d{1,3})?\]",
        RegexOptions.Compiled,
        TimeSpan.FromMilliseconds(500));

    private readonly LibraryDatabase _database;
    private readonly ISettingsService _settingsService;
    private readonly ITagService? _tagService;
    private readonly IPlatformFolderService? _platformFolderService;
    private readonly IAudioQualityAnalyzer? _qualityAnalyzer;

    public LibraryScannerService(
        LibraryDatabase database,
        ISettingsService settingsService,
        ITagService? tagService = null,
        IPlatformFolderService? platformFolderService = null,
        IAudioQualityAnalyzer? qualityAnalyzer = null)
    {
        _database = database ?? throw new ArgumentNullException(nameof(database));
        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
        _tagService = tagService;
        _platformFolderService = platformFolderService;
        _qualityAnalyzer = qualityAnalyzer;
    }

    public async Task<ScanProgress> ScanAllFoldersAsync(
        IProgress<ScanProgress>? progress = null,
        CancellationToken ct = default,
        bool forceRescan = false)
    {
        var settings = await _settingsService.LoadAsync(ct).ConfigureAwait(false);
        var aggregate = new ScanProgress();
        var folderStatusChanged = false;

        foreach (var folder in settings.SourceFolders)
        {
            ct.ThrowIfCancellationRequested();

            var prevAccessible = folder.IsAccessible;
            var prevCanRead = folder.CanRead;
            var prevCanWrite = folder.CanWrite;

            var folderProgress = new Progress<ScanProgress>(p =>
            {
                progress?.Report(new ScanProgress
                {
                    ScannedFiles = aggregate.ScannedFiles + p.ScannedFiles,
                    AddedFiles = aggregate.AddedFiles + p.AddedFiles,
                    UpdatedFiles = aggregate.UpdatedFiles + p.UpdatedFiles,
                    SkippedUnchangedFiles = aggregate.SkippedUnchangedFiles + p.SkippedUnchangedFiles,
                    RemovedFiles = aggregate.RemovedFiles + p.RemovedFiles,
                    CurrentFolder = p.CurrentFolder
                });
            });

            var result = await ScanFolderAsync(folder, folderProgress, ct, forceRescan).ConfigureAwait(false);

            aggregate.ScannedFiles += result.ScannedFiles;
            aggregate.AddedFiles += result.AddedFiles;
            aggregate.UpdatedFiles += result.UpdatedFiles;
            aggregate.SkippedUnchangedFiles += result.SkippedUnchangedFiles;
            aggregate.RemovedFiles += result.RemovedFiles;
            aggregate.CurrentFolder = result.CurrentFolder;

            if (prevAccessible != folder.IsAccessible ||
                prevCanRead != folder.CanRead ||
                prevCanWrite != folder.CanWrite)
            {
                folderStatusChanged = true;
            }
        }

        if (folderStatusChanged)
        {
            await _settingsService.SaveAsync(settings, ct).ConfigureAwait(false);
        }

        // Purge any indexed tracks belonging to source folders that are no longer configured.
        var orphansRemoved = await PurgeOrphanTracksAsync(settings.SourceFolders, ct).ConfigureAwait(false);
        aggregate.RemovedFiles += orphansRemoved;

        progress?.Report(CloneProgress(aggregate));
        return aggregate;
    }

    public async Task<ScanProgress> ScanFolderAsync(
        SourceFolderConfig folder,
        IProgress<ScanProgress>? progress = null,
        CancellationToken ct = default,
        bool forceRescan = false)
    {
        if (folder == null)
            throw new ArgumentNullException(nameof(folder));

        var state = new ScanProgress { CurrentFolder = folder.Path };

        if (string.IsNullOrWhiteSpace(folder.Path))
        {
            folder.IsAccessible = false;
            folder.CanRead = false;
            return state;
        }

        var normalizedRoot = NormalizePath(folder.Path);

        // Verify folder accessibility without deleting existing rows if inaccessible (PRD FR-10.5).
        var isAccessible = await CheckFolderAccessibilityAsync(folder, normalizedRoot, ct).ConfigureAwait(false);
        if (!isAccessible)
        {
            folder.IsAccessible = false;
            folder.CanRead = false;
            progress?.Report(CloneProgress(state));
            return state;
        }

        folder.IsAccessible = true;
        folder.CanRead = true;

        var conn = await _database.GetConnectionAsync(ct).ConfigureAwait(false);
        var pathComparer = GetPathComparer();

        var existingForFolder = await LoadTracksForSourceFolderAsync(conn, normalizedRoot, pathComparer)
            .ConfigureAwait(false);

        var isFirstScanOfFolder = existingForFolder.Count == 0;

        // Immediately prune indexed tracks in this accessible folder that were removed externally
        // so stale rows are cleaned up up-front even before long tag/quality scans finish.
        var missingUpfront = new List<TrackRecord>();
        var remainingExistingForFolder = new List<TrackRecord>(existingForFolder.Count);
        foreach (var rec in existingForFolder)
        {
            ct.ThrowIfCancellationRequested();
            if (!System.IO.File.Exists(NormalizePath(rec.FilePath)))
            {
                missingUpfront.Add(rec);
            }
            else
            {
                remainingExistingForFolder.Add(rec);
            }
        }

        if (missingUpfront.Count > 0)
        {
            await conn.RunInTransactionAsync(syncConn =>
            {
                foreach (var del in missingUpfront)
                {
                    syncConn.Delete(del);
                }
            }).ConfigureAwait(false);
            state.RemovedFiles += missingUpfront.Count;
        }

        existingForFolder = remainingExistingForFolder;

        var existingByPath = new Dictionary<string, TrackRecord>(pathComparer);
        var duplicateCaseRecords = new List<TrackRecord>();
        foreach (var rec in existingForFolder)
        {
            var recNormPath = NormalizePath(rec.FilePath);
            if (existingByPath.TryGetValue(recNormPath, out var prior))
            {
                duplicateCaseRecords.Add(prior);
            }
            existingByPath[recNormPath] = rec;
        }

        if (duplicateCaseRecords.Count > 0)
        {
            await conn.RunInTransactionAsync(syncConn =>
            {
                foreach (var dup in duplicateCaseRecords)
                {
                    syncConn.Delete(dup);
                }
            }).ConfigureAwait(false);
            state.RemovedFiles += duplicateCaseRecords.Count;
            var dupIds = duplicateCaseRecords.Select(d => d.Id).ToHashSet();
            existingForFolder = existingForFolder.Where(r => !dupIds.Contains(r.Id)).ToList();
        }

        var seenPaths = new HashSet<string>(pathComparer);
        var toInsert = new List<TrackRecord>();
        var toUpdate = new List<TrackRecord>();
        var discoveredArtists = new List<string>();
        var discoveredGenres = new List<string>();

        var useWindowsCreationTime = IsWindowsPlatform();
        var progressClock = Stopwatch.StartNew();

        foreach (var filePath in EnumerateAudioFilesRecursive(normalizedRoot, ct))
        {
            ct.ThrowIfCancellationRequested();

            var normalizedFilePath = NormalizePath(filePath);
            seenPaths.Add(normalizedFilePath);

            FileInfo fileInfo;
            try
            {
                fileInfo = new FileInfo(normalizedFilePath);
                if (!fileInfo.Exists)
                    continue;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            var fileSize = fileInfo.Length;
            var lastModifiedUtc = EnsureUtc(fileInfo.LastWriteTimeUtc);

            if (existingByPath.TryGetValue(normalizedFilePath, out var existing))
            {
                var actualFileName = Path.GetFileName(normalizedFilePath);
                var actualFolderPath = Path.GetDirectoryName(normalizedFilePath) ?? string.Empty;
                var pathOrNameChanged =
                    !string.Equals(existing.FilePath, normalizedFilePath, StringComparison.Ordinal) ||
                    !string.Equals(existing.FileName, actualFileName, StringComparison.Ordinal) ||
                    !string.Equals(existing.FolderPath, actualFolderPath, StringComparison.Ordinal);

                var isUnchangedOnDisk = !forceRescan &&
                    existing.FileSizeBytes == fileSize &&
                    Math.Abs((EnsureUtc(existing.LastModifiedUtc) - lastModifiedUtc).TotalMilliseconds) < 10;

                if (isUnchangedOnDisk)
                {
                    var recordModified = false;
                    if (pathOrNameChanged)
                    {
                        existing.FilePath = normalizedFilePath;
                        existing.FileName = actualFileName;
                        existing.FolderPath = actualFolderPath;
                        recordModified = true;
                    }

                    // If audio quality has not been analyzed yet, run spectral analysis once and cache it.
                    if (NeedsQualityAnalysis(existing) &&
                        _qualityAnalyzer is { IsSupported: true })
                    {
                        var quality = await TryAnalyzeQualityAsync(
                            normalizedFilePath,
                            (AudioFormat)existing.Format,
                            existing.BitrateKbps,
                            ct).ConfigureAwait(false);
                        if (quality != null)
                        {
                            ApplyQualityToRecord(existing, quality);
                            recordModified = true;
                        }
                        else
                        {
                            ApplyQualityFailureToRecord(existing);
                            toUpdate.Add(existing);
                            if (recordModified)
                                state.UpdatedFiles++;
                            else
                                state.SkippedUnchangedFiles++;
                            state.ScannedFiles++;
                            ReportThrottled(progress, state, progressClock);
                            if (toInsert.Count + toUpdate.Count >= ScanBatchFlushSize)
                                await FlushScanBatchAsync(conn, toInsert, toUpdate).ConfigureAwait(false);
                            continue;
                        }
                    }

                    if (recordModified)
                    {
                        toUpdate.Add(existing);
                        state.UpdatedFiles++;
                    }
                    else
                    {
                        state.SkippedUnchangedFiles++;
                    }

                    state.ScannedFiles++;
                    ReportThrottled(progress, state, progressClock);
                    if (toInsert.Count + toUpdate.Count >= ScanBatchFlushSize)
                        await FlushScanBatchAsync(conn, toInsert, toUpdate).ConfigureAwait(false);
                    continue;
                }

                // File modified (or explicit Refresh force-rescan): re-read summary tags and preserve original DateAddedUtc.
                var summary = await ReadSummaryTagsAsync(normalizedFilePath, ct).ConfigureAwait(false);
                var needsQuality = _qualityAnalyzer is { IsSupported: true } &&
                    (NeedsQualityAnalysis(existing) || !isUnchangedOnDisk);
                if (forceRescan && !needsQuality && !HasSummaryChanged(existing, normalizedFilePath, normalizedRoot, fileSize, lastModifiedUtc, summary))
                {
                    state.SkippedUnchangedFiles++;
                    state.ScannedFiles++;
                    ReportThrottled(progress, state, progressClock);
                    continue;
                }

                ApplySummaryToRecord(existing, normalizedFilePath, normalizedRoot, fileSize, lastModifiedUtc, summary);
                if (needsQuality && _qualityAnalyzer is { IsSupported: true })
                {
                    var quality = await TryAnalyzeQualityAsync(
                        normalizedFilePath,
                        (AudioFormat)existing.Format,
                        summary.BitrateKbps,
                        ct).ConfigureAwait(false);
                    if (quality != null)
                        ApplyQualityToRecord(existing, quality);
                    else
                        ApplyQualityFailureToRecord(existing);
                }

                toUpdate.Add(existing);
                discoveredArtists.AddRange(summary.ArtistTokens);
                discoveredGenres.AddRange(summary.GenreTokens);

                state.UpdatedFiles++;
                state.ScannedFiles++;
                ReportThrottled(progress, state, progressClock);
                if (toInsert.Count + toUpdate.Count >= ScanBatchFlushSize)
                    await FlushScanBatchAsync(conn, toInsert, toUpdate).ConfigureAwait(false);
            }
            else
            {
                var summary = await ReadSummaryTagsAsync(normalizedFilePath, ct).ConfigureAwait(false);
                var dateAddedUtc = ComputeDateAddedUtc(fileInfo, isFirstScanOfFolder, useWindowsCreationTime);

                var record = new TrackRecord
                {
                    DateAddedUtc = dateAddedUtc
                };
                ApplySummaryToRecord(record, normalizedFilePath, normalizedRoot, fileSize, lastModifiedUtc, summary);
                if (_qualityAnalyzer is { IsSupported: true })
                {
                    var quality = await TryAnalyzeQualityAsync(
                        normalizedFilePath,
                        (AudioFormat)record.Format,
                        summary.BitrateKbps,
                        ct).ConfigureAwait(false);
                    if (quality != null)
                        ApplyQualityToRecord(record, quality);
                    else
                        ApplyQualityFailureToRecord(record);
                }

                toInsert.Add(record);
                discoveredArtists.AddRange(summary.ArtistTokens);
                discoveredGenres.AddRange(summary.GenreTokens);

                state.AddedFiles++;
                state.ScannedFiles++;
                ReportThrottled(progress, state, progressClock);
                if (toInsert.Count + toUpdate.Count >= ScanBatchFlushSize)
                    await FlushScanBatchAsync(conn, toInsert, toUpdate).ConfigureAwait(false);
            }
        }

        // Identify any additional files removed during this scan from this accessible folder.
        var toDelete = existingForFolder
            .Where(r => !seenPaths.Contains(NormalizePath(r.FilePath)))
            .ToList();
        state.RemovedFiles += toDelete.Count;

        if (toInsert.Count > 0 || toUpdate.Count > 0 || toDelete.Count > 0)
        {
            await FlushScanBatchAsync(conn, toInsert, toUpdate, toDelete).ConfigureAwait(false);
        }

        if (discoveredArtists.Count > 0 || discoveredGenres.Count > 0)
        {
            await AddSuggestionsAsync(discoveredArtists, discoveredGenres, ct).ConfigureAwait(false);
        }

        progress?.Report(CloneProgress(state));
        return state;
    }

    public async Task<List<TrackItem>> QueryTracksAsync(
        string? searchQuery = null,
        string? sourceFolderFilter = null,
        AudioFormat? formatFilter = null,
        TrackSortOrder sortOrder = TrackSortOrder.DateAddedNewest,
        LyricsFilter lyricsFilter = LyricsFilter.All,
        CancellationToken ct = default,
        LibraryHealthFilter healthFilter = LibraryHealthFilter.All,
        QualityFilter qualityFilter = QualityFilter.All)
    {
        var conn = await _database.GetConnectionAsync(ct).ConfigureAwait(false);
        var settings = await _settingsService.LoadAsync(ct).ConfigureAwait(false);

        var pathComparer = GetPathComparer();
        var folderMap = new Dictionary<string, SourceFolderConfig>(pathComparer);
        foreach (var sf in settings.SourceFolders)
        {
            if (!string.IsNullOrWhiteSpace(sf.Path))
            {
                folderMap[NormalizePath(sf.Path)] = sf;
            }
        }

        var query = conn.Table<TrackRecord>();

        if (formatFilter.HasValue && formatFilter.Value != AudioFormat.Unknown)
        {
            var formatInt = (int)formatFilter.Value;
            query = query.Where(t => t.Format == formatInt);
        }

        var records = await query.ToListAsync().ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();

        IEnumerable<TrackRecord> filtered = records;

        // When source folders are configured, exclude any stale tracks from removed folders.
        if (folderMap.Count > 0)
        {
            filtered = filtered.Where(r =>
                !string.IsNullOrWhiteSpace(r.SourceFolderPath) &&
                folderMap.ContainsKey(NormalizePath(r.SourceFolderPath)));
        }

        if (!string.IsNullOrWhiteSpace(sourceFolderFilter))
        {
            var normalizedFilter = NormalizePath(sourceFolderFilter);
            var filterPrefix = normalizedFilter.EndsWith(Path.DirectorySeparatorChar)
                ? normalizedFilter
                : normalizedFilter + Path.DirectorySeparatorChar;
            var pathComparison = IsCaseInsensitiveFileSystem()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;

            filtered = filtered.Where(r =>
                pathComparer.Equals(NormalizePath(r.SourceFolderPath), normalizedFilter) ||
                NormalizePath(r.FilePath).StartsWith(filterPrefix, pathComparison));
        }

        if (lyricsFilter == LyricsFilter.WithLyrics)
        {
            filtered = filtered.Where(r => r.HasLyrics);
        }
        else if (lyricsFilter == LyricsFilter.WithoutLyrics)
        {
            filtered = filtered.Where(r => !r.HasLyrics);
        }

        filtered = healthFilter switch
        {
            LibraryHealthFilter.NeedsTags => filtered.Where(r =>
                string.IsNullOrWhiteSpace(r.Title) || string.IsNullOrWhiteSpace(r.Artists)),
            LibraryHealthFilter.NoArt => filtered.Where(r => !r.HasEmbeddedArt),
            LibraryHealthFilter.NoLyrics => filtered.Where(r => !r.HasLyrics),
            LibraryHealthFilter.UnsyncedLyrics => filtered.Where(r => r.HasLyrics && !r.HasSyncedLyrics),
            _ => filtered
        };

        filtered = qualityFilter switch
        {
            QualityFilter.Fail => filtered.Where(r => r.QualityStatus == (int)AudioQualityStatus.Fail),
            QualityFilter.Warn => filtered.Where(r => r.QualityStatus == (int)AudioQualityStatus.Warn),
            QualityFilter.Pass => filtered.Where(r => r.QualityStatus == (int)AudioQualityStatus.Pass),
            _ => filtered
        };

        string? foldedNeedle = null;
        string? normalizedPathNeedle = null;
        string? alphaNumNeedle = null;
        if (!string.IsNullOrWhiteSpace(searchQuery))
        {
            var needle = searchQuery.Trim();
            foldedNeedle = FoldDiacritics(needle);
            normalizedPathNeedle = FoldDiacritics(needle.Replace('\\', '/'));
            alphaNumNeedle = FoldAlphaNumeric(foldedNeedle);
            filtered = filtered.Where(r => MatchesSearchQuery(r, foldedNeedle, normalizedPathNeedle, alphaNumNeedle));
        }

        var sorted = sortOrder switch
        {
            TrackSortOrder.DateAddedOldest => filtered
                .OrderBy(r => r.DateAddedUtc)
                .ThenBy(r => r.FileName, StringComparer.OrdinalIgnoreCase),
            TrackSortOrder.FileNameAsc => filtered
                .OrderBy(r => r.FileName, StringComparer.OrdinalIgnoreCase),
            TrackSortOrder.TitleAsc => filtered
                .OrderBy(r => string.IsNullOrEmpty(r.Title) ? r.FileName : r.Title, StringComparer.OrdinalIgnoreCase)
                .ThenBy(r => r.FileName, StringComparer.OrdinalIgnoreCase),
            TrackSortOrder.ArtistAsc => filtered
                .OrderBy(r => string.IsNullOrEmpty(r.Artists) ? r.FileName : r.Artists, StringComparer.OrdinalIgnoreCase)
                .ThenBy(r => r.Title, StringComparer.OrdinalIgnoreCase),
            TrackSortOrder.DateModifiedNewest => filtered
                .OrderByDescending(r => r.LastModifiedUtc)
                .ThenBy(r => r.FileName, StringComparer.OrdinalIgnoreCase),
            _ => filtered
                .OrderByDescending(r => r.DateAddedUtc)
                .ThenBy(r => r.FileName, StringComparer.OrdinalIgnoreCase)
        };

        var items = new List<TrackItem>();
        foreach (var rec in sorted)
        {
            var (isAccessible, isReadOnly) = ResolveFolderFlags(rec.SourceFolderPath, folderMap);
            var item = rec.ToTrackItem(isAccessible, isReadOnly);
            if (foldedNeedle != null &&
                normalizedPathNeedle != null &&
                alphaNumNeedle != null &&
                !MatchesMetadataOrFileName(rec, foldedNeedle, alphaNumNeedle) &&
                MatchesPath(rec, normalizedPathNeedle, alphaNumNeedle))
            {
                item.SearchMatchedFolderLabel = ComputeRelativeFolderDisplay(rec.FolderPath, rec.SourceFolderPath);
            }
            items.Add(item);
        }

        return items;
    }

    public async Task<List<string>> GetSubfoldersAsync(
        string? sourceFolderFilter = null,
        CancellationToken ct = default)
    {
        var summary = await GetSubfolderSummaryAsync(sourceFolderFilter, ct).ConfigureAwait(false);
        return summary.Subfolders.Select(s => s.FolderPath).ToList();
    }

    public async Task<SubfolderDiscoveryResult> GetSubfolderSummaryAsync(
        string? sourceFolderFilter = null,
        CancellationToken ct = default)
    {
        var conn = await _database.GetConnectionAsync(ct).ConfigureAwait(false);
        var settings = await _settingsService.LoadAsync(ct).ConfigureAwait(false);

        var pathComparer = GetPathComparer();
        var configuredRoots = new HashSet<string>(pathComparer);
        foreach (var sf in settings.SourceFolders)
        {
            if (!string.IsNullOrWhiteSpace(sf.Path))
            {
                configuredRoots.Add(NormalizePath(sf.Path));
            }
        }

        var records = await conn.Table<TrackRecord>().ToListAsync().ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();

        IEnumerable<TrackRecord> filtered = records;

        if (configuredRoots.Count > 0)
        {
            filtered = filtered.Where(r =>
                !string.IsNullOrWhiteSpace(r.SourceFolderPath) &&
                configuredRoots.Contains(NormalizePath(r.SourceFolderPath)));
        }

        string? normalizedFilter = null;
        string? filterPrefix = null;
        var pathComparison = IsCaseInsensitiveFileSystem()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        if (!string.IsNullOrWhiteSpace(sourceFolderFilter))
        {
            normalizedFilter = NormalizePath(sourceFolderFilter);
            filterPrefix = normalizedFilter.EndsWith(Path.DirectorySeparatorChar)
                ? normalizedFilter
                : normalizedFilter + Path.DirectorySeparatorChar;

            filtered = filtered.Where(r =>
                pathComparer.Equals(NormalizePath(r.SourceFolderPath), normalizedFilter) ||
                NormalizePath(r.FilePath).StartsWith(filterPrefix, pathComparison));
        }

        int totalTrackCount = 0;
        var subfolderCounts = new Dictionary<string, (string SourceRoot, int Count)>(pathComparer);
        foreach (var rec in filtered)
        {
            totalTrackCount++;

            if (string.IsNullOrWhiteSpace(rec.FolderPath))
                continue;

            var folderNorm = NormalizePath(rec.FolderPath);
            var sourceNorm = string.IsNullOrWhiteSpace(rec.SourceFolderPath)
                ? string.Empty
                : NormalizePath(rec.SourceFolderPath);

            // Exclude the root folder itself so only actual subfolders are listed.
            if (!string.IsNullOrWhiteSpace(normalizedFilter))
            {
                if (pathComparer.Equals(folderNorm, normalizedFilter))
                    continue;
            }
            else if (!string.IsNullOrEmpty(sourceNorm) && pathComparer.Equals(folderNorm, sourceNorm))
            {
                continue;
            }

            if (subfolderCounts.TryGetValue(folderNorm, out var entry))
            {
                subfolderCounts[folderNorm] = (entry.SourceRoot, entry.Count + 1);
            }
            else
            {
                subfolderCounts[folderNorm] = (sourceNorm, 1);
            }
        }

        var subfolders = subfolderCounts
            .OrderBy(kvp => kvp.Key, StringComparer.OrdinalIgnoreCase)
            .Select(kvp => new SubfolderInfo
            {
                FolderPath = kvp.Key,
                SourceFolderPath = kvp.Value.SourceRoot,
                DirectTrackCount = kvp.Value.Count
            })
            .ToList();

        return new SubfolderDiscoveryResult
        {
            TotalTrackCount = totalTrackCount,
            Subfolders = subfolders
        };
    }

    private static bool MatchesSearchQuery(
        TrackRecord record,
        string foldedNeedle,
        string normalizedPathNeedle,
        string alphaNumNeedle) =>
        MatchesMetadataOrFileName(record, foldedNeedle, alphaNumNeedle) ||
        MatchesPath(record, normalizedPathNeedle, alphaNumNeedle);

    private static bool MatchesMetadataOrFileName(
        TrackRecord record,
        string foldedNeedle,
        string alphaNumNeedle) =>
        MatchesTextField(record.FileName, foldedNeedle, alphaNumNeedle) ||
        MatchesTextField(record.Title, foldedNeedle, alphaNumNeedle) ||
        MatchesTextField(record.Artists, foldedNeedle, alphaNumNeedle) ||
        MatchesTextField(record.Album, foldedNeedle, alphaNumNeedle) ||
        MatchesTextField(record.Genre, foldedNeedle, alphaNumNeedle);

    private static bool MatchesPath(
        TrackRecord record,
        string normalizedPathNeedle,
        string alphaNumNeedle) =>
        MatchesPathField(record.FilePath, normalizedPathNeedle, alphaNumNeedle) ||
        MatchesPathField(record.FolderPath, normalizedPathNeedle, alphaNumNeedle);

    private static string ComputeRelativeFolderDisplay(string? folderPath, string? sourceFolderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath))
            return string.Empty;

        var trimmedFolder = folderPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (!string.IsNullOrWhiteSpace(sourceFolderPath))
        {
            var trimmedRoot = sourceFolderPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (trimmedFolder.StartsWith(trimmedRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
                trimmedFolder.StartsWith(trimmedRoot + Path.AltDirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                var rel = trimmedFolder.Substring(trimmedRoot.Length + 1);
                if (!string.IsNullOrWhiteSpace(rel))
                    return rel.Replace('\\', '/').Replace("/", " / ");
            }
        }

        var leaf = Path.GetFileName(trimmedFolder);
        return string.IsNullOrWhiteSpace(leaf) ? trimmedFolder : leaf;
    }

    private static bool MatchesTextField(string? value, string foldedNeedle, string alphaNumNeedle)
    {
        if (string.IsNullOrEmpty(value))
            return false;

        var folded = FoldDiacritics(value);
        if (folded.Contains(foldedNeedle, StringComparison.Ordinal))
            return true;

        return alphaNumNeedle.Length >= 2 &&
               FoldAlphaNumeric(folded).Contains(alphaNumNeedle, StringComparison.Ordinal);
    }

    private static bool MatchesPathField(string? path, string normalizedPathNeedle, string alphaNumNeedle)
    {
        if (string.IsNullOrEmpty(path))
            return false;

        var foldedPath = FoldDiacritics(path.Replace('\\', '/'));
        if (foldedPath.Contains(normalizedPathNeedle, StringComparison.Ordinal))
            return true;

        return alphaNumNeedle.Length >= 2 &&
               FoldAlphaNumeric(foldedPath).Contains(alphaNumNeedle, StringComparison.Ordinal);
    }

    internal static string FoldDiacritics(string input)
    {
        if (string.IsNullOrEmpty(input))
            return string.Empty;

        var decomposed = input.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
        {
            var category = CharUnicodeInfo.GetUnicodeCategory(ch);
            if (category == UnicodeCategory.NonSpacingMark)
                continue;

            switch (char.ToLowerInvariant(ch))
            {
                case 'ø':
                    sb.Append('o');
                    break;
                case 'ł':
                    sb.Append('l');
                    break;
                case 'đ':
                    sb.Append('d');
                    break;
                case 'ß':
                    sb.Append("ss");
                    break;
                case 'æ':
                    sb.Append("ae");
                    break;
                case 'œ':
                    sb.Append("oe");
                    break;
                default:
                    sb.Append(char.ToLowerInvariant(ch));
                    break;
            }
        }

        return sb.ToString();
    }

    internal static string FoldAlphaNumeric(string foldedLowerInput)
    {
        if (string.IsNullOrEmpty(foldedLowerInput))
            return string.Empty;

        var sb = new StringBuilder(foldedLowerInput.Length);
        foreach (var ch in foldedLowerInput)
        {
            if (char.IsLetterOrDigit(ch))
                sb.Append(ch);
        }

        return sb.ToString();
    }

    public async Task<TrackItem?> GetTrackByPathAsync(string filePath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return null;

        var conn = await _database.GetConnectionAsync(ct).ConfigureAwait(false);
        var normalized = NormalizePath(filePath);
        var record = await FindTrackRecordByPathAsync(conn, normalized).ConfigureAwait(false);
        if (record == null)
            return null;

        var settings = await _settingsService.LoadAsync(ct).ConfigureAwait(false);
        var pathComparer = GetPathComparer();
        var folderMap = new Dictionary<string, SourceFolderConfig>(pathComparer);
        foreach (var sf in settings.SourceFolders)
        {
            if (!string.IsNullOrWhiteSpace(sf.Path))
            {
                folderMap[NormalizePath(sf.Path)] = sf;
            }
        }

        var (isAccessible, isReadOnly) = ResolveFolderFlags(record.SourceFolderPath, folderMap);
        return record.ToTrackItem(isAccessible, isReadOnly);
    }

    public async Task<TrackItem?> RefreshTrackFromDiskAsync(string filePath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return null;

        var normalized = ResolveActualDiskPath(NormalizePath(filePath));
        FileInfo fileInfo;
        try
        {
            fileInfo = new FileInfo(normalized);
            if (!fileInfo.Exists)
                return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        var conn = await _database.GetConnectionAsync(ct).ConfigureAwait(false);
        var settings = await _settingsService.LoadAsync(ct).ConfigureAwait(false);
        var existing = await FindTrackRecordByPathAsync(conn, normalized).ConfigureAwait(false);

        var fileSize = fileInfo.Length;
        var lastModifiedUtc = EnsureUtc(fileInfo.LastWriteTimeUtc);
        var summary = await ReadSummaryTagsAsync(normalized, ct).ConfigureAwait(false);
        var sourceFolderPath = FindBestOwningSourceFolder(normalized, settings.SourceFolders)
            ?? existing?.SourceFolderPath
            ?? NormalizePath(Path.GetDirectoryName(normalized) ?? string.Empty);

        var record = existing ?? new TrackRecord
        {
            DateAddedUtc = ComputeDateAddedUtc(fileInfo, isFirstScanOfFolder: false, IsWindowsPlatform())
        };

        ApplySummaryToRecord(record, normalized, sourceFolderPath, fileSize, lastModifiedUtc, summary);
        var fileChangedOrUnanalyzed = existing == null ||
            record.QualityStatus == (int)AudioQualityStatus.Unknown ||
            existing.FileSizeBytes != fileSize ||
            Math.Abs((EnsureUtc(existing.LastModifiedUtc) - lastModifiedUtc).TotalMilliseconds) >= 10;

        if (fileChangedOrUnanalyzed && _qualityAnalyzer is { IsSupported: true })
        {
            var quality = await TryAnalyzeQualityAsync(normalized, (AudioFormat)record.Format, summary.BitrateKbps, ct).ConfigureAwait(false);
            if (quality != null)
                ApplyQualityToRecord(record, quality);
        }

        await conn.RunInTransactionAsync(syncConn =>
        {
            if (record.Id > 0)
                syncConn.Update(record);
            else
                syncConn.Insert(record);

            var nowUtc = DateTime.UtcNow;
            UpsertSuggestionBatch(syncConn, ArtistCategory, summary.ArtistTokens, nowUtc);
            UpsertSuggestionBatch(syncConn, GenreCategory, summary.GenreTokens, nowUtc);
        }).ConfigureAwait(false);

        var pathComparer = GetPathComparer();
        var folderMap = new Dictionary<string, SourceFolderConfig>(pathComparer);
        foreach (var sf in settings.SourceFolders)
        {
            if (!string.IsNullOrWhiteSpace(sf.Path))
            {
                folderMap[NormalizePath(sf.Path)] = sf;
            }
        }

        var (isAccessible, isReadOnly) = ResolveFolderFlags(record.SourceFolderPath, folderMap);
        return record.ToTrackItem(isAccessible, isReadOnly);
    }

    public async Task<TrackItem?> AnalyzeTrackQualityAsync(
        string filePath,
        bool forceReanalyze = false,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(filePath) || _qualityAnalyzer is not { IsSupported: true })
            return await GetTrackByPathAsync(filePath, ct).ConfigureAwait(false);

        var normalized = NormalizePath(filePath);
        if (!System.IO.File.Exists(normalized))
            return null;

        var conn = await _database.GetConnectionAsync(ct).ConfigureAwait(false);
        var record = await FindTrackRecordByPathAsync(conn, normalized).ConfigureAwait(false);

        if (record != null && !forceReanalyze && record.QualityStatus != (int)AudioQualityStatus.Unknown)
        {
            return await GetTrackByPathAsync(normalized, ct).ConfigureAwait(false);
        }

        var format = record != null
            ? (AudioFormat)record.Format
            : DetectAudioFormat(normalized, AudioFormat.Unknown);
        var bitrate = record?.BitrateKbps ?? 0;

        if (bitrate <= 0)
        {
            var summary = await ReadSummaryTagsAsync(normalized, ct).ConfigureAwait(false);
            format = DetectAudioFormat(normalized, format);
            bitrate = summary.BitrateKbps;
        }

        var quality = await TryAnalyzeQualityAsync(normalized, format, bitrate, ct).ConfigureAwait(false);
        if (quality == null)
            return record?.ToTrackItem();

        if (record != null)
        {
            ApplyQualityToRecord(record, quality);
            await conn.UpdateAsync(record).ConfigureAwait(false);
            return await GetTrackByPathAsync(normalized, ct).ConfigureAwait(false);
        }

        // Transient file (e.g., dragged & dropped outside configured source folders)
        var transient = new TrackItem
        {
            FilePath = normalized,
            FileName = Path.GetFileName(normalized),
            FolderPath = Path.GetDirectoryName(normalized) ?? string.Empty,
            Format = format,
            BitrateKbps = bitrate
        };
        transient.ApplyQualityResult(quality);
        return transient;
    }

    public async Task<int> AnalyzeAllTracksQualityAsync(
        IProgress<ScanProgress>? progress = null,
        bool forceReanalyze = false,
        CancellationToken ct = default)
    {
        if (_qualityAnalyzer is not { IsSupported: true })
            return 0;

        var conn = await _database.GetConnectionAsync(ct).ConfigureAwait(false);
        var allRecords = await conn.Table<TrackRecord>().ToListAsync().ConfigureAwait(false);
        var targets = forceReanalyze
            ? allRecords
            : allRecords.Where(NeedsQualityAnalysis).ToList();

        var state = new ScanProgress { TotalFiles = targets.Count };
        int analyzed = 0;
        var progressClock = Stopwatch.StartNew();

        if (targets.Count > 0)
        {
            progress?.Report(CloneProgress(state));
        }

        foreach (var rec in targets)
        {
            ct.ThrowIfCancellationRequested();
            var normalized = NormalizePath(rec.FilePath);
            if (!System.IO.File.Exists(normalized))
            {
                state.ScannedFiles++;
                ReportThrottled(progress, state, progressClock, fileInterval: 5);
                continue;
            }

            var quality = await TryAnalyzeQualityAsync(
                normalized,
                (AudioFormat)rec.Format,
                rec.BitrateKbps,
                ct).ConfigureAwait(false);

            state.ScannedFiles++;
            if (quality != null)
            {
                ApplyQualityToRecord(rec, quality);
                await conn.UpdateAsync(rec).ConfigureAwait(false);
                analyzed++;
                state.UpdatedFiles = analyzed;
            }
            else
            {
                ApplyQualityFailureToRecord(rec);
                await conn.UpdateAsync(rec).ConfigureAwait(false);
            }

            state.CurrentFolder = rec.FolderPath;
            ReportThrottled(progress, state, progressClock, fileInterval: 5);
        }

        progress?.Report(CloneProgress(state));
        return analyzed;
    }

    private async Task<AudioQualityResult?> TryAnalyzeQualityAsync(
        string filePath,
        AudioFormat format,
        int bitrateKbps,
        CancellationToken ct)
    {
        if (_qualityAnalyzer is not { IsSupported: true })
            return null;

        try
        {
            var analyzeTask = _qualityAnalyzer.AnalyzeFileAsync(filePath, format, bitrateKbps, null, ct);
            return await analyzeTask.WaitAsync(QualityAnalysisFileTimeout, ct).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            return null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    private static bool NeedsQualityAnalysis(TrackRecord record)
    {
        return record.QualityStatus == (int)AudioQualityStatus.Unknown &&
               record.QualityAnalyzedUtc == null;
    }

    private static void ApplyQualityToRecord(TrackRecord record, AudioQualityResult quality)
    {
        record.QualityStatus = (int)quality.Status;
        record.QualityCutoffKhz = quality.CutoffKhz;
        record.QualityNyquistKhz = quality.NyquistKhz;
        record.QualityConfidence = quality.ConfidencePercent;
        record.QualityProbableSource = quality.ProbableSource ?? string.Empty;
        record.QualityReason = quality.Reason ?? string.Empty;
        record.QualityTags = quality.SerializeTags();
        record.QualitySpectrumCsv = quality.SerializeSpectrumCsv();
        record.QualityAnalyzedUtc = quality.AnalyzedAtUtc;
    }

    private static void ApplyQualityFailureToRecord(TrackRecord record)
    {
        record.QualityStatus = (int)AudioQualityStatus.Unknown;
        record.QualityCutoffKhz = 0;
        record.QualityConfidence = 0;
        record.QualityProbableSource = "Unreadable audio stream";
        record.QualityReason = "Could not decode audio stream (corrupt file or decode timeout).";
        record.QualityTags = string.Empty;
        record.QualitySpectrumCsv = string.Empty;
        record.QualityAnalyzedUtc = DateTime.UtcNow;
    }

    private static async Task FlushScanBatchAsync(
        SQLite.SQLiteAsyncConnection conn,
        List<TrackRecord> toInsert,
        List<TrackRecord> toUpdate,
        List<TrackRecord>? toDelete = null)
    {
        if (toInsert.Count == 0 && toUpdate.Count == 0 && (toDelete == null || toDelete.Count == 0))
            return;

        await conn.RunInTransactionAsync(syncConn =>
        {
            if (toDelete != null)
            {
                foreach (var del in toDelete)
                {
                    syncConn.Delete(del);
                }
            }

            foreach (var upd in toUpdate)
            {
                syncConn.Update(upd);
            }

            foreach (var ins in toInsert)
            {
                // Guard against overlapping source folders where the same FilePath may already exist.
                var duplicate = syncConn.Table<TrackRecord>()
                    .FirstOrDefault(t => t.FilePath == ins.FilePath);
                if (duplicate != null)
                {
                    ins.Id = duplicate.Id;
                    ins.DateAddedUtc = duplicate.DateAddedUtc;
                    syncConn.Update(ins);
                }
                else
                {
                    syncConn.Insert(ins);
                }
            }
        }).ConfigureAwait(false);

        toInsert.Clear();
        toUpdate.Clear();
    }

    public async Task RemoveTrackByPathAsync(string filePath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return;

        var conn = await _database.GetConnectionAsync(ct).ConfigureAwait(false);
        var normalized = NormalizePath(filePath);
        var record = await FindTrackRecordByPathAsync(conn, normalized).ConfigureAwait(false);
        if (record != null)
        {
            await conn.DeleteAsync(record).ConfigureAwait(false);
        }
    }

    public async Task<int> RemoveTracksForFolderAsync(string sourceFolderPath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(sourceFolderPath))
            return 0;

        var conn = await _database.GetConnectionAsync(ct).ConfigureAwait(false);
        var settings = await _settingsService.LoadAsync(ct).ConfigureAwait(false);
        var pathComparer = GetPathComparer();
        var normalizedRemoved = NormalizePath(sourceFolderPath);
        var removedPrefix = normalizedRemoved.EndsWith(Path.DirectorySeparatorChar)
            ? normalizedRemoved
            : normalizedRemoved + Path.DirectorySeparatorChar;
        var comparison = IsCaseInsensitiveFileSystem()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        var remainingFolders = settings.SourceFolders
            .Where(f => !string.IsNullOrWhiteSpace(f.Path) &&
                        !pathComparer.Equals(NormalizePath(f.Path), normalizedRemoved))
            .ToList();

        var allRecords = await conn.Table<TrackRecord>().ToListAsync().ConfigureAwait(false);
        var toDelete = new List<TrackRecord>();
        var toRehome = new List<TrackRecord>();

        foreach (var rec in allRecords)
        {
            var recSource = NormalizePath(rec.SourceFolderPath);
            var recPath = NormalizePath(rec.FilePath);
            var belongsToRemoved = pathComparer.Equals(recSource, normalizedRemoved) ||
                                   recPath.StartsWith(removedPrefix, comparison);

            if (!belongsToRemoved)
                continue;

            var rehomedRoot = FindBestOwningSourceFolder(recPath, remainingFolders);
            if (!string.IsNullOrWhiteSpace(rehomedRoot))
            {
                if (!pathComparer.Equals(recSource, rehomedRoot))
                {
                    rec.SourceFolderPath = rehomedRoot;
                    toRehome.Add(rec);
                }
            }
            else
            {
                toDelete.Add(rec);
            }
        }

        if (toDelete.Count > 0 || toRehome.Count > 0)
        {
            await conn.RunInTransactionAsync(syncConn =>
            {
                foreach (var upd in toRehome)
                    syncConn.Update(upd);
                foreach (var del in toDelete)
                    syncConn.Delete(del);
            }).ConfigureAwait(false);
        }

        return toDelete.Count;
    }

    public async Task<List<TrackItem>> PruneMissingTracksAsync(CancellationToken ct = default)
    {
        var settings = await _settingsService.LoadAsync(ct).ConfigureAwait(false);
        if (settings.SourceFolders.Count == 0)
            return new List<TrackItem>();

        var pathComparer = GetPathComparer();
        var activeRoots = new HashSet<string>(pathComparer);
        var accessibleRoots = new HashSet<string>(pathComparer);

        foreach (var folder in settings.SourceFolders)
        {
            ct.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(folder.Path))
                continue;

            var normalizedRoot = NormalizePath(folder.Path);
            activeRoots.Add(normalizedRoot);

            if (CanReadFolderForPrune(normalizedRoot))
            {
                accessibleRoots.Add(normalizedRoot);
            }
        }

        var conn = await _database.GetConnectionAsync(ct).ConfigureAwait(false);
        var allRecords = await conn.Table<TrackRecord>().ToListAsync().ConfigureAwait(false);
        if (allRecords.Count == 0)
            return new List<TrackItem>();

        var toDelete = new List<TrackRecord>();
        var toRehome = new List<TrackRecord>();

        foreach (var rec in allRecords)
        {
            ct.ThrowIfCancellationRequested();
            var recSource = NormalizePath(rec.SourceFolderPath);
            var recPath = NormalizePath(rec.FilePath);

            if (!activeRoots.Contains(recSource))
            {
                var rehomedRoot = FindBestOwningSourceFolder(recPath, settings.SourceFolders);
                if (!string.IsNullOrWhiteSpace(rehomedRoot))
                {
                    if (accessibleRoots.Contains(rehomedRoot) && !System.IO.File.Exists(recPath))
                    {
                        toDelete.Add(rec);
                    }
                    else
                    {
                        rec.SourceFolderPath = rehomedRoot;
                        toRehome.Add(rec);
                    }
                }
                else
                {
                    toDelete.Add(rec);
                }
                continue;
            }

            // PRD FR-10.5: Never prune tracks from currently inaccessible folders so they
            // remain visible (greyed out) with the Access-Lost recovery banner.
            if (!accessibleRoots.Contains(recSource))
                continue;

            if (!System.IO.File.Exists(recPath))
            {
                toDelete.Add(rec);
            }
        }

        if (toDelete.Count > 0 || toRehome.Count > 0)
        {
            await conn.RunInTransactionAsync(syncConn =>
            {
                foreach (var upd in toRehome)
                    syncConn.Update(upd);
                foreach (var del in toDelete)
                    syncConn.Delete(del);
            }).ConfigureAwait(false);
        }

        return toDelete.Select(r => r.ToTrackItem()).ToList();
    }

    private bool CanReadFolderForPrune(string normalizedRoot)
    {
        if (_platformFolderService is { IsAndroid: true } && !_platformFolderService.HasAllFilesAccess())
            return false;

        try
        {
            if (!Directory.Exists(normalizedRoot))
                return false;

            using var enumerator = Directory.EnumerateFileSystemEntries(normalizedRoot).GetEnumerator();
            _ = enumerator.MoveNext();
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or DirectoryNotFoundException or IOException)
        {
            return false;
        }
    }

    private async Task<int> PurgeOrphanTracksAsync(List<SourceFolderConfig> configuredFolders, CancellationToken ct)
    {
        var conn = await _database.GetConnectionAsync(ct).ConfigureAwait(false);
        var pathComparer = GetPathComparer();
        var activeRoots = new HashSet<string>(
            configuredFolders
                .Where(f => !string.IsNullOrWhiteSpace(f.Path))
                .Select(f => NormalizePath(f.Path)),
            pathComparer);

        var allRecords = await conn.Table<TrackRecord>().ToListAsync().ConfigureAwait(false);
        var toDelete = new List<TrackRecord>();
        var toRehome = new List<TrackRecord>();

        foreach (var rec in allRecords)
        {
            var recSource = NormalizePath(rec.SourceFolderPath);
            if (activeRoots.Contains(recSource))
                continue;

            var rehomedRoot = FindBestOwningSourceFolder(NormalizePath(rec.FilePath), configuredFolders);
            if (!string.IsNullOrWhiteSpace(rehomedRoot))
            {
                rec.SourceFolderPath = rehomedRoot;
                toRehome.Add(rec);
            }
            else
            {
                toDelete.Add(rec);
            }
        }

        if (toDelete.Count > 0 || toRehome.Count > 0)
        {
            await conn.RunInTransactionAsync(syncConn =>
            {
                foreach (var upd in toRehome)
                    syncConn.Update(upd);
                foreach (var del in toDelete)
                    syncConn.Delete(del);
            }).ConfigureAwait(false);
        }

        return toDelete.Count;
    }

    private string? FindBestOwningSourceFolder(string normalizedFilePath, List<SourceFolderConfig> sourceFolders)
    {
        var comparison = IsCaseInsensitiveFileSystem()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        string? bestMatch = null;
        foreach (var sf in sourceFolders)
        {
            if (string.IsNullOrWhiteSpace(sf.Path))
                continue;

            var normalizedSf = NormalizePath(sf.Path);
            var prefix = normalizedSf.EndsWith(Path.DirectorySeparatorChar)
                ? normalizedSf
                : normalizedSf + Path.DirectorySeparatorChar;

            if (normalizedFilePath.StartsWith(prefix, comparison))
            {
                if (bestMatch == null || normalizedSf.Length > bestMatch.Length)
                {
                    bestMatch = normalizedSf;
                }
            }
        }

        return bestMatch;
    }

    public async Task UpdateTrackAfterAppWriteAsync(
        string oldFilePath,
        string newFilePath,
        TrackMetadata writtenMetadata,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(newFilePath))
            throw new ArgumentException("New file path must not be empty.", nameof(newFilePath));
        if (writtenMetadata == null)
            throw new ArgumentNullException(nameof(writtenMetadata));

        var conn = await _database.GetConnectionAsync(ct).ConfigureAwait(false);
        var settings = await _settingsService.LoadAsync(ct).ConfigureAwait(false);

        var normalizedOld = string.IsNullOrWhiteSpace(oldFilePath) ? string.Empty : NormalizePath(oldFilePath);
        var normalizedNew = NormalizePath(newFilePath);
        var pathComparer = GetPathComparer();

        TrackRecord? existing = null;
        if (!string.IsNullOrEmpty(normalizedOld))
        {
            existing = await FindTrackRecordByPathAsync(conn, normalizedOld).ConfigureAwait(false);
        }

        var existingAtNew = pathComparer.Equals(normalizedOld, normalizedNew)
            ? existing
            : await FindTrackRecordByPathAsync(conn, normalizedNew).ConfigureAwait(false);

        // Preserve original DateAddedUtc across in-app renames and moves (PRD FR-1.5).
        var preservedDateAddedUtc = existing != null
            ? EnsureUtc(existing.DateAddedUtc)
            : existingAtNew != null
                ? EnsureUtc(existingAtNew.DateAddedUtc)
                : DateTime.UtcNow;

        long fileSizeBytes = writtenMetadata.TechDetails.FileSizeBytes;
        DateTime lastModifiedUtc = writtenMetadata.TechDetails.LastModifiedUtc != default
            ? EnsureUtc(writtenMetadata.TechDetails.LastModifiedUtc)
            : DateTime.UtcNow;

        try
        {
            var fi = new FileInfo(normalizedNew);
            if (fi.Exists)
            {
                fileSizeBytes = fi.Length;
                lastModifiedUtc = EnsureUtc(fi.LastWriteTimeUtc);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Fall back to TechDetails values if file stat fails.
        }

        var sourceFolderPath = FindBestOwningSourceFolder(normalizedNew, settings.SourceFolders)
            ?? NormalizePath(Path.GetDirectoryName(normalizedNew) ?? string.Empty);

        var targetRecord = existing ?? existingAtNew ?? new TrackRecord();
        targetRecord.FilePath = normalizedNew;
        targetRecord.FileName = Path.GetFileName(normalizedNew);
        targetRecord.FolderPath = Path.GetDirectoryName(normalizedNew) ?? string.Empty;
        targetRecord.SourceFolderPath = sourceFolderPath;
        targetRecord.Format = (int)DetectAudioFormat(normalizedNew, writtenMetadata.TechDetails.Format);
        targetRecord.FileSizeBytes = fileSizeBytes;
        targetRecord.LastModifiedUtc = lastModifiedUtc;
        targetRecord.DateAddedUtc = preservedDateAddedUtc;
        targetRecord.Title = writtenMetadata.Title ?? string.Empty;
        targetRecord.Artists = string.Join(", ", SplitAndCleanTokens(writtenMetadata.Artists));
        targetRecord.Album = writtenMetadata.Album ?? string.Empty;
        targetRecord.Genre = string.Join(", ", SplitAndCleanTokens(writtenMetadata.Genres));
        targetRecord.BitrateKbps = writtenMetadata.TechDetails.BitrateKbps > 0
            ? writtenMetadata.TechDetails.BitrateKbps
            : targetRecord.BitrateKbps;
        targetRecord.DurationSeconds = writtenMetadata.TechDetails.Duration.TotalSeconds > 0
            ? writtenMetadata.TechDetails.Duration.TotalSeconds
            : targetRecord.DurationSeconds;
        targetRecord.HasEmbeddedArt = !writtenMetadata.RemoveAlbumArt &&
                                      writtenMetadata.AlbumArt != null &&
                                      writtenMetadata.AlbumArt.Bytes.Length > 0;
        targetRecord.HasLyrics = !string.IsNullOrWhiteSpace(writtenMetadata.Lyrics);
        targetRecord.HasSyncedLyrics = targetRecord.HasLyrics &&
                                       (writtenMetadata.IsSyncedLyrics || LrcTimestampRegex.IsMatch(writtenMetadata.Lyrics!));
        targetRecord.MusicBrainzRecordingId = writtenMetadata.MusicBrainzRecordingId;
        targetRecord.AcoustId = writtenMetadata.AcoustId;

        await conn.RunInTransactionAsync(syncConn =>
        {
            // If overwriting a different existing row at newFilePath, remove it first to satisfy UNIQUE(FilePath).
            if (existingAtNew != null && existing != null && existingAtNew.Id != existing.Id)
            {
                syncConn.Delete(existingAtNew);
            }

            if (targetRecord.Id > 0)
            {
                syncConn.Update(targetRecord);
            }
            else
            {
                syncConn.Insert(targetRecord);
            }
        }).ConfigureAwait(false);

        // Immediately add newly saved artists, album artists, and genres to auto-suggest cache (PRD FR-5.3).
        var allArtists = writtenMetadata.Artists.Concat(writtenMetadata.AlbumArtists);
        await AddSuggestionsAsync(allArtists, writtenMetadata.Genres, ct).ConfigureAwait(false);
    }

    public Task<List<string>> SuggestArtistsAsync(string activeToken, int limit = 15, CancellationToken ct = default)
    {
        return SuggestByCategoryAsync(ArtistCategory, activeToken, limit, ct);
    }

    public Task<List<string>> SuggestGenresAsync(string activeToken, int limit = 15, CancellationToken ct = default)
    {
        return SuggestByCategoryAsync(GenreCategory, activeToken, limit, ct);
    }

    public async Task AddSuggestionsAsync(
        IEnumerable<string> artists,
        IEnumerable<string> genres,
        CancellationToken ct = default)
    {
        var artistTokens = SplitAndCleanTokens(artists);
        var genreTokens = SplitAndCleanTokens(genres);

        if (artistTokens.Count == 0 && genreTokens.Count == 0)
            return;

        var conn = await _database.GetConnectionAsync(ct).ConfigureAwait(false);
        var now = DateTime.UtcNow;

        await conn.RunInTransactionAsync(syncConn =>
        {
            UpsertSuggestionBatch(syncConn, ArtistCategory, artistTokens, now);
            UpsertSuggestionBatch(syncConn, GenreCategory, genreTokens, now);
        }).ConfigureAwait(false);
    }

    private async Task<List<string>> SuggestByCategoryAsync(
        string category,
        string activeToken,
        int limit,
        CancellationToken ct)
    {
        if (limit <= 0)
            return new List<string>();

        var conn = await _database.GetConnectionAsync(ct).ConfigureAwait(false);
        var segment = ExtractActiveSegment(activeToken);
        var normalizedSegment = segment.ToLowerInvariant();

        var records = await conn.Table<SuggestionRecord>()
            .Where(s => s.Category == category)
            .ToListAsync()
            .ConfigureAwait(false);

        ct.ThrowIfCancellationRequested();

        if (string.IsNullOrEmpty(normalizedSegment))
        {
            return records
                .OrderByDescending(r => r.UsageCount)
                .ThenBy(r => r.Value, StringComparer.OrdinalIgnoreCase)
                .Take(limit)
                .Select(r => r.Value)
                .ToList();
        }

        return records
            .Where(r => r.NormalizedValue.Contains(normalizedSegment, StringComparison.Ordinal))
            .OrderByDescending(r => r.NormalizedValue.StartsWith(normalizedSegment, StringComparison.Ordinal))
            .ThenByDescending(r => r.UsageCount)
            .ThenBy(r => r.Value, StringComparer.OrdinalIgnoreCase)
            .Take(limit)
            .Select(r => r.Value)
            .ToList();
    }

    private static void UpsertSuggestionBatch(
        SQLite.SQLiteConnection syncConn,
        string category,
        List<string> tokens,
        DateTime nowUtc)
    {
        if (tokens.Count == 0)
            return;

        // Deduplicate within this batch while counting occurrences.
        var counts = new Dictionary<string, (string Display, int Count)>(StringComparer.OrdinalIgnoreCase);
        foreach (var token in tokens)
        {
            var normalized = token.ToLowerInvariant();
            if (counts.TryGetValue(normalized, out var existing))
            {
                counts[normalized] = (existing.Display, existing.Count + 1);
            }
            else
            {
                counts[normalized] = (token, 1);
            }
        }

        foreach (var kvp in counts)
        {
            var normalized = kvp.Key;
            var uniqueKey = $"{category}:{normalized}";
            var record = syncConn.Table<SuggestionRecord>()
                .FirstOrDefault(s => s.UniqueKey == uniqueKey);

            if (record != null)
            {
                record.UsageCount += kvp.Value.Count;
                record.LastUsedUtc = nowUtc;
                syncConn.Update(record);
            }
            else
            {
                syncConn.Insert(new SuggestionRecord
                {
                    UniqueKey = uniqueKey,
                    Category = category,
                    Value = kvp.Value.Display,
                    NormalizedValue = normalized,
                    UsageCount = kvp.Value.Count,
                    LastUsedUtc = nowUtc
                });
            }
        }
    }

    private async Task<bool> CheckFolderAccessibilityAsync(
        SourceFolderConfig folder,
        string normalizedRoot,
        CancellationToken ct)
    {
        if (_platformFolderService != null)
        {
            try
            {
                var access = await _platformFolderService.CheckFolderAccessAsync(normalizedRoot, ct)
                    .ConfigureAwait(false);
                folder.CanWrite = access.CanWrite;
                return access.Exists && access.CanRead;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                return false;
            }
        }

        try
        {
            if (!Directory.Exists(normalizedRoot))
                return false;

            // Verify we can actually enumerate entries (catches revoked permissions).
            using var enumerator = Directory.EnumerateFileSystemEntries(normalizedRoot).GetEnumerator();
            _ = enumerator.MoveNext();
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or DirectoryNotFoundException or IOException)
        {
            return false;
        }
    }

    private static IEnumerable<string> EnumerateAudioFilesRecursive(string rootPath, CancellationToken ct)
    {
        var pathComparer = OperatingSystem.IsWindows() || OperatingSystem.IsAndroid()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;
        var visitedDirs = new HashSet<string>(pathComparer);
        var pending = new Stack<(string Path, int Depth)>();

        var normalizedRoot = NormalizePath(rootPath);
        if (!string.IsNullOrEmpty(normalizedRoot))
        {
            visitedDirs.Add(normalizedRoot);
            pending.Push((normalizedRoot, 0));
        }

        while (pending.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var (currentDir, depth) = pending.Pop();

            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(currentDir);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or DirectoryNotFoundException or IOException)
            {
                continue;
            }

            foreach (var file in files)
            {
                ct.ThrowIfCancellationRequested();
                if (IsSupportedAudioExtension(file))
                {
                    yield return file;
                }
            }

            if (depth >= MaxScanRecursionDepth)
                continue;

            IEnumerable<string> subDirs;
            try
            {
                subDirs = Directory.EnumerateDirectories(currentDir);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or DirectoryNotFoundException or IOException)
            {
                continue;
            }

            foreach (var subDir in subDirs)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    // Guard against directory symlinks / NTFS junctions causing infinite loops or root escapes.
                    if ((System.IO.File.GetAttributes(subDir) & FileAttributes.ReparsePoint) != 0)
                        continue;

                    var normalizedSub = NormalizePath(subDir);
                    if (!string.IsNullOrEmpty(normalizedSub) && visitedDirs.Add(normalizedSub))
                    {
                        pending.Push((normalizedSub, depth + 1));
                    }
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or DirectoryNotFoundException or IOException)
                {
                    continue;
                }
            }
        }
    }

    private async Task<TagSummary> ReadSummaryTagsAsync(string filePath, CancellationToken ct)
    {
        if (_tagService != null)
        {
            try
            {
                var metadata = await _tagService.ReadMetadataAsync(filePath, ct).ConfigureAwait(false);
                var artistTokens = SplitAndCleanTokens(metadata.Artists.Concat(metadata.AlbumArtists));
                var genreTokens = SplitAndCleanTokens(metadata.Genres);

                return new TagSummary
                {
                    Title = metadata.Title ?? string.Empty,
                    ArtistsDisplay = string.Join(", ", SplitAndCleanTokens(metadata.Artists)),
                    Album = metadata.Album ?? string.Empty,
                    GenreDisplay = string.Join(", ", genreTokens),
                    BitrateKbps = metadata.TechDetails.BitrateKbps,
                    DurationSeconds = metadata.TechDetails.Duration.TotalSeconds,
                    HasEmbeddedArt = metadata.AlbumArt != null && metadata.AlbumArt.Bytes.Length > 0,
                    HasLyrics = !string.IsNullOrWhiteSpace(metadata.Lyrics),
                    HasSyncedLyrics = !string.IsNullOrWhiteSpace(metadata.Lyrics) &&
                                      (metadata.IsSyncedLyrics || LrcTimestampRegex.IsMatch(metadata.Lyrics)),
                    MusicBrainzRecordingId = metadata.MusicBrainzRecordingId,
                    AcoustId = metadata.AcoustId,
                    ArtistTokens = artistTokens,
                    GenreTokens = genreTokens
                };
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                // Fall back to direct TagLibSharp read or filename-only summary.
            }
        }

        return ReadSummaryWithTagLib(filePath);
    }

    private static TagSummary ReadSummaryWithTagLib(string filePath)
    {
        try
        {
            using var tlFile = TagLib.File.Create(filePath);
            var tag = tlFile.Tag;

            var artists = SplitAndCleanTokens(tag.Performers ?? Array.Empty<string>());
            var albumArtists = SplitAndCleanTokens(tag.AlbumArtists ?? Array.Empty<string>());
            var genres = SplitAndCleanTokens(tag.Genres ?? Array.Empty<string>());

            var lyrics = tag.Lyrics;
            var hasLyrics = !string.IsNullOrWhiteSpace(lyrics);
            var hasSyncedLyrics = hasLyrics && LrcTimestampRegex.IsMatch(lyrics!);

            string? acoustId = null;
            if (tlFile.GetTag(TagTypes.Xiph) is XiphComment xiph)
            {
                acoustId = xiph.GetFirstField("ACOUSTID_ID");
            }
            else if (tlFile.GetTag(TagTypes.Id3v2) is TagLib.Id3v2.Tag id3v2)
            {
                var frame = UserTextInformationFrame.Get(id3v2, "Acoustid Id", false)
                            ?? UserTextInformationFrame.Get(id3v2, "ACOUSTID_ID", false);
                acoustId = frame?.Text?.FirstOrDefault();
            }

            return new TagSummary
            {
                Title = tag.Title ?? string.Empty,
                ArtistsDisplay = string.Join(", ", artists),
                Album = tag.Album ?? string.Empty,
                GenreDisplay = string.Join(", ", genres),
                BitrateKbps = tlFile.Properties?.AudioBitrate ?? 0,
                DurationSeconds = tlFile.Properties?.Duration.TotalSeconds ?? 0,
                HasEmbeddedArt = tag.Pictures != null && tag.Pictures.Length > 0,
                HasLyrics = hasLyrics,
                HasSyncedLyrics = hasSyncedLyrics,
                MusicBrainzRecordingId = string.IsNullOrWhiteSpace(tag.MusicBrainzTrackId)
                    ? null
                    : tag.MusicBrainzTrackId,
                AcoustId = string.IsNullOrWhiteSpace(acoustId) ? null : acoustId,
                ArtistTokens = artists.Concat(albumArtists).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                GenreTokens = genres
            };
        }
        catch
        {
            return new TagSummary();
        }
    }

    private static void ApplySummaryToRecord(
        TrackRecord record,
        string normalizedFilePath,
        string normalizedSourceFolder,
        long fileSizeBytes,
        DateTime lastModifiedUtc,
        TagSummary summary)
    {
        record.FilePath = normalizedFilePath;
        record.FileName = Path.GetFileName(normalizedFilePath);
        record.FolderPath = Path.GetDirectoryName(normalizedFilePath) ?? string.Empty;
        record.SourceFolderPath = normalizedSourceFolder;
        record.Format = (int)DetectAudioFormat(normalizedFilePath, AudioFormat.Unknown);
        record.FileSizeBytes = fileSizeBytes;
        record.LastModifiedUtc = lastModifiedUtc;
        record.Title = summary.Title;
        record.Artists = summary.ArtistsDisplay;
        record.Album = summary.Album;
        record.Genre = summary.GenreDisplay;
        record.BitrateKbps = summary.BitrateKbps;
        record.DurationSeconds = summary.DurationSeconds;
        record.HasEmbeddedArt = summary.HasEmbeddedArt;
        record.HasLyrics = summary.HasLyrics;
        record.HasSyncedLyrics = summary.HasSyncedLyrics;
        record.MusicBrainzRecordingId = summary.MusicBrainzRecordingId;
        record.AcoustId = summary.AcoustId;
    }

    private static bool HasSummaryChanged(
        TrackRecord existing,
        string normalizedFilePath,
        string normalizedSourceFolder,
        long fileSizeBytes,
        DateTime lastModifiedUtc,
        TagSummary summary)
    {
        return existing.FileSizeBytes != fileSizeBytes ||
               Math.Abs((EnsureUtc(existing.LastModifiedUtc) - lastModifiedUtc).TotalMilliseconds) >= 10 ||
               !string.Equals(existing.SourceFolderPath, normalizedSourceFolder, StringComparison.Ordinal) ||
               !string.Equals(existing.FilePath, normalizedFilePath, StringComparison.Ordinal) ||
               !string.Equals(existing.FileName, Path.GetFileName(normalizedFilePath), StringComparison.Ordinal) ||
               !string.Equals(existing.FolderPath, Path.GetDirectoryName(normalizedFilePath) ?? string.Empty, StringComparison.Ordinal) ||
               !string.Equals(existing.Title, summary.Title, StringComparison.Ordinal) ||
               !string.Equals(existing.Artists, summary.ArtistsDisplay, StringComparison.Ordinal) ||
               !string.Equals(existing.Album, summary.Album, StringComparison.Ordinal) ||
               !string.Equals(existing.Genre, summary.GenreDisplay, StringComparison.Ordinal) ||
               existing.BitrateKbps != summary.BitrateKbps ||
               Math.Abs(existing.DurationSeconds - summary.DurationSeconds) >= 0.01 ||
               existing.HasEmbeddedArt != summary.HasEmbeddedArt ||
               existing.HasLyrics != summary.HasLyrics ||
               existing.HasSyncedLyrics != summary.HasSyncedLyrics ||
               !string.Equals(existing.MusicBrainzRecordingId, summary.MusicBrainzRecordingId, StringComparison.Ordinal) ||
               !string.Equals(existing.AcoustId, summary.AcoustId, StringComparison.Ordinal);
    }

    private static DateTime ComputeDateAddedUtc(
        FileInfo fileInfo,
        bool isFirstScanOfFolder,
        bool useWindowsCreationTime)
    {
        if (!isFirstScanOfFolder)
            return DateTime.UtcNow;

        if (useWindowsCreationTime)
        {
            var created = EnsureUtc(fileInfo.CreationTimeUtc);
            if (created.Year >= 1980)
                return created;
        }

        return EnsureUtc(fileInfo.LastWriteTimeUtc);
    }

    private async Task<List<TrackRecord>> LoadTracksForSourceFolderAsync(
        SQLite.SQLiteAsyncConnection conn,
        string normalizedRoot,
        StringComparer pathComparer)
    {
        var all = await conn.Table<TrackRecord>().ToListAsync().ConfigureAwait(false);
        return all.Where(r => pathComparer.Equals(NormalizePath(r.SourceFolderPath), normalizedRoot)).ToList();
    }

    private async Task<TrackRecord?> FindTrackRecordByPathAsync(
        SQLite.SQLiteAsyncConnection conn,
        string normalizedPath)
    {
        var exact = await conn.Table<TrackRecord>()
            .FirstOrDefaultAsync(t => t.FilePath == normalizedPath)
            .ConfigureAwait(false);
        if (exact != null || !IsCaseInsensitiveFileSystem())
            return exact;

        var all = await conn.Table<TrackRecord>().ToListAsync().ConfigureAwait(false);
        return all.FirstOrDefault(t =>
            string.Equals(NormalizePath(t.FilePath), normalizedPath, StringComparison.OrdinalIgnoreCase));
    }

    private static (bool IsAccessible, bool IsReadOnly) ResolveFolderFlags(
        string sourceFolderPath,
        Dictionary<string, SourceFolderConfig> folderMap)
    {
        if (!string.IsNullOrWhiteSpace(sourceFolderPath) &&
            folderMap.TryGetValue(NormalizePath(sourceFolderPath), out var sf))
        {
            return (sf.IsAccessible, !sf.CanWrite);
        }

        return (true, false);
    }

    private bool IsWindowsPlatform()
    {
        if (_platformFolderService != null)
            return _platformFolderService.IsWindows;

        return OperatingSystem.IsWindows();
    }

    private bool IsAndroidPlatform()
    {
        if (_platformFolderService != null)
            return _platformFolderService.IsAndroid;

        return OperatingSystem.IsAndroid();
    }

    /// <summary>
    /// Windows NTFS and Android shared storage (/storage/emulated/0 FUSE/sdcardfs, exFAT SD cards)
    /// are case-insensitive and case-preserving.
    /// </summary>
    private bool IsCaseInsensitiveFileSystem()
    {
        return IsWindowsPlatform() || IsAndroidPlatform();
    }

    private StringComparer GetPathComparer()
    {
        return IsCaseInsensitiveFileSystem() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    }

    private string ResolveActualDiskPath(string normalizedPath)
    {
        if (string.IsNullOrWhiteSpace(normalizedPath) || !IsCaseInsensitiveFileSystem())
            return normalizedPath;

        try
        {
            var dir = Path.GetDirectoryName(normalizedPath);
            var fileName = Path.GetFileName(normalizedPath);
            if (string.IsNullOrEmpty(dir) ||
                string.IsNullOrEmpty(fileName) ||
                !Directory.Exists(dir))
            {
                return normalizedPath;
            }

            if (IsWindowsPlatform() && !fileName.Contains('*') && !fileName.Contains('?'))
            {
                foreach (var candidate in Directory.EnumerateFiles(dir, fileName))
                {
                    var normalizedCandidate = NormalizePath(candidate);
                    if (string.Equals(normalizedCandidate, normalizedPath, StringComparison.OrdinalIgnoreCase))
                    {
                        return normalizedCandidate;
                    }
                }
            }
            else
            {
                // On Android (FUSE/sdcardfs), Directory.EnumerateFiles(dir, pattern) does case-sensitive
                // managed pattern matching, so enumerate the folder and match case-insensitively.
                string? caseInsensitiveMatch = null;
                foreach (var candidate in Directory.EnumerateFiles(dir))
                {
                    var normalizedCandidate = NormalizePath(candidate);
                    if (string.Equals(normalizedCandidate, normalizedPath, StringComparison.Ordinal))
                        return normalizedCandidate;

                    if (caseInsensitiveMatch == null &&
                        string.Equals(normalizedCandidate, normalizedPath, StringComparison.OrdinalIgnoreCase))
                    {
                        caseInsensitiveMatch = normalizedCandidate;
                    }
                }

                if (caseInsensitiveMatch != null)
                    return caseInsensitiveMatch;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Fall back to normalized path if filesystem query fails.
        }

        return normalizedPath;
    }

    private static string NormalizePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return string.Empty;

        try
        {
            var full = Path.GetFullPath(path);
            if (full.Length > 3)
            {
                full = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            }

            return full;
        }
        catch
        {
            return path.Trim();
        }
    }

    private static bool IsSupportedAudioExtension(string filePath)
    {
        var ext = Path.GetExtension(filePath);
        return ext.Equals(".mp3", StringComparison.OrdinalIgnoreCase) ||
               ext.Equals(".flac", StringComparison.OrdinalIgnoreCase);
    }

    private static AudioFormat DetectAudioFormat(string filePath, AudioFormat fallback)
    {
        var ext = Path.GetExtension(filePath);
        if (ext.Equals(".mp3", StringComparison.OrdinalIgnoreCase))
            return AudioFormat.Mp3;
        if (ext.Equals(".flac", StringComparison.OrdinalIgnoreCase))
            return AudioFormat.Flac;
        return fallback;
    }

    private static List<string> SplitAndCleanTokens(IEnumerable<string>? rawValues)
    {
        var results = new List<string>();
        if (rawValues == null)
            return results;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in rawValues)
        {
            if (string.IsNullOrWhiteSpace(raw))
                continue;

            var parts = raw.Split(MultiValueSeparators, StringSplitOptions.RemoveEmptyEntries);
            foreach (var part in parts)
            {
                var trimmed = part.Trim();
                if (!string.IsNullOrEmpty(trimmed) && seen.Add(trimmed))
                {
                    results.Add(trimmed);
                }
            }
        }

        return results;
    }

    private static string ExtractActiveSegment(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
            return string.Empty;

        var lastSepIndex = input.LastIndexOfAny(MultiValueSeparators);
        var segment = lastSepIndex >= 0 ? input[(lastSepIndex + 1)..] : input;
        return segment.Trim();
    }

    private static DateTime EnsureUtc(DateTime dt)
    {
        return dt.Kind switch
        {
            DateTimeKind.Utc => dt,
            DateTimeKind.Local => dt.ToUniversalTime(),
            _ => DateTime.SpecifyKind(dt, DateTimeKind.Utc)
        };
    }

    private static void ReportThrottled(
        IProgress<ScanProgress>? progress,
        ScanProgress state,
        Stopwatch? clock = null,
        int fileInterval = 25)
    {
        if (progress == null)
            return;

        bool hitCount = state.ScannedFiles % fileInterval == 0;
        bool hitTime = clock != null && clock.ElapsedMilliseconds >= 500;
        if (hitCount || hitTime)
        {
            progress.Report(CloneProgress(state));
            clock?.Restart();
        }
    }

    private static ScanProgress CloneProgress(ScanProgress p)
    {
        return new ScanProgress
        {
            ScannedFiles = p.ScannedFiles,
            TotalFiles = p.TotalFiles,
            AddedFiles = p.AddedFiles,
            UpdatedFiles = p.UpdatedFiles,
            SkippedUnchangedFiles = p.SkippedUnchangedFiles,
            RemovedFiles = p.RemovedFiles,
            CurrentFolder = p.CurrentFolder
        };
    }

    private sealed class TagSummary
    {
        public string Title { get; set; } = string.Empty;
        public string ArtistsDisplay { get; set; } = string.Empty;
        public string Album { get; set; } = string.Empty;
        public string GenreDisplay { get; set; } = string.Empty;
        public int BitrateKbps { get; set; }
        public double DurationSeconds { get; set; }
        public bool HasEmbeddedArt { get; set; }
        public bool HasLyrics { get; set; }
        public bool HasSyncedLyrics { get; set; }
        public string? MusicBrainzRecordingId { get; set; }
        public string? AcoustId { get; set; }
        public List<string> ArtistTokens { get; set; } = new();
        public List<string> GenreTokens { get; set; } = new();
    }
}
