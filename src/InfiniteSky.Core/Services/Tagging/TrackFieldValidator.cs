namespace InfiniteSky.Core.Services.Tagging;

public readonly record struct TrackValidationResult(
    bool IsValid,
    int? TrackNumber,
    int? TrackTotal,
    string ErrorMessage);

/// <summary>
/// Validates Track # and optional Total inputs per PRD FR-3 / FR-5.1:
/// accepts N or N/M where 1 <= N <= M; empty clears the tag cleanly.
/// </summary>
public static class TrackFieldValidator
{
    public static TrackValidationResult Validate(string? trackNumberText, string? trackTotalText)
    {
        var rawNum = (trackNumberText ?? string.Empty).Trim();
        var rawTotal = (trackTotalText ?? string.Empty).Trim();

        // Allow "N/M" typed directly into the Track # box when Total is blank.
        if (rawNum.Contains('/') && string.IsNullOrEmpty(rawTotal))
        {
            var parts = rawNum.Split('/', StringSplitOptions.TrimEntries);
            if (parts.Length != 2)
            {
                return new TrackValidationResult(false, null, null, "Use a positive number (e.g. 3) or N/M (e.g. 3/12).");
            }
            rawNum = parts[0];
            rawTotal = parts[1];
        }

        if (string.IsNullOrEmpty(rawNum) && string.IsNullOrEmpty(rawTotal))
        {
            return new TrackValidationResult(true, null, null, string.Empty);
        }

        int? parsedNum = null;
        if (!string.IsNullOrEmpty(rawNum))
        {
            if (!int.TryParse(rawNum, out var n) || n < 1)
            {
                return new TrackValidationResult(false, null, null, "Track # must be a positive integer (1 or higher).");
            }
            parsedNum = n;
        }

        int? parsedTotal = null;
        if (!string.IsNullOrEmpty(rawTotal))
        {
            if (!int.TryParse(rawTotal, out var m) || m < 1)
            {
                return new TrackValidationResult(false, parsedNum, null, "Total tracks must be a positive integer (1 or higher).");
            }
            parsedTotal = m;
        }

        if (parsedTotal.HasValue && !parsedNum.HasValue)
        {
            return new TrackValidationResult(false, null, parsedTotal, "Enter Track # when Total tracks is specified.");
        }

        if (parsedNum.HasValue && parsedTotal.HasValue && parsedNum.Value > parsedTotal.Value)
        {
            return new TrackValidationResult(false, parsedNum, parsedTotal, $"Track # ({parsedNum.Value}) cannot exceed Total ({parsedTotal.Value}).");
        }

        return new TrackValidationResult(true, parsedNum, parsedTotal, string.Empty);
    }
}
