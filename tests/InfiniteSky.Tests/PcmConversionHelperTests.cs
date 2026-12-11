using System.Buffers.Binary;
using InfiniteSky.Core.Services.Providers;

namespace InfiniteSky.Tests;

public class PcmConversionHelperTests
{
    [Fact]
    public void ConvertToPcm16_Pcm16Bit_PreservesExactSamples()
    {
        short[] input = { short.MinValue, -12345, 0, 12345, short.MaxValue, -1 };
        byte[] bytes = new byte[input.Length * 2];
        for (int i = 0; i < input.Length; i++)
            BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(i * 2, 2), input[i]);

        short[] dest = Array.Empty<short>();
        int count = PcmConversionHelper.ConvertToPcm16(bytes, bytes.Length, PcmSampleFormat.Pcm16Bit, 2, out int outCh, ref dest);

        Assert.Equal(2, outCh);
        Assert.Equal(input.Length, count);
        for (int i = 0; i < input.Length; i++)
            Assert.Equal(input[i], dest[i]);
    }

    [Fact]
    public void ConvertToPcm16_Pcm24BitPacked_ExtractsTop16BitsSigned()
    {
        // 3-byte signed little-endian samples:
        // +0x7FFFFF -> top 16 bits = 0x7FFF (+32767)
        // -0x800000 (0x00, 0x00, 0x80) -> top 16 bits = -32768
        //  0x000000 -> 0
        // +0x123456 -> top 16 bits = 0x1234 (4660)
        byte[] bytes =
        {
            0xFF, 0xFF, 0x7F,
            0x00, 0x00, 0x80,
            0x00, 0x00, 0x00,
            0x56, 0x34, 0x12
        };

        short[] dest = new short[2]; // intentionally smaller to verify resize
        int count = PcmConversionHelper.ConvertToPcm16(bytes, bytes.Length, PcmSampleFormat.Pcm24BitPacked, 2, out int outCh, ref dest);

        Assert.Equal(2, outCh);
        Assert.Equal(4, count);
        Assert.Equal(short.MaxValue, dest[0]);
        Assert.Equal(short.MinValue, dest[1]);
        Assert.Equal(0, dest[2]);
        Assert.Equal(0x1234, dest[3]);
    }

    [Fact]
    public void ConvertToPcm16_Pcm32Bit_ExtractsTop16BitsSigned()
    {
        int[] samples32 = { int.MaxValue, int.MinValue, 0, unchecked((int)0x40000000) };
        byte[] bytes = new byte[samples32.Length * 4];
        for (int i = 0; i < samples32.Length; i++)
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(i * 4, 4), samples32[i]);

        short[] dest = Array.Empty<short>();
        int count = PcmConversionHelper.ConvertToPcm16(bytes, bytes.Length, PcmSampleFormat.Pcm32Bit, 2, out int outCh, ref dest);

        Assert.Equal(2, outCh);
        Assert.Equal(4, count);
        Assert.Equal(short.MaxValue, dest[0]);
        Assert.Equal(short.MinValue, dest[1]);
        Assert.Equal(0, dest[2]);
        Assert.Equal(16384, dest[3]);
    }

    [Fact]
    public void ConvertToPcm16_PcmFloat32_ScalesAndClamps()
    {
        float[] floats = { 1.0f, -1.0f, 0.0f, 0.5f, 2.5f, -2.5f };
        byte[] bytes = new byte[floats.Length * 4];
        for (int i = 0; i < floats.Length; i++)
            BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(i * 4, 4), floats[i]);

        short[] dest = Array.Empty<short>();
        int count = PcmConversionHelper.ConvertToPcm16(bytes, bytes.Length, PcmSampleFormat.PcmFloat32, 2, out int outCh, ref dest);

        Assert.Equal(2, outCh);
        Assert.Equal(6, count);
        Assert.Equal(32767, dest[0]);
        Assert.Equal(-32767, dest[1]);
        Assert.Equal(0, dest[2]);
        Assert.InRange(dest[3], 16383, 16384);
        Assert.Equal(32767, dest[4]);
        Assert.Equal(-32767, dest[5]);
    }

    [Fact]
    public void ConvertToPcm16_Pcm8BitUnsigned_CentersToSigned16Bit()
    {
        byte[] bytes = { 0, 128, 255 };
        short[] dest = Array.Empty<short>();
        int count = PcmConversionHelper.ConvertToPcm16(bytes, bytes.Length, PcmSampleFormat.Pcm8BitUnsigned, 1, out int outCh, ref dest);

        Assert.Equal(1, outCh);
        Assert.Equal(3, count);
        Assert.Equal(short.MinValue, dest[0]);
        Assert.Equal(0, dest[1]);
        Assert.Equal(32512, dest[2]);
    }

    [Fact]
    public void ConvertToPcm16_SixChannel51_DownmixesToStereo()
    {
        // 2 frames of 6-channel 16-bit audio:
        // Frame 0: FL=20000, FR=10000, FC=10000, LFE=5000, BL=0, BR=0
        //   L = (20000 + 0.7071*10000 + 0) * 0.5 = 13536
        //   R = (10000 + 0.7071*10000 + 0) * 0.5 = 8536
        // Frame 1: FL=-20000, FR=0, FC=0, LFE=0, BL=-10000, BR=10000
        //   L = (-20000 + 0 + 0.7071*-10000) * 0.5 = -13536
        //   R = (0 + 0 + 0.7071*10000) * 0.5 = 3536
        short[] frames =
        {
            20000, 10000, 10000, 5000, 0, 0,
            -20000, 0, 0, 0, -10000, 10000
        };
        byte[] bytes = new byte[frames.Length * 2];
        for (int i = 0; i < frames.Length; i++)
            BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(i * 2, 2), frames[i]);

        short[] dest = Array.Empty<short>();
        int count = PcmConversionHelper.ConvertToPcm16(bytes, bytes.Length, PcmSampleFormat.Pcm16Bit, 6, out int outCh, ref dest);

        Assert.Equal(2, outCh);
        Assert.Equal(4, count); // 2 frames * 2 stereo channels
        Assert.InRange(dest[0], 13534, 13537);
        Assert.InRange(dest[1], 8534, 8537);
        Assert.InRange(dest[2], -13537, -13534);
        Assert.InRange(dest[3], 3534, 3537);
    }

    [Fact]
    public void ConvertToPcm16_FourChannel_DownmixesToStereo()
    {
        // 1 frame of 4-channel 16-bit audio: ch0=10000, ch1=-10000, ch2=20000, ch3=-20000
        // Even channels (0,2) -> avg = 15000; Odd channels (1,3) -> avg = -15000
        short[] frames = { 10000, -10000, 20000, -20000 };
        byte[] bytes = new byte[frames.Length * 2];
        for (int i = 0; i < frames.Length; i++)
            BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(i * 2, 2), frames[i]);

        short[] dest = Array.Empty<short>();
        int count = PcmConversionHelper.ConvertToPcm16(bytes, bytes.Length, PcmSampleFormat.Pcm16Bit, 4, out int outCh, ref dest);

        Assert.Equal(2, outCh);
        Assert.Equal(2, count);
        Assert.Equal(15000, dest[0]);
        Assert.Equal(-15000, dest[1]);
    }
}
