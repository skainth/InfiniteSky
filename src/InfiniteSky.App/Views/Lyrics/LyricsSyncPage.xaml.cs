using System.ComponentModel;
using InfiniteSky.App.ViewModels.Lyrics;

namespace InfiniteSky.App.Views.Lyrics;

public partial class LyricsSyncPage : ContentPage
{
    private readonly LyricsSyncViewModel _viewModel;
    private bool _isProgrammaticScroll;
    private bool _isUpdatingOffsetSlider;
    private bool _isDraggingOffsetSlider;
    private bool _isUpdatingScrubber;
    private bool _isDraggingScrubber;
    private bool? _isCompactLayout;

    public LyricsSyncPage(LyricsSyncViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = _viewModel;

        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        _viewModel.ScrollToActiveLineRequested += OnScrollToActiveLineRequested;
        _viewModel.NavigationCloseRequested += OnNavigationCloseRequested;
        _viewModel.NavigateHomeRequested += OnNavigateHomeRequested;
    }

    public void Initialize(LyricsSyncRequest request)
    {
        _viewModel.Initialize(request);
        SyncSlidersFromViewModel();
    }

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        if (width <= 0) return;

        bool compact = width < 860;
        if (_isCompactLayout == compact) return;
        _isCompactLayout = compact;

        ApplyResponsiveLayout(compact);
    }

    private void ApplyResponsiveLayout(bool compact)
    {
        if (compact)
        {
            WorkspaceGrid.Padding = new Thickness(10, 8, 10, 10);
            SyncControlsCard.Padding = new Thickness(12, 10);
            WorkspaceGrid.ColumnDefinitions = new ColumnDefinitionCollection { new ColumnDefinition(GridLength.Star) };
            WorkspaceGrid.RowDefinitions = new RowDefinitionCollection { new RowDefinition(GridLength.Star), new RowDefinition(GridLength.Auto) };
            Grid.SetRow(LyricsPreviewCard, 0);
            Grid.SetColumn(LyricsPreviewCard, 0);
            Grid.SetRow(SyncControlsCard, 1);
            Grid.SetColumn(SyncControlsCard, 0);
        }
        else
        {
            WorkspaceGrid.Padding = new Thickness(16, 10, 16, 14);
            SyncControlsCard.Padding = new Thickness(16, 14);
            WorkspaceGrid.ColumnDefinitions = new ColumnDefinitionCollection { new ColumnDefinition(GridLength.Star), new ColumnDefinition(new GridLength(420)) };
            WorkspaceGrid.RowDefinitions = new RowDefinitionCollection { new RowDefinition(GridLength.Star) };
            Grid.SetRow(LyricsPreviewCard, 0);
            Grid.SetColumn(LyricsPreviewCard, 0);
            Grid.SetRow(SyncControlsCard, 0);
            Grid.SetColumn(SyncControlsCard, 1);
        }
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _viewModel.OnAppearing();
        SyncSlidersFromViewModel();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _viewModel.OnDisappearing();
    }

    protected override bool OnBackButtonPressed()
    {
        if (_viewModel.HasUnsavedSyncChanges)
        {
            MainThread.BeginInvokeOnMainThread(async () =>
            {
                if (_viewModel.CancelCommand.CanExecute(null))
                {
                    await _viewModel.CancelCommand.ExecuteAsync(null);
                }
            });
            return true;
        }

        return base.OnBackButtonPressed();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LyricsSyncViewModel.SliderValue))
        {
            if (!_isDraggingOffsetSlider)
            {
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    _isUpdatingOffsetSlider = true;
                    try
                    {
                        var target = Math.Clamp(_viewModel.SliderValue, OffsetSlider.Minimum, OffsetSlider.Maximum);
                        if (Math.Abs(OffsetSlider.Value - target) > 0.5)
                            OffsetSlider.Value = target;
                    }
                    finally
                    {
                        _isUpdatingOffsetSlider = false;
                    }
                });
            }
        }
        else if (e.PropertyName == nameof(LyricsSyncViewModel.PlaybackPositionSeconds) ||
                 e.PropertyName == nameof(LyricsSyncViewModel.PlaybackDurationSeconds))
        {
            if (!_isDraggingScrubber)
            {
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    _isUpdatingScrubber = true;
                    try
                    {
                        var max = Math.Max(1.0, _viewModel.PlaybackDurationSeconds);
                        if (Math.Abs(TopScrubber.Maximum - max) > 0.5)
                            TopScrubber.Maximum = max;
                        TopScrubber.Value = Math.Clamp(_viewModel.PlaybackPositionSeconds, 0, max);
                    }
                    finally
                    {
                        _isUpdatingScrubber = false;
                    }
                });
            }
        }
    }

    private void SyncSlidersFromViewModel()
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            _isUpdatingOffsetSlider = true;
            try
            {
                OffsetSlider.Value = Math.Clamp(_viewModel.SliderValue, OffsetSlider.Minimum, OffsetSlider.Maximum);
            }
            finally
            {
                _isUpdatingOffsetSlider = false;
            }

            _isUpdatingScrubber = true;
            try
            {
                var max = Math.Max(1.0, _viewModel.PlaybackDurationSeconds);
                TopScrubber.Maximum = max;
                TopScrubber.Value = Math.Clamp(_viewModel.PlaybackPositionSeconds, 0, max);
            }
            finally
            {
                _isUpdatingScrubber = false;
            }
        });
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
                SyncLinesCollection.ScrollTo(index, position: ScrollToPosition.Center, animate: true);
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

    private void OnScrubberDragStarted(object? sender, EventArgs e)
    {
        _isDraggingScrubber = true;
    }

    private async void OnScrubberDragCompleted(object? sender, EventArgs e)
    {
        _isDraggingScrubber = false;
        await _viewModel.SeekToSecondsAsync(TopScrubber.Value);
    }

    private async void OnScrubberValueChanged(object? sender, ValueChangedEventArgs e)
    {
        if (_isUpdatingScrubber || _isDraggingScrubber) return;
        if (Math.Abs(e.NewValue - _viewModel.PlaybackPositionSeconds) >= 0.75)
        {
            await _viewModel.SeekToSecondsAsync(e.NewValue);
        }
    }

    private void OnOffsetSliderDragStarted(object? sender, EventArgs e)
    {
        _isDraggingOffsetSlider = true;
    }

    private void OnOffsetSliderValueChanged(object? sender, ValueChangedEventArgs e)
    {
        if (_isUpdatingOffsetSlider) return;

        double snapped = Math.Round(e.NewValue / LyricsSyncViewModel.SliderTickMs) * LyricsSyncViewModel.SliderTickMs;
        snapped = Math.Clamp(snapped, LyricsSyncViewModel.SliderMinMs, LyricsSyncViewModel.SliderMaxMs);

        if ((int)snapped != _viewModel.OffsetMs)
        {
            _isUpdatingOffsetSlider = true;
            try
            {
                _viewModel.ApplySliderValueFromUser(snapped);
                if (!_isDraggingOffsetSlider && Math.Abs(OffsetSlider.Value - snapped) > 0.5)
                {
                    OffsetSlider.Value = snapped;
                }
            }
            finally
            {
                _isUpdatingOffsetSlider = false;
            }
        }
    }

    private void OnOffsetSliderDragCompleted(object? sender, EventArgs e)
    {
        _isDraggingOffsetSlider = false;
        _isUpdatingOffsetSlider = true;
        try
        {
            double snapped = Math.Round(OffsetSlider.Value / LyricsSyncViewModel.SliderTickMs) * LyricsSyncViewModel.SliderTickMs;
            snapped = Math.Clamp(snapped, LyricsSyncViewModel.SliderMinMs, LyricsSyncViewModel.SliderMaxMs);
            OffsetSlider.Value = snapped;
            _viewModel.ApplySliderValueFromUser(snapped);
        }
        finally
        {
            _isUpdatingOffsetSlider = false;
        }
    }

    private void OnCustomOffsetCompleted(object? sender, EventArgs e)
    {
        _viewModel.ApplyCustomOffsetText(CustomOffsetEntry.Text);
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

    private async void OnNavigateHomeRequested(object? sender, EventArgs e)
    {
        if (Shell.Current != null)
        {
            await Shell.Current.GoToAsync("//MainPage");
        }
        else if (Navigation.NavigationStack.Count > 1)
        {
            await Navigation.PopToRootAsync(animated: true);
        }
    }
}
