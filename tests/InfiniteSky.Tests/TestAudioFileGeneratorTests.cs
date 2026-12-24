using SkiaSharp;

namespace InfiniteSky.Tests;

/// <summary>
/// Self-tests for TestAudioFileGenerator ensuring our pure-C# golden MP3, golden FLAC,
/// and SkiaSharp test images are 100% valid and readable/writable by TagLibSharp & SkiaSharp.
/// </summary>
public class TestAudioFileGeneratorTests
{
    [Fact]
    public void CreateMinimalMp3_IsReadableAndWritableByTagLibSharp()
    {
        using var temp = new TempTestDirectory("GoldenMp3");
        string path = TestAudioFileGenerator.CreateMinimalMp3(temp.Combine("sample.mp3"));

        using (var file = TagLib.File.Create(path))
        {
            Assert.Equal(44100, file.Properties.AudioSampleRate);
            Assert.Equal(2, file.Properties.AudioChannels);
            Assert.Equal(128, file.Properties.AudioBitrate);
            Assert.True(file.Properties.Duration > TimeSpan.FromMilliseconds(500));

            file.Tag.Title = "Golden MP3 Test";
            file.Tag.Performers = new[] { "Test Artist" };
            file.Save();
        }

        using (var verify = TagLib.File.Create(path))
        {
            Assert.Equal("Golden MP3 Test", verify.Tag.Title);
            Assert.Contains("Test Artist", verify.Tag.Performers);
        }
    }

    [Fact]
    public void CreateMinimalFlac_IsReadableAndWritableByTagLibSharp()
    {
        using var temp = new TempTestDirectory("GoldenFlac");
        string path = TestAudioFileGenerator.CreateMinimalFlac(temp.Combine("sample.flac"), durationSeconds: 2);

        using (var file = TagLib.File.Create(path))
        {
            Assert.Equal(44100, file.Properties.AudioSampleRate);
            Assert.Equal(2, file.Properties.AudioChannels);
            Assert.Equal(16, file.Properties.BitsPerSample);
            Assert.True(file.Properties.Duration >= TimeSpan.FromSeconds(1.9));

            file.Tag.Title = "Golden FLAC Test";
            file.Tag.Performers = new[] { "Artist One", "Artist Two" };
            file.Save();
        }

        using (var verify = TagLib.File.Create(path))
        {
            Assert.Equal("Golden FLAC Test", verify.Tag.Title);
            Assert.Equal(2, verify.Tag.Performers.Length);
        }
    }

    [Fact]
    public void CreateLargeImageOver3Mb_Exceeds3MbAndDecodesWithSkiaSharp()
    {
        byte[] bytes = TestAudioFileGenerator.CreateLargeImageOver3Mb(2400, 1800);
        Assert.True(bytes.Length > 3 * 1024 * 1024, $"Expected > 3 MB, got {bytes.Length} bytes");

        using var bitmap = SKBitmap.Decode(bytes);
        Assert.NotNull(bitmap);
        Assert.Equal(2400, bitmap.Width);
        Assert.Equal(1800, bitmap.Height);
    }
}
