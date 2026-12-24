namespace InfiniteSky.Core.Models;

public enum DurationToleranceBand
{
    Unknown = 0,
    Good = 1,       // <= 2s (green)
    Warning = 2,    // 2-5s (amber)
    Mismatch = 3    // > 5s (red: "timing likely wrong")
}

public class LyricCandidate
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string ProviderName { get; set; } = string.Empty;
    public List<string> AlsoFoundOn { get; set; } = new();
    public string TrackTitle { get; set; } = string.Empty;
    public string ArtistName { get; set; } = string.Empty;
    public string AlbumName { get; set; } = string.Empty;
    public double? DurationSeconds { get; set; }
    public double? DurationDeltaSeconds { get; set; }
    /// <summary>
    /// Signed difference (candidate duration - local file duration) in seconds.
    /// Positive means lyrics are longer than the local file; negative means lyrics are shorter.
    /// </summary>
    public double? SignedDurationDeltaSeconds { get; set; }
    /// <summary>
    /// Suggested LRC offset in milliseconds (local duration - candidate duration) when time-synced
    /// and |delta| >= 0.5s. Positive shifts lyrics later; negative shifts lyrics earlier.
    /// </summary>
    public int? SuggestedOffsetMs { get; set; }
    public DurationToleranceBand DurationBand { get; set; } = DurationToleranceBand.Unknown;
    public bool IsTimeSynced { get; set; }
    public bool IsPartial { get; set; }
    public string Content { get; set; } = string.Empty;
    public string? PlainContent { get; set; }
    public string LanguageCode { get; set; } = "eng";
    public string? LyricistCredit { get; set; }
    public string? ComposerCredit { get; set; }
    public double MatchScore { get; set; }
    public int ProviderPriority { get; set; }
    public bool IsBestMatch { get; set; }
    public bool IsExistingEmbedded { get; set; }
    public DateTime? CachedAtUtc { get; set; }

    public string PreviewSnippet
    {
        get
        {
            if (string.IsNullOrWhiteSpace(Content)) return string.Empty;
            var lines = Content.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            return string.Join(Environment.NewLine, lines.Take(2));
        }
    }
}

public class LrcInlineSegment
{
    public TimeSpan? Timestamp { get; set; }
    public string Text { get; set; } = string.Empty;
}

public class LrcLine
{
    public int Index { get; set; }
    public TimeSpan Timestamp { get; set; }
    public string Text { get; set; } = string.Empty;
    public List<LrcInlineSegment> InlineSegments { get; set; } = new();
}

public class LrcDocument
{
    public List<LrcLine> Lines { get; set; } = new();
    public Dictionary<string, string> MetadataTags { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>
    /// The effective shift in ms that was folded in from an existing [offset:] header (in app convention: + = later, - = earlier).
    /// </summary>
    public int FoldedOffsetMs { get; set; }
    public bool HadOffsetHeader { get; set; }
    public bool IsSynced => Lines.Count > 0;
}
