using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Models;

namespace InfiniteSky.Core.Services.Quality;

/// <summary>
/// Pure managed C# spectral audio quality analyzer using Radix-2 Cooley-Tukey FFT
/// with Hann windowing and active-frame averaging to detect upscaled FLACs and fake
/// high-bitrate MP3s without external binaries or network calls.
/// </summary>
public sealed class SpectralQualityAnalyzer : IAudioQualityAnalyzer
{
    private const int FftSize = 4096;
    private const int HopSize = 2048; // 50% overlap
    private const int MaxFramesToAnalyze = 128;
    private const int SpectrumPointCount = 23; // 0 kHz .. 22 kHz
    private const double MinFloorDb = -80.0;

    private static readonly double[] HannWindow = BuildHannWindow(FftSize);

    private readonly IAudioPcmDecoder? _decoder;

    public SpectralQualityAnalyzer(IAudioPcmDecoder? decoder = null)
    {
        _decoder = decoder;
    }

    public bool IsSupported => _decoder?.IsSupported ?? false;

    public async Task<AudioQualityResult?> AnalyzeFileAsync(
        string filePath,
        AudioFormat format,
        int bitrateKbps,
        int? bitDepth = null,
        CancellationToken ct = default)
    {
        if (_decoder == null || !_decoder.IsSupported || string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return null;

        var pcm = await _decoder.DecodeSamplesAsync(filePath, ct).ConfigureAwait(false);
        if (pcm == null || pcm.MonoSamples.Length < FftSize || pcm.SampleRate < 8000)
            return null;

        return AnalyzePcm(pcm, format, bitrateKbps, bitDepth);
    }

    public AudioQualityResult AnalyzePcm(
        DecodedPcmSample pcm,
        AudioFormat format,
        int bitrateKbps,
        int? bitDepth = null)
    {
        if (pcm == null || pcm.MonoSamples.Length < FftSize || pcm.SampleRate < 8000)
        {
            return new AudioQualityResult
            {
                Status = AudioQualityStatus.Unknown,
                CutoffKhz = 0,
                NyquistKhz = 22.05,
                ConfidencePercent = 0,
                ProbableSource = "Insufficient audio data",
                Reason = "Track is too short or silent to perform reliable spectral analysis.",
                SpectrumDb = Enumerable.Repeat(MinFloorDb, SpectrumPointCount).ToArray(),
                AnalyzedAtUtc = DateTime.UtcNow
            };
        }

        int sampleRate = pcm.SampleRate;
        double nyquistHz = sampleRate / 2.0;
        double nyquistKhz = Math.Round(nyquistHz / 1000.0, 2);
        int halfBins = FftSize / 2;
        double binWidthHz = (double)sampleRate / FftSize;

        // Gather candidate frames and rank by RMS energy so silent intros/pauses don't distort the spectrum.
        var samples = pcm.MonoSamples;
        int totalPossibleFrames = (samples.Length - FftSize) / HopSize + 1;
        int strideFrames = Math.Max(1, totalPossibleFrames / (MaxFramesToAnalyze * 2));

        var frameOffsets = new List<(int Offset, double Rms)>();
        for (int f = 0; f < totalPossibleFrames; f += strideFrames)
        {
            int offset = f * HopSize;
            double sumSq = 0;
            for (int i = 0; i < FftSize; i += 4)
            {
                double s = samples[offset + i];
                sumSq += s * s;
            }
            double rms = Math.Sqrt(sumSq / (FftSize / 4.0));
            if (rms > 1e-5)
            {
                frameOffsets.Add((offset, rms));
            }
        }

        if (frameOffsets.Count == 0)
        {
            return new AudioQualityResult
            {
                Status = AudioQualityStatus.Unknown,
                CutoffKhz = 0,
                NyquistKhz = nyquistKhz,
                ConfidencePercent = 0,
                ProbableSource = "Silent audio",
                Reason = "Decoded audio slices contain only digital silence.",
                SpectrumDb = Enumerable.Repeat(MinFloorDb, SpectrumPointCount).ToArray(),
                AnalyzedAtUtc = DateTime.UtcNow
            };
        }

        // Keep top 75% loudest frames (capped at MaxFramesToAnalyze) for clean spectral average.
        frameOffsets.Sort((a, b) => b.Rms.CompareTo(a.Rms));
        int framesToUse = Math.Clamp((int)Math.Ceiling(frameOffsets.Count * 0.75), 1, MaxFramesToAnalyze);

        var avgPower = new double[halfBins];
        var real = new double[FftSize];
        var imag = new double[FftSize];

        for (int k = 0; k < framesToUse; k++)
        {
            int offset = frameOffsets[k].Offset;
            for (int i = 0; i < FftSize; i++)
            {
                real[i] = samples[offset + i] * HannWindow[i];
                imag[i] = 0.0;
            }

            ComputeFftInPlace(real, imag);

            for (int b = 0; b < halfBins; b++)
            {
                double p = real[b] * real[b] + imag[b] * imag[b];
                avgPower[b] += p;
            }
        }

        for (int b = 0; b < halfBins; b++)
        {
            avgPower[b] /= framesToUse;
        }

        // Convert to dB and normalize relative to the 90th-percentile energy in the 0.3–6 kHz musical core band.
        var rawDb = new double[halfBins];
        for (int b = 0; b < halfBins; b++)
        {
            rawDb[b] = 10.0 * Math.Log10(Math.Max(avgPower[b], 1e-20));
        }

        int coreStart = Math.Clamp((int)(300.0 / binWidthHz), 1, halfBins - 1);
        int coreEnd = Math.Clamp((int)(6000.0 / binWidthHz), coreStart + 1, halfBins - 1);
        var coreVals = new List<double>(coreEnd - coreStart + 1);
        for (int b = coreStart; b <= coreEnd; b++)
        {
            coreVals.Add(rawDb[b]);
        }
        coreVals.Sort();
        double refDb = coreVals[(int)(coreVals.Count * 0.90)];

        var normDb = new double[halfBins];
        for (int b = 0; b < halfBins; b++)
        {
            normDb[b] = Math.Clamp(rawDb[b] - refDb, MinFloorDb, 0.0);
        }

        // Build 23-point spectrum curve (0..22 kHz, 1 kHz bands) for the Forensic Spectrogram chart.
        var spectrum23 = new double[SpectrumPointCount];
        for (int khz = 0; khz < SpectrumPointCount; khz++)
        {
            double lowHz = Math.Max(40.0, (khz - 0.45) * 1000.0);
            double highHz = Math.Min(nyquistHz, (khz + 0.45) * 1000.0);
            if (lowHz >= nyquistHz)
            {
                spectrum23[khz] = MinFloorDb;
                continue;
            }

            int b0 = Math.Clamp((int)Math.Floor(lowHz / binWidthHz), 1, halfBins - 1);
            int b1 = Math.Clamp((int)Math.Ceiling(highHz / binWidthHz), b0, halfBins - 1);

            // Use 80th percentile within each 1 kHz band so tonal harmonics are preserved without spike noise.
            var band = new List<double>(b1 - b0 + 1);
            for (int b = b0; b <= b1; b++) band.Add(normDb[b]);
            band.Sort();
            spectrum23[khz] = Math.Round(band[(int)(band.Count * 0.80)], 1);
        }

        // Compute fine 250 Hz sub-band profile from 8 kHz to Nyquist (capped at 22 kHz) for accurate cutoff & brickwall detection.
        double maxInspectKhz = Math.Min(22.0, nyquistKhz);
        int stepCount = Math.Max(1, (int)Math.Floor((maxInspectKhz - 8.0) / 0.25) + 1);
        var subFreqKhz = new double[stepCount];
        var subBandDb = new double[stepCount];

        for (int s = 0; s < stepCount; s++)
        {
            double fKhz = 8.0 + s * 0.25;
            subFreqKhz[s] = fKhz;
            int b0 = Math.Clamp((int)Math.Floor((fKhz * 1000.0 - 125.0) / binWidthHz), 1, halfBins - 1);
            int b1 = Math.Clamp((int)Math.Ceiling((fKhz * 1000.0 + 125.0) / binWidthHz), b0, halfBins - 1);
            double sum = 0;
            for (int b = b0; b <= b1; b++) sum += normDb[b];
            subBandDb[s] = sum / (b1 - b0 + 1);
        }

        // Measure floor in the very top band (20.8 - 22.0 kHz) and upper band (16.5 - 21.5 kHz).
        double upperBandAvgDb = AverageBandDb(normDb, binWidthHz, 16500, Math.Min(21500, nyquistHz));
        double topNoiseFloorDb = AverageBandDb(normDb, binWidthHz, Math.Min(20800, nyquistHz - 800), Math.Min(22000, nyquistHz));

        // Detect effective cutoff frequency:
        // Find the highest sub-band above active threshold (-54 dB, or at least +10 dB above a deep noise floor).
        double activeThresholdDb = Math.Max(-56.0, Math.Min(-44.0, topNoiseFloorDb + 12.0));
        double cutoffKhz = maxInspectKhz;
        int cutoffIdx = stepCount - 1;

        // Scan downward from Nyquist to find where real musical energy begins.
        for (int s = stepCount - 1; s >= 0; s--)
        {
            if (subBandDb[s] > activeThresholdDb)
            {
                cutoffIdx = s;
                cutoffKhz = subFreqKhz[s];
                break;
            }
            if (s == 0)
            {
                cutoffIdx = 0;
                cutoffKhz = subFreqKhz[0];
            }
        }

        // Also detect sharp brickwall cliff (drop >= 18 dB within 1.25 kHz where post-cliff stays <= -58 dB).
        bool isBrickwall = false;
        double maxDropDb = 0;
        for (int s = 0; s < stepCount - 5; s++)
        {
            double beforeDb = (subBandDb[Math.Max(0, s - 1)] + subBandDb[s]) / 2.0;
            double afterDb = (subBandDb[s + 4] + subBandDb[s + 5]) / 2.0;
            double drop = beforeDb - afterDb;

            if (beforeDb > -48.0 && afterDb <= -58.0 && drop >= 16.0)
            {
                // Verify the band remains dead above the cliff
                double tailAvg = 0;
                int tailCount = 0;
                for (int t = s + 5; t < stepCount; t++)
                {
                    tailAvg += subBandDb[t];
                    tailCount++;
                }
                if (tailCount > 0 && (tailAvg / tailCount) <= -58.0)
                {
                    isBrickwall = true;
                    if (drop > maxDropDb)
                    {
                        maxDropDb = drop;
                        cutoffKhz = subFreqKhz[s + 1];
                    }
                    break;
                }
            }
        }

        cutoffKhz = Math.Round(Math.Clamp(cutoffKhz, 8.0, nyquistKhz), 1);

        return ClassifyResult(
            format,
            bitrateKbps,
            sampleRate,
            bitDepth,
            nyquistKhz,
            cutoffKhz,
            isBrickwall,
            upperBandAvgDb,
            spectrum23);
    }

    private static AudioQualityResult ClassifyResult(
        AudioFormat format,
        int bitrateKbps,
        int sampleRate,
        int? bitDepth,
        double nyquistKhz,
        double cutoffKhz,
        bool isBrickwall,
        double upperBandAvgDb,
        double[] spectrum23)
    {
        var srKhz = (sampleRate / 1000.0).ToString("0.#");
        var tags = new List<string>();

        if (format == AudioFormat.Flac)
        {
            if (cutoffKhz < 17.5 && (isBrickwall || upperBandAvgDb <= -56.0))
            {
                var estBitrate = cutoffKhz < 16.5 ? "~128 kbps MP3" : "~160–192 kbps MP3";
                tags.Add($"FAIL|{(isBrickwall ? "Brickwall" : "Hard cutoff")} @ {cutoffKhz:F1} kHz");
                tags.Add($"FAIL|16.5–21.5k silent ({upperBandAvgDb:F0} dB)");
                tags.Add("PASS|Valid FLAC stream");

                return new AudioQualityResult
                {
                    Status = AudioQualityStatus.Fail,
                    CutoffKhz = cutoffKhz,
                    NyquistKhz = nyquistKhz,
                    ConfidencePercent = isBrickwall ? 96 : 90,
                    ProbableSource = $"Likely transcoded from {estBitrate}",
                    Reason = $"Hard frequency cutoff at {cutoffKhz:F1} kHz despite a {srKhz} kHz lossless FLAC container. Upper band (16.5–21.5 kHz) is empty ({upperBandAvgDb:F1} dB), consistent with a lossy transcode.",
                    DiagnosticTags = tags,
                    SpectrumDb = spectrum23,
                    AnalyzedAtUtc = DateTime.UtcNow
                };
            }

            if (cutoffKhz < 19.2)
            {
                if (isBrickwall)
                {
                    tags.Add($"FAIL|Brickwall @ {cutoffKhz:F1} kHz");
                    tags.Add($"FAIL|Dead band above {cutoffKhz:F1} kHz");
                    tags.Add("PASS|Valid FLAC stream");

                    return new AudioQualityResult
                    {
                        Status = AudioQualityStatus.Fail,
                        CutoffKhz = cutoffKhz,
                        NyquistKhz = nyquistKhz,
                        ConfidencePercent = 91,
                        ProbableSource = "Likely transcoded from ~192–256 kbps MP3/AAC",
                        Reason = $"Sharp brickwall low-pass shelf at {cutoffKhz:F1} kHz inside a {srKhz} kHz FLAC container. Genuine lossless audio should extend smoothly to ~20–22 kHz.",
                        DiagnosticTags = tags,
                        SpectrumDb = spectrum23,
                        AnalyzedAtUtc = DateTime.UtcNow
                    };
                }

                tags.Add($"WARN|Soft roll-off @ {cutoffKhz:F1} kHz");
                tags.Add($"WARN|Upper band ({upperBandAvgDb:F0} dB)");
                tags.Add("PASS|No sharp MP3 cliff");

                return new AudioQualityResult
                {
                    Status = AudioQualityStatus.Warn,
                    CutoffKhz = cutoffKhz,
                    NyquistKhz = nyquistKhz,
                    ConfidencePercent = 64,
                    ProbableSource = "Ambiguous: vintage/warm master OR ~256 kbps lossy",
                    Reason = $"High frequencies taper off gradually around {cutoffKhz:F1} kHz without a razor-sharp MP3 cliff. This can occur naturally on vintage analog/acoustic masters or high-bitrate lossy transcodes.",
                    DiagnosticTags = tags,
                    SpectrumDb = spectrum23,
                    AnalyzedAtUtc = DateTime.UtcNow
                };
            }

            tags.Add($"PASS|Full band @ {cutoffKhz:F1} kHz");
            tags.Add($"PASS|Upper band active ({upperBandAvgDb:F0} dB)");
            if (bitDepth.HasValue && bitDepth.Value > 0)
                tags.Add($"PASS|{bitDepth.Value}-bit / {srKhz} kHz PCM");

            return new AudioQualityResult
            {
                Status = AudioQualityStatus.Pass,
                CutoffKhz = cutoffKhz,
                NyquistKhz = nyquistKhz,
                ConfidencePercent = 98,
                ProbableSource = "Verified genuine lossless PCM",
                Reason = $"Natural harmonic energy extends cleanly to {cutoffKhz:F1} kHz (matching the {srKhz} kHz lossless ceiling) with no artificial low-pass transcode shelf.",
                DiagnosticTags = tags,
                SpectrumDb = spectrum23,
                AnalyzedAtUtc = DateTime.UtcNow
            };
        }

        // MP3 handling (Per user decision: flag high-bitrate MP3s >= 256 kbps that are upscaled;
        // honest lower-bitrate MP3s < 256 kbps PASS unless severely degraded).
        if (format == AudioFormat.Mp3)
        {
            if (bitrateKbps >= 256)
            {
                if (cutoffKhz < 16.8 && (isBrickwall || upperBandAvgDb <= -56.0))
                {
                    tags.Add($"FAIL|Hard shelf @ {cutoffKhz:F1} kHz");
                    tags.Add($"FAIL|Dead 17–20 kHz ({upperBandAvgDb:F0} dB)");
                    tags.Add($"WARN|Claimed {bitrateKbps} kbps");

                    return new AudioQualityResult
                    {
                        Status = AudioQualityStatus.Fail,
                        CutoffKhz = cutoffKhz,
                        NyquistKhz = nyquistKhz,
                        ConfidencePercent = isBrickwall ? 94 : 88,
                        ProbableSource = "Likely upscaled from ~128 kbps MP3 / web rip",
                        Reason = $"Claimed bitrate is {bitrateKbps} kbps, but the audio spectrum ends sharply at {cutoffKhz:F1} kHz (authentic {bitrateKbps} kbps MP3 typically extends to ~19.5–20.5 kHz).",
                        DiagnosticTags = tags,
                        SpectrumDb = spectrum23,
                        AnalyzedAtUtc = DateTime.UtcNow
                    };
                }

                if (bitrateKbps >= 300 && cutoffKhz < 18.2)
                {
                    if (isBrickwall)
                    {
                        tags.Add($"FAIL|Brickwall @ {cutoffKhz:F1} kHz");
                        tags.Add($"WARN|Below 320k expectation");
                        return new AudioQualityResult
                        {
                            Status = AudioQualityStatus.Fail,
                            CutoffKhz = cutoffKhz,
                            NyquistKhz = nyquistKhz,
                            ConfidencePercent = 87,
                            ProbableSource = "Likely upscaled from ~160–192 kbps MP3",
                            Reason = $"Encoded at {bitrateKbps} kbps, yet exhibits a sharp low-pass shelf at {cutoffKhz:F1} kHz consistent with a lower-bitrate source.",
                            DiagnosticTags = tags,
                            SpectrumDb = spectrum23,
                            AnalyzedAtUtc = DateTime.UtcNow
                        };
                    }

                    tags.Add($"WARN|Early roll-off @ {cutoffKhz:F1} kHz");
                    tags.Add($"WARN|Claimed {bitrateKbps} kbps");
                    return new AudioQualityResult
                    {
                        Status = AudioQualityStatus.Warn,
                        CutoffKhz = cutoffKhz,
                        NyquistKhz = nyquistKhz,
                        ConfidencePercent = 62,
                        ProbableSource = "Possible ~192 kbps upscale OR warm/vintage master",
                        Reason = $"Spectrum tapers around {cutoffKhz:F1} kHz without a hard brickwall cliff, which is lower than typical {bitrateKbps} kbps MP3 encodes.",
                        DiagnosticTags = tags,
                        SpectrumDb = spectrum23,
                        AnalyzedAtUtc = DateTime.UtcNow
                    };
                }

                tags.Add($"PASS|Clean {bitrateKbps}k @ {cutoffKhz:F1} kHz");
                tags.Add($"PASS|Upper band active ({upperBandAvgDb:F0} dB)");
                return new AudioQualityResult
                {
                    Status = AudioQualityStatus.Pass,
                    CutoffKhz = cutoffKhz,
                    NyquistKhz = nyquistKhz,
                    ConfidencePercent = 96,
                    ProbableSource = $"Verified authentic {bitrateKbps} kbps MP3",
                    Reason = $"Frequency response extends to {cutoffKhz:F1} kHz, matching the expected {bitrateKbps} kbps MP3 profile with no signs of upscaling.",
                    DiagnosticTags = tags,
                    SpectrumDb = spectrum23,
                    AnalyzedAtUtc = DateTime.UtcNow
                };
            }

            // Honest lower-bitrate MP3 (< 256 kbps)
            var rateLabel = bitrateKbps > 0 ? $"{bitrateKbps} kbps" : "standard";
            tags.Add($"PASS|Honest {rateLabel} MP3");
            tags.Add($"PASS|Cutoff @ {cutoffKhz:F1} kHz");

            return new AudioQualityResult
            {
                Status = AudioQualityStatus.Pass,
                CutoffKhz = cutoffKhz,
                NyquistKhz = nyquistKhz,
                ConfidencePercent = 90,
                ProbableSource = $"Honest {rateLabel} MP3 (not upscaled)",
                Reason = $"Measured {cutoffKhz:F1} kHz ceiling is consistent with a native {rateLabel} MP3 encode and shows no signs of container upscaling.",
                DiagnosticTags = tags,
                SpectrumDb = spectrum23,
                AnalyzedAtUtc = DateTime.UtcNow
            };
        }

        return new AudioQualityResult
        {
            Status = AudioQualityStatus.Unknown,
            CutoffKhz = cutoffKhz,
            NyquistKhz = nyquistKhz,
            ConfidencePercent = 0,
            ProbableSource = "Unsupported format",
            Reason = "Spectral quality analysis supports MP3 and FLAC files.",
            SpectrumDb = spectrum23,
            AnalyzedAtUtc = DateTime.UtcNow
        };
    }

    private static double AverageBandDb(double[] normDb, double binWidthHz, double lowHz, double highHz)
    {
        if (highHz <= lowHz) return MinFloorDb;
        int b0 = Math.Clamp((int)Math.Floor(lowHz / binWidthHz), 1, normDb.Length - 1);
        int b1 = Math.Clamp((int)Math.Ceiling(highHz / binWidthHz), b0, normDb.Length - 1);
        double sum = 0;
        for (int b = b0; b <= b1; b++) sum += normDb[b];
        return sum / (b1 - b0 + 1);
    }

    private static double[] BuildHannWindow(int size)
    {
        var w = new double[size];
        double factor = 2.0 * Math.PI / (size - 1);
        for (int i = 0; i < size; i++)
        {
            w[i] = 0.5 * (1.0 - Math.Cos(factor * i));
        }
        return w;
    }

    /// <summary>
    /// In-place iterative Radix-2 Cooley-Tukey FFT. Length must be a power of 2.
    /// </summary>
    private static void ComputeFftInPlace(double[] real, double[] imag)
    {
        int n = real.Length;
        int j = 0;
        for (int i = 0; i < n; i++)
        {
            if (i < j)
            {
                (real[i], real[j]) = (real[j], real[i]);
                (imag[i], imag[j]) = (imag[j], imag[i]);
            }
            int m = n >> 1;
            while (m >= 1 && j >= m)
            {
                j -= m;
                m >>= 1;
            }
            j += m;
        }

        for (int len = 2; len <= n; len <<= 1)
        {
            double angle = -2.0 * Math.PI / len;
            double wLenR = Math.Cos(angle);
            double wLenI = Math.Sin(angle);
            int halfLen = len >> 1;

            for (int i = 0; i < n; i += len)
            {
                double wR = 1.0;
                double wI = 0.0;
                for (int k = 0; k < halfLen; k++)
                {
                    int u = i + k;
                    int v = u + halfLen;
                    double tR = real[v] * wR - imag[v] * wI;
                    double tI = real[v] * wI + imag[v] * wR;

                    real[v] = real[u] - tR;
                    imag[v] = imag[u] - tI;
                    real[u] += tR;
                    imag[u] += tI;

                    double nextWR = wR * wLenR - wI * wLenI;
                    wI = wR * wLenI + wI * wLenR;
                    wR = nextWR;
                }
            }
        }
    }
}
