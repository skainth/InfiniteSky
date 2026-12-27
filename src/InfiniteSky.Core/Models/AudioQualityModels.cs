using System.Globalization;

namespace InfiniteSky.Core.Models;

public enum AudioQualityStatus
{
    Unknown = 0,
    Pass = 1,
    Warn = 2,
    Fail = 3
}

public enum QualityFilter
{
    All = 0,
    Fail = 1,
    Warn = 2,
    Pass = 3
}

public sealed class DecodedPcmSample
{
    public int SampleRate { get; init; }
    public int Channels { get; init; }
    public float[] MonoSamples { get; init; } = Array.Empty<float>();
    public double TotalDurationSeconds { get; init; }
}

public sealed class AudioQualityResult
{
    public AudioQualityStatus Status { get; set; } = AudioQualityStatus.Unknown;
    public double CutoffKhz { get; set; }
    public double NyquistKhz { get; set; } = 22.05;
    public int ConfidencePercent { get; set; }
    public string ProbableSource { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;

    /// <summary>
    /// Diagnostic tag strings in "STATUS|Label" format (e.g. "FAIL|Brickwall @ 16.2 kHz").
    /// </summary>
    public List<string> DiagnosticTags { get; set; } = new();

    /// <summary>
    /// 23-point averaged frequency spectrum in dB (0 kHz to 22 kHz, 1 kHz step), clamped to [-80, 0].
    /// </summary>
    public double[] SpectrumDb { get; set; } = Array.Empty<double>();

    public DateTime AnalyzedAtUtc { get; set; } = DateTime.UtcNow;

    public string SerializeSpectrumCsv()
    {
        if (SpectrumDb == null || SpectrumDb.Length == 0)
            return string.Empty;

        return string.Join(',', SpectrumDb.Select(v => v.ToString("F1", CultureInfo.InvariantCulture)));
    }

    public static double[] ParseSpectrumCsv(string? csv)
    {
        if (string.IsNullOrWhiteSpace(csv))
            return Array.Empty<double>();

        var parts = csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var result = new double[parts.Length];
        for (int i = 0; i < parts.Length; i++)
        {
            if (double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var v))
                result[i] = v;
            else
                result[i] = -80.0;
        }
        return result;
    }

    public string SerializeTags()
    {
        if (DiagnosticTags == null || DiagnosticTags.Count == 0)
            return string.Empty;
        return string.Join(";;", DiagnosticTags);
    }

    public static List<string> ParseTags(string? serialized)
    {
        if (string.IsNullOrWhiteSpace(serialized))
            return new List<string>();

        return serialized
            .Split(";;", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();
    }
}
