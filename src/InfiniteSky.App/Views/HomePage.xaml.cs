using System.ComponentModel;
using InfiniteSky.App.ViewModels;
using InfiniteSky.Core.Models;

namespace InfiniteSky.App.Views;

public partial class HomePage : ContentPage
{
    private readonly HomeViewModel _viewModel;
    private Window? _subscribedWindow;
    private bool _isVmSubscribed;
    private CancellationTokenSource? _statusBannerCts;

    public HomePage(HomeViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = _viewModel;
        _viewModel.ScrollToTrackRequested += OnScrollToTrackRequested;
        _viewModel.StatusToastRequested += OnStatusToastRequested;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        SubscribeWindowResumed();
        if (!_isVmSubscribed)
        {
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
            _isVmSubscribed = true;
        }
        SyncRefreshIndicatorState();
        await _viewModel.InitializeAsync();
        SyncRefreshIndicatorState();
    }

    protected override void OnDisappearing()
    {
        if (_isVmSubscribed)
        {
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            _isVmSubscribed = false;
        }
        ClearDetachedRefreshIndicator();
        UnsubscribeWindowResumed();
        base.OnDisappearing();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(HomeViewModel.IsRefreshing) && !_viewModel.IsRefreshing)
        {
            SyncRefreshIndicatorState();
        }
    }

    private void SyncRefreshIndicatorState()
    {
        if (_viewModel.IsRefreshing)
            return;

        MainThread.BeginInvokeOnMainThread(() =>
        {
            if (_viewModel.IsRefreshing)
                return;

            HomeRefreshView.IsRefreshing = false;
#if ANDROID
            if (HomeRefreshView.Handler?.PlatformView is AndroidX.SwipeRefreshLayout.Widget.SwipeRefreshLayout swipeLayout)
            {
                swipeLayout.Refreshing = false;
                swipeLayout.ClearAnimation();
                swipeLayout.Post(() =>
                {
                    if (!_viewModel.IsRefreshing)
                    {
                        swipeLayout.Refreshing = false;
                        swipeLayout.ClearAnimation();
                    }
                });
            }
#endif
        });
    }

    private void ClearDetachedRefreshIndicator()
    {
#if ANDROID
        if (HomeRefreshView.Handler?.PlatformView is AndroidX.SwipeRefreshLayout.Widget.SwipeRefreshLayout swipeLayout)
        {
            if (!_viewModel.IsRefreshing)
                swipeLayout.Refreshing = false;
            swipeLayout.ClearAnimation();
        }
#endif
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

    private async void OnSwipeDeleteInvoked(object? sender, EventArgs e)
    {
        if (sender is not SwipeItemView { BindingContext: TrackItem track })
            return;

        var message = _viewModel.BuildDeleteConfirmationMessage(track);
        var confirmed = await DisplayAlertAsync(
            "Delete File Permanently?",
            message,
            "Delete",
            "Cancel");

        if (!confirmed)
            return;

        var result = await _viewModel.DeleteTrackAsync(track);
        if (!result.Success)
        {
            await DisplayAlertAsync(
                "Could Not Delete File",
                result.ErrorMessage ?? "Failed to delete file.",
                "OK");
        }
    }

    private void OnThemeCycled(object? sender, string toastLabel)
    {
        OnStatusToastRequested(sender, toastLabel);
    }

    private void OnStatusToastRequested(object? sender, string message)
    {
        if (string.IsNullOrWhiteSpace(message))
            return;

        MainThread.BeginInvokeOnMainThread(async () =>
        {
            if (_viewModel.IsBackgroundProcessing)
                return;

            _statusBannerCts?.Cancel();
            _statusBannerCts?.Dispose();
            _statusBannerCts = new CancellationTokenSource();
            var ct = _statusBannerCts.Token;

            _viewModel.StatusBannerText = message;
            try
            {
                await Task.Delay(3200, ct);
                if (!ct.IsCancellationRequested && _viewModel.StatusBannerText == message)
                {
                    _viewModel.StatusBannerText = string.Empty;
                }
            }
            catch (OperationCanceledException)
            {
                // Replaced by a newer status message.
            }
        });
    }
}
