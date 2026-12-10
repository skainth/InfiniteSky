using InfiniteSky.App.ViewModels.Lyrics;

namespace InfiniteSky.App.Views.Lyrics;

public partial class LyricsSyncPage : ContentPage
{
    private readonly LyricsSyncViewModel _viewModel;
    private bool _isProgrammaticScroll;
    private bool _isUpdatingSlider;

    public LyricsSyncPage(LyricsSyncViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = _viewModel;

        _viewModel.ScrollToActiveLineRequested += OnScrollToActiveLineRequested;
        _viewModel.NavigationCloseRequested += OnNavigationCloseRequested;
    }

    public void Initialize(LyricsSyncRequest request)
    {
        _viewModel.Initialize(request);
    }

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

    private async void OnScrubberDragCompleted(object? sender, EventArgs e)
    {
        await _viewModel.SeekToSecondsAsync(TopScrubber.Value);
    }

    private void OnOffsetSliderValueChanged(object? sender, ValueChangedEventArgs e)
    {
        if (_isUpdatingSlider) return;

        double snapped = Math.Round(e.NewValue / LyricsSyncViewModel.SliderTickMs) * LyricsSyncViewModel.SliderTickMs;
        if (Math.Abs(snapped - _viewModel.OffsetMs) >= LyricsSyncViewModel.SliderTickMs ||
            Math.Abs(snapped - _viewModel.SliderValue) >= 1)
        {
            _isUpdatingSlider = true;
            try
            {
                _viewModel.ApplySliderValueFromUser(snapped);
                if (Math.Abs(OffsetSlider.Value - snapped) > 0.5)
                {
                    OffsetSlider.Value = snapped;
                }
            }
            finally
            {
                _isUpdatingSlider = false;
            }
        }
    }

    private void OnOffsetSliderDragCompleted(object? sender, EventArgs e)
    {
        _isUpdatingSlider = true;
        try
        {
            double snapped = Math.Round(OffsetSlider.Value / LyricsSyncViewModel.SliderTickMs) * LyricsSyncViewModel.SliderTickMs;
            OffsetSlider.Value = snapped;
            _viewModel.ApplySliderValueFromUser(snapped);
        }
        finally
        {
            _isUpdatingSlider = false;
        }
    }

    private void OnCustomOffsetTextChanged(object? sender, TextChangedEventArgs e)
    {
        _viewModel.ApplyCustomOffsetText(e.NewTextValue);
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
}
