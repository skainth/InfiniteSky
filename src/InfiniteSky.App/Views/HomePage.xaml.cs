using InfiniteSky.App.ViewModels;
using InfiniteSky.Core.Models;

namespace InfiniteSky.App.Views;

public partial class HomePage : ContentPage
{
    private readonly HomeViewModel _viewModel;
    private Window? _subscribedWindow;

    public HomePage(HomeViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = _viewModel;
        _viewModel.ScrollToTrackRequested += OnScrollToTrackRequested;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        SubscribeWindowResumed();
        await _viewModel.InitializeAsync();
    }

    protected override void OnDisappearing()
    {
        UnsubscribeWindowResumed();
        base.OnDisappearing();
    }

    private void SubscribeWindowResumed()
    {
        var window = Window;
        if (window == null || ReferenceEquals(_subscribedWindow, window))
            return;

        UnsubscribeWindowResumed();
        _subscribedWindow = window;
        _subscribedWindow.Resumed += OnWindowResumed;
    }

    private void UnsubscribeWindowResumed()
    {
        if (_subscribedWindow != null)
        {
            _subscribedWindow.Resumed -= OnWindowResumed;
            _subscribedWindow = null;
        }
    }

    private void OnWindowResumed(object? sender, EventArgs e)
    {
        if (!_viewModel.HasAccessLostFolders)
            return;

        MainThread.BeginInvokeOnMainThread(async () =>
        {
            try
            {
                await _viewModel.RefreshAccessLostFoldersOnResumeAsync();
            }
            catch
            {
                // Ignore transient resume refresh errors.
            }
        });
    }

    private void OnScrollToTrackRequested(object? sender, TrackItem track)
    {
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            await Task.Delay(50);
            try
            {
                if (_viewModel.Tracks.Contains(track))
                {
                    HomeTracksCollection.ScrollTo(track, position: ScrollToPosition.Center, animate: true);
                }
            }
            catch
            {
                // Ignore transient scroll failures if list is still laying out.
            }
        });
    }
}
