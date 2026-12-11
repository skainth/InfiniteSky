using System.Buffers.Binary;

namespace InfiniteSky.Core.Services.Providers;

/// <summary>
/// Supported raw PCM encodings produced by platform decoders (such as Android MediaCodec).
/// </summary>
public enum PcmSampleFormat
{
    Pcm16Bit,
    PcmFloat32,
    Pcm24BitPacked,
    Pcm32Bit,
    Pcm8BitUnsigned
}

/// <summary>
/// Pure, platform-independent PCM conversion and multi-channel downmix helper
/// targeting signed 16-bit interleaved PCM (1 or 2 channels) for Chromaprint / AcoustID.
/// </summary>
public static class PcmConversionHelper
{
    private const double SurroundMixCoeff = 0.7071067811865475; // 1 / sqrt(2)
    private const double FivePointOneNorm = 0.5;

    /// <summary>
    /// Converts raw decoded PCM bytes into signed 16-bit interleaved PCM samples,
    /// downmixing audio with more than 2 channels to stereo.
    /// </summary>
    /// <param name="sourceBytes">Raw PCM byte buffer.</param>
    /// <param name="byteCount">Number of valid bytes in <paramref name="sourceBytes"/>.</param>
    /// <param name="format">Input PCM sample format.</param>
    /// <param name="sourceChannels">Number of interleaved channels in the input buffer.</param>
    /// <param name="outputChannels">Resulting output channel count (1 for mono, 2 for stereo/downmixed).</param>
    /// <param name="destShorts">Reusable destination buffer; resized automatically if too small.</param>
    /// <returns>Total number of 16-bit samples written to <paramref name="destShorts"/>.</returns>
    public static int ConvertToPcm16(
        byte[] sourceBytes,
        int byteCount,
        PcmSampleFormat format,
        int sourceChannels,
        out int outputChannels,
        ref short[] destShorts)
    {
        if (sourceBytes == null || byteCount <= 0)
        {
            outputChannels = Math.Clamp(Math.Max(1, sourceChannels), 1, 2);
            return 0;
        }

        int clampedBytes = Math.Min(byteCount, sourceBytes.Length);
        return ConvertToPcm16(
            sourceBytes.AsSpan(0, clampedBytes),
            format,
            sourceChannels,
            out outputChannels,
            ref destShorts);
    }

    /// <summary>
    /// Converts raw decoded PCM bytes into signed 16-bit interleaved PCM samples,
    /// downmixing audio with more than 2 channels to stereo.
    /// </summary>
    public static int ConvertToPcm16(
        ReadOnlySpan<byte> sourceBytes,
        PcmSampleFormat format,
        int sourceChannels,
        out int outputChannels,
        ref short[] destShorts)
    {
        int inChannels = Math.Max(1, sourceChannels);
        outputChannels = inChannels <= 2 ? inChannels : 2;

        int bytesPerSample = GetBytesPerSample(format);
        int bytesPerFrame = bytesPerSample * inChannels;
        if (sourceBytes.Length < bytesPerFrame)
        {
            return 0;
        }

        int frameCount = sourceBytes.Length / bytesPerFrame;
        int outSampleCount = frameCount * outputChannels;
        if (destShorts == null || destShorts.Length < outSampleCount)
        {
            destShorts = new short[outSampleCount];
        }

        if (inChannels <= 2)
        {
            ConvertDirect(sourceBytes, format, outSampleCount, destShorts);
            return outSampleCount;
        }

        DownmixToStereo(sourceBytes, format, inChannels, frameCount, destShorts);
        return outSampleCount;
    }

    public static int GetBytesPerSample(PcmSampleFormat format) => format switch
    {
        PcmSampleFormat.Pcm8BitUnsigned => 1,
        PcmSampleFormat.Pcm16Bit => 2,
        PcmSampleFormat.Pcm24BitPacked => 3,
        PcmSampleFormat.Pcm32Bit => 4,
        PcmSampleFormat.PcmFloat32 => 4,
        _ => 2
    };

    private static void ConvertDirect(ReadOnlySpan<byte> sourceBytes, PcmSampleFormat format, int sampleCount, short[] destShorts)
    {
        switch (format)
        {
            case PcmSampleFormat.Pcm16Bit:
                for (int i = 0; i < sampleCount; i++)
                {
                    destShorts[i] = BinaryPrimitives.ReadInt16LittleEndian(sourceBytes.Slice(i * 2, 2));
                }
                break;

            case PcmSampleFormat.PcmFloat32:
                for (int i = 0; i < sampleCount; i++)
                {
                    float f = BinaryPrimitives.ReadSingleLittleEndian(sourceBytes.Slice(i * 4, 4));
                    destShorts[i] = FloatToInt16(f);
                }
                break;

            case PcmSampleFormat.Pcm24BitPacked:
                for (int i = 0; i < sampleCount; i++)
                {
                    int offset = i * 3;
                    // 24-bit signed little-endian [b0, b1, b2] -> top 16 bits are [b1, b2]
                    destShorts[i] = unchecked((short)((sourceBytes[offset + 2] << 8) | sourceBytes[offset + 1]));
                }
                break;

            case PcmSampleFormat.Pcm32Bit:
                for (int i = 0; i < sampleCount; i++)
                {
                    int sample32 = BinaryPrimitives.ReadInt32LittleEndian(sourceBytes.Slice(i * 4, 4));
                    destShorts[i] = (short)(sample32 >> 16);
                }
                break;

            case PcmSampleFormat.Pcm8BitUnsigned:
                for (int i = 0; i < sampleCount; i++)
                {
                    destShorts[i] = (short)((sourceBytes[i] - 128) << 8);
                }
                break;
        }
    }

    private static void DownmixToStereo(
        ReadOnlySpan<byte> sourceBytes,
        PcmSampleFormat format,
        int inChannels,
        int frameCount,
        short[] destShorts)
    {
        int bytesPerSample = GetBytesPerSample(format);
        int bytesPerFrame = bytesPerSample * inChannels;

        if (inChannels == 6)
        {
            // Standard 5.1 layout: 0=FL, 1=FR, 2=FC, 3=LFE, 4=BL, 5=BR
            for (int frame = 0; frame < frameCount; frame++)
            {
                int frameOffset = frame * bytesPerFrame;
                double fl = ReadSampleAsInt16(sourceBytes, frameOffset + 0 * bytesPerSample, format);
                double fr = ReadSampleAsInt16(sourceBytes, frameOffset + 1 * bytesPerSample, format);
                double fc = ReadSampleAsInt16(sourceBytes, frameOffset + 2 * bytesPerSample, format);
                double bl = ReadSampleAsInt16(sourceBytes, frameOffset + 4 * bytesPerSample, format);
                double br = ReadSampleAsInt16(sourceBytes, frameOffset + 5 * bytesPerSample, format);

                double left = (fl + SurroundMixCoeff * fc + SurroundMixCoeff * bl) * FivePointOneNorm;
                double right = (fr + SurroundMixCoeff * fc + SurroundMixCoeff * br) * FivePointOneNorm;

                destShorts[frame * 2] = ClampToInt16(left);
                destShorts[frame * 2 + 1] = ClampToInt16(right);
            }
            return;
        }

        // General >2 channel downmix: average even channels into Left, odd channels into Right
        int leftCount = (inChannels + 1) / 2;
        int rightCount = inChannels / 2;

        for (int frame = 0; frame < frameCount; frame++)
        {
            int frameOffset = frame * bytesPerFrame;
            double leftSum = 0;
            double rightSum = 0;

            for (int ch = 0; ch < inChannels; ch++)
            {
                short sample = ReadSampleAsInt16(sourceBytes, frameOffset + ch * bytesPerSample, format);
                if ((ch & 1) == 0)
                    leftSum += sample;
                else
                    rightSum += sample;
            }

            destShorts[frame * 2] = ClampToInt16(leftSum / leftCount);
            destShorts[frame * 2 + 1] = ClampToInt16(rightSum / Math.Max(1, rightCount));
        }
    }

    private static short ReadSampleAsInt16(ReadOnlySpan<byte> sourceBytes, int offset, PcmSampleFormat format)
    {
        return format switch
        {
            PcmSampleFormat.Pcm16Bit => BinaryPrimitives.ReadInt16LittleEndian(sourceBytes.Slice(offset, 2)),
            PcmSampleFormat.PcmFloat32 => FloatToInt16(BinaryPrimitives.ReadSingleLittleEndian(sourceBytes.Slice(offset, 4))),
            PcmSampleFormat.Pcm24BitPacked => unchecked((short)((sourceBytes[offset + 2] << 8) | sourceBytes[offset + 1])),
            PcmSampleFormat.Pcm32Bit => (short)(BinaryPrimitives.ReadInt32LittleEndian(sourceBytes.Slice(offset, 4)) >> 16),
            PcmSampleFormat.Pcm8BitUnsigned => (short)((sourceBytes[offset] - 128) << 8),
            _ => 0
        };
    }

    private static short FloatToInt16(float value)
    {
        if (float.IsNaN(value)) return 0;
        int scaled = (int)Math.Round(Math.Clamp(value, -1.0f, 1.0f) * 32767.0f);
        return (short)Math.Clamp(scaled, short.MinValue, short.MaxValue);
    }

    private static short ClampToInt16(double value)
    {
        if (double.IsNaN(value)) return 0;
        return (short)Math.Clamp((int)Math.Round(value), short.MinValue, short.MaxValue);
    }
}
