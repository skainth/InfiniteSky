using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Models;
using InfiniteSky.Core.Services.Providers;
using Xunit;

namespace InfiniteSky.Tests;

public sealed class LyricsSuggestedOffsetTests : IDisposable
{
    private readonly string _tempDir;
    private readonly LyricsCacheStore _cacheStore;

    public LyricsSuggestedOffsetTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"infinitesky_lyric_offset_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _cacheStore = new LyricsCacheStore(Path.Combine(_tempDir, "lyrics_cache.db"));
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    private sealed class StubLyricsProvider : ILyricsProvider
    {
        private readonly List<LyricCandidate> _candidates;
        public StubLyricsProvider(params LyricCandidate[] candidates) => _candidates = candidates.ToList();
        public string ProviderId => "stub";
        public string DisplayName => "Stub";
        public bool RequiresApiKey => false;
        public Task<List<LyricCandidate>> SearchLyricsAsync(LyricsQuery query, CancellationToken ct = default)
            => Task.FromResult(_candidates.Select(c => new LyricCandidate
            {
                ProviderName = c.ProviderName,
                TrackTitle = c.TrackTitle,
                ArtistName = c.ArtistName,
                DurationSeconds = c.DurationSeconds,
                IsTimeSynced = c.IsTimeSynced,
                Content = c.Content
            }).ToList());
        public Task<(bool Success, string Message)> TestConnectionAsync(CancellationToken ct = default)
            => Task.FromResult((true, "OK"));
    }

    private sealed class EmptyKeyStore : ISecureKeyStore
    {
        public Task<string?> GetKeyAsync(string keyName) => Task.FromResult<string?>(null);
        public Task SetKeyAsync(string keyName, string value) => Task.CompletedTask;
        public Task RemoveKeyAsync(string keyName) => Task.CompletedTask;
        public Task<bool> HasKeyAsync(string keyName) => Task.FromResult(false);
    }

    [Fact]
    public async Task LocalLongerThanLyrics_SuggestsPositiveOffset()
    {
        var provider = new StubLyricsProvider(new LyricCandidate
        {
            ProviderName = "LRCLIB",
            TrackTitle = "Track A",
            ArtistName = "Artist A",
            DurationSeconds = 200.0,
            IsTimeSynced = true,
            Content = "[00:10.00] First line\n[00:20.00] Second line"
        });

        var aggregator = new LyricsAggregatorService(new[] { provider }, _cacheStore, new EmptyKeyStore());
        var result = await aggregator.SearchAllAsync(new LyricsQuery
        {
            Title = "Track A",
            Artist = "Artist A",
            DurationSeconds = 204.5
        });

        var candidate = Assert.Single(result.TimeSyncedCandidates);
        Assert.Equal(4.5, candidate.DurationDeltaSeconds);
        Assert.Equal(-4.5, candidate.SignedDurationDeltaSeconds);
        Assert.Equal(4500, candidate.SuggestedOffsetMs);
        Assert.Equal(DurationToleranceBand.Warning, candidate.DurationBand);
    }

    [Fact]
    public async Task LocalShorterThanLyrics_SuggestsNegativeOffset()
    {
        var provider = new StubLyricsProvider(new LyricCandidate
        {
            ProviderName = "LRCLIB",
            TrackTitle = "Track B",
            ArtistName = "Artist B",
            DurationSeconds = 210.0,
            IsTimeSynced = true,
            Content = "[00:10.00] First line"
        });

        var aggregator = new LyricsAggregatorService(new[] { provider }, _cacheStore, new EmptyKeyStore());
        var result = await aggregator.SearchAllAsync(new LyricsQuery
        {
            Title = "Track B",
            Artist = "Artist B",
            DurationSeconds = 203.0
        });

        var candidate = Assert.Single(result.TimeSyncedCandidates);
        Assert.Equal(7.0, candidate.DurationDeltaSeconds);
        Assert.Equal(7.0, candidate.SignedDurationDeltaSeconds);
        Assert.Equal(-7000, candidate.SuggestedOffsetMs);
        Assert.Equal(DurationToleranceBand.Mismatch, candidate.DurationBand);
    }

    [Fact]
    public async Task SubHalfSecondDifference_OrRegularLyrics_HasNoSuggestedOffset()
    {
        var provider = new StubLyricsProvider(
            new LyricCandidate
            {
                ProviderName = "LRCLIB",
                TrackTitle = "Track C",
                ArtistName = "Artist C",
                DurationSeconds = 200.3,
                IsTimeSynced = true,
                Content = "[00:10.00] Close enough"
            },
            new LyricCandidate
            {
                ProviderName = "LRCLIB",
                TrackTitle = "Track C",
                ArtistName = "Artist C",
                DurationSeconds = 210.0,
                IsTimeSynced = false,
                Content = "Plain unsynced lyrics"
            });

        var aggregator = new LyricsAggregatorService(new[] { provider }, _cacheStore, new EmptyKeyStore());
        var result = await aggregator.SearchAllAsync(new LyricsQuery
        {
            Title = "Track C",
            Artist = "Artist C",
            DurationSeconds = 200.0
        });

        var synced = Assert.Single(result.TimeSyncedCandidates);
        Assert.Null(synced.SuggestedOffsetMs);

        var regular = Assert.Single(result.RegularCandidates);
        Assert.Null(regular.SuggestedOffsetMs);
    }
}
