using InfiniteSky.Core.Models;
using TagLib;
using TagLib.Id3v2;
using TagLib.Ogg;

namespace InfiniteSky.Tests;

/// <summary>
/// Contract tests for ITagService and IImageResizeService (PRD FR-3, FR-4.3, FR-6.1, Section 4, Section 5):
/// - Golden MP3 ID3v2.4 UTF-8 + non-Latin Hindi/Japanese scripts + USLT language code + stale USLT/SYLT removal
///   + unmanaged ReplayGain TXXX preservation
/// - Golden FLAC Vorbis multi-value ARTIST/ALBUMARTIST/GENRE + LYRICS + stale UNSYNCEDLYRICS removal
///   + METADATA_BLOCK_PICTURE FrontCover round-trip
/// - SkiaSharp 3 MB / <= 1200px proportional resize guardrail
/// </summary>
public class TagRoundTripContractTests
{
    [Fact]
    public void Mp3_WriteAndRead_UsesId3v24Utf8_PreservesNonLatinScriptsAndUsltLanguage()
    {
        var tagService = TestServiceFactory.TryCreateTagService();
        if (tagService == null) return;

        using var temp = new TempTestDirectory("Mp3Utf8");
        string mp3Path = TestAudioFileGenerator.CreateMinimalMp3(temp.Combine("hindi_jp.mp3"));
        byte[] artBytes = TestAudioFileGenerator.CreateSmallJpegImage(500, 500);

        var input = new TrackMetadata
        {
            Title = "तुम ही हो / 残酷な天使のテーゼ",
            Artists = new List<string> { "अरिजीत सिंह", "高橋洋子" },
            Album = "आशिकी 2",
            AlbumArtists = new List<string> { "Mithoon" },
            Year = 2013,
            TrackNumber = 1,
            TrackTotal = 11,
            Genres = new List<string> { "Bollywood", "Soundtrack" },
            Lyricist = "Mithoon",
            Composer = "Mithoon",
            Comments = "Non-Latin UTF-8 test",
            Lyrics = "[00:05.00]हम तेरे बिन अब रह नहीं सकते\n[00:10.50]残酷な天使のように",
            IsSyncedLyrics = true,
            LyricsLanguageCode = "hin",
            MusicBrainzRecordingId = "11111111-2222-3333-4444-555555555555",
            AcoustId = "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee",
            AlbumArt = new EmbeddedArtData { Bytes = artBytes, MimeType = "image/jpeg", Width = 500, Height = 500 }
        };

        tagService.WriteMetadata(mp3Path, input, tagSeparator: "/");

        // Verify raw ID3v2.4 + UTF-8 + USLT language/description via TagLibSharp
        using (var rawFile = TagLib.File.Create(mp3Path))
        {
            var id3v2 = (TagLib.Id3v2.Tag)rawFile.GetTag(TagTypes.Id3v2, false);
            Assert.NotNull(id3v2);
            Assert.Equal(4, id3v2.Version);

            var usltFrames = id3v2.GetFrames<UnsynchronisedLyricsFrame>().ToList();
            Assert.Single(usltFrames);
            Assert.Equal("hin", usltFrames[0].Language);
            Assert.True(string.IsNullOrEmpty(usltFrames[0].Description));
            Assert.Equal(StringType.UTF8, usltFrames[0].TextEncoding);
        }

        // Verify round-trip via ITagService.ReadMetadata
        var readBack = tagService.ReadMetadata(mp3Path);
        Assert.Equal(input.Title, readBack.Title);
        Assert.Equal(2, readBack.Artists.Count);
        Assert.Contains("अरिजीत सिंह", readBack.Artists);
        Assert.Contains("高橋洋子", readBack.Artists);
        Assert.Equal("आशिकी 2", readBack.Album);
        Assert.Equal(2013, readBack.Year);
        Assert.Equal(1, readBack.TrackNumber);
        Assert.Equal(11, readBack.TrackTotal);
        Assert.Contains("Bollywood", readBack.Genres);
        Assert.Equal("Mithoon", readBack.Lyricist);
        Assert.Equal("Mithoon", readBack.Composer);
        Assert.Equal("hin", readBack.LyricsLanguageCode);
        Assert.Contains("हम तेरे बिन अब रह नहीं सकते", readBack.Lyrics);
        Assert.NotNull(readBack.AlbumArt);
        Assert.True(readBack.AlbumArt!.Bytes.Length > 0);
        Assert.Equal(input.MusicBrainzRecordingId, readBack.MusicBrainzRecordingId);
        Assert.Equal(input.AcoustId, readBack.AcoustId);
    }

    [Fact]
    public void Mp3_WriteMetadata_RemovesStaleUsltAndSyltFrames_AndPreservesReplayGainTxxx()
    {
        var tagService = TestServiceFactory.TryCreateTagService();
        if (tagService == null) return;

        using var temp = new TempTestDirectory("Mp3StaleAndTxxx");
        string mp3Path = TestAudioFileGenerator.CreateMinimalMp3(temp.Combine("stale.mp3"));

        // Seed stale USLT frames (multiple languages/descriptions), a SYLT frame, and unmanaged ReplayGain TXXX frames
        using (var seed = TagLib.File.Create(mp3Path))
        {
            var id3v2 = (TagLib.Id3v2.Tag)seed.GetTag(TagTypes.Id3v2, true);
            id3v2.Version = 4;

            id3v2.AddFrame(new UnsynchronisedLyricsFrame("old1", "eng", StringType.UTF8) { Text = "Old English lyrics" });
            id3v2.AddFrame(new UnsynchronisedLyricsFrame("old2", "jpn", StringType.UTF8) { Text = "Old Japanese lyrics" });
            id3v2.AddFrame(new SynchronisedLyricsFrame("synced", "eng", SynchedTextType.Lyrics, StringType.UTF8)
            {
                Format = TimestampFormat.AbsoluteMilliseconds,
                Text = new[] { new SynchedText(1000, "Old SYLT line") }
            });

            var rgGain = UserTextInformationFrame.Get(id3v2, "REPLAYGAIN_TRACK_GAIN", true);
            rgGain.Text = new[] { "-7.25 dB" };
            var rgPeak = UserTextInformationFrame.Get(id3v2, "REPLAYGAIN_TRACK_PEAK", true);
            rgPeak.Text = new[] { "0.981234" };

            seed.Save();
        }

        // Before write: ReadMetadata must report existing stale lyric tag count
        var before = tagService.ReadMetadata(mp3Path);
        Assert.True(before.ExistingLyricTagCount >= 2, $"Expected >= 2 existing lyric frames, got {before.ExistingLyricTagCount}");

        // Write clean metadata with new lyrics
        before.Title = "Clean Track";
        before.Artists = new List<string> { "Clean Artist" };
        before.Lyrics = "[00:01.00]Brand new clean lyrics";
        before.LyricsLanguageCode = "eng";
        tagService.WriteMetadata(mp3Path, before);

        // Verify raw ID3v2 frames: exactly 1 USLT, 0 SYLT, and ReplayGain TXXX preserved untouched
        using (var verify = TagLib.File.Create(mp3Path))
        {
            var id3v2 = (TagLib.Id3v2.Tag)verify.GetTag(TagTypes.Id3v2, false);
            Assert.NotNull(id3v2);

            var usltFrames = id3v2.GetFrames<UnsynchronisedLyricsFrame>().ToList();
            var syltFrames = id3v2.GetFrames<SynchronisedLyricsFrame>().ToList();

            Assert.Single(usltFrames);
            Assert.Equal("[00:01.00]Brand new clean lyrics", usltFrames[0].Text);
            Assert.Empty(syltFrames);

            var rgGain = UserTextInformationFrame.Get(id3v2, "REPLAYGAIN_TRACK_GAIN", false);
            var rgPeak = UserTextInformationFrame.Get(id3v2, "REPLAYGAIN_TRACK_PEAK", false);
            Assert.NotNull(rgGain);
            Assert.Equal("-7.25 dB", rgGain!.Text.FirstOrDefault());
            Assert.NotNull(rgPeak);
            Assert.Equal("0.981234", rgPeak!.Text.FirstOrDefault());
        }
    }

    [Fact]
    public void Flac_WriteAndRead_WritesMultiValueVorbis_RemovesStaleLyrics_AndRoundTripsPicture()
    {
        var tagService = TestServiceFactory.TryCreateTagService();
        if (tagService == null) return;

        using var temp = new TempTestDirectory("FlacRoundTrip");
        string flacPath = TestAudioFileGenerator.CreateMinimalFlac(temp.Combine("track.flac"), durationSeconds: 2);
        byte[] artBytes = TestAudioFileGenerator.CreateSmallJpegImage(600, 600);

        // Seed stale FLAC lyric keys + unmanaged ReplayGain Vorbis comment
        using (var seed = TagLib.File.Create(flacPath))
        {
            var xiph = (XiphComment)seed.GetTag(TagTypes.Xiph, true);
            xiph.SetField("LYRICS", "Old lyrics 1");
            xiph.SetField("UNSYNCEDLYRICS", "Old unsynced lyrics");
            xiph.SetField("UNSYNCED LYRICS", "Old spaced unsynced lyrics");
            xiph.SetField("REPLAYGAIN_TRACK_GAIN", "-5.10 dB");
            seed.Save();
        }

        var before = tagService.ReadMetadata(flacPath);
        Assert.True(before.ExistingLyricTagCount >= 2, $"Expected >= 2 existing FLAC lyric keys, got {before.ExistingLyricTagCount}");

        var input = new TrackMetadata
        {
            Title = "Under Pressure",
            Artists = new List<string> { "Queen", "David Bowie" },
            Album = "Hot Space",
            AlbumArtists = new List<string> { "Queen" },
            Year = 1982,
            TrackNumber = 11,
            TrackTotal = 11,
            Genres = new List<string> { "Rock", "Pop Rock" },
            Lyricist = "Freddie Mercury",
            Composer = "Queen & David Bowie",
            Comments = "FLAC Vorbis test",
            Lyrics = "[00:02.00]Pressure pushing down on me",
            IsSyncedLyrics = true,
            MusicBrainzRecordingId = "mbid-flac-001",
            AcoustId = "acoustid-flac-001",
            AlbumArt = new EmbeddedArtData { Bytes = artBytes, MimeType = "image/jpeg", Width = 600, Height = 600 }
        };

        tagService.WriteMetadata(flacPath, input);

        // Verify raw Vorbis Comments & METADATA_BLOCK_PICTURE
        using (var verify = TagLib.File.Create(flacPath))
        {
            var xiph = (XiphComment)verify.GetTag(TagTypes.Xiph, false);
            Assert.NotNull(xiph);

            var rawArtists = xiph.GetField("ARTIST");
            Assert.Equal(2, rawArtists.Length);
            Assert.Contains("Queen", rawArtists);
            Assert.Contains("David Bowie", rawArtists);

            var rawGenres = xiph.GetField("GENRE");
            Assert.Equal(2, rawGenres.Length);
            Assert.Contains("Rock", rawGenres);
            Assert.Contains("Pop Rock", rawGenres);

            Assert.Single(xiph.GetField("LYRICS"));
            Assert.Empty(xiph.GetField("UNSYNCEDLYRICS"));
            Assert.Empty(xiph.GetField("UNSYNCED LYRICS"));
            Assert.Equal("-5.10 dB", xiph.GetFirstField("REPLAYGAIN_TRACK_GAIN"));

            Assert.Single(verify.Tag.Pictures);
            Assert.Equal(PictureType.FrontCover, verify.Tag.Pictures[0].Type);
        }

        // Verify read-back via ITagService
        var readBack = tagService.ReadMetadata(flacPath);
        Assert.Equal("Under Pressure", readBack.Title);
        Assert.Equal(2, readBack.Artists.Count);
        Assert.Equal(2, readBack.Genres.Count);
        Assert.Equal("[00:02.00]Pressure pushing down on me", readBack.Lyrics);
        Assert.NotNull(readBack.AlbumArt);
        Assert.Equal(AudioFormat.Flac, readBack.TechDetails.Format);
        Assert.Equal(44100, readBack.TechDetails.SampleRateHz);
        Assert.Equal(16, readBack.TechDetails.BitDepth);
        Assert.Equal(2, readBack.TechDetails.Channels);

        // Verify RemoveAlbumArt clears embedded picture
        readBack.RemoveAlbumArt = true;
        readBack.AlbumArt = null;
        tagService.WriteMetadata(flacPath, readBack);

        var afterRemove = tagService.ReadMetadata(flacPath);
        Assert.Null(afterRemove.AlbumArt);
    }

    [Fact]
    public void TagService_ParseMultiValueField_SplitsSeparatorsAndHandlesAcDc()
    {
        var tagService = TestServiceFactory.TryCreateTagService();
        if (tagService == null) return;

        var slash = tagService.ParseMultiValueField("Queen / David Bowie");
        Assert.Equal(new[] { "Queen", "David Bowie" }, slash);

        var comma = tagService.ParseMultiValueField("Rock, Pop Rock; Classic Rock");
        Assert.Equal(new[] { "Rock", "Pop Rock", "Classic Rock" }, comma);

        var acdc = tagService.ParseMultiValueField("AC/DC");
        Assert.Single(acdc);
        Assert.Equal("AC/DC", acdc[0]);
    }

    [Fact]
    public void TagService_VerifyAudioFileIntegrity_DetectsValidVsCorruptedFiles()
    {
        var tagService = TestServiceFactory.TryCreateTagService();
        if (tagService == null) return;

        using var temp = new TempTestDirectory("Integrity");
        string validMp3 = TestAudioFileGenerator.CreateMinimalMp3(temp.Combine("valid.mp3"));
        string validFlac = TestAudioFileGenerator.CreateMinimalFlac(temp.Combine("valid.flac"));
        string corruptMp3 = temp.Combine("corrupt.mp3");
        System.IO.File.WriteAllBytes(corruptMp3, new byte[] { 0x00, 0x01, 0x02, 0x03 });

        Assert.True(tagService.VerifyAudioFileIntegrity(validMp3));
        Assert.True(tagService.VerifyAudioFileIntegrity(validFlac));
        Assert.False(tagService.VerifyAudioFileIntegrity(corruptMp3));
    }

    [Fact]
    public void ImageResizeService_Over3MbImage_ResizesProportionallyToMax1200PxAndUnder3Mb()
    {
        var resizeService = TestServiceFactory.TryCreateImageResizeService();
        if (resizeService == null) return;

        byte[] largePng = TestAudioFileGenerator.CreateLargeImageOver3Mb(2400, 1800);
        Assert.True(largePng.Length > 3 * 1024 * 1024);

        var result = resizeService.EnsureWithinLimit(largePng, "image/png");

        Assert.True(result.WasResized);
        Assert.True(result.FinalSizeBytes <= 3 * 1024 * 1024, $"Expected <= 3 MB, got {result.FinalSizeBytes}");
        Assert.True(result.Width <= 1200, $"Expected width <= 1200, got {result.Width}");
        // Proportional aspect ratio check (2400:1800 = 4:3 -> 1200x900)
        double originalRatio = 2400.0 / 1800.0;
        double resizedRatio = (double)result.Width / result.Height;
        Assert.InRange(Math.Abs(originalRatio - resizedRatio), 0.0, 0.03);
        Assert.False(string.IsNullOrWhiteSpace(result.NoticeMessage));
        Assert.Contains("3 MB", result.NoticeMessage);
    }

    [Fact]
    public void ImageResizeService_Under3MbImage_PassesThroughUnchanged()
    {
        var resizeService = TestServiceFactory.TryCreateImageResizeService();
        if (resizeService == null) return;

        byte[] smallJpeg = TestAudioFileGenerator.CreateSmallJpegImage(600, 600);
        Assert.True(smallJpeg.Length < 3 * 1024 * 1024);

        var (w, h) = resizeService.GetImageDimensions(smallJpeg);
        Assert.Equal(600, w);
        Assert.Equal(600, h);

        var result = resizeService.EnsureWithinLimit(smallJpeg, "image/jpeg");
        Assert.False(result.WasResized);
        Assert.Equal(600, result.Width);
        Assert.Equal(600, result.Height);

        // Image between 2 MB and 3 MB (~2.5 MB noisy PNG) must also pass through untouched.
        byte[] midPng = TestAudioFileGenerator.CreateLargeImageOver3Mb(950, 900);
        Assert.InRange(midPng.Length, 2 * 1024 * 1024 + 1, 3 * 1024 * 1024);

        var midResult = resizeService.EnsureWithinLimit(midPng, "image/png");
        Assert.False(midResult.WasResized);
        Assert.Equal(midPng.Length, midResult.FinalSizeBytes);
        Assert.Equal(950, midResult.Width);
        Assert.Equal(900, midResult.Height);
    }
}
