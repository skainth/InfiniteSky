using CommunityToolkit.Mvvm.ComponentModel;
using InfiniteSky.Core.Models;

namespace InfiniteSky.App.ViewModels.Lyrics;

public enum LyricLineVisualState
{
    Upcoming = 0,
    Active = 1,
    Past = 2
}

public sealed record LanguageOption(string Code, string DisplayName)
{
    public string PickerLabel => $"{Code} — {DisplayName}";

    public static IReadOnlyList<LanguageOption> StandardOptions { get; } = new List<LanguageOption>
    {
        new("eng", "English"),
        new("hin", "Hindi"),
        new("pan", "Punjabi"),
        new("jpn", "Japanese"),
        new("kor", "Korean"),
        new("ara", "Arabic"),
        new("spa", "Spanish"),
        new("fra", "French"),
        new("deu", "German"),
        new("ita", "Italian"),
        new("por", "Portuguese"),
        new("rus", "Russian"),
        new("zho", "Chinese"),
        new("tam", "Tamil"),
        new("tel", "Telugu"),
        new("urd", "Urdu"),
        new("und", "Undetermined")
    };
}

public sealed class LyricsSearchRequest
{
    public string? TrackFilePath { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Artists { get; set; } = string.Empty;
    public string? Album { get; set; }
    public double? DurationSeconds { get; set; }
    public string? MusicBrainzRecordingId { get; set; }
    public string? Isrc { get; set; }

    public string? ExistingLyrics { get; set; }
    public bool ExistingIsSynced { get; set; }
    public string ExistingLanguageCode { get; set; } = "eng";
    public int ExistingLyricTagCount { get; set; }

    /// <summary>
    /// Callback invoked when the user confirms "Use Lyrics" on Screen 5.
    /// </summary>
    public Action<LyricsSelectionResult>? OnLyricsSelected { get; set; }
}

public sealed class LyricsSelectionResult
{
    public string? Lyrics { get; set; }
    public bool IsTimeSynced { get; set; }
    public string LanguageCode { get; set; } = "eng";
    public string? SourceProviderName { get; set; }
    public string? LyricistCredit { get; set; }
    public string? ComposerCredit { get; set; }
    public bool Cleared { get; set; }
}

public sealed class LyricsSyncRequest
{
    public string? TrackFilePath { get; set; }
    public string TrackTitle { get; set; } = string.Empty;
    public string ArtistName { get; set; } = string.Empty;
    public string LrcText { get; set; } = string.Empty;
    public string? LanguageCode { get; set; }
    /// <summary>
    /// Optional suggested offset (ms) to pre-apply for live preview when opening Sync (without saving).
    /// </summary>
    public int? InitialOffsetMs { get; set; }

    /// <summary>
    /// Callback invoked when the user confirms "Apply Offset" on Screen 6.
    /// </summary>
    public Action<LyricsSyncResult>? OnSyncApplied { get; set; }
}

public sealed class LyricsSyncResult
{
    public string SyncedLrcText { get; set; } = string.Empty;
    public int AppliedOffsetMs { get; set; }
    public int FoldedOffsetMs { get; set; }
}

public sealed class LyricsPreviewRequest
{
    public string? TrackFilePath { get; set; }
    public LyricCandidate Candidate { get; set; } = new();
    /// <summary>
    /// Optional suggested offset (ms) to pre-apply for live preview without saving.
    /// </summary>
    public int? InitialOffsetMs { get; set; }
    /// <summary>
    /// When true, starts audio playback automatically if paused so the user can immediately verify sync.
    /// </summary>
    public bool AutoPlay { get; set; }
    public Action<LyricCandidate>? OnSelected { get; set; }
    public Action<LyricCandidate>? OnAdjustSyncRequested { get; set; }
    public Action<LyricCandidate, int>? OnAdjustSyncWithOffsetRequested { get; set; }
}

/// <summary>
/// Observable wrapper for a single lyric line used in live synced previews (Preview Modal &amp; Screen 6).
/// </summary>
public partial class SyncLyricLineItem : ObservableObject
{
    public int Index { get; init; }
    public int LineNumber => Index + 1;
    public TimeSpan BaseTimestamp { get; init; }
    public string Text { get; init; } = string.Empty;

    [ObservableProperty]
    private TimeSpan _displayTimestamp;

    [ObservableProperty]
    private string _formattedTimestamp = "00:00.0";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsActive))]
    [NotifyPropertyChangedFor(nameof(IsPast))]
    [NotifyPropertyChangedFor(nameof(IsUpcoming))]
    [NotifyPropertyChangedFor(nameof(TextOpacity))]
    private LyricLineVisualState _visualState = LyricLineVisualState.Upcoming;

    [ObservableProperty]
    private bool _isTargetLine;

    public bool IsActive => VisualState == LyricLineVisualState.Active;
    public bool IsPast => VisualState == LyricLineVisualState.Past;
    public bool IsUpcoming => VisualState == LyricLineVisualState.Upcoming;

    public double TextOpacity => VisualState switch
    {
        LyricLineVisualState.Past => 0.45,
        LyricLineVisualState.Active => 1.0,
        _ => 0.90
    };

    public void UpdateForOffset(int offsetMs)
    {
        var shifted = BaseTimestamp + TimeSpan.FromMilliseconds(offsetMs);
        if (shifted < TimeSpan.Zero)
            shifted = TimeSpan.Zero;

        DisplayTimestamp = shifted;
        FormattedTimestamp = FormatDisplayTimestamp(shifted);
    }

    public static string FormatDisplayTimestamp(TimeSpan ts)
    {
        if (ts < TimeSpan.Zero) ts = TimeSpan.Zero;
        int minutes = (int)ts.TotalMinutes;
        int tenths = ts.Milliseconds / 100;
        return $"{minutes:D2}:{ts.Seconds:D2}.{tenths}";
    }
}

/// <summary>
/// Observable wrapper for a LyricCandidate card on Screen 5 (Tab 1: Search &amp; Select).
/// </summary>
public partial class LyricCandidateItem : ObservableObject
{
    public LyricCandidate Candidate { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RadioGlyph))]
    private bool _isSelected;

    public LyricCandidateItem(LyricCandidate candidate)
    {
        Candidate = candidate;
    }

    public string RadioGlyph => IsSelected ? "●" : "○";
    public string TypeBadgeText => Candidate.IsTimeSynced ? "Time-Synced" : "Regular";
    public bool IsTimeSynced => Candidate.IsTimeSynced;
    public bool IsPartial => Candidate.IsPartial;
    public bool IsBestMatch => Candidate.IsBestMatch;
    public string ProviderName => Candidate.ProviderName;
    public DurationToleranceBand DurationBand => Candidate.DurationBand;
    public bool IsGoodDuration => Candidate.DurationBand == DurationToleranceBand.Good;
    public bool IsWarningDuration => Candidate.DurationBand == DurationToleranceBand.Warning;
    public bool IsMismatchDuration => Candidate.DurationBand == DurationToleranceBand.Mismatch;

    public string TrackSubtitle
    {
        get
        {
            if (string.IsNullOrWhiteSpace(Candidate.ArtistName))
                return Candidate.TrackTitle;
            if (string.IsNullOrWhiteSpace(Candidate.TrackTitle))
                return Candidate.ArtistName;
            return $"{Candidate.TrackTitle} — {Candidate.ArtistName}";
        }
    }

    public bool HasAlsoFoundOn => Candidate.AlsoFoundOn.Count > 0;
    public string AlsoFoundOnText => HasAlsoFoundOn
        ? $"Also found on: {string.Join(", ", Candidate.AlsoFoundOn)}"
        : string.Empty;

    public string PreviewSnippet => Candidate.PreviewSnippet;

    public string DurationDisplay
    {
        get
        {
            if (!Candidate.DurationSeconds.HasValue || Candidate.DurationSeconds.Value <= 0)
                return string.Empty;

            var ts = TimeSpan.FromSeconds(Candidate.DurationSeconds.Value);
            var formatted = $"{(int)ts.TotalMinutes:D2}:{ts.Seconds:D2}";

            return Candidate.DurationBand switch
            {
                DurationToleranceBand.Good => $"{formatted} ✓",
                DurationToleranceBand.Warning => $"{formatted} ⚠",
                DurationToleranceBand.Mismatch => $"🔴 {formatted}",
                _ => formatted
            };
        }
    }

    public bool HasDurationWarningNote =>
        Candidate.DurationBand is DurationToleranceBand.Warning or DurationToleranceBand.Mismatch
        && (Candidate.SignedDurationDeltaSeconds.HasValue || Candidate.DurationDeltaSeconds.HasValue);

    public string DurationDeltaNote
    {
        get
        {
            var rawDelta = Candidate.SignedDurationDeltaSeconds ?? Candidate.DurationDeltaSeconds;
            if (!HasDurationWarningNote || !rawDelta.HasValue)
                return string.Empty;

            var delta = rawDelta.Value;
            var sign = delta >= 0 ? "+" : "-";
            var abs = TimeSpan.FromSeconds(Math.Abs(delta));
            string deltaStr = abs.TotalMinutes >= 1
                ? $"{sign}{(int)abs.TotalMinutes}m {abs.Seconds:D2}s"
                : $"{sign}{Math.Round(abs.TotalSeconds):0}s";

            return Candidate.DurationBand == DurationToleranceBand.Mismatch
                ? $"{deltaStr} vs local: timing likely wrong"
                : $"{deltaStr} vs local duration";
        }
    }

    public int? SuggestedOffsetMs => Candidate.IsTimeSynced ? Candidate.SuggestedOffsetMs : null;

    public bool HasSuggestedOffset => SuggestedOffsetMs.HasValue && Math.Abs(SuggestedOffsetMs.Value) >= 500;

    public string FormattedSuggestedOffset => HasSuggestedOffset
        ? FormatCompactOffset(SuggestedOffsetMs!.Value)
        : string.Empty;

    public string SuggestedOffsetButtonText => HasSuggestedOffset
        ? $"⚡ Preview {FormattedSuggestedOffset}"
        : string.Empty;

    public static string FormatCompactOffset(int ms)
    {
        if (ms == 0) return "0s";
        var sign = ms > 0 ? "+" : "-";
        var absMs = Math.Abs(ms);
        return absMs >= 1000
            ? $"{sign}{absMs / 1000.0:0.#}s"
            : $"{sign}{absMs}ms";
    }
}
