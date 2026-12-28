using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using InfiniteSky.Core.Interfaces;
using SQLite;

namespace InfiniteSky.Core.Services.Providers;

/// <summary>
/// 7-day SQLite cache for lyrics aggregation results so reopening a track skips network calls
/// unless BypassCache=true is requested.
/// </summary>
public sealed class LyricsCacheStore
{
    public static readonly TimeSpan CacheTtl = TimeSpan.FromDays(7);

    private readonly string _dbPath;
    private readonly SemaphoreSlim _initGate = new(1, 1);
    private SQLiteAsyncConnection? _connection;

    static LyricsCacheStore()
    {
        SQLitePCL.Batteries_V2.Init();
    }

    public LyricsCacheStore(string? dbPath = null)
    {
        if (!string.IsNullOrWhiteSpace(dbPath))
        {
            _dbPath = dbPath;
        }
        else
        {
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var dir = Path.Combine(appData, "InfiniteSky");
            Directory.CreateDirectory(dir);
            _dbPath = Path.Combine(dir, "lyrics_cache.db3");
        }
    }

    public static string BuildCacheKey(LyricsQuery query, IEnumerable<string>? activeProviderIds = null)
    {
        var durationBucket = query.DurationSeconds.HasValue
            ? ((int)Math.Round(query.DurationSeconds.Value)).ToString()
            : string.Empty;

        var providerSegment = activeProviderIds == null
            ? string.Empty
            : string.Join(",", activeProviderIds
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .Select(p => p.Trim().ToLowerInvariant())
                .Distinct()
                .OrderBy(p => p, StringComparer.Ordinal));

        var raw = string.Join("|",
            (query.Title ?? string.Empty).Trim().ToLowerInvariant(),
            (query.Artist ?? string.Empty).Trim().ToLowerInvariant(),
            (query.Album ?? string.Empty).Trim().ToLowerInvariant(),
            durationBucket,
            (query.MusicBrainzRecordingId ?? string.Empty).Trim().ToLowerInvariant(),
            (query.Isrc ?? string.Empty).Trim().ToLowerInvariant(),
            providerSegment);

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        return Convert.ToHexString(hash);
    }

    public async Task<LyricsAggregationResult?> TryGetAsync(string cacheKey, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var conn = await GetConnectionAsync(ct).ConfigureAwait(false);

        var row = await conn.FindAsync<LyricsCacheRecord>(cacheKey).ConfigureAwait(false);
        if (row == null)
        {
            return null;
        }

        if (DateTime.UtcNow - row.CachedAtUtc > CacheTtl)
        {
            await conn.DeleteAsync(row).ConfigureAwait(false);
            return null;
        }

        try
        {
            var result = JsonSerializer.Deserialize<LyricsAggregationResult>(row.PayloadJson);
            if (result == null)
            {
                return null;
            }

            result.ServedFromCache = true;
            result.CachedAtUtc = row.CachedAtUtc;
            foreach (var c in result.TimeSyncedCandidates) c.CachedAtUtc = row.CachedAtUtc;
            foreach (var c in result.RegularCandidates) c.CachedAtUtc = row.CachedAtUtc;
            return result;
        }
        catch
        {
            await conn.DeleteAsync(row).ConfigureAwait(false);
            return null;
        }
    }

    public async Task SetAsync(string cacheKey, LyricsAggregationResult result, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var conn = await GetConnectionAsync(ct).ConfigureAwait(false);

        var now = DateTime.UtcNow;
        var payload = JsonSerializer.Serialize(result);
        var record = new LyricsCacheRecord
        {
            CacheKey = cacheKey,
            PayloadJson = payload,
            CachedAtUtc = now
        };

        await conn.InsertOrReplaceAsync(record).ConfigureAwait(false);
    }

    public async Task InvalidateAsync(string cacheKey, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var conn = await GetConnectionAsync(ct).ConfigureAwait(false);
        await conn.DeleteAsync<LyricsCacheRecord>(cacheKey).ConfigureAwait(false);
    }

    public async Task ClearExpiredAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var conn = await GetConnectionAsync(ct).ConfigureAwait(false);
        var cutoff = DateTime.UtcNow - CacheTtl;
        await conn.Table<LyricsCacheRecord>()
            .Where(r => r.CachedAtUtc < cutoff)
            .DeleteAsync()
            .ConfigureAwait(false);
    }

    private async Task<SQLiteAsyncConnection> GetConnectionAsync(CancellationToken ct)
    {
        if (_connection != null)
        {
            return _connection;
        }

        await _initGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_connection == null)
            {
                var dir = Path.GetDirectoryName(_dbPath);
                if (!string.IsNullOrWhiteSpace(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                var conn = new SQLiteAsyncConnection(_dbPath);
                await conn.CreateTableAsync<LyricsCacheRecord>().ConfigureAwait(false);
                _connection = conn;
            }

            return _connection;
        }
        finally
        {
            _initGate.Release();
        }
    }

    [Table("LyricsCache")]
    private sealed class LyricsCacheRecord
    {
        [PrimaryKey]
        public string CacheKey { get; set; } = string.Empty;

        public string PayloadJson { get; set; } = string.Empty;

        [Indexed]
        public DateTime CachedAtUtc { get; set; }
    }
}
