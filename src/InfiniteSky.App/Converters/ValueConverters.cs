using System.Globalization;
using InfiniteSky.App.Views.Controls;
using InfiniteSky.Core.Models;

namespace InfiniteSky.App.Converters;

public class InverseBoolConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is bool b ? !b : true;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is bool b ? !b : false;
}

public class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var flag = value is bool b && b;
        if (parameter is string s && s.Equals("invert", StringComparison.OrdinalIgnoreCase))
            flag = !flag;
        return flag;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is bool b && b;
}

public class StringNotEmptyConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var notEmpty = !string.IsNullOrWhiteSpace(value as string);
        if (parameter is string s && s.Equals("invert", StringComparison.OrdinalIgnoreCase))
            return !notEmpty;
        return notEmpty;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public class IntGreaterThanZeroConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is int i && i > 0;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public class BoolToOpacityConverter : IValueConverter
{
    public double TrueOpacity { get; set; } = 1.0;
    public double FalseOpacity { get; set; } = 0.45;

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is bool b && b ? TrueOpacity : FalseOpacity;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public class DurationFormatConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        TimeSpan ts = value switch
        {
            TimeSpan t => t,
            double d when d >= 0 => TimeSpan.FromSeconds(d),
            int i when i >= 0 => TimeSpan.FromSeconds(i),
            _ => TimeSpan.Zero
        };

        return ts.TotalHours >= 1
            ? $"{(int)ts.TotalHours}:{ts.Minutes:D2}:{ts.Seconds:D2}"
            : $"{ts.Minutes:D2}:{ts.Seconds:D2}";
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public class FileSizeFormatConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        long bytes = value switch
        {
            long l => l,
            int i => i,
            double d => (long)d,
            _ => 0
        };

        if (bytes <= 0) return "0 B";
        string[] units = { "B", "KB", "MB", "GB" };
        double size = bytes;
        int unitIndex = 0;
        while (size >= 1024 && unitIndex < units.Length - 1)
        {
            size /= 1024.0;
            unitIndex++;
        }

        return unitIndex == 0 ? $"{size:F0} {units[unitIndex]}" : $"{size:F1} {units[unitIndex]}";
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public class StatusColorConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value switch
        {
            ProviderConnectionStatus.Connected => Color.FromArgb("#16A34A"),
            ProviderConnectionStatus.NoKeyNeeded => Color.FromArgb("#16A34A"),
            ProviderConnectionStatus.KeyRequiredNotSet => Color.FromArgb("#D97706"),
            ProviderConnectionStatus.KeySavedUnverified => Color.FromArgb("#D97706"),
            ProviderConnectionStatus.KeyInvalid => Color.FromArgb("#DC2626"),
            DurationToleranceBand.Good => Color.FromArgb("#16A34A"),
            DurationToleranceBand.Warning => Color.FromArgb("#D97706"),
            DurationToleranceBand.Mismatch => Color.FromArgb("#DC2626"),
            bool b => b ? Color.FromArgb("#16A34A") : Color.FromArgb("#D97706"),
            _ => Color.FromArgb("#64748B")
        };
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public class ProviderStatusTextConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value switch
        {
            ProviderConnectionStatus.Connected => "✓ Connected",
            ProviderConnectionStatus.NoKeyNeeded => "No key needed",
            ProviderConnectionStatus.KeyRequiredNotSet => "⚠ Key required — tap to add",
            ProviderConnectionStatus.KeySavedUnverified => "Key saved — unverified",
            ProviderConnectionStatus.KeyInvalid => "✕ Key invalid",
            _ => "Unknown"
        };
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public class ByteArrayToImageSourceConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is byte[] bytes && bytes.Length > 0)
        {
            return ImageSource.FromStream(() => new MemoryStream(bytes));
        }

        return null;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public class AudioFormatBadgeConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value switch
        {
            AudioFormat.Mp3 => "MP3",
            AudioFormat.Flac => "FLAC",
            _ => "AUDIO"
        };
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>
/// Maps AudioFormat (FLAC vs MP3) to Style 3 micro-pill icon and theme-aware colors:
/// parameter = "icon" | "iconColor" | "badgeBg" | "badgeBorder" | "badgeText"
/// </summary>
public class AudioFormatStyleConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var format = value is AudioFormat f ? f : AudioFormat.Unknown;
        var mode = (parameter as string)?.Trim().ToLowerInvariant() ?? "badgetext";
        bool isDark = Application.Current?.RequestedTheme == AppTheme.Dark;
        bool isFlac = format == AudioFormat.Flac;

        if (mode == "icon")
            return isFlac ? DuotoneIconKind.WaveLossless : DuotoneIconKind.WaveLossy;

        if (isFlac)
        {
            // Light: crisp violet | Dark: Option 3 Soft Sky-Cyan (harmonizes with teal accent)
            return mode switch
            {
                "iconcolor" => isDark ? Color.FromArgb("#7DD3FC") : Color.FromArgb("#6D28D9"),
                "badgetext" => isDark ? Color.FromArgb("#BAE6FD") : Color.FromArgb("#6D28D9"),
                "badgebg" => isDark ? Color.FromArgb("#38BDF8").WithAlpha(0.12f) : Color.FromArgb("#7C3AED").WithAlpha(0.11f),
                "badgeborder" => isDark ? Color.FromArgb("#7DD3FC").WithAlpha(0.30f) : Color.FromArgb("#7C3AED").WithAlpha(0.32f),
                _ => isDark ? Color.FromArgb("#BAE6FD") : Color.FromArgb("#6D28D9")
            };
        }

        // Light: neutral slate | Dark: Option 3 Crisp Frost
        return mode switch
        {
            "iconcolor" => isDark ? Color.FromArgb("#CBD5E1") : Color.FromArgb("#475569"),
            "badgetext" => isDark ? Color.FromArgb("#E2E8F0") : Color.FromArgb("#475569"),
            "badgebg" => isDark ? Color.FromArgb("#94A3B8").WithAlpha(0.16f) : Color.FromArgb("#64748B").WithAlpha(0.12f),
            "badgeborder" => isDark ? Color.FromArgb("#CBD5E1").WithAlpha(0.30f) : Color.FromArgb("#64748B").WithAlpha(0.28f),
            _ => isDark ? Color.FromArgb("#E2E8F0") : Color.FromArgb("#475569")
        };
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>
/// Maps AudioQualityStatus to semantic colors for Mock C:
/// parameter = "stripe" | "badgeBg" | "badgeBorder" | "badgeText" | "bannerBg"
/// </summary>
public class QualityStatusColorConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var status = value is AudioQualityStatus s ? s : AudioQualityStatus.Unknown;
        var mode = (parameter as string)?.Trim().ToLowerInvariant() ?? "stripe";
        bool isDark = Application.Current?.RequestedTheme == AppTheme.Dark;

        if (status == AudioQualityStatus.Unknown)
        {
            return mode switch
            {
                "stripe" => Colors.Transparent,
                "badgebg" => Colors.Transparent,
                "badgeborder" => Colors.Transparent,
                "bannerbg" => Colors.Transparent,
                _ => isDark ? Color.FromArgb("#93A3B8") : Color.FromArgb("#64748B")
            };
        }

        Color baseColor = status switch
        {
            AudioQualityStatus.Pass => isDark ? Color.FromArgb("#22C55E") : Color.FromArgb("#16A34A"),
            AudioQualityStatus.Warn => isDark ? Color.FromArgb("#F59E0B") : Color.FromArgb("#D97706"),
            AudioQualityStatus.Fail => isDark ? Color.FromArgb("#EF4444") : Color.FromArgb("#DC2626"),
            _ => isDark ? Color.FromArgb("#93A3B8") : Color.FromArgb("#64748B")
        };

        return mode switch
        {
            "stripe" => baseColor,
            "badgetext" => baseColor,
            "badgebg" => baseColor.WithAlpha(isDark ? 0.16f : 0.11f),
            "badgeborder" => baseColor.WithAlpha(isDark ? 0.42f : 0.34f),
            "bannerbg" => baseColor.WithAlpha(isDark ? 0.12f : 0.08f),
            _ => baseColor
        };
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
