using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Models;
using InfiniteSky.Core.Services.Providers;
using Xunit;

namespace InfiniteSky.Tests;

public sealed class ProviderOptimizationTests
{
    [Fact]
    public void QueryNormalization_StripsEditionsAndBuildsFallbackTriples()
    {
        var normTitle = QueryNormalizationHelper.NormalizeTitle("Blinding Lights (Official Video) (Remastered 2021)");
        Assert.Equal("Blinding Lights", normTitle);

        var primary = QueryNormalizationHelper.ExtractPrimaryArtist("The Weeknd feat. Ariana Grande");
        Assert.Equal("The Weeknd", primary);

        var triples = QueryNormalizationHelper.BuildFallbackTriples(
            "Save Your Tears (Remix) (feat. Ariana Grande)",
            "The Weeknd, Ariana Grande",
            "After Hours (Deluxe)");

        Assert.True(triples.Count >= 2);
        // Final fallback drops album and uses primary artist
        Assert.Null(triples[^1].Album);
        Assert.Equal("The Weeknd", triples[^1].Artist);
    }

    [Fact]
    public async Task MetadataAggregator_RespectsSettingsDisableFlagsAcrossAllCategories()
    {
        var mb = new FakeMetadataProvider("musicbrainz", "MusicBrainz",
            new TrackMatchCandidate { ProviderId = "musicbrainz", MatchSource = "MusicBrainz", Title = "Song A", Artists = { "Artist A" }, ConfidenceScore = 0.9 });
        var deezer = new FakeMetadataProvider("deezer", "Deezer",
            new TrackMatchCandidate { ProviderId = "deezer", MatchSource = "Deezer", Title = "Song A", Artists = { "Artist A" }, ConfidenceScore = 0.88, Year = 2020 });
        var itunes = new FakeMetadataProvider("itunes", "iTunes",
            new TrackMatchCandidate { ProviderId = "itunes", MatchSource = "iTunes", Title = "Song A", Artists = { "Artist A" }, ConfidenceScore = 0.85, Genres = { "Pop" } });

        var settings = new FakeSettingsService(new AppSettings
        {
            Providers = new List<ProviderConfig>
            {
                new() { Id = "musicbrainz", Category = ProviderCategory.Metadata, IsEnabled = false, Priority = 1 },
                new() { Id = "deezer", Category = ProviderCategory.AlbumArt, IsEnabled = true, Priority = 2 },
                new() { Id = "itunes", Category = ProviderCategory.AlbumArt, IsEnabled = true, Priority = 3 }
            }
        });

        var aggregator = new MetadataAggregatorService(
            new IMetadataProvider[] { mb, deezer, itunes },
            new FakeSecureKeyStore(),
            settings);

        var result = await aggregator.SearchByTagsAsync("Song A", "Artist A", null, localDurationSeconds: 200);

        Assert.Equal(0, mb.SearchCalls);
        Assert.Equal(1, deezer.SearchCalls);
        Assert.Equal(1, itunes.SearchCalls);
        Assert.Single(result.Candidates);
        // Merged fields from Deezer + iTunes
        Assert.Equal(2020, result.Candidates[0].Year);
        Assert.Contains("Pop", result.Candidates[0].Genres);
    }

    [Fact]
    public async Task MetadataAggregator_MergesRichFieldsAcrossSources()
    {
        var mb = new FakeMetadataProvider("musicbrainz", "MusicBrainz",
            new TrackMatchCandidate
            {
                ProviderId = "musicbrainz",
                MatchSource = "MusicBrainz",
                Title = "Bohemian Rhapsody",
                Artists = { "Queen" },
                Album = "A Night at the Opera",
                MusicBrainzRecordingId = "mbid-123",
                Isrc = "GBUM71029604",
                DurationSeconds = 354,
                ConfidenceScore = 0.95
            });

        var itunes = new FakeMetadataProvider("itunes", "iTunes",
            new TrackMatchCandidate
            {
                ProviderId = "itunes",
                MatchSource = "iTunes",
                Title = "Bohemian Rhapsody",
                Artists = { "Queen" },
                Album = "A Night at the Opera",
                Year = 1975,
                TrackNumber = 11,
                TrackTotal = 12,
                Genres = { "Rock" },
                DurationSeconds = 355,
                ConfidenceScore = 0.90
            });

        var aggregator = new MetadataAggregatorService(
            new IMetadataProvider[] { mb, itunes },
            new FakeSecureKeyStore());

        var result = await aggregator.SearchByTagsAsync("Bohemian Rhapsody", "Queen", "A Night at the Opera", localDurationSeconds: 355);

        Assert.Single(result.Candidates);
        var merged = result.Candidates[0];
        Assert.Equal("mbid-123", merged.MusicBrainzRecordingId);
        Assert.Equal("GBUM71029604", merged.Isrc);
        Assert.Equal(1975, merged.Year);
        Assert.Equal(11, merged.TrackNumber);
        Assert.Equal(12, merged.TrackTotal);
        Assert.Contains("Rock", merged.Genres);
    }

    [Fact]
    public async Task MetadataAggregator_GetActiveSearchProviders_RespectsPriorityExcludesAcoustIdDisabledAndMissingKey()
    {
        var acoustId = new FakeMetadataProvider("acoustid", "AcoustID");
        var mb = new FakeMetadataProvider("musicbrainz", "MusicBrainz");
        var deezer = new FakeMetadataProvider("deezer", "Deezer");
        var itunes = new FakeMetadataProvider("itunes", "iTunes");
        var discogs = new FakeMetadataProvider("discogs", "Discogs");
        var lastfm = new FakeMetadataProvider("lastfm", "Last.fm");

        var keyStore = new FakeSecureKeyStore();
        await keyStore.SetKeyAsync("acoustid", "acoust-key");
        await keyStore.SetKeyAsync("discogs", "discogs-token");
        // Intentionally omit lastfm key even though it is enabled

        var settings = new FakeSettingsService(new AppSettings
        {
            Providers = new List<ProviderConfig>
            {
                new() { Id = "acoustid", Category = ProviderCategory.Fingerprinting, IsEnabled = true, Priority = 1 },
                new() { Id = "musicbrainz", Category = ProviderCategory.Metadata, IsEnabled = true, Priority = 3 },
                new() { Id = "deezer", Category = ProviderCategory.AlbumArt, IsEnabled = true, Priority = 1 },
                new() { Id = "itunes", Category = ProviderCategory.AlbumArt, IsEnabled = false, Priority = 2 },
                new() { Id = "discogs", Category = ProviderCategory.Metadata, IsEnabled = true, Priority = 2 },
                new() { Id = "lastfm", Category = ProviderCategory.Metadata, IsEnabled = true, Priority = 4 }
            }
        });

        var aggregator = new MetadataAggregatorService(
            new IMetadataProvider[] { acoustId, mb, deezer, itunes, discogs, lastfm },
            keyStore,
            settings);

        var active = await aggregator.GetActiveSearchProvidersAsync();

        Assert.Equal(new[] { "Deezer", "Discogs", "MusicBrainz" }, active);
    }

    [Fact]
    public async Task LyricsAggregator_ContinuesToNormalizedFallbackWhenAttempt1OnlyReturnsPartial()
    {
        var tempDb = Path.Combine(Path.GetTempPath(), $"infinitesky_test_{Guid.NewGuid():N}.db3");
        try
        {
            var cache = new LyricsCacheStore(tempDb);
            var keyStore = new FakeSecureKeyStore();
            await keyStore.SetKeyAsync("musixmatch", "fake-key");

            // Attempt 1 (exact with "Official Video"): Musixmatch returns partial snippet, LRCLIB returns nothing
            // Attempt 2 (normalized title): LRCLIB returns full synced lyrics
            var lrclib = new FakeLyricsProvider("lrclib", "LRCLIB", requiresKey: false, q =>
            {
                if (!q.Title.Contains("Official Video", StringComparison.OrdinalIgnoreCase))
                {
                    return new List<LyricCandidate>
                    {
                        new()
                        {
                            ProviderName = "LRCLIB",
                            TrackTitle = "Blinding Lights",
                            ArtistName = "The Weeknd",
                            DurationSeconds = 200,
                            IsTimeSynced = true,
                            IsPartial = false,
                            Content = "[00:10.00] I been tryna call\n[00:14.00] I been on my own for long enough"
                        }
                    };
                }
                return new List<LyricCandidate>();
            });

            var musixmatch = new FakeLyricsProvider("musixmatch", "Musixmatch", requiresKey: true, _ =>
                new List<LyricCandidate>
                {
                    new()
                    {
                        ProviderName = "Musixmatch",
                        TrackTitle = "Blinding Lights",
                        ArtistName = "The Weeknd",
                        DurationSeconds = 200,
                        IsTimeSynced = false,
                        IsPartial = true,
                        Content = "I been tryna call\n******* This Lyrics is NOT for Commercial use *******"
                    }
                });

            var aggregator = new LyricsAggregatorService(
                new ILyricsProvider[] { lrclib, musixmatch },
                cache,
                keyStore);

            var result = await aggregator.SearchAllAsync(new LyricsQuery
            {
                Title = "Blinding Lights (Official Video)",
                Artist = "The Weeknd",
                DurationSeconds = 200,
                BypassCache = true
            });

            Assert.Single(result.TimeSyncedCandidates);
            Assert.Equal("LRCLIB", result.TimeSyncedCandidates[0].ProviderName);
            Assert.True(result.TimeSyncedCandidates[0].IsBestMatch);
            Assert.True(lrclib.SearchCalls >= 2);
        }
        finally
        {
            try { if (File.Exists(tempDb)) File.Delete(tempDb); } catch { }
        }
    }

    [Fact]
    public void LyricsCacheStore_BuildCacheKey_DiffersWhenActiveProvidersChange()
    {
        var query = new LyricsQuery
        {
            Title = "Numb",
            Artist = "Linkin Park",
            Album = "Meteora",
            DurationSeconds = 187
        };

        var keyLrcOnly = LyricsCacheStore.BuildCacheKey(query, new[] { "lrclib" });
        var keyBoth = LyricsCacheStore.BuildCacheKey(query, new[] { "musixmatch", "lrclib" });
        var keyBothReordered = LyricsCacheStore.BuildCacheKey(query, new[] { "lrclib", "musixmatch" });

        Assert.NotEqual(keyLrcOnly, keyBoth);
        Assert.Equal(keyBoth, keyBothReordered);
    }

    private sealed class FakeMetadataProvider : IMetadataProvider
    {
        private readonly TrackMatchCandidate[] _candidates;
        public int SearchCalls { get; private set; }

        public FakeMetadataProvider(string id, string name, params TrackMatchCandidate[] candidates)
        {
            ProviderId = id;
            DisplayName = name;
            _candidates = candidates;
        }

        public string ProviderId { get; }
        public string DisplayName { get; }

        public Task<List<TrackMatchCandidate>> LookupByFingerprintAsync(FingerprintResult fingerprint, CancellationToken ct = default)
            => Task.FromResult(new List<TrackMatchCandidate>());

        public Task<List<TrackMatchCandidate>> SearchAsync(string? title, string? artist, string? album, CancellationToken ct = default)
        {
            SearchCalls++;
            return Task.FromResult(_candidates.ToList());
        }

        public Task<TrackMatchCandidate?> EnrichCandidateAsync(TrackMatchCandidate candidate, CancellationToken ct = default)
            => Task.FromResult<TrackMatchCandidate?>(candidate);

        public Task<(bool Success, string Message)> TestConnectionAsync(CancellationToken ct = default)
            => Task.FromResult((true, "OK"));
    }

    private sealed class FakeLyricsProvider : ILyricsProvider
    {
        private readonly Func<LyricsQuery, List<LyricCandidate>> _handler;
        public int SearchCalls { get; private set; }

        public FakeLyricsProvider(string id, string name, bool requiresKey, Func<LyricsQuery, List<LyricCandidate>> handler)
        {
            ProviderId = id;
            DisplayName = name;
            RequiresApiKey = requiresKey;
            _handler = handler;
        }

        public string ProviderId { get; }
        public string DisplayName { get; }
        public bool RequiresApiKey { get; }

        public Task<List<LyricCandidate>> SearchLyricsAsync(LyricsQuery query, CancellationToken ct = default)
        {
            SearchCalls++;
            return Task.FromResult(_handler(query));
        }

        public Task<(bool Success, string Message)> TestConnectionAsync(CancellationToken ct = default)
            => Task.FromResult((true, "OK"));
    }

    private sealed class FakeSecureKeyStore : ISecureKeyStore
    {
        private readonly Dictionary<string, string> _keys = new(StringComparer.OrdinalIgnoreCase);

        public Task<string?> GetKeyAsync(string providerId)
            => Task.FromResult(_keys.TryGetValue(providerId, out var val) ? val : null);

        public Task SetKeyAsync(string providerId, string apiKey)
        {
            _keys[providerId] = apiKey;
            return Task.CompletedTask;
        }

        public Task RemoveKeyAsync(string providerId)
        {
            _keys.Remove(providerId);
            return Task.CompletedTask;
        }

        public Task<bool> HasKeyAsync(string providerId)
            => Task.FromResult(_keys.TryGetValue(providerId, out var val) && !string.IsNullOrWhiteSpace(val));
    }

    private sealed class FakeSettingsService : ISettingsService
    {
        private AppSettings _settings;
        public FakeSettingsService(AppSettings settings) => _settings = settings;
        public Task<AppSettings> LoadAsync(CancellationToken ct = default) => Task.FromResult(_settings);
        public Task SaveAsync(AppSettings settings, CancellationToken ct = default) { _settings = settings; return Task.CompletedTask; }
        public Task<string> ExportSettingsJsonAsync(bool includeApiKeys = false, string? passphrase = null, CancellationToken ct = default) => Task.FromResult("{}");
        public Task<AppSettings> ImportSettingsJsonAsync(string json, string? passphrase = null, CancellationToken ct = default) => Task.FromResult(_settings);
    }
}
