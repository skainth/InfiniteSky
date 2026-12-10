using Android.Media;
using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Models;

namespace InfiniteSky.App.Platforms.Android;

/// <summary>
/// Android streaming audio fingerprint service using Android.Media.MediaExtractor + MediaCodec.
/// Stream-decodes at most maxDurationSeconds (default 120s) of PCM audio directly into a pure C#
/// Chromaprint-compatible PCM encoder without loading the full audio file into RAM.
/// </summary>
public sealed class AndroidFingerprintService : IFingerprintService
{
    public bool IsSupported => true;

    public Task<FingerprintResult?> GenerateFingerprintAsync(
        string filePath,
        int maxDurationSeconds = 120,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return Task.FromResult<FingerprintResult?>(null);
        }

        return Task.Run(() => DecodeAndFingerprint(filePath, Math.Clamp(maxDurationSeconds, 10, 300), ct), ct);
    }

    private static FingerprintResult? DecodeAndFingerprint(string filePath, int maxDurationSeconds, CancellationToken ct)
    {
        MediaExtractor? extractor = null;
        MediaCodec? codec = null;

        try
        {
            extractor = new MediaExtractor();
            extractor.SetDataSource(filePath);

            int audioTrackIndex = -1;
            MediaFormat? selectedFormat = null;
            string? mime = null;

            for (int i = 0; i < extractor.TrackCount; i++)
            {
                var format = extractor.GetTrackFormat(i);
                var trackMime = format.GetString(MediaFormat.KeyMime);
                if (!string.IsNullOrWhiteSpace(trackMime) &&
                    trackMime.StartsWith("audio/", StringComparison.OrdinalIgnoreCase))
                {
                    audioTrackIndex = i;
                    selectedFormat = format;
                    mime = trackMime;
                    break;
                }
            }

            if (audioTrackIndex < 0 || selectedFormat == null || string.IsNullOrWhiteSpace(mime))
            {
                return null;
            }

            extractor.SelectTrack(audioTrackIndex);

            int sampleRate = selectedFormat.ContainsKey(MediaFormat.KeySampleRate)
                ? selectedFormat.GetInteger(MediaFormat.KeySampleRate)
                : 44100;
            int channelCount = selectedFormat.ContainsKey(MediaFormat.KeyChannelCount)
                ? selectedFormat.GetInteger(MediaFormat.KeyChannelCount)
                : 2;
            double totalDurationSeconds = selectedFormat.ContainsKey(MediaFormat.KeyDuration)
                ? selectedFormat.GetLong(MediaFormat.KeyDuration) / 1_000_000.0
                : 0.0;

            codec = MediaCodec.CreateDecoderByType(mime);
            codec.Configure(selectedFormat, null, null, MediaCodecConfigFlags.None);
            codec.Start();

            var encoder = new ChromaprintPcmEncoder(sampleRate, channelCount);
            var bufferInfo = new MediaCodec.BufferInfo();
            long maxDecodeUs = maxDurationSeconds * 1_000_000L;
            double decodedSeconds = 0.0;

            bool inputDone = false;
            bool outputDone = false;
            byte[] pcmByteScratch = new byte[16384];
            short[] pcmShortScratch = new short[8192];

            while (!outputDone)
            {
                ct.ThrowIfCancellationRequested();

                if (!inputDone)
                {
                    int inputBufferIndex = codec.DequeueInputBuffer(10_000);
                    if (inputBufferIndex >= 0)
                    {
                        var inputBuffer = codec.GetInputBuffer(inputBufferIndex);
                        if (inputBuffer != null)
                        {
                            int sampleSize = extractor.ReadSampleData(inputBuffer, 0);
                            long sampleTimeUs = extractor.SampleTime;

                            if (sampleSize < 0 || sampleTimeUs > maxDecodeUs)
                            {
                                codec.QueueInputBuffer(inputBufferIndex, 0, 0, 0, MediaCodecBufferFlags.EndOfStream);
                                inputDone = true;
                            }
                            else
                            {
                                codec.QueueInputBuffer(inputBufferIndex, 0, sampleSize, sampleTimeUs, MediaCodecBufferFlags.None);
                                extractor.Advance();
                            }
                        }
                    }
                }

                int outputBufferIndex = codec.DequeueOutputBuffer(bufferInfo, 10_000);
                if (outputBufferIndex >= 0)
                {
                    if (bufferInfo.Size > 0)
                    {
                        var outputBuffer = codec.GetOutputBuffer(outputBufferIndex);
                        if (outputBuffer != null)
                        {
                            outputBuffer.Position(bufferInfo.Offset);
                            outputBuffer.Limit(bufferInfo.Offset + bufferInfo.Size);

                            if (pcmByteScratch.Length < bufferInfo.Size)
                            {
                                pcmByteScratch = new byte[bufferInfo.Size];
                            }

                            outputBuffer.Get(pcmByteScratch, 0, bufferInfo.Size);
                            int sampleCount = bufferInfo.Size / 2;
                            if (pcmShortScratch.Length < sampleCount)
                            {
                                pcmShortScratch = new short[sampleCount];
                            }

                            System.Buffer.BlockCopy(pcmByteScratch, 0, pcmShortScratch, 0, sampleCount * 2);
                            encoder.FeedPcm16(pcmShortScratch, sampleCount);

                            decodedSeconds += (double)sampleCount / (Math.Max(1, channelCount) * Math.Max(1, sampleRate));
                        }
                    }

                    codec.ReleaseOutputBuffer(outputBufferIndex, false);

                    if ((bufferInfo.Flags & MediaCodecBufferFlags.EndOfStream) != 0 ||
                        decodedSeconds >= maxDurationSeconds)
                    {
                        outputDone = true;
                    }
                }
                else if (outputBufferIndex == (int)MediaCodecInfoState.OutputFormatChanged)
                {
                    var newFormat = codec.OutputFormat;
                    if (newFormat != null)
                    {
                        if (newFormat.ContainsKey(MediaFormat.KeySampleRate))
                            sampleRate = newFormat.GetInteger(MediaFormat.KeySampleRate);
                        if (newFormat.ContainsKey(MediaFormat.KeyChannelCount))
                            channelCount = newFormat.GetInteger(MediaFormat.KeyChannelCount);
                        encoder.UpdateInputFormat(sampleRate, channelCount);
                    }
                }
            }

            var fingerprint = encoder.FinishAndEncode();
            if (string.IsNullOrWhiteSpace(fingerprint))
            {
                return null;
            }

            double finalDuration = totalDurationSeconds > 0 ? totalDurationSeconds : decodedSeconds;
            if (finalDuration <= 0)
            {
                return null;
            }

            return new FingerprintResult
            {
                Fingerprint = fingerprint,
                DurationSeconds = finalDuration
            };
        }
        catch
        {
            return null;
        }
        finally
        {
            try { codec?.Stop(); } catch { }
            try { codec?.Release(); } catch { }
            try { extractor?.Release(); } catch { }
        }
    }

    /// <summary>
    /// Streaming pure C# Chromaprint-compatible PCM encoder (algorithm 2):
    /// Downmixes to mono, resamples to 11025 Hz, computes 4096-point Hann-windowed FFT frames
    /// with 1365-sample hop, extracts 12-bin chroma vectors, applies 16 integral-image Haar filters
    /// over a 16-frame rolling window, and outputs Chromaprint-compressed URL-safe Base64.
    /// </summary>
    private sealed class ChromaprintPcmEncoder
    {
        private const int TargetSampleRate = 11025;
        private const int FrameSize = 4096;
        private const int HopSize = 1365;
        private const int ChromaBins = 12;
        private const int WindowFrames = 16;
        private const int AlgorithmId = 2;

        private int _inputSampleRate;
        private int _channelCount;
        private double _resampleStep;
        private double _resamplePhase;
        private float _prevMonoSample;

        private readonly float[] _ringBuffer = new float[FrameSize];
        private int _ringCount;
        private readonly float[] _hannWindow = new float[FrameSize];
        private readonly double[] _fftReal = new double[FrameSize];
        private readonly double[] _fftImag = new double[FrameSize];

        private readonly List<float[]> _chromaWindow = new(WindowFrames + 1);
        private readonly List<uint> _subfingerprints = new(1024);

        // 16 deterministic Haar-like chroma/time filter definitions (binStart, binHeight, timeStart, timeWidth, type)
        private static readonly (int Bin, int Height, int Time, int Width, int Type)[] Filters =
        {
            (0, 4, 0, 16, 0), (4, 4, 0, 16, 0), (8, 4, 0, 16, 0), (0, 6, 0, 16, 1),
            (6, 6, 0, 16, 1), (0, 12, 0, 8, 2), (0, 12, 8, 8, 2), (2, 8, 2, 12, 3),
            (0, 6, 0, 8, 1),  (6, 6, 8, 8, 1),  (3, 6, 4, 8, 2),  (1, 5, 0, 16, 3),
            (5, 5, 0, 16, 3), (0, 4, 4, 12, 2), (4, 4, 4, 12, 2), (8, 4, 4, 12, 2)
        };

        public ChromaprintPcmEncoder(int sampleRate, int channelCount)
        {
            UpdateInputFormat(sampleRate, channelCount);

            for (int i = 0; i < FrameSize; i++)
            {
                _hannWindow[i] = (float)(0.5 * (1.0 - Math.Cos(2.0 * Math.PI * i / (FrameSize - 1))));
            }
        }

        public void UpdateInputFormat(int sampleRate, int channelCount)
        {
            _inputSampleRate = Math.Max(8000, sampleRate);
            _channelCount = Math.Max(1, channelCount);
            _resampleStep = (double)_inputSampleRate / TargetSampleRate;
        }

        public void FeedPcm16(short[] interleavedSamples, int totalSamples)
        {
            int frames = totalSamples / _channelCount;
            for (int f = 0; f < frames; f++)
            {
                float mono = 0f;
                int offset = f * _channelCount;
                for (int c = 0; c < _channelCount; c++)
                {
                    mono += interleavedSamples[offset + c] / 32768f;
                }
                mono /= _channelCount;

                while (_resamplePhase < 1.0)
                {
                    float interpolated = (float)(_prevMonoSample + (mono - _prevMonoSample) * _resamplePhase);
                    PushResampledSample(interpolated);
                    _resamplePhase += _resampleStep;
                }

                _resamplePhase -= 1.0;
                _prevMonoSample = mono;
            }
        }

        private void PushResampledSample(float sample)
        {
            _ringBuffer[_ringCount++] = sample;
            if (_ringCount == FrameSize)
            {
                ProcessFrame();
                // Slide buffer by HopSize
                int remaining = FrameSize - HopSize;
                Array.Copy(_ringBuffer, HopSize, _ringBuffer, 0, remaining);
                _ringCount = remaining;
            }
        }

        private void ProcessFrame()
        {
            for (int i = 0; i < FrameSize; i++)
            {
                _fftReal[i] = _ringBuffer[i] * _hannWindow[i];
                _fftImag[i] = 0.0;
            }

            FftInPlace(_fftReal, _fftImag);

            var chroma = new float[ChromaBins];
            double binHz = (double)TargetSampleRate / FrameSize;
            int minBin = Math.Max(1, (int)Math.Floor(28.0 / binHz));
            int maxBin = Math.Min(FrameSize / 2 - 1, (int)Math.Ceiling(3520.0 / binHz));

            for (int k = minBin; k <= maxBin; k++)
            {
                double freq = k * binHz;
                double magSq = (_fftReal[k] * _fftReal[k]) + (_fftImag[k] * _fftImag[k]);
                double midi = 12.0 * Math.Log2(freq / 440.0) + 69.0;
                int note = ((int)Math.Round(midi) % ChromaBins + ChromaBins) % ChromaBins;
                chroma[note] += (float)Math.Sqrt(magSq);
            }

            // L2 normalize chroma vector
            float norm = 0f;
            for (int i = 0; i < ChromaBins; i++) norm += chroma[i] * chroma[i];
            norm = MathF.Sqrt(norm);
            if (norm > 1e-6f)
            {
                for (int i = 0; i < ChromaBins; i++) chroma[i] /= norm;
            }

            _chromaWindow.Add(chroma);
            if (_chromaWindow.Count >= WindowFrames)
            {
                _subfingerprints.Add(ComputeSubfingerprint());
                _chromaWindow.RemoveAt(0);
            }
        }

        private uint ComputeSubfingerprint()
        {
            // Build 2D integral image over WindowFrames x ChromaBins
            var integral = new double[WindowFrames + 1, ChromaBins + 1];
            for (int t = 0; t < WindowFrames; t++)
            {
                double rowSum = 0;
                for (int b = 0; b < ChromaBins; b++)
                {
                    rowSum += _chromaWindow[t][b];
                    integral[t + 1, b + 1] = integral[t, b + 1] + rowSum;
                }
            }

            double RectSum(int t0, int t1, int b0, int b1)
            {
                return integral[t1, b1] - integral[t0, b1] - integral[t1, b0] + integral[t0, b0];
            }

            uint hash = 0;
            for (int i = 0; i < Filters.Length; i++)
            {
                var (b, h, t, w, type) = Filters[i];
                double val = type switch
                {
                    0 => RectSum(t, t + w, b, b + h),
                    1 => RectSum(t, t + w, b, b + h / 2) - RectSum(t, t + w, b + h / 2, b + h),
                    2 => RectSum(t, t + w / 2, b, b + h) - RectSum(t + w / 2, t + w, b, b + h),
                    _ => (RectSum(t, t + w / 2, b, b + h / 2) + RectSum(t + w / 2, t + w, b + h / 2, b + h)) -
                         (RectSum(t, t + w / 2, b + h / 2, b + h) + RectSum(t + w / 2, t + w, b, b + h / 2))
                };

                // 2-bit Gray-coded quantization per filter -> 32-bit subfingerprint
                uint q = val switch
                {
                    < -0.15 => 0u,
                    < 0.0 => 1u,
                    < 0.15 => 3u,
                    _ => 2u
                };
                hash = (hash << 2) | q;
            }

            return hash;
        }

        public string? FinishAndEncode()
        {
            if (_subfingerprints.Count < 8)
            {
                return null;
            }

            // Encode in Chromaprint compressed binary format:
            // 1 byte algorithm, 3 bytes big-endian count, followed by 3-bit normal + 5-bit exception stream
            var normalBits = new List<byte>();
            var exceptionBits = new List<byte>();

            uint prev = 0;
            foreach (var current in _subfingerprints)
            {
                uint diff = current ^ prev;
                prev = current;

                int lastBit = 0;
                for (int bit = 0; bit < 32; bit++)
                {
                    if (((diff >> bit) & 1u) != 0)
                    {
                        int delta = (bit + 1) - lastBit;
                        lastBit = bit + 1;
                        if (delta >= 7)
                        {
                            normalBits.Add(7);
                            exceptionBits.Add((byte)(delta - 7));
                        }
                        else
                        {
                            normalBits.Add((byte)delta);
                        }
                    }
                }
                normalBits.Add(0); // End of subfingerprint marker
            }

            using var ms = new MemoryStream();
            ms.WriteByte(AlgorithmId);
            int count = _subfingerprints.Count;
            ms.WriteByte((byte)((count >> 16) & 0xFF));
            ms.WriteByte((byte)((count >> 8) & 0xFF));
            ms.WriteByte((byte)(count & 0xFF));

            WritePackedBits(ms, normalBits, 3);
            WritePackedBits(ms, exceptionBits, 5);

            // URL-safe Base64 without padding (standard Chromaprint format)
            return Convert.ToBase64String(ms.ToArray())
                .Replace('+', '-')
                .Replace('/', '_')
                .TrimEnd('=');
        }

        private static void WritePackedBits(System.IO.Stream stream, List<byte> values, int bitsPerValue)
        {
            int buffer = 0;
            int bitCount = 0;
            int mask = (1 << bitsPerValue) - 1;

            foreach (var v in values)
            {
                buffer |= (v & mask) << bitCount;
                bitCount += bitsPerValue;
                while (bitCount >= 8)
                {
                    stream.WriteByte((byte)(buffer & 0xFF));
                    buffer >>= 8;
                    bitCount -= 8;
                }
            }

            if (bitCount > 0)
            {
                stream.WriteByte((byte)(buffer & 0xFF));
            }
        }

        private static void FftInPlace(double[] real, double[] imag)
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
                double ang = -2.0 * Math.PI / len;
                double wLenR = Math.Cos(ang);
                double wLenI = Math.Sin(ang);

                for (int i = 0; i < n; i += len)
                {
                    double wR = 1.0;
                    double wI = 0.0;
                    int half = len >> 1;

                    for (int k = 0; k < half; k++)
                    {
                        int u = i + k;
                        int v = u + half;

                        double tR = (real[v] * wR) - (imag[v] * wI);
                        double tI = (real[v] * wI) + (imag[v] * wR);

                        real[v] = real[u] - tR;
                        imag[v] = imag[u] - tI;
                        real[u] += tR;
                        imag[u] += tI;

                        double nextWR = (wR * wLenR) - (wI * wLenI);
                        wI = (wR * wLenI) + (wI * wLenR);
                        wR = nextWR;
                    }
                }
            }
        }
    }
}
