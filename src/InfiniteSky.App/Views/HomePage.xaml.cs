using InfiniteSky.App.ViewModels;
using InfiniteSky.Core.Models;

namespace InfiniteSky.App.Views;

public partial class HomePage : ContentPage
{
    private readonly HomeViewModel _viewModel;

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
        await _viewModel.InitializeAsync();
    }

    private void OnScrollToTrackRequested(object? sender, TrackItem track)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            try
            {
                HomeTracksCollection.ScrollTo(track, position: ScrollToPosition.Center, animate: true);
            }
            catch
            {
                // Ignore transient scroll failures if list is still laying out.
            }
        });
    }
}
