using AcoustID;
using Android.Media;
using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Models;
using InfiniteSky.Core.Services.Providers;

namespace InfiniteSky.App.Platforms.Android;

/// <summary>
/// Android streaming audio fingerprint service using Android.Media.MediaExtractor + MediaCodec
/// feeding up to maxDurationSeconds (default 120s) of decoded PCM audio directly into
/// AcoustID.NET's exact Chromaprint Algorithm 2 (TEST2) ChromaContext.
/// Supports 8-bit, 16-bit, 24-bit packed, 32-bit int, and 32-bit float PCM plus >2ch stereo downmix,
/// guarded by a 20-second decode timeout and zero-size stall protection.
/// </summary>
public sealed class AndroidFingerprintService : IFingerprintService
{
    private static readonly TimeSpan DecodeTimeout = TimeSpan.FromSeconds(20);
    private const int MaxConsecutiveZeroSampleReads = 32;
    private const int MaxConsecutiveNoOutputSpins = 200;

    // Android.Media.Encoding integer constants (avoids API-level analyzer warnings on older minSdk)
    private const int EncodingPcm16Bit = 2;
    private const int EncodingPcm8Bit = 3;
    private const int EncodingPcmFloat = 4;
    private const int EncodingPcm24BitPacked = 21;
    private const int EncodingPcm32Bit = 22;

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

        return Task.Run(() =>
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(DecodeTimeout);
            return DecodeAndFingerprint(filePath, Math.Clamp(maxDurationSeconds, 10, 300), timeoutCts.Token);
        }, ct);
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
            int pcmEncoding = selectedFormat.ContainsKey(MediaFormat.KeyPcmEncoding)
                ? selectedFormat.GetInteger(MediaFormat.KeyPcmEncoding)
                : EncodingPcm16Bit;
            double totalDurationSeconds = selectedFormat.ContainsKey(MediaFormat.KeyDuration)
                ? selectedFormat.GetLong(MediaFormat.KeyDuration) / 1_000_000.0
                : 0.0;

            codec = MediaCodec.CreateDecoderByType(mime);
            codec.Configure(selectedFormat, null, null, MediaCodecConfigFlags.None);
            codec.Start();

            // Exact Chromaprint Algorithm 2 (TEST2 default) — matches fpcalc.exe 1:1
            var chromaContext = new ChromaContext();
            bool contextStarted = false;
            int startedChannels = Math.Clamp(Math.Max(1, channelCount), 1, 2);

            var bufferInfo = new MediaCodec.BufferInfo();
            long maxDecodeUs = maxDurationSeconds * 1_000_000L;
            double decodedSeconds = 0.0;

            bool inputDone = false;
            bool outputDone = false;
            int consecutiveZeroSamples = 0;
            int consecutiveNoOutputSpins = 0;
            byte[] pcmByteScratch = new byte[32768];
            short[] pcmShortScratch = new short[16384];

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
                            else if (sampleSize == 0)
                            {
                                consecutiveZeroSamples++;
                                if (!extractor.Advance() || consecutiveZeroSamples >= MaxConsecutiveZeroSampleReads)
                                {
                                    codec.QueueInputBuffer(inputBufferIndex, 0, 0, 0, MediaCodecBufferFlags.EndOfStream);
                                    inputDone = true;
                                }
                                else
                                {
                                    codec.QueueInputBuffer(inputBufferIndex, 0, 0, Math.Max(0, sampleTimeUs), MediaCodecBufferFlags.None);
                                }
                            }
                            else
                            {
                                consecutiveZeroSamples = 0;
                                codec.QueueInputBuffer(inputBufferIndex, 0, sampleSize, Math.Max(0, sampleTimeUs), MediaCodecBufferFlags.None);
                                extractor.Advance();
                            }
                        }
                    }
                }

                int outputBufferIndex = codec.DequeueOutputBuffer(bufferInfo, 10_000);
                if (outputBufferIndex >= 0)
                {
                    consecutiveNoOutputSpins = 0;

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

                            var sampleFormat = MapPcmEncoding(pcmEncoding);
                            int sampleCount = PcmConversionHelper.ConvertToPcm16(
                                pcmByteScratch,
                                bufferInfo.Size,
                                sampleFormat,
                                channelCount,
                                out int outChannels,
                                ref pcmShortScratch);

                            if (sampleCount > 0)
                            {
                                // Start ChromaContext lazily on first PCM frame so OutputFormatChanged has settled
                                if (!contextStarted)
                                {
                                    startedChannels = outChannels;
                                    chromaContext.Start(Math.Max(8000, sampleRate), startedChannels);
                                    contextStarted = true;
                                }

                                chromaContext.Feed(pcmShortScratch, sampleCount);
                                decodedSeconds += (double)sampleCount / (Math.Max(1, startedChannels) * Math.Max(1, sampleRate));
                            }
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
                    consecutiveNoOutputSpins = 0;
                    var newFormat = codec.OutputFormat;
                    if (newFormat != null)
                    {
                        if (newFormat.ContainsKey(MediaFormat.KeySampleRate))
                            sampleRate = newFormat.GetInteger(MediaFormat.KeySampleRate);
                        if (newFormat.ContainsKey(MediaFormat.KeyChannelCount))
                            channelCount = newFormat.GetInteger(MediaFormat.KeyChannelCount);
                        if (newFormat.ContainsKey(MediaFormat.KeyPcmEncoding))
                            pcmEncoding = newFormat.GetInteger(MediaFormat.KeyPcmEncoding);
                    }
                }
                else
                {
                    if (inputDone)
                    {
                        consecutiveNoOutputSpins++;
                        if (consecutiveNoOutputSpins >= MaxConsecutiveNoOutputSpins)
                        {
                            outputDone = true;
                        }
                    }
                }
            }

            if (!contextStarted)
            {
                return null;
            }

            chromaContext.Finish();
            var fingerprint = chromaContext.GetFingerprint();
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
                Fingerprint = fingerprint.Trim(),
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

    private static PcmSampleFormat MapPcmEncoding(int pcmEncoding) => pcmEncoding switch
    {
        EncodingPcmFloat => PcmSampleFormat.PcmFloat32,
        EncodingPcm24BitPacked => PcmSampleFormat.Pcm24BitPacked,
        EncodingPcm32Bit => PcmSampleFormat.Pcm32Bit,
        EncodingPcm8Bit => PcmSampleFormat.Pcm8BitUnsigned,
        _ => PcmSampleFormat.Pcm16Bit
    };
}
