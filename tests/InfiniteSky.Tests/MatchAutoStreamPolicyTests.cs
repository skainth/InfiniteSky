using InfiniteSky.Core.Models;
using InfiniteSky.Core.Services.Providers;

namespace InfiniteSky.Tests;

public class MatchAutoStreamPolicyTests
{
    [Fact]
    public void ShouldAutoStreamMedia_NullOrEmptyTitle_ReturnsFalse()
    {
        Assert.False(MatchAutoStreamPolicy.ShouldAutoStreamMedia(null, 240));
        Assert.False(MatchAutoStreamPolicy.ShouldAutoStreamMedia(new TrackMatchCandidate
        {
            Title = "   ",
            ConfidenceScore = 0.99,
            DurationSeconds = 240
        }, 240));
    }

    [Theory]
    [InlineData(0.95, 240.0, 240.0, true)]
    [InlineData(0.85, 245.0, 240.0, true)]   // exact boundary: 85% and +5s
    [InlineData(0.85, 235.0, 240.0, true)]   // exact boundary: 85% and -5s
    [InlineData(0.92, null, 240.0, true)]    // candidate duration unknown, confidence high
    [InlineData(0.92, 240.0, 0.0, true)]     // local duration unknown, confidence high
    [InlineData(0.84, 240.0, 240.0, false)]  // confidence below 85%
    [InlineData(0.0, 240.0, 240.0, false)]   // unscored tag fallback
    [InlineData(0.98, 246.0, 240.0, false)]  // duration delta > 5s (extended/live mismatch)
    [InlineData(0.98, 234.0, 240.0, false)]  // duration delta < -5s
    public void ShouldAutoStreamMedia_EvaluatesConfidenceAndDurationGate(
        double confidence,
        double? candidateDuration,
        double localDuration,
        bool expected)
    {
        var candidate = new TrackMatchCandidate
        {
            Title = "Under Pressure",
            ConfidenceScore = confidence,
            DurationSeconds = candidateDuration
        };

        Assert.Equal(expected, MatchAutoStreamPolicy.ShouldAutoStreamMedia(candidate, localDuration));
    }
}
