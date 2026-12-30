using InfiniteSky.Core.Services.Tagging;
using Xunit;

namespace InfiniteSky.Tests;

public class GenreSuggestionFilterTests
{
    private static readonly string[] SampleCache =
    {
        "Rock", "Electronic", "Pop", "Indie Rock", "Synthwave",
        "Bollywood", "Punjabi", "Alternative Rock", "Hip-Hop", "R&B",
        "Lo-Fi", "Ambient", "Jazz", "Classical", "Metal", "Soundtrack"
    };

    [Theory]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData("Rock", "Rock")]
    [InlineData("  Rock  ", "Rock")]
    [InlineData("Rock/syn", "syn")]
    [InlineData("Rock / syn", "syn")]
    [InlineData("Rock, syn", "syn")]
    [InlineData("Rock;  ind", "ind")]
    [InlineData("Rock/", "")]
    [InlineData("Rock, ", "")]
    public void ExtractActiveToken_ReturnsTrimmedLastSegment(string? input, string expected)
    {
        Assert.Equal(expected, GenreSuggestionFilter.ExtractActiveToken(input));
    }

    [Theory]
    [InlineData(null, "Rock", "Rock")]
    [InlineData("", "Rock", "Rock")]
    [InlineData("roc", "Rock", "Rock")]
    [InlineData("Rock/syn", "Synthwave", "Rock/Synthwave")]
    [InlineData("Rock / syn", "Synthwave", "Rock / Synthwave")]
    [InlineData("Rock, syn", "Synthwave", "Rock, Synthwave")]
    [InlineData("Rock,syn", "Synthwave", "Rock, Synthwave")]
    [InlineData("Rock;syn", "Synthwave", "Rock; Synthwave")]
    [InlineData("Rock/", "Electronic", "Rock/Electronic")]
    public void ReplaceActiveToken_PreservesPreviousGenresAndDelimiterRules(string? input, string chosen, string expected)
    {
        Assert.Equal(expected, GenreSuggestionFilter.ReplaceActiveToken(input, chosen));
    }

    [Fact]
    public void FilterSuggestions_EmptyToken_ReturnsFrequencyOrderUpToCap()
    {
        var result = GenreSuggestionFilter.FilterSuggestions(SampleCache, string.Empty, maxResults: 5);
        Assert.Equal(new[] { "Rock", "Electronic", "Pop", "Indie Rock", "Synthwave" }, result);
    }

    [Fact]
    public void FilterSuggestions_RanksPrefixBeforeSubstring_CaseInsensitive()
    {
        var result = GenreSuggestionFilter.FilterSuggestions(SampleCache, "Electronic / rock", maxResults: 10);
        Assert.Equal(new[] { "Rock", "Indie Rock", "Alternative Rock" }, result);
    }

    [Fact]
    public void FilterSuggestions_HandlesNullOrEmptySource()
    {
        Assert.Empty(GenreSuggestionFilter.FilterSuggestions(null, "rock"));
        Assert.Empty(GenreSuggestionFilter.FilterSuggestions(Array.Empty<string>(), "rock"));
        Assert.Empty(GenreSuggestionFilter.FilterSuggestions(SampleCache, "rock", maxResults: 0));
    }

    [Fact]
    public void FilterSuggestions_AfterDelimiter_ReturnsFullCache()
    {
        var result = GenreSuggestionFilter.FilterSuggestions(SampleCache, "Rock/ ", maxResults: 3);
        Assert.Equal(new[] { "Rock", "Electronic", "Pop" }, result);
    }
}
