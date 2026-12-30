using System.Text;
using System.Text.RegularExpressions;

namespace InfiniteSky.Core.Services.Providers;

/// <summary>
/// Shared query normalization and token-similarity utilities used across
/// metadata, lyrics, and album art providers for consistent fallback matching.
/// </summary>
public static partial class QueryNormalizationHelper
{
    public static string NormalizeTitle(string? title)
    {
        if (string.IsNullOrWhiteSpace(title)) return string.Empty;

        var result = title.Trim();
        result = FeatSuffixRegex().Replace(result, string.Empty);
        result = RemasterOrEditionSuffixRegex().Replace(result, string.Empty);
        result = MultiSpaceRegex().Replace(result, " ").Trim(' ', '-', '–', '—');
        return string.IsNullOrWhiteSpace(result) ? title.Trim() : result;
    }

    public static string NormalizeArtist(string? artist)
    {
        if (string.IsNullOrWhiteSpace(artist)) return string.Empty;
        var result = FeatSuffixRegex().Replace(artist.Trim(), string.Empty);
        return MultiSpaceRegex().Replace(result, " ").Trim();
    }

    public static string ExtractPrimaryArtist(string? artist)
    {
        if (string.IsNullOrWhiteSpace(artist)) return string.Empty;

        var parts = PrimaryArtistSplitRegex().Split(artist.Trim(), 2);
        return parts.Length > 0 && !string.IsNullOrWhiteSpace(parts[0])
            ? parts[0].Trim()
            : artist.Trim();
    }

    public static string NormalizeForComparison(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return string.Empty;

        var sb = new StringBuilder(input.Length);
        foreach (var ch in input)
        {
            if (char.IsLetterOrDigit(ch)) sb.Append(char.ToLowerInvariant(ch));
            else if (char.IsWhiteSpace(ch)) sb.Append(' ');
        }
        return MultiSpaceRegex().Replace(sb.ToString(), " ").Trim();
    }

    public static double ComputeTokenSimilarity(string? a, string? b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b))
        {
            return 0.0;
        }

        var normA = NormalizeForComparison(a);
        var normB = NormalizeForComparison(b);
        if (normA == normB) return 1.0;

        var tokensA = normA.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        var tokensB = normB.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        if (tokensA.Count == 0 || tokensB.Count == 0) return 0.0;

        int overlap = tokensA.Intersect(tokensB).Count();
        int union = tokensA.Union(tokensB).Count();
        return union == 0 ? 0.0 : (double)overlap / union;
    }

    /// <summary>
    /// Computes a 0..1 metadata match score comparing candidate title/artist/album against the search query.
    /// </summary>
    public static double ComputeMetadataConfidence(
        string? candidateTitle,
        string? candidateArtist,
        string? candidateAlbum,
        string? queryTitle,
        string? queryArtist,
        string? queryAlbum)
    {
        double weightedSum = 0.0;
        double totalWeight = 0.0;

        if (!string.IsNullOrWhiteSpace(queryTitle))
        {
            var rawSim = ComputeTokenSimilarity(candidateTitle, queryTitle);
            var normSim = ComputeTokenSimilarity(NormalizeTitle(candidateTitle), NormalizeTitle(queryTitle));
            weightedSum += Math.Max(rawSim, normSim) * 0.55;
            totalWeight += 0.55;
        }

        if (!string.IsNullOrWhiteSpace(queryArtist))
        {
            var rawSim = ComputeTokenSimilarity(candidateArtist, queryArtist);
            var primSim = ComputeTokenSimilarity(ExtractPrimaryArtist(candidateArtist), ExtractPrimaryArtist(queryArtist));
            weightedSum += Math.Max(rawSim, primSim) * 0.35;
            totalWeight += 0.35;
        }

        if (!string.IsNullOrWhiteSpace(queryAlbum))
        {
            var rawSim = ComputeTokenSimilarity(candidateAlbum, queryAlbum);
            var normSim = ComputeTokenSimilarity(NormalizeTitle(candidateAlbum), NormalizeTitle(queryAlbum));
            weightedSum += Math.Max(rawSim, normSim) * 0.10;
            totalWeight += 0.10;
        }

        if (totalWeight <= 0) return 0.5;
        return Math.Round(Math.Clamp(weightedSum / totalWeight, 0.0, 1.0), 4);
    }

    /// <summary>
    /// Builds deduplicated ordered query attempts: exact -> normalized -> primary artist without album.
    /// </summary>
    public static List<(string? Title, string? Artist, string? Album)> BuildFallbackTriples(
        string? title,
        string? artist,
        string? album)
    {
        var list = new List<(string? Title, string? Artist, string? Album)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void TryAdd(string? t, string? a, string? al)
        {
            var nt = string.IsNullOrWhiteSpace(t) ? null : t.Trim();
            var na = string.IsNullOrWhiteSpace(a) ? null : a.Trim();
            var nal = string.IsNullOrWhiteSpace(al) ? null : al.Trim();
            if (nt == null && na == null && nal == null) return;
            var key = $"{nt}|{na}|{nal}";
            if (seen.Add(key))
            {
                list.Add((nt, na, nal));
            }
        }

        TryAdd(title, artist, album);

        var normTitle = NormalizeTitle(title);
        var normArtist = NormalizeArtist(artist);
        var normAlbum = string.IsNullOrWhiteSpace(album) ? null : NormalizeTitle(album);
        TryAdd(normTitle, normArtist, normAlbum);

        var primaryArtist = ExtractPrimaryArtist(normArtist);
        TryAdd(normTitle, primaryArtist, null);

        return list;
    }

    [GeneratedRegex(@"\s*[\(\[]\s*(?:feat\.?|ft\.?|featuring)\s+[^\)\]]+[\)\]]|\s+(?:feat\.?|ft\.?|featuring)\s+.+$", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 500)]
    private static partial Regex FeatSuffixRegex();

    [GeneratedRegex(@"\s*(?:-\s*(?:Remastered(?:\s+\d{4})?|Radio Edit|Single Version|Live(?:\s+at\s+.+)?|Acoustic|Deluxe Edition|Bonus Track|Official\s+(?:Music\s+)?Video|Official\s+Audio|Lyric\s+Video)|[\(\[]\s*(?:Remastered(?:\s+\d{4})?|\d{4}\s+Remaster(?:ed)?|Live(?:\s+at\s+[^\)\]]+)?|Radio Edit|Single Version|Deluxe(?:\s+Edition)?|Explicit|Clean|Album Version|Bonus Track|Official\s+(?:Music\s+)?Video|Official\s+Audio|Lyric\s+Video|Audio|HD|4K)\s*[\)\]])", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 500)]
    private static partial Regex RemasterOrEditionSuffixRegex();

    [GeneratedRegex(@"\s*(?:,|/|;|&|\bfeat\.?\b|\bft\.?\b|\bfeaturing\b|\bx\b)\s*", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 500)]
    private static partial Regex PrimaryArtistSplitRegex();

    [GeneratedRegex(@"\s{2,}", RegexOptions.None, matchTimeoutMilliseconds: 500)]
    private static partial Regex MultiSpaceRegex();
}
