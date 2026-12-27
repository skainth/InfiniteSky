using InfiniteSky.App.Services;

namespace InfiniteSky.App;

public partial class App : Application
{
    private readonly AppShell _shell;

    public App(AppShell shell)
    {
        InitializeComponent();
        _shell = shell;
        // Apply cached theme preference immediately to avoid startup theme flicker
        // (defaults to Light on Windows and System on Android).
        AppThemeHelper.Apply(AppThemeHelper.LoadFastStartupPreference(), cacheForStartup: false);
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        var window = new Window(_shell)
        {
            Title = "InfiniteSky"
        };
#if WINDOWS
        window.Width = 1320;
        window.Height = 820;
        window.MinimumWidth = 900;
        window.MinimumHeight = 620;
#endif
        return window;
    }
}
