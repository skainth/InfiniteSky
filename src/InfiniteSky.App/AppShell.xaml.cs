using InfiniteSky.App.Services;
using InfiniteSky.App.Views;
using InfiniteSky.App.Views.Lyrics;
using InfiniteSky.Core.Interfaces;

namespace InfiniteSky.App;

public partial class AppShell : Shell
{
    private readonly ISettingsService _settingsService;
    private bool _checkedOnboarding;

    public AppShell(IServiceProvider services, ISettingsService settingsService)
    {
        InitializeComponent();
        _settingsService = settingsService;

        // Register all v1 navigation routes
        Routing.RegisterRoute("OnboardingPage", typeof(OnboardingPage));
        Routing.RegisterRoute("FileDetailsPage", typeof(FileDetailsPage));
        Routing.RegisterRoute("TrackIdentificationPage", typeof(TrackIdentificationPage));
        Routing.RegisterRoute("EditMetadataPage", typeof(EditMetadataPage));
        Routing.RegisterRoute("LyricsSearchPage", typeof(LyricsSearchPage));
        Routing.RegisterRoute("LyricsSyncPage", typeof(LyricsSyncPage));
        Routing.RegisterRoute("SettingsPage", typeof(SettingsPage));
        Routing.RegisterRoute("SourcesPage", typeof(SourcesPage));
        Routing.RegisterRoute("ProviderDetailPage", typeof(ProviderDetailPage));

        // Root screen: Desktop two-pane on Windows, Home list on Android
#if WINDOWS
        RootShellContent.ContentTemplate = new DataTemplate(() => services.GetRequiredService<DesktopMainPage>());
#else
        RootShellContent.ContentTemplate = new DataTemplate(() => services.GetRequiredService<HomePage>());
#endif
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();

        if (_checkedOnboarding) return;
        _checkedOnboarding = true;

        try
        {
            var settings = await _settingsService.LoadAsync();
            AppThemeHelper.Apply(AppThemeHelper.Resolve(settings.ThemePreference));
            if (!settings.OnboardingCompleted)
            {
                await GoToAsync("OnboardingPage");
            }
        }
        catch
        {
            // Keep main page usable even if settings read fails on first launch.
        }
    }
}
