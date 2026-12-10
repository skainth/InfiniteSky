using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Models;

namespace InfiniteSky.Core.Services.Scanner;

/// <summary>
/// Evaluates enabled Smart Folder Rules against track metadata using case-insensitive
/// substring matching and returns matching configured destination folders deduplicated by label.
/// </summary>
public class SmartFolderRuleEvaluator : ISmartFolderRuleEvaluator
{
    public List<DestinationFolderConfig> EvaluateMatches(
        TrackMetadata metadata,
        IEnumerable<SmartFolderRule> rules,
        IEnumerable<DestinationFolderConfig> destinationFolders)
    {
        var results = new List<DestinationFolderConfig>();
        if (metadata == null || rules == null || destinationFolders == null)
            return results;

        // Index configured destination folders by label (case-insensitive), preferring lowest SortOrder.
        var destinationByLabel = new Dictionary<string, DestinationFolderConfig>(StringComparer.OrdinalIgnoreCase);
        foreach (var dest in destinationFolders.OrderBy(d => d.SortOrder))
        {
            var label = dest.Label?.Trim();
            if (string.IsNullOrWhiteSpace(label))
                continue;

            destinationByLabel.TryAdd(label, dest);
        }

        if (destinationByLabel.Count == 0)
            return results;

        var matchedLabels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var rule in rules)
        {
            if (rule == null || !rule.IsEnabled)
                continue;

            var needle = rule.ContainsValue?.Trim();
            var targetLabel = rule.DestinationLabel?.Trim();
            if (string.IsNullOrWhiteSpace(needle) || string.IsNullOrWhiteSpace(targetLabel))
                continue;

            if (matchedLabels.Contains(targetLabel))
                continue;

            if (!destinationByLabel.TryGetValue(targetLabel, out var matchedDestination))
                continue;

            if (MatchesRule(metadata, rule.Field, needle))
            {
                matchedLabels.Add(targetLabel);
                results.Add(matchedDestination);
            }
        }

        return results;
    }

    private static bool MatchesRule(TrackMetadata metadata, SmartRuleField field, string needle)
    {
        return field switch
        {
            SmartRuleField.Genre => MatchesList(metadata.Genres, needle),
            SmartRuleField.Artist => MatchesList(metadata.Artists, needle),
            SmartRuleField.AlbumArtist => MatchesList(metadata.AlbumArtists, needle),
            SmartRuleField.Album => !string.IsNullOrWhiteSpace(metadata.Album) &&
                                    metadata.Album.Contains(needle, StringComparison.OrdinalIgnoreCase),
            _ => false
        };
    }

    private static bool MatchesList(List<string>? values, string needle)
    {
        if (values == null || values.Count == 0)
            return false;

        foreach (var value in values)
        {
            if (!string.IsNullOrWhiteSpace(value) &&
                value.Contains(needle, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        if (values.Count > 1)
        {
            var combined = string.Join(", ", values);
            if (combined.Contains(needle, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }
}
