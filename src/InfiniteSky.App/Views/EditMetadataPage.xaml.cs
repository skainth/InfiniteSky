using System.ComponentModel;
using InfiniteSky.App.ViewModels;
using InfiniteSky.App.Views.Controls;

namespace InfiniteSky.App.Views;

public partial class EditMetadataPage : ContentPage
{
    private enum SheetDetent
    {
        Collapsed,
        Half,
        Full
    }

    private const string SheetHeightAnimationName = "SheetDetentAnim";
    private readonly EditMetadataViewModel _viewModel;
    private readonly SourcesInspectorViewModel _sourcesViewModel;
    private Window? _attachedWindow;
    private SheetDetent _sheetDetent = SheetDetent.Collapsed;
    private double _lastAllocatedHeight;
    private double _lastHandlePanY;
    private MobileSourcesSheetBodyView? _sheetBodyView;
    private MobileSpecsDetailsView? _specsDetailsView;
    private bool _isVmSubscribed;
    private CancellationTokenSource? _toastCts;

#if ANDROID
    private Android.Views.View? _decorView;
#endif

    public EditMetadataPage(
        EditMetadataViewModel viewModel,
        SourcesInspectorViewModel sourcesViewModel)
    {
        InitializeComponent();
        try
        {
            var display = DeviceDisplay.Current.MainDisplayInfo;
            if (display.Density > 0 && display.Width > 0)
            {
                var dpWidth = display.Width / display.Density;
                var initialArtSize = Math.Clamp(Math.Round(dpWidth * 0.70), 180, 340);
                HeroArtFrame.WidthRequest = initialArtSize;
                HeroArtFrame.HeightRequest = initialArtSize;
                HeroArtBannerGrid.HeightRequest = initialArtSize + 20;
            }
        }
        catch
        {
            // Keep XAML default size if display metrics are unavailable.
        }

        _viewModel = viewModel;
        _sourcesViewModel = sourcesViewModel;

        // Prototype B (Android): Always-Visible Editor + persistent 3-detent peeking bottom Sources sheet.
        _viewModel.IsInlineDesktopMode = true;
        BindingContext = _viewModel;
        PeekingSourcesSheet.BindingContext = _sourcesViewModel;
        _sourcesViewModel.AttachEditor(_viewModel);

        _viewModel.FileLoaded += OnFileLoaded;
        _viewModel.InlineSearchRequested += OnInlineSearchRequested;
        _viewModel.InlineOpenArtRequested += OnInlineOpenArtRequested;
        _viewModel.InlineOpenLyricsRequested += OnInlineOpenLyricsRequested;
        _viewModel.ToastRequested += OnToastRequested;

        _sourcesViewModel.PropertyChanged += OnSourcesPropertyChanged;
        _sourcesViewModel.ScrollSyncLineRequested += OnScrollSyncLineRequested;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (!_isVmSubscribed)
        {
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
            _isVmSubscribed = true;
        }
        if (_viewModel.IsTechDetailsExpanded)
        {
            EnsureSpecsDetailsLoaded();
        }
        _sourcesViewModel.OnAppearing();
        AttachWindowClipboardRefresh();
#if !ANDROID
        _ = _viewModel.RefreshClipboardImageStateAsync();
#else
        AttachAndroidKeyboardListener();
#endif
    }

    protected override void OnNavigatedTo(NavigatedToEventArgs args)
    {
        base.OnNavigatedTo(args);
        _ = _viewModel.BeginPendingLoadAsync();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        if (_isVmSubscribed)
        {
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            _isVmSubscribed = false;
        }
        _sourcesViewModel.OnDisappearing();
        DetachWindowClipboardRefresh();
#if ANDROID
        DetachAndroidKeyboardListener();
#endif
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(EditMetadataViewModel.IsTechDetailsExpanded) && _viewModel.IsTechDetailsExpanded)
        {
            EnsureSpecsDetailsLoaded();
        }
    }

    private void EnsureSpecsDetailsLoaded()
    {
        if (_specsDetailsView != null)
            return;

        _specsDetailsView = new MobileSpecsDetailsView
        {
            BindingContext = _viewModel
        };
        SpecsDetailsHost.Content = _specsDetailsView;
    }

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        if (width > 0)
        {
            var artSize = Math.Clamp(Math.Round(width * 0.70), 180, 340);
            if (Math.Abs(HeroArtFrame.WidthRequest - artSize) > 0.5)
            {
                HeroArtFrame.WidthRequest = artSize;
                HeroArtFrame.HeightRequest = artSize;
                HeroArtBannerGrid.HeightRequest = artSize + 20;
            }
        }
        if (height > 0 && Math.Abs(_lastAllocatedHeight - height) > 0.5)
        {
            _lastAllocatedHeight = height;
            ApplySheetDetent(_sheetDetent, animate: false);
        }
    }

    private void OnFileLoaded(object? sender, string filePath)
    {
        _sourcesViewModel.ResetForTrack(filePath);
    }

    private async void OnInlineSearchRequested(object? sender, EventArgs e)
    {
        ApplySheetDetent(SheetDetent.Half);
        await _sourcesViewModel.RunUnifiedSearchAsync();
    }

    private void OnInlineOpenArtRequested(object? sender, bool triggerFetch)
    {
        _sourcesViewModel.SelectTab("1");
        ApplySheetDetent(SheetDetent.Half);
        if (triggerFetch)
            _ = _viewModel.FetchOnlineAlbumArtCommand.ExecuteAsync(null);
    }

    private void OnInlineOpenLyricsRequested(object? sender, string subMode)
    {
        _sourcesViewModel.SelectLyricsSubMode(subMode);
        ApplySheetDetent(subMode == "sync" ? SheetDetent.Full : SheetDetent.Half);
    }

    private async void OnJumpToSpecsTapped(object? sender, TappedEventArgs e)
    {
        EnsureSpecsDetailsLoaded();
        _viewModel.IsTechDetailsExpanded = true;
        await Task.Delay(60);
        await EditorScrollView.ScrollToAsync(SpecsSectionHost, ScrollToPosition.Start, animated: true);
    }

    private async void OnJumpToLyricsTapped(object? sender, TappedEventArgs e)
    {
        await EditorScrollView.ScrollToAsync(LyricsSectionHost, ScrollToPosition.Center, animated: true);
    }

    private void OnOpenLyricsEditClicked(object? sender, EventArgs e)
    {
        _sourcesViewModel.SelectLyricsSubMode("edit");
        ApplySheetDetent(SheetDetent.Full);
    }

    private void OnSheetHandleTapped(object? sender, TappedEventArgs e)
    {
        var next = _sheetDetent switch
        {
            SheetDetent.Collapsed => SheetDetent.Half,
            SheetDetent.Half => SheetDetent.Full,
            _ => SheetDetent.Collapsed
        };
        ApplySheetDetent(next);
    }

    private void OnSheetHandlePanUpdated(object? sender, PanUpdatedEventArgs e)
    {
        switch (e.StatusType)
        {
            case GestureStatus.Started:
                _lastHandlePanY = 0;
                break;
            case GestureStatus.Running:
                _lastHandlePanY = e.TotalY;
                break;
            case GestureStatus.Completed:
                if (Math.Abs(_lastHandlePanY) >= 28)
                {
                    var next = _sheetDetent;
                    if (_lastHandlePanY <= -150)
                    {
                        next = SheetDetent.Full;
                    }
                    else if (_lastHandlePanY < 0)
                    {
                        next = _sheetDetent == SheetDetent.Collapsed ? SheetDetent.Half : SheetDetent.Full;
                    }
                    else if (_lastHandlePanY >= 150)
                    {
                        next = SheetDetent.Collapsed;
                    }
                    else
                    {
                        next = _sheetDetent == SheetDetent.Full ? SheetDetent.Half : SheetDetent.Collapsed;
                    }

                    if (next != _sheetDetent)
                    {
                        ApplySheetDetent(next);
                    }
                }
                _lastHandlePanY = 0;
                break;
            case GestureStatus.Canceled:
                _lastHandlePanY = 0;
                break;
        }
    }

    private void OnSheetBackdropTapped(object? sender, TappedEventArgs e)
    {
        ApplySheetDetent(SheetDetent.Collapsed);
    }

    private void OnSheetTabClicked(object? sender, EventArgs e)
    {
        if (sender is Button btn && btn.CommandParameter is string tabIdx && int.TryParse(tabIdx, out var idx))
        {
            if (_sheetDetent == SheetDetent.Collapsed)
            {
                _sourcesViewModel.SelectTab(tabIdx);
                ApplySheetDetent(SheetDetent.Half);
            }
            else if (_sourcesViewModel.ActiveTabIndex == idx)
            {
                ApplySheetDetent(SheetDetent.Collapsed);
            }
            else
            {
                _sourcesViewModel.SelectTab(tabIdx);
            }
        }
    }

    private void EnsureSheetBodyLoaded()
    {
        if (_sheetBodyView != null)
            return;

        _sheetBodyView = new MobileSourcesSheetBodyView
        {
            BindingContext = _sourcesViewModel
        };
        _sheetBodyView.SyncSliderUserChanged += (_, val) => _sourcesViewModel.ApplySyncSliderFromUser(val);
        _sheetBodyView.LightboxRequested += OnOpenLightboxRequested;
        _sheetBodyView.UpdateSyncSlider(_sourcesViewModel.SyncSliderValue);
        SheetBodyHost.Content = _sheetBodyView;
    }

    private void ApplySheetDetent(SheetDetent detent, bool animate = true)
    {
        _sheetDetent = detent;
        var isOpen = detent != SheetDetent.Collapsed;
        _sourcesViewModel.IsMobileSheetOpen = isOpen;
        SheetBackdropScrim.IsVisible = isOpen;

        var viewportHeight = RootOverlayGrid.Height > 0 ? RootOverlayGrid.Height : Height;
        if (viewportHeight <= 0) viewportHeight = 760;

        var targetHeight = detent switch
        {
            SheetDetent.Collapsed => 58,
            SheetDetent.Half => Math.Max(300, viewportHeight * 0.54),
            _ => Math.Max(420, viewportHeight * 0.90)
        };

        if (isOpen)
        {
            EnsureSheetBodyLoaded();
            SheetBodyHost.IsVisible = true;
#if ANDROID
            _ = _viewModel.RefreshClipboardImageStateAsync();
#endif
        }

        PeekingSourcesSheet.AbortAnimation(SheetHeightAnimationName);

        var currentHeight = PeekingSourcesSheet.Height > 0 ? PeekingSourcesSheet.Height : PeekingSourcesSheet.HeightRequest;
        if (!animate || currentHeight <= 0 || double.IsNaN(currentHeight) || Math.Abs(currentHeight - targetHeight) < 1)
        {
            PeekingSourcesSheet.HeightRequest = targetHeight;
            if (!isOpen)
            {
                SheetBodyHost.IsVisible = false;
            }
            return;
        }

        var anim = new Animation(
            v => PeekingSourcesSheet.HeightRequest = v,
            currentHeight,
            targetHeight,
            Easing.CubicOut);
        anim.Commit(
            PeekingSourcesSheet,
            SheetHeightAnimationName,
            rate: 16,
            length: 170,
            finished: (_, _) =>
            {
                if (_sheetDetent == SheetDetent.Collapsed)
                {
                    SheetBodyHost.IsVisible = false;
                }
            });
    }

    private void OnSourcesPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SourcesInspectorViewModel.SyncSliderValue) && _sheetBodyView != null)
        {
            MainThread.BeginInvokeOnMainThread(() =>
            {
                _sheetBodyView?.UpdateSyncSlider(_sourcesViewModel.SyncSliderValue);
            });
        }
    }

    private void OnScrollSyncLineRequested(object? sender, int index)
    {
        if (_sheetBodyView == null || index < 0 || index >= _sourcesViewModel.SyncLines.Count) return;
        MainThread.BeginInvokeOnMainThread(() =>
        {
            _sheetBodyView?.ScrollToSyncLine(index);
        });
    }

    private void OnThemeCycled(object? sender, string toastLabel)
    {
        OnToastRequested(sender, toastLabel);
    }

    private async void OnTopBarBackClicked(object? sender, EventArgs e)
    {
        if (_sheetDetent != SheetDetent.Collapsed)
        {
            ApplySheetDetent(SheetDetent.Collapsed);
            return;
        }

        if (_viewModel.HasUnsavedChanges)
        {
            var discard = await _viewModel.ConfirmDiscardIfDirtyAsync();
            if (!discard)
                return;

            _viewModel.HasUnsavedChanges = false;
        }

        await Shell.Current.GoToAsync("..");
    }

    private void OnToastRequested(object? sender, string message)
    {
        if (string.IsNullOrWhiteSpace(message)) return;
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            _toastCts?.Cancel();
            _toastCts?.Dispose();
            _toastCts = new CancellationTokenSource();
            var ct = _toastCts.Token;

            MobileToastLabel.Text = message;
            MobileToastBorder.IsVisible = true;
            try
            {
                await Task.Delay(2600, ct);
                if (!ct.IsCancellationRequested)
                    MobileToastBorder.IsVisible = false;
            }
            catch (OperationCanceledException) { }
        });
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
#if ANDROID
        if (_sheetDetent == SheetDetent.Collapsed)
            return;
#endif
        _ = _viewModel.RefreshClipboardImageStateAsync();
    }

    protected override bool OnBackButtonPressed()
    {
        if (_sheetDetent != SheetDetent.Collapsed)
        {
            ApplySheetDetent(SheetDetent.Collapsed);
            return true;
        }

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

    private async void OnOpenLightboxRequested(object? sender, ArtCandidateDisplayItem? clicked)
    {
        if (_viewModel.ArtCandidates.Count == 0)
            return;

        int initialIndex = 0;
        if (clicked != null)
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
        var rect = new Android.Graphics.Rect();
        _decorView.GetWindowVisibleDisplayFrame(rect);
        var screenHeight = _decorView.RootView?.Height ?? 0;
        if (screenHeight <= 0) return;

        var keypadHeight = screenHeight - rect.Bottom;
        bool isKeyboardOpen = keypadHeight > screenHeight * 0.15;
        _viewModel.IsBottomBarVisible = !isKeyboardOpen;
        PeekingSourcesSheet.IsVisible = !isKeyboardOpen || _sheetDetent != SheetDetent.Collapsed;
    }
#endif
}
