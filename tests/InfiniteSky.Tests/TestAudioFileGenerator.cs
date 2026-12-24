using SkiaSharp;

namespace InfiniteSky.Tests;

/// <summary>
/// Pure C# generator for minimal, spec-compliant golden MP3 and FLAC audio files
/// and test cover art images so TagLibSharp and SkiaSharp tests run in isolated temp
/// directories with zero external binary fixtures.
/// </summary>
public static class TestAudioFileGenerator
{
    /// <summary>
    /// Creates a valid minimal MP3 file with an empty ID3v2.4 header followed by valid
    /// silent MPEG-1 Layer III frames (44.1 kHz, 128 kbps, Stereo).
    /// </summary>
    public static string CreateMinimalMp3(string filePath, int frameCount = 40)
    {
        var dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        // 10-byte empty ID3v2.4 header
        byte[] id3Header =
        {
            (byte)'I', (byte)'D', (byte)'3',
            0x04, 0x00, // ID3v2.4.0
            0x00,       // flags
            0x00, 0x00, 0x00, 0x00 // syncsafe size = 0
        };

        // MPEG-1 Layer III, 128 kbps, 44100 Hz, Stereo, no CRC, no padding -> 417 bytes/frame
        const int frameSize = 417;
        byte[] frame = new byte[frameSize];
        frame[0] = 0xFF;
        frame[1] = 0xFB; // sync + MPEG1 + Layer III + no CRC
        frame[2] = 0x90; // 128 kbps + 44100 Hz + no padding
        frame[3] = 0x00; // Stereo

        using var fs = new FileStream(filePath, FileMode.Create, FileAccess.Write, FileShare.None);
        fs.Write(id3Header, 0, id3Header.Length);
        for (int i = 0; i < frameCount; i++)
        {
            fs.Write(frame, 0, frame.Length);
        }

        return filePath;
    }

    /// <summary>
    /// Creates a valid minimal FLAC file with fLaC magic, STREAMINFO metadata block
    /// (44.1 kHz, 16-bit, Stereo, configurable duration), and a valid constant-silent audio frame
    /// with CRC-8 and CRC-16 checksums.
    /// </summary>
    public static string CreateMinimalFlac(string filePath, int durationSeconds = 1)
    {
        var dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        const uint sampleRate = 44100;
        const uint channels = 2;
        const uint bitsPerSample = 16;
        ulong totalSamples = (ulong)Math.Max(1, durationSeconds) * sampleRate;

        using var ms = new MemoryStream();

        // 1. Magic "fLaC"
        ms.Write(new byte[] { (byte)'f', (byte)'L', (byte)'a', (byte)'C' });

        // 2. STREAMINFO metadata block header (last block = 1, type = 0 -> 0x80, length = 34)
        ms.Write(new byte[] { 0x80, 0x00, 0x00, 0x22 });

        // Min/Max block size = 4096 (0x1000)
        ms.Write(new byte[] { 0x10, 0x00, 0x10, 0x00 });
        // Min/Max frame size = 0 (unknown)
        ms.Write(new byte[] { 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 });

        // 64 bits: sampleRate (20) | (channels-1) (3) | (bps-1) (5) | totalSamples (36)
        ulong packed = ((ulong)sampleRate << 44)
                     | ((ulong)(channels - 1) << 41)
                     | ((ulong)(bitsPerSample - 1) << 36)
                     | (totalSamples & 0x0000_000F_FFFF_FFFFUL);

        for (int shift = 56; shift >= 0; shift -= 8)
        {
            ms.WriteByte((byte)((packed >> shift) & 0xFF));
        }

        // MD5 signature (16 zero bytes)
        ms.Write(new byte[16]);

        // 3. Minimal valid FLAC audio frame (4096 silent samples, stereo, 16-bit)
        byte[] frameHeaderWithoutCrc =
        {
            0xFF, 0xF8, // sync + fixed blocksize
            0xC9,       // blocksize 4096 (0xC) + sample rate 44100 Hz (0x9)
            0x18,       // 2 channels (0x1) + 16-bit (0x4 << 1 = 0x8)
            0x00        // frame number 0
        };
        byte crc8 = ComputeCrc8(frameHeaderWithoutCrc);

        using var frameStream = new MemoryStream();
        frameStream.Write(frameHeaderWithoutCrc);
        frameStream.WriteByte(crc8);

        // Subframe 0 (Left): CONSTANT (0x00) + 16-bit sample value 0
        frameStream.Write(new byte[] { 0x00, 0x00, 0x00 });
        // Subframe 1 (Right): CONSTANT (0x00) + 16-bit sample value 0
        frameStream.Write(new byte[] { 0x00, 0x00, 0x00 });

        byte[] frameBody = frameStream.ToArray();
        ushort crc16 = ComputeCrc16(frameBody);
        ms.Write(frameBody);
        ms.WriteByte((byte)(crc16 >> 8));
        ms.WriteByte((byte)(crc16 & 0xFF));

        File.WriteAllBytes(filePath, ms.ToArray());
        return filePath;
    }

    /// <summary>
    /// Creates a valid image guaranteed to exceed 3 MB (e.g. 2400x1800 noisy PNG)
    /// for testing SkiaSharp proportional resize & 3 MB guardrail.
    /// </summary>
    public static byte[] CreateLargeImageOver3Mb(int width = 2400, int height = 1800)
    {
        using var bitmap = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque);
        var rng = new Random(42);
        var pixels = new uint[width * height];
        for (int i = 0; i < pixels.Length; i++)
        {
            uint r = (uint)rng.Next(256);
            uint g = (uint)rng.Next(256);
            uint b = (uint)rng.Next(256);
            pixels[i] = 0xFF000000u | (b << 16) | (g << 8) | r;
        }

        System.Runtime.InteropServices.Marshal.Copy(
            Array.ConvertAll(pixels, p => unchecked((int)p)),
            0,
            bitmap.GetPixels(),
            pixels.Length);

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    /// <summary>
    /// Creates a small valid JPEG image well under 3 MB for standard album art round-trip tests.
    /// </summary>
    public static byte[] CreateSmallJpegImage(int width = 600, int height = 600)
    {
        using var bitmap = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(new SKColor(30, 80, 160));
        using var paint = new SKPaint { Color = new SKColor(240, 200, 60), IsAntialias = true };
        canvas.DrawCircle(width / 2f, height / 2f, Math.Min(width, height) * 0.35f, paint);

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 85);
        return data.ToArray();
    }

    private static byte ComputeCrc8(ReadOnlySpan<byte> data)
    {
        byte crc = 0;
        foreach (byte b in data)
        {
            crc ^= b;
            for (int i = 0; i < 8; i++)
            {
                crc = (crc & 0x80) != 0 ? (byte)((crc << 1) ^ 0x07) : (byte)(crc << 1);
            }
        }
        return crc;
    }

    private static ushort ComputeCrc16(ReadOnlySpan<byte> data)
    {
        ushort crc = 0;
        foreach (byte b in data)
        {
            crc ^= (ushort)(b << 8);
            for (int i = 0; i < 8; i++)
            {
                crc = (crc & 0x8000) != 0 ? (ushort)((crc << 1) ^ 0x8005) : (ushort)(crc << 1);
            }
        }
        return crc;
    }
}

/// <summary>
/// Isolated temporary directory helper that automatically cleans up after each test.
/// </summary>
public sealed class TempTestDirectory : IDisposable
{
    public string Path { get; }

    public TempTestDirectory(string prefix = "InfiniteSkyTest")
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"{prefix}_{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path);
    }

    public string Combine(params string[] parts)
    {
        var all = new string[parts.Length + 1];
        all[0] = Path;
        Array.Copy(parts, 0, all, 1, parts.Length);
        return System.IO.Path.Combine(all);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(Path))
                Directory.Delete(Path, recursive: true);
        }
        catch
        {
            // Best-effort cleanup on Windows if SQLite holds a brief file handle
        }
    }
}
