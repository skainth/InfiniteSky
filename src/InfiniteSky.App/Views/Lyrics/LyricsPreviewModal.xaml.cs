using InfiniteSky.App.ViewModels.Lyrics;

namespace InfiniteSky.App.Views.Lyrics;

public partial class LyricsPreviewModal : ContentPage
{
    private readonly LyricsPreviewViewModel _viewModel;
    private bool _isProgrammaticScroll;

    public LyricsPreviewModal(LyricsPreviewViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = _viewModel;

        _viewModel.ScrollToActiveLineRequested += OnScrollToActiveLineRequested;
        _viewModel.CloseRequested += OnCloseRequested;
    }

    public void Initialize(LyricsPreviewRequest request)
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

    private async void OnScrubberDragCompleted(object? sender, EventArgs e)
    {
        await _viewModel.SeekToSecondsAsync(PreviewScrubber.Value);
    }

    private async void OnCloseRequested(object? sender, EventArgs e)
    {
        if (Navigation.ModalStack.Count > 0)
        {
            await Navigation.PopModalAsync(animated: true);
        }
    }
}
