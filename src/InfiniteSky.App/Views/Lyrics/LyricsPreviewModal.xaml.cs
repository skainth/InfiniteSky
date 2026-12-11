using System.ComponentModel;
using InfiniteSky.App.ViewModels.Lyrics;

namespace InfiniteSky.App.Views.Lyrics;

public partial class LyricsPreviewModal : ContentPage
{
    private readonly LyricsPreviewViewModel _viewModel;
    private bool _isProgrammaticScroll;
    private bool _isUpdatingScrubber;
    private bool _isDraggingScrubber;

    public LyricsPreviewModal(LyricsPreviewViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = _viewModel;

        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        _viewModel.ScrollToActiveLineRequested += OnScrollToActiveLineRequested;
        _viewModel.CloseRequested += OnCloseRequested;
    }

    public void Initialize(LyricsPreviewRequest request)
    {
        _viewModel.Initialize(request);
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
        if (e.Key == Windows.System.VirtualKey.Escape)
        {
            e.Handled = true;
            _viewModel.CloseCommand.Execute(null);
        }
        else if (e.Key == Windows.System.VirtualKey.Space)
        {
            e.Handled = true;
            await _viewModel.TogglePlayPauseCommand.ExecuteAsync(null);
        }
    }
#endif

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _viewModel.OnDisappearing();
    }

    private void OnScrollToActiveLineRequested(object? sender, int index)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            if (index < 0 || index >= _viewModel.Lines.Count)
                return;

            _isProgrammaticScroll = true;
            try
            {
                PreviewLinesCollection.ScrollTo(index, position: ScrollToPosition.Center, animate: true);
            }
            finally
            {
                _isProgrammaticScroll = false;
            }
        });
    }

    private void OnLinesScrolled(object? sender, ItemsViewScrolledEventArgs e)
    {
        if (_isProgrammaticScroll) return;
        if (Math.Abs(e.VerticalDelta) > 2)
        {
            _viewModel.NotifyUserManualScroll();
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LyricsPreviewViewModel.PlaybackPositionSeconds) ||
            e.PropertyName == nameof(LyricsPreviewViewModel.PlaybackDurationSeconds))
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
                if (Math.Abs(PreviewScrubber.Maximum - max) > 0.5)
                    PreviewScrubber.Maximum = max;
                PreviewScrubber.Value = Math.Clamp(_viewModel.PlaybackPositionSeconds, 0, max);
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
        await _viewModel.SeekToSecondsAsync(PreviewScrubber.Value);
    }

    private async void OnScrubberValueChanged(object? sender, ValueChangedEventArgs e)
    {
        if (_isUpdatingScrubber || _isDraggingScrubber) return;
        if (Math.Abs(e.NewValue - _viewModel.PlaybackPositionSeconds) >= 0.75)
        {
            await _viewModel.SeekToSecondsAsync(e.NewValue);
        }
    }

    private async void OnCloseRequested(object? sender, EventArgs e)
    {
        if (Navigation.ModalStack.Count > 0)
        {
            await Navigation.PopModalAsync(animated: true);
        }
    }
}
