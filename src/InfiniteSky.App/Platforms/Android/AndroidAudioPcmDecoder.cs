#if ANDROID
using Android.Media;
using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Models;
using InfiniteSky.Core.Services.Providers;

namespace InfiniteSky.App.Platforms.Android;

/// <summary>
/// Android native PCM decoder using MediaExtractor + MediaCodec to extract representative
/// mono float32 slices (~2s each at 20%, 50%, 75%) for fast local FFT spectral quality analysis.
/// </summary>
public sealed class AndroidAudioPcmDecoder : IAudioPcmDecoder
{
    private static readonly TimeSpan DecodeTimeout = TimeSpan.FromSeconds(10);
    private const double SliceDurationSeconds = 2.0;
    private const int MaxSamplesPerSlice = 192_000;
    private const int MaxConsecutiveZeroSampleReads = 32;
    private const int MaxConsecutiveNoOutputSpins = 120;

    private const int EncodingPcm16Bit = 2;
    private const int EncodingPcm8Bit = 3;
    private const int EncodingPcmFloat = 4;
    private const int EncodingPcm24BitPacked = 21;
    private const int EncodingPcm32Bit = 22;

    public bool IsSupported => true;

    public async Task<DecodedPcmSample?> DecodeSamplesAsync(string filePath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return null;

        var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(DecodeTimeout);
        var linkedToken = timeoutCts.Token;

        var decodeTask = Task.Run(() => DecodeInternal(filePath, linkedToken), ct);
        _ = decodeTask.ContinueWith(_ => timeoutCts.Dispose(), TaskScheduler.Default);

        try
        {
            return await decodeTask.WaitAsync(DecodeTimeout, ct).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            try { timeoutCts.Cancel(); } catch { }
            return null;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return null;
        }
    }

    private static DecodedPcmSample? DecodeInternal(string filePath, CancellationToken ct)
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
                return null;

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

            double[] sliceStarts = totalDurationSeconds >= 12.0
                ? new[] { totalDurationSeconds * 0.20, totalDurationSeconds * 0.50, totalDurationSeconds * 0.75 }
                : new[] { 0.0 };

            int targetSamplesPerSlice = Math.Min(MaxSamplesPerSlice, (int)(Math.Max(8000, sampleRate) * SliceDurationSeconds));
            var monoList = new List<float>(targetSamplesPerSlice * sliceStarts.Length);
            var bufferInfo = new MediaCodec.BufferInfo();
            byte[] pcmByteScratch = new byte[32768];
            short[] pcmShortScratch = new short[16384];

            foreach (var startSec in sliceStarts)
            {
                ct.ThrowIfCancellationRequested();

                if (startSec > 0.1)
                {
                    codec.Flush();
                    extractor.SeekTo((long)(startSec * 1_000_000.0), MediaExtractorSeekTo.ClosestSync);
                }

                int collectedForSlice = 0;
                bool inputDone = false;
                bool outputDone = false;
                int zeroReads = 0;
                int noOutputSpins = 0;

                while (!outputDone && collectedForSlice < targetSamplesPerSlice)
                {
                    ct.ThrowIfCancellationRequested();

                    if (!inputDone)
                    {
                        int inputIdx = codec.DequeueInputBuffer(10_000);
                        if (inputIdx >= 0)
                        {
                            var inputBuf = codec.GetInputBuffer(inputIdx);
                            if (inputBuf != null)
                            {
                                int sampleSize = extractor.ReadSampleData(inputBuf, 0);
                                long sampleTimeUs = extractor.SampleTime;
                                if (sampleSize < 0)
                                {
                                    codec.QueueInputBuffer(inputIdx, 0, 0, 0, MediaCodecBufferFlags.EndOfStream);
                                    inputDone = true;
                                }
                                else if (sampleSize == 0)
                                {
                                    zeroReads++;
                                    if (!extractor.Advance() || zeroReads >= MaxConsecutiveZeroSampleReads)
                                    {
                                        codec.QueueInputBuffer(inputIdx, 0, 0, 0, MediaCodecBufferFlags.EndOfStream);
                                        inputDone = true;
                                    }
                                    else
                                    {
                                        codec.QueueInputBuffer(inputIdx, 0, 0, Math.Max(0, sampleTimeUs), MediaCodecBufferFlags.None);
                                    }
                                }
                                else
                                {
                                    zeroReads = 0;
                                    codec.QueueInputBuffer(inputIdx, 0, sampleSize, Math.Max(0, sampleTimeUs), MediaCodecBufferFlags.None);
                                    extractor.Advance();
                                }
                            }
                        }
                    }

                    int outIdx = codec.DequeueOutputBuffer(bufferInfo, 10_000);
                    if (outIdx >= 0)
                    {
                        noOutputSpins = 0;
                        if (bufferInfo.Size > 0)
                        {
                            var outBuf = codec.GetOutputBuffer(outIdx);
                            if (outBuf != null)
                            {
                                outBuf.Position(bufferInfo.Offset);
                                outBuf.Limit(bufferInfo.Offset + bufferInfo.Size);
                                if (pcmByteScratch.Length < bufferInfo.Size)
                                    pcmByteScratch = new byte[bufferInfo.Size];
                                outBuf.Get(pcmByteScratch, 0, bufferInfo.Size);

                                int sampleCount = PcmConversionHelper.ConvertToPcm16(
                                    pcmByteScratch,
                                    bufferInfo.Size,
                                    MapPcmEncoding(pcmEncoding),
                                    channelCount,
                                    out int outChannels,
                                    ref pcmShortScratch);

                                if (sampleCount > 0)
                                {
                                    int ch = Math.Max(1, outChannels);
                                    int frames = sampleCount / ch;
                                    int toTake = Math.Min(frames, targetSamplesPerSlice - collectedForSlice);
                                    for (int f = 0; f < toTake; f++)
                                    {
                                        float sum = 0f;
                                        int baseIdx = f * ch;
                                        for (int c = 0; c < ch; c++)
                                            sum += pcmShortScratch[baseIdx + c] / 32768f;
                                        monoList.Add(sum / ch);
                                    }
                                    collectedForSlice += toTake;
                                }
                            }
                        }

                        codec.ReleaseOutputBuffer(outIdx, false);
                        if ((bufferInfo.Flags & MediaCodecBufferFlags.EndOfStream) != 0)
                            outputDone = true;
                    }
                    else if (outIdx == (int)MediaCodecInfoState.OutputFormatChanged)
                    {
                        var outFmt = codec.OutputFormat;
                        if (outFmt.ContainsKey(MediaFormat.KeySampleRate))
                            sampleRate = outFmt.GetInteger(MediaFormat.KeySampleRate);
                        if (outFmt.ContainsKey(MediaFormat.KeyChannelCount))
                            channelCount = outFmt.GetInteger(MediaFormat.KeyChannelCount);
                        if (outFmt.ContainsKey(MediaFormat.KeyPcmEncoding))
                            pcmEncoding = outFmt.GetInteger(MediaFormat.KeyPcmEncoding);
                    }
                    else
                    {
                        noOutputSpins++;
                        if (noOutputSpins >= MaxConsecutiveNoOutputSpins)
                            break;
                    }
                }
            }

            if (monoList.Count < 4096)
                return null;

            return new DecodedPcmSample
            {
                SampleRate = Math.Max(8000, sampleRate),
                Channels = Math.Max(1, channelCount),
                MonoSamples = monoList.ToArray(),
                TotalDurationSeconds = totalDurationSeconds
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

    private static PcmSampleFormat MapPcmEncoding(int encoding) => encoding switch
    {
        EncodingPcm8Bit => PcmSampleFormat.Pcm8BitUnsigned,
        EncodingPcmFloat => PcmSampleFormat.PcmFloat32,
        EncodingPcm24BitPacked => PcmSampleFormat.Pcm24BitPacked,
        EncodingPcm32Bit => PcmSampleFormat.Pcm32Bit,
        _ => PcmSampleFormat.Pcm16Bit
    };
}
#endif
