using InfiniteSky.App.ViewModels;
using InfiniteSky.App.Views.Controls;
using InfiniteSky.Core.Models;

namespace InfiniteSky.App.Views;

public partial class DesktopMainPage : ContentPage
{
    private readonly HomeViewModel _homeViewModel;
    private readonly EditMetadataViewModel _editViewModel;
    private bool _suppressSelectionChanged;
    private CancellationTokenSource? _toastCts;
    private Window? _attachedWindow;
#if WINDOWS
    private bool _clipboardListenerAttached;
#endif

    public DesktopMainPage(HomeViewModel homeViewModel, EditMetadataViewModel editViewModel)
    {
        InitializeComponent();
        _homeViewModel = homeViewModel;
        _editViewModel = editViewModel;
        _editViewModel.IsInlineDesktopMode = true;

        LeftPaneGrid.BindingContext = _homeViewModel;
        RightPaneGrid.BindingContext = _editViewModel;

        _homeViewModel.ScrollToTrackRequested += OnScrollToTrackRequested;
        _homeViewModel.StatusToastRequested += OnToastRequested;
        _editViewModel.FileSaved += OnInlineFileSaved;
        _editViewModel.ToastRequested += OnToastRequested;
        _editViewModel.RemoveMissingTrackRequested += OnRemoveMissingTrackRequested;
        _editViewModel.RescanLibraryRequested += OnRescanLibraryRequested;
    }

    private void OnToastRequested(object? sender, string message)
    {
        ShowToast(message, isWarning: message.StartsWith("⚠", StringComparison.Ordinal));
    }

    private void ShowToast(string message, bool isWarning = false)
    {
        if (string.IsNullOrWhiteSpace(message)) return;

        _toastCts?.Cancel();
        _toastCts?.Dispose();
        _toastCts = new CancellationTokenSource();
        var ct = _toastCts.Token;

        MainThread.BeginInvokeOnMainThread(async () =>
        {
            try
            {
                ToastLabel.Text = message;
                ToastBorder.Stroke = isWarning ? Color.FromArgb("#D97706") : Color.FromArgb("#16A34A");
                ToastBorder.IsVisible = true;
                await ToastBorder.FadeToAsync(1, 140);
                await Task.Delay(3400, ct);
                if (!ct.IsCancellationRequested)
                {
                    await ToastBorder.FadeToAsync(0, 220);
                    ToastBorder.IsVisible = false;
                }
            }
            catch (OperationCanceledException)
            {
                // Replaced by newer toast.
            }
            catch
            {
                // Ignore transient UI animation failures.
            }
        });
    }

    private void OnScrollToTrackRequested(object? sender, TrackItem track)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            try
            {
                DesktopTracksCollection.ScrollTo(track, position: ScrollToPosition.Center, animate: true);
            }
            catch { }
        });
    }

    private async void OnInlineFileSaved(object? sender, string savedFilePath)
    {
        TrackItem? selected;
        _suppressSelectionChanged = true;
        try
        {
            selected = await _homeViewModel.RefreshAndSelectTrackAsync(savedFilePath);
        }
        finally
        {
            _suppressSelectionChanged = false;
        }

        await _editViewModel.LoadFileAsync(selected?.FilePath ?? savedFilePath);
    }

    private async void OnRemoveMissingTrackRequested(object? sender, string missingFilePath)
    {
        _suppressSelectionChanged = true;
        try
        {
            await _homeViewModel.RemoveStaleTrackAsync(missingFilePath);
        }
        finally
        {
            _suppressSelectionChanged = false;
        }
        ShowToast($"✓ Removed stale entry: {Path.GetFileName(missingFilePath)}");
    }

    private async void OnRescanLibraryRequested(object? sender, EventArgs e)
    {
        await _homeViewModel.RefreshAsync();
        if (!string.IsNullOrWhiteSpace(_editViewModel.FilePath) && File.Exists(_editViewModel.FilePath))
        {
            await _editViewModel.LoadFileAsync(_editViewModel.FilePath);
        }
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        var pendingPath = HomeViewModel.PendingSelectedFilePath;

        _suppressSelectionChanged = true;
        try
        {
            await _homeViewModel.InitializeAsync();
        }
        finally
        {
            _suppressSelectionChanged = false;
        }

        if (!string.IsNullOrWhiteSpace(pendingPath) && File.Exists(pendingPath))
        {
            await _editViewModel.LoadFileAsync(pendingPath);
        }
        else if (!string.IsNullOrWhiteSpace(_editViewModel.FilePath) &&
                 !_editViewModel.HasUnsavedChanges &&
                 !_homeViewModel.Tracks.Any(t => string.Equals(t.FilePath, _editViewModel.FilePath, StringComparison.OrdinalIgnoreCase)))
        {
            await _editViewModel.ClearSelectionAsync();
        }

#if WINDOWS
        AttachWindowsKeyboardHandler();
        AttachWindowsNativeDragDrop();
        AttachWindowsClosingGuard();
        AttachWindowsClipboardListener();
#endif
        AttachWindowClipboardRefresh();
        _ = _editViewModel.RefreshClipboardImageStateAsync();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        DetachWindowClipboardRefresh();
#if WINDOWS
        DetachWindowsClipboardListener();
#endif
    }

    private void AttachWindowClipboardRefresh()
    {
        var window = this.Window ?? Application.Current?.Windows.FirstOrDefault();
        if (window == null || ReferenceEquals(_attachedWindow, window))
            return;

        DetachWindowClipboardRefresh();
        _attachedWindow = window;
        _attachedWindow.Activated += OnWindowActivatedForClipboard;
    }

    private void DetachWindowClipboardRefresh()
    {
        if (_attachedWindow != null)
        {
            _attachedWindow.Activated -= OnWindowActivatedForClipboard;
            _attachedWindow = null;
        }
    }

    private void OnWindowActivatedForClipboard(object? sender, EventArgs e)
    {
        _ = _editViewModel.RefreshClipboardImageStateAsync();
    }

#if WINDOWS
    private void AttachWindowsClipboardListener()
    {
        if (_clipboardListenerAttached)
            return;

        try
        {
            Windows.ApplicationModel.DataTransfer.Clipboard.ContentChanged += OnWindowsClipboardContentChanged;
            _clipboardListenerAttached = true;
        }
        catch
        {
            // Fallback to Window.Activated refresh if clipboard change hook is unavailable.
        }
    }

    private void DetachWindowsClipboardListener()
    {
        if (!_clipboardListenerAttached)
            return;

        try
        {
            Windows.ApplicationModel.DataTransfer.Clipboard.ContentChanged -= OnWindowsClipboardContentChanged;
        }
        catch
        {
            // Ignore cleanup failure.
        }
        _clipboardListenerAttached = false;
    }

    private void OnWindowsClipboardContentChanged(object? sender, object e)
    {
        _ = _editViewModel.RefreshClipboardImageStateAsync();
    }
#endif

    private async void OnDesktopTrackSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelectionChanged)
            return;

        if (e.CurrentSelection.FirstOrDefault() is TrackItem track && track.IsFolderAccessible)
        {
            if (string.Equals(track.FilePath, _editViewModel.FilePath, StringComparison.OrdinalIgnoreCase) &&
                !_editViewModel.IsFileMissing)
            {
                return;
            }

            if (_editViewModel.HasUnsavedChanges)
            {
                var discard = await _editViewModel.ConfirmDiscardIfDirtyAsync();
                if (!discard)
                {
                    // Restore visual selection back to the track currently being edited.
                    var currentTrack = _homeViewModel.Tracks.FirstOrDefault(t =>
                        string.Equals(t.FilePath, _editViewModel.FilePath, StringComparison.OrdinalIgnoreCase));
                    _suppressSelectionChanged = true;
                    try
                    {
                        _homeViewModel.SelectedTrack = currentTrack;
                        DesktopTracksCollection.SelectedItem = currentTrack;
                    }
                    finally
                    {
                        _suppressSelectionChanged = false;
                    }
                    return;
                }
            }

            await _editViewModel.LoadFileAsync(track.FilePath);
        }
    }

    private async void OnOpenArtTileLightboxClicked(object? sender, EventArgs e)
    {
        if (_editViewModel.ArtCandidates.Count == 0)
            return;

        int initialIndex = 0;
        if (sender is Button btn && btn.CommandParameter is ArtCandidateDisplayItem clicked)
        {
            var idx = _editViewModel.ArtCandidates.IndexOf(clicked);
            if (idx >= 0) initialIndex = idx;
        }

        var candidates = _editViewModel.ArtCandidates.Select(i => i.Candidate).ToList();
        await Navigation.PushModalAsync(new AlbumArtLightboxPage(
            candidates,
            initialIndex,
            selected =>
            {
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    var match = _editViewModel.ArtCandidates.FirstOrDefault(i => ReferenceEquals(i.Candidate, selected));
                    if (match != null)
                        _editViewModel.SelectArtCandidate(match);
                });
            }));
    }

    private void OnFileDragOver(object? sender, DragEventArgs e)
    {
        e.AcceptedOperation = DataPackageOperation.Copy;
#if WINDOWS
        if (e.PlatformArgs?.DragEventArgs is { } winArgs)
        {
            winArgs.AcceptedOperation = Windows.ApplicationModel.DataTransfer.DataPackageOperation.Copy;
            winArgs.DragUIOverride.Caption = "Open MP3 / FLAC in InfiniteSky";
            winArgs.DragUIOverride.IsCaptionVisible = true;
            winArgs.DragUIOverride.IsGlyphVisible = true;
        }
#endif
        DropZoneBorder.StrokeThickness = 2.5;
        DropZoneLabel.Text = "Release to open MP3 / FLAC file";
    }

    private void OnFileDragLeave(object? sender, DragEventArgs e)
    {
        DropZoneBorder.StrokeThickness = 1.5;
        DropZoneLabel.Text = "Drop MP3 / FLAC file here to inspect & edit";
    }

    private async void OnFileDropped(object? sender, DropEventArgs e)
    {
        DropZoneBorder.StrokeThickness = 1.5;
        DropZoneLabel.Text = "Drop MP3 / FLAC file here to inspect & edit";

#if WINDOWS
        try
        {
            if (e.PlatformArgs?.DragEventArgs?.DataView is { } dataView)
            {
                await HandleWindowsStorageDropAsync(dataView);
            }
        }
        catch
        {
            ShowToast("⚠ Could not read dropped item — drop a local .mp3 or .flac file", isWarning: true);
        }
#else
        await Task.CompletedTask;
#endif
    }

    private void OnAddFolderMenuClicked(object? sender, EventArgs e)
        => _homeViewModel.AddSourceFolderCommand.Execute(null);

    private async void OnRefreshMenuClicked(object? sender, EventArgs e)
    {
        await _homeViewModel.RefreshAsync();
        if (!string.IsNullOrWhiteSpace(_editViewModel.FilePath) &&
            !_editViewModel.HasUnsavedChanges &&
            !_homeViewModel.Tracks.Any(t => string.Equals(t.FilePath, _editViewModel.FilePath, StringComparison.OrdinalIgnoreCase)))
        {
            await _editViewModel.ClearSelectionAsync();
        }
    }

    private void OnSourcesMenuClicked(object? sender, EventArgs e)
        => _homeViewModel.OpenSourcesCommand.Execute(null);

    private void OnSettingsMenuClicked(object? sender, EventArgs e)
        => _homeViewModel.OpenSettingsCommand.Execute(null);

    private void OnSearchShortcutClicked(object? sender, EventArgs e)
        => DesktopSearchBar.Focus();

    private void OnSaveShortcutClicked(object? sender, EventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(_editViewModel.FilePath) && _editViewModel.CanSaveChanges)
        {
            _editViewModel.SaveChangesCommand.Execute(null);
        }
    }

    private async void OnPlayPauseShortcutClicked(object? sender, EventArgs e)
    {
        await _editViewModel.PlaybackService.TogglePlayPauseAsync();
    }

#if WINDOWS
    private bool _windowsKeyHooked;
    private bool _windowsDropHooked;
    private bool _windowsCloseHooked;
    private bool _allowWindowClose;

    private void AttachWindowsKeyboardHandler()
    {
        if (_windowsKeyHooked) return;
        if (Handler?.PlatformView is Microsoft.UI.Xaml.UIElement uiElement)
        {
            uiElement.PreviewKeyDown += OnWindowsPreviewKeyDown;
            _windowsKeyHooked = true;
        }
    }

    private void AttachWindowsClosingGuard()
    {
        if (_windowsCloseHooked) return;
        if (Window?.Handler?.PlatformView is Microsoft.UI.Xaml.Window winUiWindow)
        {
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(winUiWindow);
            var windowId = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(hwnd);
            var appWindow = Microsoft.UI.Windowing.AppWindow.GetFromWindowId(windowId);
            if (appWindow != null)
            {
                appWindow.Closing += OnWindowsAppWindowClosing;
                _windowsCloseHooked = true;
            }
        }
    }

    private void OnWindowsAppWindowClosing(
        Microsoft.UI.Windowing.AppWindow sender,
        Microsoft.UI.Windowing.AppWindowClosingEventArgs args)
    {
        if (_allowWindowClose || !_editViewModel.HasUnsavedChanges)
            return;

        args.Cancel = true;
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            var discard = await _editViewModel.ConfirmDiscardIfDirtyAsync();
            if (discard)
            {
                _allowWindowClose = true;
                Application.Current?.Quit();
            }
        });
    }

    private void AttachWindowsNativeDragDrop()
    {
        if (_windowsDropHooked) return;
        if (DropZoneBorder.Handler?.PlatformView is Microsoft.UI.Xaml.UIElement dropEl)
        {
            dropEl.AllowDrop = true;
            dropEl.DragOver += OnWinNativeDragOver;
            dropEl.DragLeave += OnWinNativeDragLeave;
            dropEl.Drop += OnWinNativeDrop;
            _windowsDropHooked = true;
        }
    }

    private void OnWinNativeDragOver(object sender, Microsoft.UI.Xaml.DragEventArgs e)
    {
        if (e.DataView.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.StorageItems))
        {
            e.AcceptedOperation = Windows.ApplicationModel.DataTransfer.DataPackageOperation.Copy;
            e.DragUIOverride.Caption = "Open MP3 / FLAC in InfiniteSky";
            e.DragUIOverride.IsCaptionVisible = true;
            e.Handled = true;
            MainThread.BeginInvokeOnMainThread(() =>
            {
                DropZoneBorder.StrokeThickness = 2.5;
                DropZoneLabel.Text = "Release to open MP3 / FLAC file";
            });
        }
    }

    private void OnWinNativeDragLeave(object sender, Microsoft.UI.Xaml.DragEventArgs e)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            DropZoneBorder.StrokeThickness = 1.5;
            DropZoneLabel.Text = "Drop MP3 / FLAC file here to inspect & edit";
        });
    }

    private async void OnWinNativeDrop(object sender, Microsoft.UI.Xaml.DragEventArgs e)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            DropZoneBorder.StrokeThickness = 1.5;
            DropZoneLabel.Text = "Drop MP3 / FLAC file here to inspect & edit";
        });

        try
        {
            var deferral = e.GetDeferral();
            try
            {
                e.Handled = true;
                await HandleWindowsStorageDropAsync(e.DataView);
            }
            finally
            {
                deferral.Complete();
            }
        }
        catch
        {
            ShowToast("⚠ Could not read dropped item — drop a local .mp3 or .flac file", isWarning: true);
        }
    }

    private async Task HandleWindowsStorageDropAsync(Windows.ApplicationModel.DataTransfer.DataPackageView dataView)
    {
        if (!dataView.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.StorageItems))
        {
            ShowToast("⚠ Only local .mp3 and .flac files are supported", isWarning: true);
            return;
        }

        var items = await dataView.GetStorageItemsAsync();
        var loadedAny = false;
        foreach (var storageItem in items)
        {
            if (string.IsNullOrWhiteSpace(storageItem.Path))
                continue;

            var ext = Path.GetExtension(storageItem.Path).ToLowerInvariant();
            if (ext == ".mp3" || ext == ".flac")
            {
                if (_editViewModel.HasUnsavedChanges)
                {
                    var discard = await _editViewModel.ConfirmDiscardIfDirtyAsync();
                    if (!discard) return;
                }

                TrackItem? dropped;
                _suppressSelectionChanged = true;
                try
                {
                    dropped = await _homeViewModel.HandleDroppedFileAsync(storageItem.Path);
                }
                finally
                {
                    _suppressSelectionChanged = false;
                }

                if (dropped != null)
                {
                    await _editViewModel.LoadFileAsync(dropped.FilePath);
                    loadedAny = true;
                    break;
                }
            }
        }

        if (!loadedAny)
        {
            ShowToast("⚠ Only .mp3 and .flac files are supported", isWarning: true);
        }
    }

    private async void OnWindowsPreviewKeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.F5)
        {
            e.Handled = true;
            _homeViewModel.RefreshCommand.Execute(null);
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
                await _editViewModel.PlaybackService.TogglePlayPauseAsync();
            }
        }
    }
#endif
}
