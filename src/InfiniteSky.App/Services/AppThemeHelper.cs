using InfiniteSky.Core.Models;

namespace InfiniteSky.App.Services;

/// <summary>
/// Centralizes Light / Dark / System theme application and fast-startup persistence
/// across Android and Windows.
/// </summary>
public static class AppThemeHelper
{
    private const string ThemePreferenceKey = "app_theme_preference";

    public static AppThemePreference CurrentPreference { get; private set; } = DefaultPreference;

    public static event EventHandler<AppThemePreference>? ThemePreferenceChanged;

    public static AppThemePreference DefaultPreference =>
#if WINDOWS
        AppThemePreference.Light;
#else
        AppThemePreference.System;
#endif

    public static AppThemePreference Resolve(AppThemePreference? stored)
        => stored ?? DefaultPreference;

    public static AppThemePreference CycleNext(AppThemePreference current) => current switch
    {
        AppThemePreference.Light => AppThemePreference.Dark,
        AppThemePreference.Dark => AppThemePreference.System,
        _ => AppThemePreference.Light
    };

    public static string GetBadgeLetter(AppThemePreference preference) => preference switch
    {
        AppThemePreference.Light => "L",
        AppThemePreference.Dark => "D",
        _ => "A"
    };

    public static string GetToastLabel(AppThemePreference preference)
    {
        if (preference == AppThemePreference.System)
        {
            var effective = Application.Current?.RequestedTheme == AppTheme.Dark ? "Dark" : "Light";
            return $"Theme: System ({effective})";
        }
        return $"Theme: {preference}";
    }

    /// <summary>
    /// Reads the cached theme preference synchronously during App construction
    /// so the first rendered frame matches the user's chosen theme without flicker.
    /// </summary>
    public static AppThemePreference LoadFastStartupPreference()
    {
        try
        {
            var raw = Preferences.Default.Get(ThemePreferenceKey, string.Empty);
            if (!string.IsNullOrWhiteSpace(raw) &&
                Enum.TryParse<AppThemePreference>(raw, ignoreCase: true, out var parsed))
            {
                CurrentPreference = parsed;
                return parsed;
            }
        }
        catch
        {
            // Fall back to platform default if Preferences storage is unavailable.
        }

        CurrentPreference = DefaultPreference;
        return DefaultPreference;
    }

    public static void Apply(AppThemePreference preference, bool cacheForStartup = true)
    {
        var changed = CurrentPreference != preference;
        CurrentPreference = preference;

        if (cacheForStartup)
        {
            try
            {
                Preferences.Default.Set(ThemePreferenceKey, preference.ToString());
            }
            catch
            {
                // Non-fatal if Preferences cannot be written.
            }
        }

        if (Application.Current != null)
        {
            var target = preference switch
            {
                AppThemePreference.Light => AppTheme.Light,
                AppThemePreference.Dark => AppTheme.Dark,
                _ => AppTheme.Unspecified
            };

            if (Application.Current.UserAppTheme != target)
            {
                Application.Current.UserAppTheme = target;
            }
        }

        if (changed)
        {
            ThemePreferenceChanged?.Invoke(null, preference);
        }
    }
}
