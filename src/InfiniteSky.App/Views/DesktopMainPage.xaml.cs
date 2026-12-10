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
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await _homeViewModel.InitializeAsync();

#if WINDOWS
        AttachWindowsKeyboardHandler();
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

    private async void OnFileDropped(object? sender, DropEventArgs e)
    {
#if WINDOWS
        try
        {
            if (e.PlatformArgs?.DragEventArgs?.DataView is { } dataView &&
                dataView.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.StorageItems))
            {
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
        if (!string.IsNullOrWhiteSpace(_editViewModel.FilePath))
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
        if (e.Key == Windows.System.VirtualKey.Space)
        {
            var focused = Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(
                (sender as Microsoft.UI.Xaml.UIElement)?.XamlRoot);
            if (focused is Microsoft.UI.Xaml.Controls.TextBox or Microsoft.UI.Xaml.Controls.RichEditBox)
                return;

            e.Handled = true;
            await _editViewModel.PlaybackService.TogglePlayPauseAsync();
        }
    }
#endif
}
