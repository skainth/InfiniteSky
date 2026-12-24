using InfiniteSky.Core.Models;

namespace InfiniteSky.Core.Services.Providers;

/// <summary>
/// High-confidence gate for automatically streaming Album Art and Lyrics in parallel
/// after Track Identification (PRD FR-3.1, FR-4.1, Design Spec Section 1.3).
/// Prevents wasting API quota or loading mismatched media when Match #1 has low confidence
/// or a significant duration mismatch (> 5s).
/// </summary>
public static class MatchAutoStreamPolicy
{
    public const double MinConfidenceThreshold = 0.85;
    public const double MaxDurationDeltaSeconds = 5.0;

    public static bool ShouldAutoStreamMedia(TrackMatchCandidate? topCandidate, double localDurationSeconds)
    {
        if (topCandidate == null || string.IsNullOrWhiteSpace(topCandidate.Title))
            return false;

        if (topCandidate.ConfidenceScore < MinConfidenceThreshold)
            return false;

        if (topCandidate.DurationSeconds.HasValue && localDurationSeconds > 0)
        {
            var delta = Math.Abs(topCandidate.DurationSeconds.Value - localDurationSeconds);
            if (delta > MaxDurationDeltaSeconds)
                return false;
        }

        return true;
    }
}
