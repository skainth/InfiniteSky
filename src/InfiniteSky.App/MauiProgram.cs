using CommunityToolkit.Maui;
using InfiniteSky.App.Services;
using InfiniteSky.App.ViewModels;
using InfiniteSky.App.ViewModels.Lyrics;
using InfiniteSky.App.Views;
using InfiniteSky.App.Views.Lyrics;
using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Services.Lyrics;
using InfiniteSky.Core.Services.Providers;
using InfiniteSky.Core.Services.Quality;
using InfiniteSky.Core.Services.Scanner;
using InfiniteSky.Core.Services.Tagging;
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
            .UseMauiCommunityToolkitMediaElement(isAndroidForegroundServiceEnabled: false)
            .ConfigureMauiHandlers(handlers =>
            {
                handlers.AddHandler<Views.Controls.GenreAutoCompleteView, Handlers.GenreAutoCompleteHandler>();
            });

#if DEBUG
        builder.Logging.AddDebug();
#endif

        RegisterCoreServices(builder.Services);
        RegisterPlatformServices(builder.Services);
        RegisterViewModelsAndPages(builder.Services);

#if WINDOWS
        Platforms.Windows.WindowsScrollWheelFix.Apply();
#elif ANDROID
        Microsoft.Maui.Handlers.EntryHandler.Mapper.AppendToMapping("BorderlessInlineEntry", (handler, view) =>
        {
            if (view is Entry { StyleId: "BorderlessInline" })
            {
                handler.PlatformView.Background = null;
                handler.PlatformView.BackgroundTintList = Android.Content.Res.ColorStateList.ValueOf(Android.Graphics.Color.Transparent);
                handler.PlatformView.SetPadding(0, 6, 0, 6);
            }
        });
#endif

        return builder.Build();
    }

    private static void RegisterCoreServices(IServiceCollection services)
    {
        // SQLite databases stored in MAUI AppDataDirectory
        services.AddSingleton(_ => new LibraryDatabase(Path.Combine(FileSystem.AppDataDirectory, "infinitesky.db3")));
        services.AddSingleton(_ => new LyricsCacheStore(Path.Combine(FileSystem.AppDataDirectory, "lyrics_cache.db3")));

        // Settings, Quality Analyzer, Scanner & Smart Folder Rules
        services.AddSingleton<ISecureKeyStore, MauiSecureKeyStore>();
        services.AddSingleton<ISmartFolderRuleEvaluator, SmartFolderRuleEvaluator>();
        services.AddSingleton<ISettingsService, SettingsService>();
        services.AddSingleton<IAudioQualityAnalyzer, SpectralQualityAnalyzer>();
        services.AddSingleton<ILibraryScanner, LibraryScannerService>();

        // Tagging, Image Resize, Filename Sanitizer & Safe Write Protocol
        services.AddSingleton<IImageResizeService, SkiaImageResizeService>();
        services.AddSingleton<IFileNameService, FileNameSanitizerService>();
        services.AddSingleton<ITagService, TagLibTagService>();
        services.AddSingleton<IFileWriteService, SafeFileWriteService>();

        // LRC Parser
        services.AddSingleton<ILrcParser, LrcParserService>();

        // HTTP & Online Providers (Metadata, Lyrics, Album Art)
        services.AddSingleton<RateLimitedHttpHelper>(sp =>
            new RateLimitedHttpHelper(sp.GetService<ISettingsService>()));

        // Metadata + Album Art shared singletons (Deezer, iTunes, Discogs, Last.fm serve both roles)
        services.AddSingleton<MusicBrainzMetadataProvider>();
        services.AddSingleton<AcoustIdMetadataProvider>();
        services.AddSingleton<DeezerAlbumArtProvider>();
        services.AddSingleton<ItunesAlbumArtProvider>();
        services.AddSingleton<DiscogsProvider>();
        services.AddSingleton<LastFmProvider>();

        services.AddSingleton<IMetadataProvider>(sp => sp.GetRequiredService<MusicBrainzMetadataProvider>());
        services.AddSingleton<IMetadataProvider>(sp => sp.GetRequiredService<AcoustIdMetadataProvider>());
        services.AddSingleton<IMetadataProvider>(sp => sp.GetRequiredService<DeezerAlbumArtProvider>());
        services.AddSingleton<IMetadataProvider>(sp => sp.GetRequiredService<ItunesAlbumArtProvider>());
        services.AddSingleton<IMetadataProvider>(sp => sp.GetRequiredService<DiscogsProvider>());
        services.AddSingleton<IMetadataProvider>(sp => sp.GetRequiredService<LastFmProvider>());
        services.AddSingleton<IMetadataAggregator, MetadataAggregatorService>();

        services.AddSingleton<ILyricsProvider, LrcLibLyricsProvider>();
        services.AddSingleton<ILyricsProvider, MusixmatchLyricsProvider>();
        services.AddSingleton<ILyricsAggregator, LyricsAggregatorService>();

        services.AddSingleton<IAlbumArtProvider, CoverArtArchiveProvider>();
        services.AddSingleton<IAlbumArtProvider>(sp => sp.GetRequiredService<DeezerAlbumArtProvider>());
        services.AddSingleton<IAlbumArtProvider>(sp => sp.GetRequiredService<ItunesAlbumArtProvider>());
        services.AddSingleton<IAlbumArtProvider>(sp => sp.GetRequiredService<DiscogsProvider>());
        services.AddSingleton<IAlbumArtProvider>(sp => sp.GetRequiredService<LastFmProvider>());
    }

    private static void RegisterPlatformServices(IServiceCollection services)
    {
        services.AddSingleton<IAudioPlaybackService, MediaElementPlaybackService>();
        services.AddSingleton<ArtworkVisualService>();
        services.AddSingleton<TrackPreloadService>();

#if ANDROID
        services.AddSingleton<IPlatformFolderService, Platforms.Android.AndroidPlatformFolderService>();
        services.AddSingleton<IFingerprintService, Platforms.Android.AndroidFingerprintService>();
        services.AddSingleton<IAudioPcmDecoder, Platforms.Android.AndroidAudioPcmDecoder>();
#elif WINDOWS
        services.AddSingleton<IPlatformFolderService, Platforms.Windows.WindowsPlatformFolderService>();
        services.AddSingleton<IFingerprintService, Platforms.Windows.WindowsFingerprintService>();
        services.AddSingleton<IAudioPcmDecoder, Platforms.Windows.WindowsAudioPcmDecoder>();
#endif
    }

    private static void RegisterViewModelsAndPages(IServiceCollection services)
    {
        // ViewModels
        services.AddTransient<HomeViewModel>();
        services.AddTransient<FileDetailsViewModel>();
        services.AddTransient<TrackIdentificationViewModel>();
        services.AddTransient<EditMetadataViewModel>();
        services.AddTransient<SourcesInspectorViewModel>();
        services.AddTransient<LyricsSearchViewModel>();
        services.AddTransient<LyricsPreviewViewModel>();
        services.AddTransient<LyricsSyncViewModel>();
        services.AddTransient<SettingsViewModel>();
        services.AddTransient<SourcesViewModel>();
        services.AddTransient<ProviderDetailViewModel>();
        services.AddTransient<OnboardingViewModel>();

        // Pages
        services.AddTransient<HomePage>();
        services.AddTransient<DesktopMainPage>();
        services.AddTransient<FileDetailsPage>();
        services.AddTransient<TrackIdentificationPage>();
        services.AddTransient<EditMetadataPage>();
        services.AddTransient<LyricsSearchPage>();
        services.AddTransient<LyricsPreviewModal>();
        services.AddTransient<LyricsSyncPage>();
        services.AddTransient<SettingsPage>();
        services.AddTransient<SourcesPage>();
        services.AddTransient<ProviderDetailPage>();
        services.AddTransient<OnboardingPage>();

        services.AddSingleton<AppShell>();
    }
}
