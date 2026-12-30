namespace InfiniteSky.Core.Services.Tagging;

/// <summary>
/// Pure, zero-I/O delimiter and in-memory filtering helpers for native genre autocomplete inputs.
/// </summary>
public static class GenreSuggestionFilter
{
    private static readonly char[] Delimiters = { '/', ',', ';' };

    /// <summary>
    /// Extracts the trimmed active genre segment after the last delimiter ('/', ',', or ';').
    /// </summary>
    public static string ExtractActiveToken(string? fullText)
    {
        if (string.IsNullOrEmpty(fullText))
            return string.Empty;

        var lastSep = fullText.LastIndexOfAny(Delimiters);
        var segment = lastSep >= 0 ? fullText[(lastSep + 1)..] : fullText;
        return segment.Trim();
    }

    /// <summary>
    /// Replaces only the active genre segment after the last delimiter, keeping earlier genres intact.
    /// </summary>
    public static string ReplaceActiveToken(string? fullText, string suggestion)
    {
        var cleanSuggestion = (suggestion ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(fullText))
            return cleanSuggestion;

        var lastSep = fullText.LastIndexOfAny(Delimiters);
        if (lastSep < 0)
            return cleanSuggestion;

        var sep = fullText[lastSep];
        var prefixUpToSep = fullText[..(lastSep + 1)];
        var afterSep = fullText[(lastSep + 1)..];

        if (sep == '/')
        {
            return afterSep.Length > 0 && char.IsWhiteSpace(afterSep[0])
                ? $"{prefixUpToSep} {cleanSuggestion}"
                : $"{prefixUpToSep}{cleanSuggestion}";
        }

        // ',' and ';' always normalize to a single space after the delimiter.
        return $"{prefixUpToSep} {cleanSuggestion}";
    }

    /// <summary>
    /// Filters an already-cached, frequency-ordered genre list against the active token.
    /// Prefix matches rank before substring matches while preserving original order within each tier.
    /// </summary>
    public static List<string> FilterSuggestions(
        IReadOnlyList<string>? cachedGenres,
        string? fullText,
        int maxResults = 40)
    {
        if (cachedGenres is null || cachedGenres.Count == 0 || maxResults <= 0)
            return new List<string>();

        var token = ExtractActiveToken(fullText);
        if (token.Length == 0)
        {
            var initial = new List<string>(Math.Min(cachedGenres.Count, maxResults));
            for (int i = 0; i < cachedGenres.Count && initial.Count < maxResults; i++)
            {
                var item = cachedGenres[i];
                if (!string.IsNullOrWhiteSpace(item))
                    initial.Add(item);
            }
            return initial;
        }

        var prefixMatches = new List<string>();
        var containsMatches = new List<string>();

        for (int i = 0; i < cachedGenres.Count; i++)
        {
            var item = cachedGenres[i];
            if (string.IsNullOrWhiteSpace(item))
                continue;

            if (item.StartsWith(token, StringComparison.OrdinalIgnoreCase))
            {
                prefixMatches.Add(item);
                if (prefixMatches.Count >= maxResults)
                    break;
            }
            else if (item.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                containsMatches.Add(item);
            }
        }

        if (prefixMatches.Count >= maxResults)
            return prefixMatches;

        var remaining = maxResults - prefixMatches.Count;
        for (int i = 0; i < containsMatches.Count && i < remaining; i++)
        {
            prefixMatches.Add(containsMatches[i]);
        }

        return prefixMatches;
    }
}
