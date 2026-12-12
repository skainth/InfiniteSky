using InfiniteSky.App.ViewModels;
using InfiniteSky.App.Views.Controls;

namespace InfiniteSky.App.Views;

public partial class EditMetadataPage : ContentPage
{
    private readonly EditMetadataViewModel _viewModel;
    private Window? _attachedWindow;
#if ANDROID
    private Android.Views.View? _decorView;
#endif

    public EditMetadataPage(EditMetadataViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = _viewModel;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        AttachWindowClipboardRefresh();
        _ = _viewModel.RefreshClipboardImageStateAsync();
#if ANDROID
        AttachAndroidKeyboardListener();
#endif
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        DetachWindowClipboardRefresh();
#if ANDROID
        DetachAndroidKeyboardListener();
#endif
    }

    private void AttachWindowClipboardRefresh()
    {
        var window = this.Window ?? Application.Current?.Windows.FirstOrDefault();
        if (window == null || ReferenceEquals(_attachedWindow, window))
            return;

        DetachWindowClipboardRefresh();
        _attachedWindow = window;
        _attachedWindow.Resumed += OnWindowClipboardRefresh;
        _attachedWindow.Activated += OnWindowClipboardRefresh;
    }

    private void DetachWindowClipboardRefresh()
    {
        if (_attachedWindow != null)
        {
            _attachedWindow.Resumed -= OnWindowClipboardRefresh;
            _attachedWindow.Activated -= OnWindowClipboardRefresh;
            _attachedWindow = null;
        }
    }

    private void OnWindowClipboardRefresh(object? sender, EventArgs e)
    {
        _ = _viewModel.RefreshClipboardImageStateAsync();
    }

    protected override bool OnBackButtonPressed()
    {
        if (_viewModel.HasUnsavedChanges)
        {
            MainThread.BeginInvokeOnMainThread(async () =>
            {
                var discard = await _viewModel.ConfirmDiscardIfDirtyAsync();
                if (discard)
                {
                    _viewModel.HasUnsavedChanges = false;
                    await Shell.Current.GoToAsync("..");
                }
            });
            return true;
        }

        return base.OnBackButtonPressed();
    }

    private async void OnOpenLightboxClicked(object? sender, EventArgs e)
    {
        if (_viewModel.ArtCandidates.Count == 0)
            return;

        int initialIndex = 0;
        if (sender is Button btn && btn.CommandParameter is ArtCandidateDisplayItem clicked)
        {
            var idx = _viewModel.ArtCandidates.IndexOf(clicked);
            if (idx >= 0) initialIndex = idx;
        }

        var candidates = _viewModel.ArtCandidates.Select(i => i.Candidate).ToList();
        await Navigation.PushModalAsync(new AlbumArtLightboxPage(
            candidates,
            initialIndex,
            selected =>
            {
                var match = _viewModel.ArtCandidates.FirstOrDefault(i => i.Candidate.Id == selected.Id);
                if (match != null)
                {
                    _viewModel.SelectArtCandidate(match);
                }
            }));
    }

#if ANDROID
    private void AttachAndroidKeyboardListener()
    {
        var activity = Microsoft.Maui.ApplicationModel.Platform.CurrentActivity;
        _decorView = activity?.Window?.DecorView;
        if (_decorView?.ViewTreeObserver != null)
        {
            _decorView.ViewTreeObserver.GlobalLayout += OnAndroidGlobalLayout;
        }
    }

    private void DetachAndroidKeyboardListener()
    {
        if (_decorView?.ViewTreeObserver != null && _decorView.ViewTreeObserver.IsAlive)
        {
            _decorView.ViewTreeObserver.GlobalLayout -= OnAndroidGlobalLayout;
        }
        _decorView = null;
    }

    private void OnAndroidGlobalLayout(object? sender, EventArgs e)
    {
        if (_decorView == null) return;
        var insets = AndroidX.Core.View.ViewCompat.GetRootWindowInsets(_decorView);
        bool imeVisible = insets?.IsVisible(AndroidX.Core.View.WindowInsetsCompat.Type.Ime()) ?? false;
        _viewModel.IsBottomBarVisible = !imeVisible;
    }
#endif
}
