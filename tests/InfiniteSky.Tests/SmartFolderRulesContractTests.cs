using InfiniteSky.Core.Models;

namespace InfiniteSky.Tests;

/// <summary>
/// Contract tests for ISmartFolderRuleEvaluator (PRD FR-1.4 & FR-9.3):
/// - Case-insensitive `contains` matching across Genre, Artist, AlbumArtist, Album
/// - Single match vs multiple matches
/// - Disabled rules ignored
/// - Overlapping rules targeting the same destination label deduplicated
/// </summary>
public class SmartFolderRulesContractTests
{
    private static List<DestinationFolderConfig> CreateDestinations() => new()
    {
        new DestinationFolderConfig { Label = "Rock Classics", LocalPath = @"D:\Music\Rock", SortOrder = 0 },
        new DestinationFolderConfig { Label = "Bollywood", LocalPath = @"D:\Music\Bollywood", SortOrder = 1 },
        new DestinationFolderConfig { Label = "Queen Collection", LocalPath = @"D:\Music\Queen", SortOrder = 2 }
    };

    [Fact]
    public void EvaluateMatches_CaseInsensitiveContains_ReturnsSingleMatch()
    {
        var evaluator = TestServiceFactory.TryCreateSmartFolderRuleEvaluator();
        if (evaluator == null) return;

        var metadata = new TrackMetadata
        {
            Title = "Bohemian Rhapsody",
            Artists = new List<string> { "Queen" },
            Genres = new List<string> { "Classic Rock", "Progressive" }
        };

        var rules = new List<SmartFolderRule>
        {
            new() { Field = SmartRuleField.Genre, ContainsValue = "rock", DestinationLabel = "Rock Classics", IsEnabled = true },
            new() { Field = SmartRuleField.Genre, ContainsValue = "bollywood", DestinationLabel = "Bollywood", IsEnabled = true }
        };

        var matches = evaluator.EvaluateMatches(metadata, rules, CreateDestinations());

        Assert.Single(matches);
        Assert.Equal("Rock Classics", matches[0].Label);
    }

    [Fact]
    public void EvaluateMatches_MultipleRulesMatchingDifferentFolders_ReturnsAllMatchingFolders()
    {
        var evaluator = TestServiceFactory.TryCreateSmartFolderRuleEvaluator();
        if (evaluator == null) return;

        var metadata = new TrackMetadata
        {
            Title = "Under Pressure",
            Artists = new List<string> { "Queen", "David Bowie" },
            Genres = new List<string> { "Classic Rock" }
        };

        var rules = new List<SmartFolderRule>
        {
            new() { Field = SmartRuleField.Genre, ContainsValue = "ROCK", DestinationLabel = "Rock Classics", IsEnabled = true },
            new() { Field = SmartRuleField.Artist, ContainsValue = "queen", DestinationLabel = "Queen Collection", IsEnabled = true }
        };

        var matches = evaluator.EvaluateMatches(metadata, rules, CreateDestinations());

        Assert.Equal(2, matches.Count);
        Assert.Contains(matches, d => d.Label == "Rock Classics");
        Assert.Contains(matches, d => d.Label == "Queen Collection");
    }

    [Fact]
    public void EvaluateMatches_DisabledRules_AreIgnored()
    {
        var evaluator = TestServiceFactory.TryCreateSmartFolderRuleEvaluator();
        if (evaluator == null) return;

        var metadata = new TrackMetadata
        {
            Genres = new List<string> { "Classic Rock" }
        };

        var rules = new List<SmartFolderRule>
        {
            new() { Field = SmartRuleField.Genre, ContainsValue = "rock", DestinationLabel = "Rock Classics", IsEnabled = false }
        };

        var matches = evaluator.EvaluateMatches(metadata, rules, CreateDestinations());
        Assert.Empty(matches);
    }

    [Fact]
    public void EvaluateMatches_OverlappingRulesSameDestinationLabel_DeduplicatesResult()
    {
        var evaluator = TestServiceFactory.TryCreateSmartFolderRuleEvaluator();
        if (evaluator == null) return;

        var metadata = new TrackMetadata
        {
            Title = "We Will Rock You",
            Artists = new List<string> { "Queen" },
            Album = "News of the World (Rock Edition)",
            AlbumArtists = new List<string> { "Queen" },
            Genres = new List<string> { "Arena Rock" }
        };

        var rules = new List<SmartFolderRule>
        {
            new() { Field = SmartRuleField.Genre, ContainsValue = "rock", DestinationLabel = "Rock Classics", IsEnabled = true },
            new() { Field = SmartRuleField.Album, ContainsValue = "rock", DestinationLabel = "Rock Classics", IsEnabled = true },
            new() { Field = SmartRuleField.AlbumArtist, ContainsValue = "queen", DestinationLabel = "Rock Classics", IsEnabled = true }
        };

        var matches = evaluator.EvaluateMatches(metadata, rules, CreateDestinations());

        Assert.Single(matches);
        Assert.Equal("Rock Classics", matches[0].Label);
    }

    [Fact]
    public void EvaluateMatches_RulePointingToUnconfiguredDestination_IsSafelyIgnored()
    {
        var evaluator = TestServiceFactory.TryCreateSmartFolderRuleEvaluator();
        if (evaluator == null) return;

        var metadata = new TrackMetadata { Genres = new List<string> { "Jazz" } };
        var rules = new List<SmartFolderRule>
        {
            new() { Field = SmartRuleField.Genre, ContainsValue = "jazz", DestinationLabel = "NonExistentLabel", IsEnabled = true }
        };

        var matches = evaluator.EvaluateMatches(metadata, rules, CreateDestinations());
        Assert.Empty(matches);
    }
}
