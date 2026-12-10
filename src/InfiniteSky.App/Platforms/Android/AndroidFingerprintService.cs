using AcoustID;
using Android.Media;
using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Models;

namespace InfiniteSky.App.Platforms.Android;

/// <summary>
/// Android streaming audio fingerprint service using Android.Media.MediaExtractor + MediaCodec
/// feeding up to maxDurationSeconds (default 120s) of decoded PCM audio directly into
/// AcoustID.NET's exact Chromaprint Algorithm 2 (TEST2) ChromaContext.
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
            int pcmEncoding = selectedFormat.ContainsKey(MediaFormat.KeyPcmEncoding)
                ? selectedFormat.GetInteger(MediaFormat.KeyPcmEncoding)
                : (int)Encoding.Pcm16bit;
            double totalDurationSeconds = selectedFormat.ContainsKey(MediaFormat.KeyDuration)
                ? selectedFormat.GetLong(MediaFormat.KeyDuration) / 1_000_000.0
                : 0.0;

            codec = MediaCodec.CreateDecoderByType(mime);
            codec.Configure(selectedFormat, null, null, MediaCodecConfigFlags.None);
            codec.Start();

            // Exact Chromaprint Algorithm 2 (TEST2 default) — matches fpcalc.exe 1:1
            var chromaContext = new ChromaContext();
            bool contextStarted = false;

            var bufferInfo = new MediaCodec.BufferInfo();
            long maxDecodeUs = maxDurationSeconds * 1_000_000L;
            double decodedSeconds = 0.0;

            bool inputDone = false;
            bool outputDone = false;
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
                            // Start ChromaContext lazily on first PCM frame so OutputFormatChanged has settled
                            if (!contextStarted)
                            {
                                chromaContext.Start(Math.Max(8000, sampleRate), Math.Clamp(channelCount, 1, 2));
                                contextStarted = true;
                            }

                            outputBuffer.Position(bufferInfo.Offset);
                            outputBuffer.Limit(bufferInfo.Offset + bufferInfo.Size);

                            if (pcmByteScratch.Length < bufferInfo.Size)
                            {
                                pcmByteScratch = new byte[bufferInfo.Size];
                            }

                            outputBuffer.Get(pcmByteScratch, 0, bufferInfo.Size);

                            int sampleCount = ConvertToPcm16(pcmByteScratch, bufferInfo.Size, pcmEncoding, ref pcmShortScratch);
                            if (sampleCount > 0)
                            {
                                chromaContext.Feed(pcmShortScratch, sampleCount);
                                decodedSeconds += (double)sampleCount / (Math.Max(1, channelCount) * Math.Max(1, sampleRate));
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

    private static int ConvertToPcm16(byte[] sourceBytes, int byteCount, int pcmEncoding, ref short[] destShorts)
    {
        if (pcmEncoding == (int)Encoding.PcmFloat)
        {
            int sampleCount = byteCount / 4;
            if (destShorts.Length < sampleCount)
                destShorts = new short[sampleCount];

            for (int i = 0; i < sampleCount; i++)
            {
                float f = BitConverter.ToSingle(sourceBytes, i * 4);
                int scaled = (int)Math.Round(Math.Clamp(f, -1.0f, 1.0f) * 32767.0f);
                destShorts[i] = (short)Math.Clamp(scaled, short.MinValue, short.MaxValue);
            }
            return sampleCount;
        }

        // Default: standard 16-bit signed little-endian PCM (Encoding.Pcm16bit)
        int count16 = byteCount / 2;
        if (destShorts.Length < count16)
            destShorts = new short[count16];

        System.Buffer.BlockCopy(sourceBytes, 0, destShorts, 0, count16 * 2);
        return count16;
    }
}
