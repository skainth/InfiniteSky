using InfiniteSky.Core.Models;

namespace InfiniteSky.Tests;

/// <summary>
/// Contract tests for IFileNameService (PRD FR-6.2 & Section 5 Edge Cases 1, 2, 3, 8):
/// - Standard format: `<Title> - <Artists>.<ext>` with comma-space `, ` between artists
/// - Invalid char strategies: `_`, remove, `-`
/// - Windows reserved names (CON, PRN, AUX, NUL, COM1-9, LPT1-9)
/// - Trailing dots and spaces stripped
/// - Lowercase extension preservation (.mp3, .flac)
/// - Collision `(1)` / `(2)` generation
/// </summary>
public class FileNameSanitizerContractTests
{
    [Fact]
    public void BuildStandardFileName_SingleAndMultipleArtists_FormatsWithCommaSpaceAndLowercaseExt()
    {
        var svc = TestServiceFactory.TryCreateFileNameService();
        if (svc == null) return;

        string single = svc.BuildStandardFileName("Bohemian Rhapsody", new[] { "Queen" }, ".FLAC");
        Assert.Equal("Bohemian Rhapsody - Queen.flac", single);

        string multi = svc.BuildStandardFileName("Under Pressure", new[] { "Queen", "David Bowie" }, ".MP3");
        Assert.Equal("Under Pressure - Queen, David Bowie.mp3", multi);

        // Extension without leading dot should also normalize cleanly
        string noDotExt = svc.BuildStandardFileName("Time", new[] { "Pink Floyd" }, "FLAC");
        Assert.Equal("Time - Pink Floyd.flac", noDotExt);
    }

    [Theory]
    [InlineData(InvalidCharStrategy.ReplaceWithUnderscore, "AC_DC")]
    [InlineData(InvalidCharStrategy.Remove, "ACDC")]
    [InlineData(InvalidCharStrategy.ReplaceWithHyphen, "AC-DC")]
    public void SanitizeSegment_HandlesInvalidCharactersPerStrategy(InvalidCharStrategy strategy, string expected)
    {
        var svc = TestServiceFactory.TryCreateFileNameService();
        if (svc == null) return;

        string actual = svc.SanitizeSegment("AC/DC", strategy);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void SanitizeSegment_AllDisallowedWindowsAndFatCharacters_ReplacedOrRemoved()
    {
        var svc = TestServiceFactory.TryCreateFileNameService();
        if (svc == null) return;

        const string raw = @"A\B/C:D*E?F""G<H>I|J";
        string underscored = svc.SanitizeSegment(raw, InvalidCharStrategy.ReplaceWithUnderscore);
        string removed = svc.SanitizeSegment(raw, InvalidCharStrategy.Remove);
        string hyphened = svc.SanitizeSegment(raw, InvalidCharStrategy.ReplaceWithHyphen);

        char[] forbidden = { '\\', '/', ':', '*', '?', '"', '<', '>', '|' };
        foreach (char c in forbidden)
        {
            Assert.DoesNotContain(c, underscored);
            Assert.DoesNotContain(c, removed);
            Assert.DoesNotContain(c, hyphened);
        }

        Assert.Equal("ABCDEFGHIJ", removed);
        Assert.Equal("A_B_C_D_E_F_G_H_I_J", underscored);
        Assert.Equal("A-B-C-D-E-F-G-H-I-J", hyphened);
    }

    [Theory]
    [InlineData("CON")]
    [InlineData("con")]
    [InlineData("PRN")]
    [InlineData("AUX")]
    [InlineData("NUL")]
    [InlineData("COM1")]
    [InlineData("COM9")]
    [InlineData("LPT1")]
    [InlineData("LPT9")]
    public void SanitizeSegment_WindowsReservedDeviceNames_AreNeutralized(string reserved)
    {
        var svc = TestServiceFactory.TryCreateFileNameService();
        if (svc == null) return;

        string sanitized = svc.SanitizeSegment(reserved, InvalidCharStrategy.ReplaceWithUnderscore);
        Assert.False(
            string.Equals(sanitized, reserved, StringComparison.OrdinalIgnoreCase),
            $"Reserved Windows name '{reserved}' must not remain unchanged.");
    }

    [Fact]
    public void SanitizeSegment_StripsTrailingDotsAndSpaces()
    {
        var svc = TestServiceFactory.TryCreateFileNameService();
        if (svc == null) return;

        string sanitized = svc.SanitizeSegment("Track Name...   ");
        Assert.False(sanitized.EndsWith('.'));
        Assert.False(sanitized.EndsWith(' '));
        Assert.Equal("Track Name", sanitized);
    }

    [Fact]
    public void HasRequiredRenameFields_RejectsBlankTitleOrArtists()
    {
        var svc = TestServiceFactory.TryCreateFileNameService();
        if (svc == null) return;

        Assert.True(svc.HasRequiredRenameFields("Title", new[] { "Artist" }));
        Assert.False(svc.HasRequiredRenameFields("", new[] { "Artist" }));
        Assert.False(svc.HasRequiredRenameFields("   ", new[] { "Artist" }));
        Assert.False(svc.HasRequiredRenameFields("Title", Array.Empty<string>()));
        Assert.False(svc.HasRequiredRenameFields("Title", new[] { "  " }));
        Assert.False(svc.HasRequiredRenameFields("Title", null));
    }

    [Fact]
    public void GenerateCollisionSafeFileName_AppendsIncrementingNumbers()
    {
        var svc = TestServiceFactory.TryCreateFileNameService();
        if (svc == null) return;

        using var temp = new TempTestDirectory("CollisionTest");

        // No collision yet -> returns desired name unchanged
        string first = svc.GenerateCollisionSafeFileName(temp.Path, "Under Pressure - Queen, David Bowie.mp3");
        Assert.Equal("Under Pressure - Queen, David Bowie.mp3", first);

        // Create base file -> expects (1)
        File.WriteAllText(temp.Combine("Under Pressure - Queen, David Bowie.mp3"), "x");
        string second = svc.GenerateCollisionSafeFileName(temp.Path, "Under Pressure - Queen, David Bowie.mp3");
        Assert.Equal("Under Pressure - Queen, David Bowie (1).mp3", second);

        // Create (1) -> expects (2)
        File.WriteAllText(temp.Combine("Under Pressure - Queen, David Bowie (1).mp3"), "x");
        string third = svc.GenerateCollisionSafeFileName(temp.Path, "Under Pressure - Queen, David Bowie.mp3");
        Assert.Equal("Under Pressure - Queen, David Bowie (2).mp3", third);
    }
}
