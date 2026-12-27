using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Models;
using InfiniteSky.Core.Services.Quality;
using InfiniteSky.Core.Services.Scanner;

namespace InfiniteSky.Tests;

public class SpectralQualityAnalyzerTests
{
    private const int SampleRate = 44100;

    [Fact]
    public void GenuineLosslessFlac_WithFullBandHarmonics_Passes()
    {
        var pcm = GenerateMultiTonePcm(SampleRate, durationSeconds: 2.0, maxFrequencyHz: 21500, softRollOff: false);
        var analyzer = new SpectralQualityAnalyzer();

        var result = analyzer.AnalyzePcm(pcm, AudioFormat.Flac, bitrateKbps: 1024, bitDepth: 16);

        Assert.Equal(AudioQualityStatus.Pass, result.Status);
        Assert.True(result.CutoffKhz >= 19.5, $"Expected cutoff >= 19.5 kHz, got {result.CutoffKhz} kHz");
        Assert.Equal(23, result.SpectrumDb.Length);
        Assert.Contains("lossless", result.ProbableSource, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void FakeFlac_WithHard16kHzCutoff_Fails()
    {
        var pcm = GenerateMultiTonePcm(SampleRate, durationSeconds: 2.0, maxFrequencyHz: 15800, softRollOff: false);
        var analyzer = new SpectralQualityAnalyzer();

        var result = analyzer.AnalyzePcm(pcm, AudioFormat.Flac, bitrateKbps: 984, bitDepth: 16);

        Assert.Equal(AudioQualityStatus.Fail, result.Status);
        Assert.True(result.CutoffKhz <= 16.8, $"Expected cutoff <= 16.8 kHz, got {result.CutoffKhz} kHz");
        Assert.Contains("transcoded", result.ProbableSource, StringComparison.OrdinalIgnoreCase);
        Assert.NotEmpty(result.Reason);
    }

    [Fact]
    public void Fake320KbpsMp3_WithHard15_8kHzCutoff_Fails()
    {
        var pcm = GenerateMultiTonePcm(SampleRate, durationSeconds: 2.0, maxFrequencyHz: 15500, softRollOff: false);
        var analyzer = new SpectralQualityAnalyzer();

        var result = analyzer.AnalyzePcm(pcm, AudioFormat.Mp3, bitrateKbps: 320);

        Assert.Equal(AudioQualityStatus.Fail, result.Status);
        Assert.True(result.CutoffKhz <= 16.5, $"Expected cutoff <= 16.5 kHz, got {result.CutoffKhz} kHz");
        Assert.Contains("upscaled", result.ProbableSource, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Genuine320KbpsMp3_With20kHzCeiling_Passes()
    {
        var pcm = GenerateMultiTonePcm(SampleRate, durationSeconds: 2.0, maxFrequencyHz: 20200, softRollOff: false);
        var analyzer = new SpectralQualityAnalyzer();

        var result = analyzer.AnalyzePcm(pcm, AudioFormat.Mp3, bitrateKbps: 320);

        Assert.Equal(AudioQualityStatus.Pass, result.Status);
        Assert.True(result.CutoffKhz >= 19.5, $"Expected cutoff >= 19.5 kHz, got {result.CutoffKhz} kHz");
    }

    [Fact]
    public void Honest128KbpsMp3_With16kHzCeiling_Passes()
    {
        // Per user requirement: honest lower-bitrate MP3s (< 256 kbps) should PASS, not be falsely flagged as upscaled.
        var pcm = GenerateMultiTonePcm(SampleRate, durationSeconds: 2.0, maxFrequencyHz: 15800, softRollOff: false);
        var analyzer = new SpectralQualityAnalyzer();

        var result = analyzer.AnalyzePcm(pcm, AudioFormat.Mp3, bitrateKbps: 128);

        Assert.Equal(AudioQualityStatus.Pass, result.Status);
        Assert.Contains("Honest 128 kbps MP3", result.ProbableSource, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AmbiguousWarmFlac_WithGradualRollOffAround18kHz_Warns()
    {
        var pcm = GenerateMultiTonePcm(SampleRate, durationSeconds: 2.0, maxFrequencyHz: 18200, softRollOff: true);
        var analyzer = new SpectralQualityAnalyzer();

        var result = analyzer.AnalyzePcm(pcm, AudioFormat.Flac, bitrateKbps: 740, bitDepth: 16);

        Assert.Equal(AudioQualityStatus.Warn, result.Status);
        Assert.InRange(result.CutoffKhz, 17.0, 19.2);
    }

    [Fact]
    public void QualityResult_RoundTripsThroughTrackItemAndCsvSerialization()
    {
        var original = new AudioQualityResult
        {
            Status = AudioQualityStatus.Fail,
            CutoffKhz = 16.2,
            NyquistKhz = 22.05,
            ConfidencePercent = 96,
            ProbableSource = "Likely transcoded from ~128 kbps MP3",
            Reason = "Hard cutoff at 16.2 kHz",
            DiagnosticTags = new List<string> { "FAIL|Brickwall @ 16.2 kHz", "PASS|Valid FLAC stream" },
            SpectrumDb = new double[] { -6.0, -10.5, -18.0, -40.0, -72.5 }
        };

        var item = new TrackItem();
        item.ApplyQualityResult(original);

        Assert.True(item.HasQualityResult);
        Assert.Equal("✕ 16.2k", item.QualityBadgeText);

        var record = TrackRecord.FromTrackItem(item);
        var restoredItem = record.ToTrackItem();
        var restored = restoredItem.ToQualityResult();

        Assert.NotNull(restored);
        Assert.Equal(AudioQualityStatus.Fail, restored!.Status);
        Assert.Equal(16.2, restored.CutoffKhz, 1);
        Assert.Equal(96, restored.ConfidencePercent);
        Assert.Equal(original.DiagnosticTags, restored.DiagnosticTags);
        Assert.Equal(original.SpectrumDb.Length, restored.SpectrumDb.Length);
        Assert.Equal(-72.5, restored.SpectrumDb[^1], 1);
    }

    [Fact]
    public async Task AnalyzeAllTracksQualityAsync_HungDecoderOnOneFile_TimesOutContinuesAndSkipsOnIncrementalRescan()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"infinitesky-hang-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var goodFile1 = Path.Combine(tempDir, "01_good.mp3");
            var hungFile = Path.Combine(tempDir, "02_hung.mp3");
            var goodFile2 = Path.Combine(tempDir, "03_good.mp3");
            TestAudioFileGenerator.CreateMinimalMp3(goodFile1);
            TestAudioFileGenerator.CreateMinimalMp3(hungFile);
            TestAudioFileGenerator.CreateMinimalMp3(goodFile2);

            var dbPath = Path.Combine(tempDir, "test.db3");
            var db = new LibraryDatabase(dbPath);
            var settings = new SettingsService(db);
            var appSettings = await settings.LoadAsync();
            appSettings.SourceFolders.Add(new SourceFolderConfig { Path = tempDir, IsAccessible = true, CanRead = true, CanWrite = true });
            await settings.SaveAsync(appSettings);

            // Seed library without quality analyzer first
            var seedScanner = new LibraryScannerService(db, settings);
            await seedScanner.ScanAllFoldersAsync();

            var fakeAnalyzer = new HungOnSpecificFileAnalyzer(hungFile);
            var scanner = new LibraryScannerService(db, settings, qualityAnalyzer: fakeAnalyzer)
            {
                QualityAnalysisFileTimeout = TimeSpan.FromMilliseconds(150)
            };

            var analyzed = await scanner.AnalyzeAllTracksQualityAsync(forceReanalyze: false);

            Assert.Equal(2, analyzed);
            Assert.Equal(1, fakeAnalyzer.HungAttempts);

            var tracks = await scanner.QueryTracksAsync();
            var good1 = tracks.Single(t => t.FileName == "01_good.mp3");
            var hung = tracks.Single(t => t.FileName == "02_hung.mp3");
            var good2 = tracks.Single(t => t.FileName == "03_good.mp3");

            Assert.Equal(AudioQualityStatus.Pass, good1.QualityStatus);
            Assert.Equal(AudioQualityStatus.Pass, good2.QualityStatus);
            Assert.Equal(AudioQualityStatus.Unknown, hung.QualityStatus);
            Assert.NotNull(hung.QualityAnalyzedUtc);

            // Second incremental pass must skip the previously timed-out file instead of stalling again
            var secondPass = await scanner.AnalyzeAllTracksQualityAsync(forceReanalyze: false);
            Assert.Equal(0, secondPass);
            Assert.Equal(1, fakeAnalyzer.HungAttempts);

            // Explicit forceReanalyze retries it
            await scanner.AnalyzeAllTracksQualityAsync(forceReanalyze: true);
            Assert.Equal(2, fakeAnalyzer.HungAttempts);

            await db.CloseAsync();
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    private sealed class HungOnSpecificFileAnalyzer : IAudioQualityAnalyzer
    {
        private readonly string _hungFilePath;
        public int HungAttempts { get; private set; }

        public HungOnSpecificFileAnalyzer(string hungFilePath) => _hungFilePath = hungFilePath;
        public bool IsSupported => true;

        public AudioQualityResult AnalyzePcm(DecodedPcmSample pcm, AudioFormat format, int bitrateKbps, int? bitDepth = null)
            => new() { Status = AudioQualityStatus.Pass, CutoffKhz = 20.0, NyquistKhz = 22.05, ConfidencePercent = 95 };

        public async Task<AudioQualityResult?> AnalyzeFileAsync(
            string filePath,
            AudioFormat format,
            int bitrateKbps,
            int? bitDepth = null,
            CancellationToken ct = default)
        {
            if (string.Equals(Path.GetFullPath(filePath), Path.GetFullPath(_hungFilePath), StringComparison.OrdinalIgnoreCase))
            {
                HungAttempts++;
                // Simulate a synchronous/native COM hang that ignores CancellationToken
                await Task.Delay(Timeout.InfiniteTimeSpan);
            }

            return new AudioQualityResult
            {
                Status = AudioQualityStatus.Pass,
                CutoffKhz = 20.1,
                NyquistKhz = 22.05,
                ConfidencePercent = 96,
                ProbableSource = "Verified authentic MP3",
                Reason = "Clean spectrum"
            };
        }
    }

    private static DecodedPcmSample GenerateMultiTonePcm(
        int sampleRate,
        double durationSeconds,
        double maxFrequencyHz,
        bool softRollOff)
    {
        int count = (int)(sampleRate * durationSeconds);
        var samples = new float[count];

        // Dense harmonic comb from 400 Hz up to maxFrequencyHz (every 350 Hz) so every 250 Hz sub-band has energy.
        var freqs = new List<(double Freq, double Amp)>();
        for (double f = 400; f <= maxFrequencyHz; f += 350)
        {
            double amp = 1.0;
            if (softRollOff && f > 12000)
            {
                // Gentle analog-like slope down to ~ -50 dB near maxFrequencyHz
                double t = (f - 12000) / Math.Max(1.0, maxFrequencyHz - 12000);
                amp = Math.Pow(10.0, (-38.0 * t) / 20.0);
            }
            freqs.Add((f, amp));
        }

        // If softRollOff, also add very gentle analog hiss up to 20 kHz so there's no hard brickwall cliff.
        var rng = new Random(42);
        double scale = 0.5 / Math.Max(1, freqs.Count);
        for (int i = 0; i < count; i++)
        {
            double t = (double)i / sampleRate;
            double v = 0;
            for (int k = 0; k < freqs.Count; k++)
            {
                v += freqs[k].Amp * Math.Sin(2.0 * Math.PI * freqs[k].Freq * t);
            }
            double sample = v * scale;
            if (softRollOff)
            {
                sample += (rng.NextDouble() * 2.0 - 1.0) * 0.00018;
            }
            samples[i] = (float)sample;
        }

        return new DecodedPcmSample
        {
            SampleRate = sampleRate,
            Channels = 1,
            MonoSamples = samples,
            TotalDurationSeconds = durationSeconds
        };
    }
}
