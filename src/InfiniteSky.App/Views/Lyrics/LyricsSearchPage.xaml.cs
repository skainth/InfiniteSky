using InfiniteSky.App.ViewModels.Lyrics;
using InfiniteSky.Core.Interfaces;

namespace InfiniteSky.App.Views.Lyrics;

public partial class LyricsSearchPage : ContentPage
{
    private readonly LyricsSearchViewModel _viewModel;
    private readonly IServiceProvider? _serviceProvider;

    public LyricsSearchPage(LyricsSearchViewModel viewModel, IServiceProvider? serviceProvider = null)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _serviceProvider = serviceProvider;
        BindingContext = _viewModel;

        _viewModel.OpenPreviewModalRequested += OnOpenPreviewModalRequested;
        _viewModel.OpenSyncPageRequested += OnOpenSyncPageRequested;
        _viewModel.NavigationCloseRequested += OnNavigationCloseRequested;
    }

    public Task InitializeAsync(LyricsSearchRequest request) => _viewModel.InitializeAsync(request);

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _viewModel.OnAppearing();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _viewModel.OnDisappearing();
    }

    private async void OnScrubberDragCompleted(object? sender, EventArgs e)
    {
        await _viewModel.SeekToSecondsAsync(StickyScrubber.Value);
    }

    private async void OnOpenPreviewModalRequested(object? sender, LyricsPreviewRequest request)
    {
        var modal = ResolvePreviewModal();
        if (modal == null) return;

        modal.Initialize(request);
        await Navigation.PushModalAsync(modal, animated: true);
    }

    private async void OnOpenSyncPageRequested(object? sender, LyricsSyncRequest request)
    {
        // Ensure any open LyricsPreviewModal is popped before pushing LyricsSyncPage
        while (Navigation.ModalStack.Count > 0)
        {
            await Navigation.PopModalAsync(animated: false);
        }

        var syncPage = ResolveSyncPage();
        if (syncPage != null)
        {
            syncPage.Initialize(request);
            await Navigation.PushAsync(syncPage, animated: true);
            return;
        }

        if (Shell.Current != null)
        {
            await Shell.Current.GoToAsync(nameof(LyricsSyncPage), new Dictionary<string, object>
            {
                ["Request"] = request
            });
        }
    }

    private async void OnNavigationCloseRequested(object? sender, EventArgs e)
    {
        if (Navigation.NavigationStack.Count > 1)
        {
            await Navigation.PopAsync(animated: true);
        }
        else if (Shell.Current != null)
        {
            await Shell.Current.GoToAsync("..");
        }
    }

    private LyricsPreviewModal? ResolvePreviewModal()
    {
        var provider = _serviceProvider ?? Handler?.MauiContext?.Services;
        if (provider == null) return null;

        var modal = provider.GetService<LyricsPreviewModal>();
        if (modal != null) return modal;

        var vm = provider.GetService<LyricsPreviewViewModel>();
        if (vm != null) return new LyricsPreviewModal(vm);

        var parser = provider.GetService<ILrcParser>();
        var playback = provider.GetService<IAudioPlaybackService>();
        if (parser != null && playback != null)
        {
            return new LyricsPreviewModal(new LyricsPreviewViewModel(parser, playback));
        }

        return null;
    }

    private LyricsSyncPage? ResolveSyncPage()
    {
        var provider = _serviceProvider ?? Handler?.MauiContext?.Services;
        if (provider == null) return null;

        var page = provider.GetService<LyricsSyncPage>();
        if (page != null) return page;

        var vm = provider.GetService<LyricsSyncViewModel>();
        if (vm != null) return new LyricsSyncPage(vm);

        var parser = provider.GetService<ILrcParser>();
        var playback = provider.GetService<IAudioPlaybackService>();
        if (parser != null && playback != null)
        {
            return new LyricsSyncPage(new LyricsSyncViewModel(parser, playback));
        }

        return null;
    }
}
