using System.ComponentModel;
using InfiniteSky.App.ViewModels.Lyrics;
using InfiniteSky.Core.Interfaces;

namespace InfiniteSky.App.Views.Lyrics;

public partial class LyricsSearchPage : ContentPage
{
    private readonly LyricsSearchViewModel _viewModel;
    private readonly IServiceProvider? _serviceProvider;
    private bool _isUpdatingScrubber;
    private bool _isDraggingScrubber;

    public LyricsSearchPage(LyricsSearchViewModel viewModel, IServiceProvider? serviceProvider = null)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _serviceProvider = serviceProvider;
        BindingContext = _viewModel;

        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        _viewModel.OpenPreviewModalRequested += OnOpenPreviewModalRequested;
        _viewModel.OpenSyncPageRequested += OnOpenSyncPageRequested;
        _viewModel.NavigationCloseRequested += OnNavigationCloseRequested;
    }

    public async Task InitializeAsync(LyricsSearchRequest request)
    {
        await _viewModel.InitializeAsync(request);
        SyncScrubberFromViewModel();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _viewModel.OnAppearing();
        SyncScrubberFromViewModel();
#if WINDOWS
        AttachWindowsKeyboardHandler();
#endif
    }

    private void OnInsertTimestampClicked(object? sender, EventArgs e)
    {
        var nextCursor = _viewModel.InsertTimestampAtCursor(LyricsEditor.CursorPosition);
        LyricsEditor.Focus();
        LyricsEditor.CursorPosition = Math.Clamp(nextCursor, 0, LyricsEditor.Text?.Length ?? 0);
    }

#if WINDOWS
    private bool _windowsKeyHooked;

    private void AttachWindowsKeyboardHandler()
    {
        if (_windowsKeyHooked) return;
        if (Handler?.PlatformView is Microsoft.UI.Xaml.UIElement uiElement)
        {
            uiElement.PreviewKeyDown += OnWindowsPreviewKeyDown;
            _windowsKeyHooked = true;
        }
    }

    private async void OnWindowsPreviewKeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        var ctrlDown = Microsoft.UI.Input.InputKeyboardSource
            .GetKeyStateForCurrentThread(Windows.System.VirtualKey.Control)
            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

        if (ctrlDown && e.Key == Windows.System.VirtualKey.F && _viewModel.IsSearchTabSelected)
        {
            e.Handled = true;
            LyricsSearchEntry.Focus();
            return;
        }

        if (e.Key == Windows.System.VirtualKey.Space)
        {
            var focused = Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(
                (sender as Microsoft.UI.Xaml.UIElement)?.XamlRoot);
            if (focused is not Microsoft.UI.Xaml.Controls.TextBox &&
                focused is not Microsoft.UI.Xaml.Controls.RichEditBox &&
                focused is not Microsoft.UI.Xaml.Controls.AutoSuggestBox)
            {
                e.Handled = true;
                await _viewModel.TogglePlayPauseCommand.ExecuteAsync(null);
            }
        }
    }
#endif

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _viewModel.OnDisappearing();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LyricsSearchViewModel.PlaybackPositionSeconds) ||
            e.PropertyName == nameof(LyricsSearchViewModel.PlaybackDurationSeconds))
        {
            if (!_isDraggingScrubber)
            {
                SyncScrubberFromViewModel();
            }
        }
    }

    private void SyncScrubberFromViewModel()
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            _isUpdatingScrubber = true;
            try
            {
                var max = Math.Max(1.0, _viewModel.PlaybackDurationSeconds);
                if (Math.Abs(StickyScrubber.Maximum - max) > 0.5)
                    StickyScrubber.Maximum = max;
                StickyScrubber.Value = Math.Clamp(_viewModel.PlaybackPositionSeconds, 0, max);
            }
            finally
            {
                _isUpdatingScrubber = false;
            }
        });
    }

    private void OnScrubberDragStarted(object? sender, EventArgs e)
    {
        _isDraggingScrubber = true;
    }

    private async void OnScrubberDragCompleted(object? sender, EventArgs e)
    {
        _isDraggingScrubber = false;
        await _viewModel.SeekToSecondsAsync(StickyScrubber.Value);
    }

    private async void OnScrubberValueChanged(object? sender, ValueChangedEventArgs e)
    {
        if (_isUpdatingScrubber || _isDraggingScrubber) return;
        if (Math.Abs(e.NewValue - _viewModel.PlaybackPositionSeconds) >= 0.75)
        {
            await _viewModel.SeekToSecondsAsync(e.NewValue);
        }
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
