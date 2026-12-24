using System.Globalization;
using System.Reflection;

namespace InfiniteSky.App.Services;

/// <summary>
/// Reads the compiled app version and build timestamp from assembly metadata so it works
/// reliably on both unpackaged Windows (WindowsPackageType=None) and Android.
/// </summary>
public static class AppVersionInfo
{
    private static readonly Lazy<(string Version, string BuildNumber, string BuildTimeDisplay)> Cached = new(Load);

    public static string ShortVersion => $"v{Cached.Value.Version}";
    public static string VersionWithBuild => $"v{Cached.Value.Version} (Build {Cached.Value.BuildNumber})";
    public static string BuildTimeDisplay => Cached.Value.BuildTimeDisplay;
    public static string TooltipText => string.IsNullOrWhiteSpace(BuildTimeDisplay)
        ? $"InfiniteSky {VersionWithBuild}"
        : $"InfiniteSky {VersionWithBuild} • Built {BuildTimeDisplay}";

    private static (string Version, string BuildNumber, string BuildTimeDisplay) Load()
    {
        var assembly = typeof(AppVersionInfo).Assembly;

        var infoVersion = assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion;

        if (!string.IsNullOrWhiteSpace(infoVersion))
        {
            var plusIndex = infoVersion.IndexOf('+');
            if (plusIndex > 0)
                infoVersion = infoVersion[..plusIndex];
        }
        else
        {
            var asmVer = assembly.GetName().Version;
            infoVersion = asmVer is not null ? $"{asmVer.Major}.{asmVer.Minor}.{asmVer.Build}" : "1.0.0";
        }

        var metadata = assembly.GetCustomAttributes<AssemblyMetadataAttribute>().ToList();
        var buildNumber = metadata.FirstOrDefault(a => a.Key == "BuildNumber")?.Value;
        if (string.IsNullOrWhiteSpace(buildNumber))
        {
            var parts = infoVersion.Split('.');
            buildNumber = parts.Length >= 3 ? parts[2] : "1";
        }

        var buildTimeDisplay = string.Empty;
        var rawUtc = metadata.FirstOrDefault(a => a.Key == "BuildTimestampUtc")?.Value;
        if (!string.IsNullOrWhiteSpace(rawUtc) &&
            DateTimeOffset.TryParse(rawUtc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dto))
        {
            buildTimeDisplay = dto.ToLocalTime().ToString("MMM dd, yyyy HH:mm", CultureInfo.CurrentCulture);
        }

        return (infoVersion, buildNumber, buildTimeDisplay);
    }
}
