using System.Text;
using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Models;

namespace InfiniteSky.Core.Services.Tagging;

/// <summary>
/// Builds and sanitizes cross-platform (Windows + Android) audio filenames using the standard
/// &lt;Title&gt; - &lt;Artists&gt;.&lt;ext&gt; pattern with strict Windows filename safety rules.
/// </summary>
public sealed class FileNameSanitizerService : IFileNameService
{
    private const int MaxBaseFileNameLength = 200;

    private static readonly HashSet<char> InvalidChars = new()
    {
        '\\', '/', ':', '*', '?', '"', '<', '>', '|'
    };

    private static readonly HashSet<string> WindowsReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    public string SanitizeSegment(string value, InvalidCharStrategy strategy = InvalidCharStrategy.ReplaceWithUnderscore)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        var replacement = strategy switch
        {
            InvalidCharStrategy.ReplaceWithUnderscore => "_",
            InvalidCharStrategy.Remove => string.Empty,
            InvalidCharStrategy.ReplaceWithHyphen => "-",
            _ => "_"
        };

        var sb = new StringBuilder(value.Length);
        foreach (var ch in value)
        {
            if (ch < 0x20 || InvalidChars.Contains(ch))
            {
                if (replacement.Length > 0)
                    sb.Append(replacement);
            }
            else
            {
                sb.Append(ch);
            }
        }

        // Trim leading/trailing whitespace and strip trailing dots or spaces (Windows/FAT32 rule).
        var cleaned = sb.ToString().Trim().TrimEnd('.', ' ');

        if (cleaned.Length == 0)
            return string.Empty;

        // Guard against Windows reserved device names (e.g. CON, PRN, AUX, NUL, COM1-9, LPT1-9).
        if (IsReservedDeviceName(cleaned))
            cleaned += "_";

        return cleaned;
    }

    public string BuildStandardFileName(
        string title,
        IEnumerable<string> artists,
        string originalExtension,
        InvalidCharStrategy strategy = InvalidCharStrategy.ReplaceWithUnderscore)
    {
        var sanitizedTitle = SanitizeSegment(title, strategy);

        var sanitizedArtistsList = (artists ?? Enumerable.Empty<string>())
            .Where(a => !string.IsNullOrWhiteSpace(a))
            .Select(a => SanitizeSegment(a, strategy))
            .Where(a => !string.IsNullOrWhiteSpace(a))
            .ToList();

        var sanitizedArtists = string.Join(", ", sanitizedArtistsList);

        string baseName;
        if (!string.IsNullOrEmpty(sanitizedTitle) && !string.IsNullOrEmpty(sanitizedArtists))
        {
            baseName = $"{sanitizedTitle} - {sanitizedArtists}";
        }
        else if (!string.IsNullOrEmpty(sanitizedTitle))
        {
            baseName = sanitizedTitle;
        }
        else if (!string.IsNullOrEmpty(sanitizedArtists))
        {
            baseName = sanitizedArtists;
        }
        else
        {
            baseName = "Untitled";
        }

        baseName = baseName.Trim().TrimEnd('.', ' ');
        if (baseName.Length == 0)
            baseName = "Untitled";

        if (baseName.Length > MaxBaseFileNameLength)
            baseName = baseName[..MaxBaseFileNameLength].TrimEnd('.', ' ');

        if (IsReservedDeviceName(baseName))
            baseName += "_";

        var normalizedExt = NormalizeExtension(originalExtension);
        return $"{baseName}{normalizedExt}";
    }

    public string GenerateCollisionSafeFileName(string directoryPath, string desiredFileName)
    {
        if (string.IsNullOrWhiteSpace(desiredFileName))
            throw new ArgumentException("Desired filename cannot be empty.", nameof(desiredFileName));

        var baseName = Path.GetFileNameWithoutExtension(desiredFileName);
        var ext = NormalizeExtension(Path.GetExtension(desiredFileName));

        var normalizedDesired = $"{baseName}{ext}";
        if (string.IsNullOrWhiteSpace(directoryPath) || !File.Exists(Path.Combine(directoryPath, normalizedDesired)))
            return normalizedDesired;

        for (var counter = 1; counter < 10_000; counter++)
        {
            var candidate = $"{baseName} ({counter}){ext}";
            if (!File.Exists(Path.Combine(directoryPath, candidate)))
                return candidate;
        }

        return $"{baseName} ({Guid.NewGuid().ToString("N")[..8]}){ext}";
    }

    public bool HasRequiredRenameFields(string? title, IEnumerable<string>? artists)
    {
        if (string.IsNullOrWhiteSpace(title))
            return false;

        if (artists is null)
            return false;

        return artists.Any(a => !string.IsNullOrWhiteSpace(a));
    }

    private static bool IsReservedDeviceName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return false;

        // Windows treats "CON.txt" or "NUL.mp3" as reserved based on the stem before the first dot.
        var firstDot = name.IndexOf('.');
        var stem = (firstDot >= 0 ? name[..firstDot] : name).TrimEnd(' ');
        return WindowsReservedNames.Contains(stem);
    }

    private static string NormalizeExtension(string? extension)
    {
        if (string.IsNullOrWhiteSpace(extension))
            return string.Empty;

        var trimmed = extension.Trim();
        if (!trimmed.StartsWith('.'))
            trimmed = "." + trimmed;

        return trimmed.ToLowerInvariant();
    }
}
