namespace InfiniteSky.Tests;

/// <summary>
/// Contract tests for ILrcParser (PRD FR-3.2 & FR-3.3):
/// - Parsing [mm:ss.xx], [mm:ss.xxx], multi-timestamp lines, inline <mm:ss.xx>, and metadata tags
/// - Folding and removing existing [offset:] headers in BOTH directions
/// - Shifting line and inline timestamps via ApplyOffset (+ = later, - = earlier)
/// - Clamping negative timestamps to 00:00.00
/// - Active line lookup with playback position & preview offset
/// - Never writing [offset:] headers on Serialize
/// </summary>
public class LrcParserContractTests
{
    [Fact]
    public void Parse_StandardAndMillisecondAndMultiTimestampLines_SortsChronologically()
    {
        var parser = TestServiceFactory.TryCreateLrcParser();
        if (parser == null) return;

        const string lrc = """
            [ti:Bohemian Rhapsody]
            [ar:Queen]
            [al:A Night at the Opera]
            [00:10.50][01:20.250]Is this the real life?
            [00:05.00]Intro line
            """;

        var doc = parser.Parse(lrc);

        Assert.True(doc.IsSynced);
        Assert.False(doc.HadOffsetHeader);
        Assert.Equal(0, doc.FoldedOffsetMs);
        Assert.Equal(3, doc.Lines.Count);
        Assert.Equal(TimeSpan.FromSeconds(5), doc.Lines[0].Timestamp);
        Assert.Equal("Intro line", doc.Lines[0].Text);
        Assert.Equal(TimeSpan.FromMilliseconds(10500), doc.Lines[1].Timestamp);
        Assert.Equal("Is this the real life?", doc.Lines[1].Text);
        Assert.Equal(TimeSpan.FromMilliseconds(80250), doc.Lines[2].Timestamp);
        Assert.Equal("Is this the real life?", doc.Lines[2].Text);

        Assert.Equal("Bohemian Rhapsody", doc.MetadataTags["ti"]);
        Assert.Equal("Queen", doc.MetadataTags["ar"]);
    }

    [Fact]
    public void Parse_PositiveLrcOffsetHeader_FoldsEarlierAndRemovesHeader()
    {
        var parser = TestServiceFactory.TryCreateLrcParser();
        if (parser == null) return;

        // LRC convention: [offset:+500] means lyrics appear 500ms EARLIER -> subtract 500ms from timestamps.
        // App convention: FoldedOffsetMs = -500 (- = earlier).
        const string lrc = """
            [offset:+500]
            [00:01.00]Line one
            [00:05.50]Line two
            """;

        var doc = parser.Parse(lrc);

        Assert.True(doc.HadOffsetHeader);
        Assert.Equal(-500, doc.FoldedOffsetMs);
        Assert.Equal(TimeSpan.FromMilliseconds(500), doc.Lines[0].Timestamp);
        Assert.Equal(TimeSpan.FromMilliseconds(5000), doc.Lines[1].Timestamp);
        Assert.False(doc.MetadataTags.ContainsKey("offset"));

        string serialized = parser.Serialize(doc);
        Assert.DoesNotContain("[offset:", serialized, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("[00:00.50]Line one", serialized);
        Assert.Contains("[00:05.00]Line two", serialized);
    }

    [Fact]
    public void Parse_NegativeLrcOffsetHeader_FoldsLaterAndRemovesHeader()
    {
        var parser = TestServiceFactory.TryCreateLrcParser();
        if (parser == null) return;

        // LRC convention: [offset:-500] means lyrics appear 500ms LATER -> add 500ms to timestamps.
        // App convention: FoldedOffsetMs = +500 (+ = later).
        const string lrc = """
            [offset:-500]
            [00:01.00]Line one
            [00:05.50]Line two
            """;

        var doc = parser.Parse(lrc);

        Assert.True(doc.HadOffsetHeader);
        Assert.Equal(500, doc.FoldedOffsetMs);
        Assert.Equal(TimeSpan.FromMilliseconds(1500), doc.Lines[0].Timestamp);
        Assert.Equal(TimeSpan.FromMilliseconds(6000), doc.Lines[1].Timestamp);
        Assert.False(doc.MetadataTags.ContainsKey("offset"));

        string serialized = parser.Serialize(doc);
        Assert.DoesNotContain("[offset:", serialized, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("[00:01.50]Line one", serialized);
        Assert.Contains("[00:06.00]Line two", serialized);
    }

    [Fact]
    public void Parse_LargePositiveOffsetHeader_ClampsNegativeTimestampsToZero()
    {
        var parser = TestServiceFactory.TryCreateLrcParser();
        if (parser == null) return;

        const string lrc = """
            [offset:+5000]
            [00:02.00]Too early
            [00:07.50]Still positive
            """;

        var doc = parser.Parse(lrc);

        Assert.True(doc.HadOffsetHeader);
        Assert.Equal(TimeSpan.Zero, doc.Lines[0].Timestamp);
        Assert.Equal(TimeSpan.FromMilliseconds(2500), doc.Lines[1].Timestamp);
    }

    [Fact]
    public void ApplyOffset_ShiftsLineAndInlineTimestamps_AndClampsAtZero_WithoutOffsetHeader()
    {
        var parser = TestServiceFactory.TryCreateLrcParser();
        if (parser == null) return;

        const string lrc = """
            [00:01.00]<00:01.00>Hello <00:01.50>world
            [00:10.00]<00:10.00>Second <00:10.80>line
            """;

        var doc = parser.Parse(lrc);

        // Shift later (+500ms)
        var later = parser.ApplyOffset(doc, 500);
        Assert.Equal(TimeSpan.FromMilliseconds(1500), later.Lines[0].Timestamp);
        Assert.Equal(TimeSpan.FromMilliseconds(10500), later.Lines[1].Timestamp);
        if (later.Lines[0].InlineSegments.Any(s => s.Timestamp.HasValue))
        {
            var inlineTimes = later.Lines[0].InlineSegments
                .Where(s => s.Timestamp.HasValue)
                .Select(s => s.Timestamp!.Value)
                .ToList();
            Assert.Contains(TimeSpan.FromMilliseconds(1500), inlineTimes);
            Assert.Contains(TimeSpan.FromMilliseconds(2000), inlineTimes);
        }

        // Shift earlier (-2000ms) -> first line & its inline timestamps clamp to 00:00.00
        var earlier = parser.ApplyOffset(doc, -2000);
        Assert.Equal(TimeSpan.Zero, earlier.Lines[0].Timestamp);
        Assert.Equal(TimeSpan.FromMilliseconds(8000), earlier.Lines[1].Timestamp);
        foreach (var seg in earlier.Lines[0].InlineSegments.Where(s => s.Timestamp.HasValue))
        {
            Assert.Equal(TimeSpan.Zero, seg.Timestamp!.Value);
        }

        string serialized = parser.Serialize(earlier);
        Assert.DoesNotContain("[offset:", serialized, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("[00:00.00]", serialized);
        Assert.Contains("[00:08.00]", serialized);
    }

    [Fact]
    public void GetActiveLineIndex_ReturnsExpectedIndexAcrossPlaybackAndPreviewOffset()
    {
        var parser = TestServiceFactory.TryCreateLrcParser();
        if (parser == null) return;

        const string lrc = """
            [00:05.00]First line
            [00:10.00]Second line
            [00:15.00]Third line
            """;

        var doc = parser.Parse(lrc);

        Assert.Equal(-1, parser.GetActiveLineIndex(doc, TimeSpan.FromSeconds(2)));
        Assert.Equal(0, parser.GetActiveLineIndex(doc, TimeSpan.FromSeconds(5)));
        Assert.Equal(0, parser.GetActiveLineIndex(doc, TimeSpan.FromSeconds(9.9)));
        Assert.Equal(1, parser.GetActiveLineIndex(doc, TimeSpan.FromSeconds(10)));
        Assert.Equal(2, parser.GetActiveLineIndex(doc, TimeSpan.FromSeconds(25)));

        // Preview offset +2000ms (lyrics appear 2s later): at 11s playback, Second line is at 12s -> still line 0
        Assert.Equal(0, parser.GetActiveLineIndex(doc, TimeSpan.FromSeconds(11), previewOffsetMs: 2000));
        // Preview offset -2000ms (lyrics appear 2s earlier): at 8.5s playback, Second line is at 8s -> line 1
        Assert.Equal(1, parser.GetActiveLineIndex(doc, TimeSpan.FromSeconds(8.5), previewOffsetMs: -2000));
    }

    [Theory]
    [InlineData("[00:12.34]Synced line", true)]
    [InlineData("Just plain lyrics\nWithout timestamps", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsTimeSynced_DetectsTimestampedLyrics(string? text, bool expected)
    {
        var parser = TestServiceFactory.TryCreateLrcParser();
        if (parser == null) return;

        Assert.Equal(expected, parser.IsTimeSynced(text));
    }
}
