using CommunityToolkit.Maui;
using Microsoft.Extensions.Logging;

namespace InfiniteSky.App;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder
            .UseMauiApp<App>()
            .UseMauiCommunityToolkit()
            .UseMauiCommunityToolkitMediaElement(isAndroidForegroundServiceEnabled: false);

#if DEBUG
        builder.Logging.AddDebug();
#endif

        // Services, ViewModels, and Pages are registered here in Phase 3 integration.
        return builder.Build();
    }
}
