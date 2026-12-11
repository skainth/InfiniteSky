using InfiniteSky.App.ViewModels;
using InfiniteSky.Core.Models;

namespace InfiniteSky.App.Views;

public partial class DesktopMainPage : ContentPage
{
    private readonly HomeViewModel _homeViewModel;
    private readonly EditMetadataViewModel _editViewModel;

    public DesktopMainPage(HomeViewModel homeViewModel, EditMetadataViewModel editViewModel)
    {
        InitializeComponent();
        _homeViewModel = homeViewModel;
        _editViewModel = editViewModel;

        LeftPaneGrid.BindingContext = _homeViewModel;
        RightPaneGrid.BindingContext = _editViewModel;

        _homeViewModel.ScrollToTrackRequested += OnScrollToTrackRequested;
        _editViewModel.FileSaved += OnInlineFileSaved;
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
        var selected = await _homeViewModel.RefreshAndSelectTrackAsync(savedFilePath);
        await _editViewModel.LoadFileAsync(selected?.FilePath ?? savedFilePath);
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        var pendingPath = HomeViewModel.PendingSelectedFilePath;
        await _homeViewModel.InitializeAsync();
        if (!string.IsNullOrWhiteSpace(pendingPath) && File.Exists(pendingPath))
        {
            await _editViewModel.LoadFileAsync(pendingPath);
        }

#if WINDOWS
        AttachWindowsKeyboardHandler();
        AttachWindowsNativeDragDrop();
#endif
    }

    private async void OnDesktopTrackSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (e.CurrentSelection.FirstOrDefault() is TrackItem track && track.IsFolderAccessible)
        {
            if (_editViewModel.HasUnsavedChanges)
            {
                var discard = await _editViewModel.ConfirmDiscardIfDirtyAsync();
                if (!discard) return;
            }

            await _editViewModel.LoadFileAsync(track.FilePath);
        }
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
            // Ignore unsupported drop payload.
        }
#else
        await Task.CompletedTask;
#endif
    }

    private void OnAddFolderMenuClicked(object? sender, EventArgs e)
        => _homeViewModel.AddSourceFolderCommand.Execute(null);

    private void OnSourcesMenuClicked(object? sender, EventArgs e)
        => _homeViewModel.OpenSourcesCommand.Execute(null);

    private void OnSettingsMenuClicked(object? sender, EventArgs e)
        => _homeViewModel.OpenSettingsCommand.Execute(null);

    private void OnSearchShortcutClicked(object? sender, EventArgs e)
        => DesktopSearchBar.Focus();

    private void OnSaveShortcutClicked(object? sender, EventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(_editViewModel.FilePath) && _editViewModel.HasUnsavedChanges)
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

    private void AttachWindowsKeyboardHandler()
    {
        if (_windowsKeyHooked) return;
        if (Handler?.PlatformView is Microsoft.UI.Xaml.UIElement uiElement)
        {
            uiElement.PreviewKeyDown += OnWindowsPreviewKeyDown;
            _windowsKeyHooked = true;
        }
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
            // Ignore unsupported drop payload.
        }
    }

    private async Task HandleWindowsStorageDropAsync(Windows.ApplicationModel.DataTransfer.DataPackageView dataView)
    {
        if (!dataView.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.StorageItems))
            return;

        var items = await dataView.GetStorageItemsAsync();
        foreach (var storageItem in items)
        {
            var ext = Path.GetExtension(storageItem.Path).ToLowerInvariant();
            if (ext == ".mp3" || ext == ".flac")
            {
                var dropped = await _homeViewModel.HandleDroppedFileAsync(storageItem.Path);
                if (dropped != null)
                {
                    await _editViewModel.LoadFileAsync(dropped.FilePath);
                    break;
                }
            }
        }
    }

    private async void OnWindowsPreviewKeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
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
