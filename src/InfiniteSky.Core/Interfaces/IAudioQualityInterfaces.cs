using InfiniteSky.Core.Models;

namespace InfiniteSky.Core.Interfaces;

/// <summary>
/// Platform-specific audio PCM decoder that extracts mono floating-point audio slices
/// (sampled across the active middle of the track) for fast local spectral analysis.
/// </summary>
public interface IAudioPcmDecoder
{
    bool IsSupported { get; }

    /// <summary>
    /// Decodes representative mono PCM slices from an MP3 or FLAC file without loading the entire track.
    /// Returns null if the file cannot be decoded.
    /// </summary>
    Task<DecodedPcmSample?> DecodeSamplesAsync(string filePath, CancellationToken ct = default);
}

/// <summary>
/// Performs local FFT spectral analysis to detect fake/upscaled FLAC and high-bitrate MP3 files.
/// </summary>
public interface IAudioQualityAnalyzer
{
    bool IsSupported { get; }

    /// <summary>
    /// Analyzes already-decoded mono PCM samples (pure managed FFT, deterministic and unit-testable).
    /// </summary>
    AudioQualityResult AnalyzePcm(
        DecodedPcmSample pcm,
        AudioFormat format,
        int bitrateKbps,
        int? bitDepth = null);

    /// <summary>
    /// Decodes and analyzes an audio file on disk. Returns null if decoding is unsupported or fails.
    /// </summary>
    Task<AudioQualityResult?> AnalyzeFileAsync(
        string filePath,
        AudioFormat format,
        int bitrateKbps,
        int? bitDepth = null,
        CancellationToken ct = default);
}
