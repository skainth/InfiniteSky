using SQLite;
using InfiniteSky.Core.Models;

namespace InfiniteSky.Core.Services.Scanner;

[Table("Tracks")]
public class TrackRecord
{
    [PrimaryKey, AutoIncrement]
    public long Id { get; set; }

    [Unique]
    public string FilePath { get; set; } = string.Empty;

    public string FileName { get; set; } = string.Empty;

    [Indexed]
    public string FolderPath { get; set; } = string.Empty;

    [Indexed]
    public string SourceFolderPath { get; set; } = string.Empty;

    public int Format { get; set; }
    public long FileSizeBytes { get; set; }
    public DateTime LastModifiedUtc { get; set; }

    [Indexed]
    public DateTime DateAddedUtc { get; set; }

    public string Title { get; set; } = string.Empty;
    public string Artists { get; set; } = string.Empty;
    public string Album { get; set; } = string.Empty;
    public string Genre { get; set; } = string.Empty;
    public int BitrateKbps { get; set; }
    public double DurationSeconds { get; set; }
    public bool HasEmbeddedArt { get; set; }
    public bool HasLyrics { get; set; }
    public bool HasSyncedLyrics { get; set; }
    public string? MusicBrainzRecordingId { get; set; }
    public string? AcoustId { get; set; }

    // Spectral audio quality analysis cache
    public int QualityStatus { get; set; }
    public double QualityCutoffKhz { get; set; }
    public double QualityNyquistKhz { get; set; }
    public int QualityConfidence { get; set; }
    public string QualityProbableSource { get; set; } = string.Empty;
    public string QualityReason { get; set; } = string.Empty;
    public string QualityTags { get; set; } = string.Empty;
    public string QualitySpectrumCsv { get; set; } = string.Empty;
    public DateTime? QualityAnalyzedUtc { get; set; }

    public TrackItem ToTrackItem(bool isFolderAccessible = true, bool isReadOnly = false)
    {
        return new TrackItem
        {
            Id = Id,
            FilePath = FilePath,
            FileName = FileName,
            FolderPath = FolderPath,
            SourceFolderPath = SourceFolderPath,
            Format = (AudioFormat)Format,
            FileSizeBytes = FileSizeBytes,
            LastModifiedUtc = DateTime.SpecifyKind(LastModifiedUtc, DateTimeKind.Utc),
            DateAddedUtc = DateTime.SpecifyKind(DateAddedUtc, DateTimeKind.Utc),
            Title = Title,
            Artists = Artists,
            Album = Album,
            Genre = Genre,
            BitrateKbps = BitrateKbps,
            DurationSeconds = DurationSeconds,
            HasEmbeddedArt = HasEmbeddedArt,
            HasLyrics = HasLyrics,
            HasSyncedLyrics = HasSyncedLyrics,
            MusicBrainzRecordingId = MusicBrainzRecordingId,
            AcoustId = AcoustId,
            QualityStatus = (AudioQualityStatus)QualityStatus,
            QualityCutoffKhz = QualityCutoffKhz,
            QualityNyquistKhz = QualityNyquistKhz > 0 ? QualityNyquistKhz : 22.05,
            QualityConfidence = QualityConfidence,
            QualityProbableSource = QualityProbableSource ?? string.Empty,
            QualityReason = QualityReason ?? string.Empty,
            QualityTags = QualityTags ?? string.Empty,
            QualitySpectrumCsv = QualitySpectrumCsv ?? string.Empty,
            QualityAnalyzedUtc = QualityAnalyzedUtc.HasValue
                ? DateTime.SpecifyKind(QualityAnalyzedUtc.Value, DateTimeKind.Utc)
                : null,
            IsFolderAccessible = isFolderAccessible,
            IsReadOnly = isReadOnly
        };
    }

    public static TrackRecord FromTrackItem(TrackItem item)
    {
        return new TrackRecord
        {
            Id = item.Id,
            FilePath = item.FilePath,
            FileName = item.FileName,
            FolderPath = item.FolderPath,
            SourceFolderPath = item.SourceFolderPath,
            Format = (int)item.Format,
            FileSizeBytes = item.FileSizeBytes,
            LastModifiedUtc = item.LastModifiedUtc.Kind == DateTimeKind.Utc
                ? item.LastModifiedUtc
                : item.LastModifiedUtc.ToUniversalTime(),
            DateAddedUtc = item.DateAddedUtc.Kind == DateTimeKind.Utc
                ? item.DateAddedUtc
                : item.DateAddedUtc.ToUniversalTime(),
            Title = item.Title,
            Artists = item.Artists,
            Album = item.Album,
            Genre = item.Genre,
            BitrateKbps = item.BitrateKbps,
            DurationSeconds = item.DurationSeconds,
            HasEmbeddedArt = item.HasEmbeddedArt,
            HasLyrics = item.HasLyrics,
            HasSyncedLyrics = item.HasSyncedLyrics,
            MusicBrainzRecordingId = item.MusicBrainzRecordingId,
            AcoustId = item.AcoustId,
            QualityStatus = (int)item.QualityStatus,
            QualityCutoffKhz = item.QualityCutoffKhz,
            QualityNyquistKhz = item.QualityNyquistKhz,
            QualityConfidence = item.QualityConfidence,
            QualityProbableSource = item.QualityProbableSource ?? string.Empty,
            QualityReason = item.QualityReason ?? string.Empty,
            QualityTags = item.QualityTags ?? string.Empty,
            QualitySpectrumCsv = item.QualitySpectrumCsv ?? string.Empty,
            QualityAnalyzedUtc = item.QualityAnalyzedUtc
        };
    }
}

[Table("Suggestions")]
public class SuggestionRecord
{
    [PrimaryKey, AutoIncrement]
    public long Id { get; set; }

    [Unique]
    public string UniqueKey { get; set; } = string.Empty;

    [Indexed]
    public string Category { get; set; } = string.Empty;

    public string Value { get; set; } = string.Empty;

    [Indexed]
    public string NormalizedValue { get; set; } = string.Empty;

    public int UsageCount { get; set; } = 1;

    public DateTime LastUsedUtc { get; set; }
}

[Table("LyricsCache")]
public class LyricsCacheRecord
{
    [PrimaryKey]
    public string CacheKey { get; set; } = string.Empty;

    public string PayloadJson { get; set; } = string.Empty;

    public DateTime CachedAtUtc { get; set; }

    [Indexed]
    public DateTime ExpiresAtUtc { get; set; }
}

[Table("AppSettings")]
public class AppSettingsRecord
{
    [PrimaryKey]
    public string Key { get; set; } = "default";

    public string SettingsJson { get; set; } = string.Empty;

    public DateTime UpdatedAtUtc { get; set; }
}

/// <summary>
/// Manages the local SQLite database for the library index, auto-suggest cache,
/// 7-day lyrics cache, and persisted application settings.
/// </summary>
public class LibraryDatabase
{
    private static readonly object BatteriesLock = new();
    private static bool _batteriesInitialized;

    private readonly SemaphoreSlim _initLock = new(1, 1);
    private SQLiteAsyncConnection? _connection;
    private bool _tablesCreated;

    public string DatabasePath { get; }

    public LibraryDatabase(string? databasePath = null)
    {
        EnsureSqliteInitialized();

        if (string.IsNullOrWhiteSpace(databasePath))
        {
            var appDataDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "InfiniteSky");
            DatabasePath = Path.Combine(appDataDir, "infinitesky.db3");
        }
        else
        {
            DatabasePath = databasePath;
        }
    }

    private static void EnsureSqliteInitialized()
    {
        if (_batteriesInitialized)
            return;

        lock (BatteriesLock)
        {
            if (!_batteriesInitialized)
            {
                SQLitePCL.Batteries_V2.Init();
                _batteriesInitialized = true;
            }
        }
    }

    public async Task<SQLiteAsyncConnection> GetConnectionAsync(CancellationToken ct = default)
    {
        if (_tablesCreated && _connection != null)
            return _connection;

        await _initLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_tablesCreated && _connection != null)
                return _connection;

            if (!string.Equals(DatabasePath, ":memory:", StringComparison.OrdinalIgnoreCase))
            {
                var directory = Path.GetDirectoryName(DatabasePath);
                if (!string.IsNullOrWhiteSpace(directory) && !Directory.Exists(directory))
                {
                    Directory.CreateDirectory(directory);
                }
            }

            _connection ??= new SQLiteAsyncConnection(
                DatabasePath,
                SQLiteOpenFlags.ReadWrite | SQLiteOpenFlags.Create | SQLiteOpenFlags.SharedCache);

            await _connection.CreateTableAsync<TrackRecord>().ConfigureAwait(false);
            await _connection.CreateTableAsync<SuggestionRecord>().ConfigureAwait(false);
            await _connection.CreateTableAsync<LyricsCacheRecord>().ConfigureAwait(false);
            await _connection.CreateTableAsync<AppSettingsRecord>().ConfigureAwait(false);

            _tablesCreated = true;
            return _connection;
        }
        finally
        {
            _initLock.Release();
        }
    }

    public async Task<LyricsCacheRecord?> GetLyricsCacheAsync(string cacheKey, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(cacheKey))
            return null;

        var conn = await GetConnectionAsync(ct).ConfigureAwait(false);
        var record = await conn.FindAsync<LyricsCacheRecord>(cacheKey).ConfigureAwait(false);
        if (record == null)
            return null;

        if (record.ExpiresAtUtc <= DateTime.UtcNow)
        {
            await conn.DeleteAsync(record).ConfigureAwait(false);
            return null;
        }

        return record;
    }

    public async Task SetLyricsCacheAsync(
        string cacheKey,
        string payloadJson,
        TimeSpan? ttl = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(cacheKey))
            throw new ArgumentException("Cache key must not be empty.", nameof(cacheKey));

        var conn = await GetConnectionAsync(ct).ConfigureAwait(false);
        var now = DateTime.UtcNow;
        var effectiveTtl = ttl ?? TimeSpan.FromDays(7);

        var record = new LyricsCacheRecord
        {
            CacheKey = cacheKey,
            PayloadJson = payloadJson,
            CachedAtUtc = now,
            ExpiresAtUtc = now.Add(effectiveTtl)
        };

        await conn.InsertOrReplaceAsync(record).ConfigureAwait(false);
    }

    public async Task<int> PurgeExpiredLyricsCacheAsync(CancellationToken ct = default)
    {
        var conn = await GetConnectionAsync(ct).ConfigureAwait(false);
        var now = DateTime.UtcNow;
        return await conn.Table<LyricsCacheRecord>()
            .Where(r => r.ExpiresAtUtc <= now)
            .DeleteAsync()
            .ConfigureAwait(false);
    }

    public async Task CloseAsync()
    {
        await _initLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_connection != null)
            {
                await _connection.CloseAsync().ConfigureAwait(false);
                _connection = null;
                _tablesCreated = false;
            }
        }
        finally
        {
            _initLock.Release();
        }
    }
}
