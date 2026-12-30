using System.Collections.ObjectModel;
using InfiniteSky.App.Services;
using InfiniteSky.App.ViewModels;
using InfiniteSky.App.Views.Controls;
using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Models;

namespace InfiniteSky.App.Views;

public sealed class CommandPaletteItem
{
    public string Title { get; init; } = string.Empty;
    public string Shortcut { get; init; } = string.Empty;
    public bool HasShortcut => !string.IsNullOrWhiteSpace(Shortcut);
    public Action Execute { get; init; } = () => { };
}

public partial class DesktopMainPage : ContentPage
{
    private readonly HomeViewModel _homeViewModel;
    private readonly EditMetadataViewModel _editViewModel;
    private readonly SourcesInspectorViewModel _sourcesViewModel;
    private readonly ISettingsService _settingsService;

    private bool _suppressSelectionChanged;
    private bool _isUpdatingSyncSlider;
    private bool _isNarrowMode;
    private bool _isNarrowDrawerOpen;
    private CancellationTokenSource? _toastCts;
    private Window? _attachedWindow;

    private readonly List<CommandPaletteItem> _allPaletteCommands = new();
    private readonly ObservableCollection<CommandPaletteItem> _filteredPaletteCommands = new();

#if WINDOWS
    private bool _clipboardListenerAttached;
    private bool _windowsKeyHooked;
    private bool _windowsDropHooked;
    private bool _windowsCloseHooked;
    private bool _allowWindowClose;
#endif

    public DesktopMainPage(
        HomeViewModel homeViewModel,
        EditMetadataViewModel editViewModel,
        SourcesInspectorViewModel sourcesViewModel,
        ISettingsService settingsService)
    {
        InitializeComponent();
        _homeViewModel = homeViewModel;
        _editViewModel = editViewModel;
        _sourcesViewModel = sourcesViewModel;
        _settingsService = settingsService;
        _editViewModel.IsInlineDesktopMode = true;

        BindingContext = _homeViewModel;
        LeftPaneGrid.BindingContext = _homeViewModel;
        CenterPaneGrid.BindingContext = _editViewModel;
        RightPaneGrid.BindingContext = _sourcesViewModel;
        _sourcesViewModel.AttachEditor(_editViewModel);

        // Library & Editor events
        _homeViewModel.ScrollToTrackRequested += OnScrollToTrackRequested;
        _homeViewModel.StatusToastRequested += OnToastRequested;
        _homeViewModel.MissingTracksPruned += OnMissingTracksPruned;
        _editViewModel.FileSaved += OnInlineFileSaved;
        _editViewModel.ToastRequested += OnToastRequested;
        _editViewModel.RemoveMissingTrackRequested += OnRemoveMissingTrackRequested;
        _editViewModel.RescanLibraryRequested += OnRescanLibraryRequested;
        _editViewModel.TrackQualityUpdated += OnTrackQualityUpdated;

        // Inline Sources Inspector events (Zero-Modal Desktop Workbench)
        _editViewModel.InlineSearchRequested += OnInlineSearchRequested;
        _editViewModel.InlineOpenArtRequested += OnInlineOpenArtRequested;
        _editViewModel.InlineOpenLyricsRequested += OnInlineOpenLyricsRequested;

        // Sources Inspector sync slider & auto-scroll hooks
        _sourcesViewModel.PropertyChanged += OnSourcesViewModelPropertyChanged;
        _sourcesViewModel.ScrollSyncLineRequested += OnScrollSyncLineRequested;
        _sourcesViewModel.ScrollPreviewLineRequested += OnScrollPreviewLineRequested;

        InitializeCommandPalette();
        UpdateThemeButtonLabel();
    }

    // ==================== INLINE SOURCES INSPECTOR ROUTING ====================
    private async void OnInlineSearchRequested(object? sender, EventArgs e)
    {
        EnsureSourcesVisible();
        await _sourcesViewModel.RunUnifiedSearchAsync();
    }

    private void OnInlineOpenArtRequested(object? sender, bool triggerFetch)
    {
        EnsureSourcesVisible();
        _sourcesViewModel.SelectTab("1");
        if (triggerFetch)
            _ = _editViewModel.FetchOnlineAlbumArtCommand.ExecuteAsync(null);
    }

    private void OnInlineOpenLyricsRequested(object? sender, string subMode)
    {
        EnsureSourcesVisible();
        _sourcesViewModel.SelectLyricsSubMode(subMode);
    }

    private void OnTrackQualityUpdated(object? sender, TrackItem updated)
    {
        MainThread.BeginInvokeOnMainThread(() => _homeViewModel.UpdateTrackQualityInPlace(updated));
    }

    private void OnAnalyzeLibraryQualityClicked(object? sender, EventArgs e)
    {
        _ = _homeViewModel.AnalyzeLibraryQualityCommand.ExecuteAsync(null);
    }

    private void EnsureSourcesVisible()
    {
        if (_isNarrowMode && !_isNarrowDrawerOpen)
        {
            _isNarrowDrawerOpen = true;
            ApplyResponsiveLayout();
        }
    }

    // ==================== RESPONSIVE 3-COLUMN / NARROW DRAWER LAYOUT ====================
    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        if (width <= 0) return;

        bool shouldBeNarrow = width < 1200;
        if (shouldBeNarrow != _isNarrowMode)
        {
            _isNarrowMode = shouldBeNarrow;
            if (!_isNarrowMode)
                _isNarrowDrawerOpen = false;
            ApplyResponsiveLayout();
        }
    }

    private void ApplyResponsiveLayout()
    {
        if (_isNarrowMode)
        {
            ToggleSourcesDrawerButton.IsVisible = true;
            if (_isNarrowDrawerOpen)
            {
                WorkbenchGrid.ColumnDefinitions = new ColumnDefinitionCollection
                {
                    new ColumnDefinition(new GridLength(320)),
                    new ColumnDefinition(GridLength.Star),
                    new ColumnDefinition(new GridLength(360))
                };
                RightPaneContainer.IsVisible = true;
                ToggleSourcesDrawerButton.Text = "Hide Sources";
            }
            else
            {
                WorkbenchGrid.ColumnDefinitions = new ColumnDefinitionCollection
                {
                    new ColumnDefinition(new GridLength(360)),
                    new ColumnDefinition(GridLength.Star),
                    new ColumnDefinition(new GridLength(0))
                };
                RightPaneContainer.IsVisible = false;
                ToggleSourcesDrawerButton.Text = "Sources";
            }
        }
        else
        {
            ToggleSourcesDrawerButton.IsVisible = false;
            RightPaneContainer.IsVisible = true;
            WorkbenchGrid.ColumnDefinitions = new ColumnDefinitionCollection
            {
                new ColumnDefinition(new GridLength(390)),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(new GridLength(390))
            };
        }
    }

    private void OnToggleSourcesDrawerClicked(object? sender, EventArgs e)
    {
        _isNarrowDrawerOpen = !_isNarrowDrawerOpen;
        ApplyResponsiveLayout();
    }

    // ==================== SYNC SLIDER & AUTO-SCROLL GUARDRAILS ====================
    private void OnSourcesViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SourcesInspectorViewModel.SyncSliderValue))
        {
            MainThread.BeginInvokeOnMainThread(() =>
            {
                _isUpdatingSyncSlider = true;
                try
                {
                    SyncOffsetSlider.Value = _sourcesViewModel.SyncSliderValue;
                }
                finally
                {
                    _isUpdatingSyncSlider = false;
                }
            });
        }
    }

    private void OnSyncSliderValueChanged(object? sender, ValueChangedEventArgs e)
    {
        if (_isUpdatingSyncSlider) return;
        _sourcesViewModel.ApplySyncSliderFromUser(e.NewValue);
    }

    private void OnSyncLyricsScrolled(object? sender, ItemsViewScrolledEventArgs e)
    {
        if (Math.Abs(e.VerticalDelta) > 2)
            _sourcesViewModel.NotifySyncManualScroll();
    }

    private void OnPreviewLyricsScrolled(object? sender, ItemsViewScrolledEventArgs e)
    {
        if (Math.Abs(e.VerticalDelta) > 2)
            _sourcesViewModel.NotifyPreviewManualScroll();
    }

    private void OnScrollSyncLineRequested(object? sender, int index)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            try
            {
                if (index >= 0 && index < _sourcesViewModel.SyncLines.Count)
                    SyncLyricsCollection.ScrollTo(index, position: ScrollToPosition.Center, animate: true);
            }
            catch { }
        });
    }

    private void OnScrollPreviewLineRequested(object? sender, int index)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            try
            {
                if (index >= 0 && index < _sourcesViewModel.LivePreviewLines.Count)
                    LyricsPreviewCollection.ScrollTo(index, position: ScrollToPosition.Center, animate: true);
            }
            catch { }
        });
    }

    // ==================== COMMAND PALETTE (Ctrl+K) ====================
    private void InitializeCommandPalette()
    {
        _allPaletteCommands.Clear();
        _allPaletteCommands.AddRange(new[]
        {
            new CommandPaletteItem { Title = "Search Track (Identify + Art + Lyrics)", Shortcut = "Search", Execute = () => OnInlineSearchRequested(this, EventArgs.Empty) },
            new CommandPaletteItem { Title = "Save Changes", Shortcut = "Ctrl+S", Execute = () => OnSaveShortcutClicked(this, EventArgs.Empty) },
            new CommandPaletteItem { Title = "Apply Top Match Candidate", Shortcut = "Ctrl+Enter", Execute = () => _ = _sourcesViewModel.ApplyTopCandidateAsync() },
            new CommandPaletteItem { Title = "Sources: Match Tab", Shortcut = "Ctrl+1", Execute = () => { EnsureSourcesVisible(); _sourcesViewModel.SelectTab("0"); } },
            new CommandPaletteItem { Title = "Sources: Album Art Tab", Shortcut = "Ctrl+2", Execute = () => { EnsureSourcesVisible(); _sourcesViewModel.SelectTab("1"); } },
            new CommandPaletteItem { Title = "Sources: Lyrics Results", Shortcut = "Ctrl+3", Execute = () => { EnsureSourcesVisible(); _sourcesViewModel.SelectLyricsSubMode("results"); } },
            new CommandPaletteItem { Title = "Sources: Edit Lyrics Text", Shortcut = "", Execute = () => { EnsureSourcesVisible(); _sourcesViewModel.SelectLyricsSubMode("edit"); } },
            new CommandPaletteItem { Title = "Sources: Sync Lyrics Timing", Shortcut = "", Execute = () => { EnsureSourcesVisible(); _sourcesViewModel.SelectLyricsSubMode("sync"); } },
            new CommandPaletteItem { Title = "Find Album Art Online", Shortcut = "", Execute = () => OnInlineOpenArtRequested(this, true) },
            new CommandPaletteItem { Title = "Toggle File Details & Audio Specs", Shortcut = "", Execute = () => _editViewModel.ToggleTechDetailsCommand.Execute(null) },
            new CommandPaletteItem { Title = "Play / Pause Audio", Shortcut = "Space", Execute = () => OnPlayPauseShortcutClicked(this, EventArgs.Empty) },
            new CommandPaletteItem { Title = "Select Next Track", Shortcut = "Alt+↓", Execute = () => _ = SelectAdjacentTrackAsync(+1) },
            new CommandPaletteItem { Title = "Select Previous Track", Shortcut = "Alt+↑", Execute = () => _ = SelectAdjacentTrackAsync(-1) },
            new CommandPaletteItem { Title = "Focus Library Search", Shortcut = "Ctrl+F", Execute = () => DesktopSearchBar.Focus() },
            new CommandPaletteItem { Title = "Jump to Subfolder…", Shortcut = "", Execute = () => { if (_homeViewModel.HasSubfolders) _ = _homeViewModel.ChooseSubfolderFilterCommand.ExecuteAsync(null); } },
            new CommandPaletteItem { Title = "Delete Current Track (Move to Recycle Bin)", Shortcut = "", Execute = () => _ = DeleteDesktopTrackWithConfirmationAsync(_homeViewModel.SelectedTrack) },
            new CommandPaletteItem { Title = "Refresh / Rescan Folders", Shortcut = "F5", Execute = () => OnRefreshMenuClicked(this, EventArgs.Empty) },
            new CommandPaletteItem { Title = "Toggle Dark / Light Theme", Shortcut = "", Execute = () => OnToggleThemeClicked(this, EventArgs.Empty) },
            new CommandPaletteItem { Title = "Add Source Folder…", Shortcut = "", Execute = () => OnAddFolderMenuClicked(this, EventArgs.Empty) },
            new CommandPaletteItem { Title = "Sources & API Keys", Shortcut = "", Execute = () => OnSourcesMenuClicked(this, EventArgs.Empty) },
            new CommandPaletteItem { Title = "Settings & Folders", Shortcut = "", Execute = () => OnSettingsMenuClicked(this, EventArgs.Empty) }
        });

        CmdPaletteCollection.ItemsSource = _filteredPaletteCommands;
        FilterCommandPalette(string.Empty);
    }

    private void FilterCommandPalette(string query)
    {
        _filteredPaletteCommands.Clear();
        var q = query?.Trim() ?? string.Empty;
        foreach (var item in _allPaletteCommands)
        {
            if (string.IsNullOrEmpty(q) || item.Title.Contains(q, StringComparison.OrdinalIgnoreCase))
                _filteredPaletteCommands.Add(item);
        }
    }

    private void OnOpenCommandPaletteClicked(object? sender, EventArgs e)
    {
        if (CommandPaletteOverlay.IsVisible)
        {
            CloseCommandPalette();
            return;
        }

        CmdPaletteEntry.Text = string.Empty;
        FilterCommandPalette(string.Empty);
        CommandPaletteOverlay.IsVisible = true;
        MainThread.BeginInvokeOnMainThread(() => CmdPaletteEntry.Focus());
    }

    private void CloseCommandPalette()
    {
        CommandPaletteOverlay.IsVisible = false;
        CmdPaletteCollection.SelectedItem = null;
    }

    private void OnCloseCommandPaletteClicked(object? sender, EventArgs e) => CloseCommandPalette();

    private void OnCommandPaletteTextChanged(object? sender, TextChangedEventArgs e)
        => FilterCommandPalette(e.NewTextValue ?? string.Empty);

    private void OnCommandPaletteSubmitted(object? sender, EventArgs e)
    {
        var first = _filteredPaletteCommands.FirstOrDefault();
        CloseCommandPalette();
        first?.Execute();
    }

    private void OnCommandPaletteItemSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (e.CurrentSelection.FirstOrDefault() is CommandPaletteItem item)
        {
            CloseCommandPalette();
            item.Execute();
        }
    }

    // ==================== THEME TOGGLE ====================
    private async void OnToggleThemeClicked(object? sender, EventArgs e)
    {
        if (Application.Current == null) return;
        var current = Application.Current.RequestedTheme;
        var next = current == AppTheme.Dark ? AppThemePreference.Light : AppThemePreference.Dark;
        AppThemeHelper.Apply(next);
        UpdateThemeButtonLabel();

        try
        {
            var settings = await _settingsService.LoadAsync();
            settings.ThemePreference = next;
            await _settingsService.SaveAsync(settings);
        }
        catch
        {
            // Theme is already applied and cached in Preferences; ignore transient DB errors.
        }
    }

    private void UpdateThemeButtonLabel()
    {
        var isDark = (Application.Current?.RequestedTheme ?? AppTheme.Light) == AppTheme.Dark;
        ThemeToggleButton.Icon = isDark ? Views.Controls.DuotoneIconKind.Sun : Views.Controls.DuotoneIconKind.Moon;
        ThemeToggleButton.Text = isDark ? "Light" : "Dark";
    }

    // ==================== TOAST & LIBRARY EVENTS ====================
    private void OnToastRequested(object? sender, string message)
        => ShowToast(message, isWarning: message.StartsWith("⚠", StringComparison.Ordinal));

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
                ToastBorder.Stroke = isWarning ? Color.FromArgb("#F59E0B") : Color.FromArgb("#14B8A6");
                ToastBorder.IsVisible = true;
                await ToastBorder.FadeToAsync(1, 140);
                await Task.Delay(3400, ct);
                if (!ct.IsCancellationRequested)
                {
                    await ToastBorder.FadeToAsync(0, 220);
                    ToastBorder.IsVisible = false;
                }
            }
            catch (OperationCanceledException) { }
            catch { }
        });
    }

    private void OnScrollToTrackRequested(object? sender, TrackItem track)
    {
        ScrollTrackIntoViewDeferred(track, ScrollToPosition.MakeVisible);
    }

    private void ScrollTrackIntoViewDeferred(TrackItem track, ScrollToPosition position = ScrollToPosition.MakeVisible)
    {
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            // Yield briefly so WinUI 3 ListView finishes layout after ObservableCollection updates/replacements.
            await Task.Delay(60);
            try
            {
                if (!_homeViewModel.Tracks.Contains(track))
                    return;

                _suppressSelectionChanged = true;
                try
                {
                    _homeViewModel.SelectedTrack = track;
                    DesktopTracksCollection.SelectedItem = track;
                }
                finally
                {
                    _suppressSelectionChanged = false;
                }

                DesktopTracksCollection.ScrollTo(track, position: position, animate: false);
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
            DesktopTracksCollection.SelectedItem = selected;
        }
        finally
        {
            _suppressSelectionChanged = false;
        }

        if (selected != null)
        {
            ScrollTrackIntoViewDeferred(selected, ScrollToPosition.MakeVisible);
        }

        var pathToLoad = selected?.FilePath ?? savedFilePath;
        await _editViewModel.LoadFileAsync(pathToLoad);
        _sourcesViewModel.ResetForTrack(pathToLoad);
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
        _sourcesViewModel.ResetForTrack(null);
        ShowToast($"✓ Removed stale entry: {Path.GetFileName(missingFilePath)}");
    }

    private async void OnMissingTracksPruned(object? sender, IReadOnlyList<TrackItem> removedTracks)
    {
        if (string.IsNullOrWhiteSpace(_editViewModel.FilePath) || _editViewModel.HasUnsavedChanges)
            return;

        if (removedTracks.Any(t => string.Equals(t.FilePath, _editViewModel.FilePath, StringComparison.OrdinalIgnoreCase)))
        {
            await _editViewModel.ClearSelectionAsync();
            _sourcesViewModel.ResetForTrack(null);
        }
    }

    // ==================== TRACK CONTEXT MENU (RIGHT-CLICK) ====================
    private async void OnTrackContextSearchClicked(object? sender, EventArgs e)
    {
        if (sender is not MenuFlyoutItem { BindingContext: TrackItem track } || !track.IsFolderAccessible)
            return;

        _suppressSelectionChanged = true;
        try
        {
            _homeViewModel.SelectedTrack = track;
            DesktopTracksCollection.SelectedItem = track;
        }
        finally
        {
            _suppressSelectionChanged = false;
        }

        await SwitchToTrackAsync(track);
        OnInlineSearchRequested(this, EventArgs.Empty);
    }

    private async void OnTrackContextRevealClicked(object? sender, EventArgs e)
    {
        if (sender is not MenuFlyoutItem { BindingContext: TrackItem track })
            return;

        await _homeViewModel.RevealTrackInExplorerAsync(track);
    }

    private async void OnTrackContextDeleteClicked(object? sender, EventArgs e)
    {
        if (sender is not MenuFlyoutItem { BindingContext: TrackItem track })
            return;

        await DeleteDesktopTrackWithConfirmationAsync(track);
    }

    private async Task DeleteDesktopTrackWithConfirmationAsync(TrackItem? track)
    {
        if (track == null || string.IsNullOrWhiteSpace(track.FilePath))
            return;

        bool isCurrentlyLoaded = !string.IsNullOrWhiteSpace(_editViewModel.FilePath) &&
            string.Equals(track.FilePath, _editViewModel.FilePath, StringComparison.OrdinalIgnoreCase);

        var message = _homeViewModel.BuildDeleteConfirmationMessage(
            track,
            hasUnsavedEdits: isCurrentlyLoaded && _editViewModel.HasUnsavedChanges);

        var confirmed = await DisplayAlertAsync(
            "Move File to Recycle Bin?",
            message,
            "Move to Recycle Bin",
            "Cancel");

        if (!confirmed)
            return;

        int previousIndex = _homeViewModel.Tracks.IndexOf(track);
        FileDeleteResult result;

        _suppressSelectionChanged = true;
        try
        {
            result = await _homeViewModel.DeleteTrackAsync(track);
        }
        finally
        {
            _suppressSelectionChanged = false;
        }

        if (!result.Success)
        {
            await DisplayAlertAsync(
                "Could Not Delete File",
                result.ErrorMessage ?? "Failed to move the file to the Recycle Bin.",
                "OK");
            return;
        }

        if (isCurrentlyLoaded)
        {
            TrackItem? nextTrack = null;
            if (_homeViewModel.Tracks.Count > 0)
            {
                int nextIdx = Math.Clamp(previousIndex < 0 ? 0 : previousIndex, 0, _homeViewModel.Tracks.Count - 1);
                var candidate = _homeViewModel.Tracks[nextIdx];
                if (candidate.IsFolderAccessible)
                    nextTrack = candidate;
            }

            _suppressSelectionChanged = true;
            try
            {
                _homeViewModel.SelectedTrack = nextTrack;
                DesktopTracksCollection.SelectedItem = nextTrack;
            }
            finally
            {
                _suppressSelectionChanged = false;
            }

            if (nextTrack != null)
            {
                await _editViewModel.LoadFileAsync(nextTrack.FilePath);
                _sourcesViewModel.ResetForTrack(nextTrack.FilePath);
            }
            else
            {
                await _editViewModel.ClearSelectionAsync();
                _sourcesViewModel.ResetForTrack(null);
            }
        }
    }

    private async void OnRescanLibraryRequested(object? sender, EventArgs e)
    {
        await _homeViewModel.RefreshAsync();
        if (!string.IsNullOrWhiteSpace(_editViewModel.FilePath) && File.Exists(_editViewModel.FilePath))
        {
            await _editViewModel.LoadFileAsync(_editViewModel.FilePath);
            _sourcesViewModel.ResetForTrack(_editViewModel.FilePath);
        }
    }

    // ==================== PAGE LIFECYCLE ====================
    protected override async void OnAppearing()
    {
        base.OnAppearing();
        UpdateThemeButtonLabel();
        _sourcesViewModel.OnAppearing();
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
            _sourcesViewModel.ResetForTrack(pendingPath);
        }
        else if (!string.IsNullOrWhiteSpace(_editViewModel.FilePath) &&
                 !_editViewModel.HasUnsavedChanges &&
                 !_homeViewModel.Tracks.Any(t => string.Equals(t.FilePath, _editViewModel.FilePath, StringComparison.OrdinalIgnoreCase)))
        {
            await _editViewModel.ClearSelectionAsync();
            _sourcesViewModel.ResetForTrack(null);
        }
        else if (!string.IsNullOrWhiteSpace(_editViewModel.FilePath))
        {
            await _editViewModel.RefreshSettingsAsync();
        }

#if WINDOWS
        InfiniteSky.App.Platforms.Windows.WindowsSubfolderPickerDialog.SetAnchor(DesktopSubfolderTriggerButton);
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
        _sourcesViewModel.OnDisappearing();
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
        => _ = _editViewModel.RefreshClipboardImageStateAsync();

    // ==================== TRACK SELECTION & ADJACENT NAVIGATION ====================
    private async void OnDesktopTrackSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelectionChanged)
            return;

        if (e.CurrentSelection.FirstOrDefault() is TrackItem track && track.IsFolderAccessible)
        {
            await SwitchToTrackAsync(track);
        }
    }

    private async Task SwitchToTrackAsync(TrackItem track)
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
        _sourcesViewModel.ResetForTrack(track.FilePath);
    }

    private async Task SelectAdjacentTrackAsync(int delta)
    {
        if (_homeViewModel.Tracks.Count == 0) return;

        int currentIndex = -1;
        for (int i = 0; i < _homeViewModel.Tracks.Count; i++)
        {
            if (string.Equals(_homeViewModel.Tracks[i].FilePath, _editViewModel.FilePath, StringComparison.OrdinalIgnoreCase))
            {
                currentIndex = i;
                break;
            }
        }

        int nextIndex = currentIndex < 0 ? 0 : Math.Clamp(currentIndex + delta, 0, _homeViewModel.Tracks.Count - 1);
        var target = _homeViewModel.Tracks[nextIndex];
        if (!target.IsFolderAccessible) return;

        _suppressSelectionChanged = true;
        try
        {
            _homeViewModel.SelectedTrack = target;
            DesktopTracksCollection.SelectedItem = target;
        }
        finally
        {
            _suppressSelectionChanged = false;
        }

        await SwitchToTrackAsync(target);
        OnScrollToTrackRequested(this, target);
    }

    // ==================== ALBUM ART LIGHTBOX ====================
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

    // ==================== MENU & SHORTCUT HANDLERS ====================
    private void OnAddFolderMenuClicked(object? sender, EventArgs e)
        => _homeViewModel.AddSourceFolderCommand.Execute(null);

    private async void OnRefreshMenuClicked(object? sender, EventArgs e)
    {
        await RefreshLibraryAndCurrentTrackAsync();
    }

    private async Task RefreshLibraryAndCurrentTrackAsync()
    {
        var currentPath = _editViewModel.FilePath;

        // 1. Immediately force-reload the currently open track from disk (<50 ms) before the folder scan,
        // releasing any open WinRT MediaPlayer handle so Windows / Google Drive never serves stale data.
        if (!string.IsNullOrWhiteSpace(currentPath))
        {
            if (!File.Exists(currentPath))
            {
                if (!_editViewModel.HasUnsavedChanges)
                {
                    await _editViewModel.ClearSelectionAsync();
                    _sourcesViewModel.ResetForTrack(null);
                }
            }
            else
            {
                var shouldReload = true;
                if (_editViewModel.HasUnsavedChanges)
                {
                    shouldReload = await DisplayAlertAsync(
                        "Reload Current Track?",
                        "You have unsaved edits for this track. Reloading from disk will discard them.",
                        "Reload from Disk",
                        "Keep My Edits");
                }

                if (shouldReload)
                {
                    await _editViewModel.PlaybackService.ReleaseFileHandleAsync();
                    var resolvedPath = currentPath;
                    _suppressSelectionChanged = true;
                    try
                    {
                        var updatedTrack = await _homeViewModel.RefreshTrackFromDiskAsync(currentPath);
                        if (updatedTrack != null)
                        {
                            resolvedPath = updatedTrack.FilePath;
                            DesktopTracksCollection.SelectedItem = updatedTrack;
                        }
                    }
                    finally
                    {
                        _suppressSelectionChanged = false;
                    }

                    await _editViewModel.LoadFileAsync(resolvedPath);
                    _sourcesViewModel.ResetForTrack(resolvedPath);
                }
            }
        }

        // 2. Run fast incremental folder scan across all configured source folders to pick up other changes.
        _suppressSelectionChanged = true;
        try
        {
            await _homeViewModel.RefreshAsync();
            DesktopTracksCollection.SelectedItem = _homeViewModel.SelectedTrack;
        }
        finally
        {
            _suppressSelectionChanged = false;
        }

        if (_homeViewModel.SelectedTrack != null)
        {
            ScrollTrackIntoViewDeferred(_homeViewModel.SelectedTrack, ScrollToPosition.MakeVisible);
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
            _editViewModel.SaveChangesCommand.Execute(null);
    }

    private async void OnPlayPauseShortcutClicked(object? sender, EventArgs e)
        => await _editViewModel.PlaybackService.TogglePlayPauseAsync();

    // ==================== DRAG & DROP ====================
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
        DropZoneBorder.StrokeThickness = 2;
        DropZoneLabel.Text = "Release to open MP3 / FLAC file";
    }

    private void OnFileDragLeave(object? sender, DragEventArgs e)
    {
        DropZoneBorder.StrokeThickness = 1;
        DropZoneLabel.Text = "Drop MP3 / FLAC file here";
    }

    private async void OnFileDropped(object? sender, DropEventArgs e)
    {
        DropZoneBorder.StrokeThickness = 1;
        DropZoneLabel.Text = "Drop MP3 / FLAC file here";

#if WINDOWS
        try
        {
            if (e.PlatformArgs?.DragEventArgs?.DataView is { } dataView)
                await HandleWindowsStorageDropAsync(dataView);
        }
        catch
        {
            ShowToast("⚠ Could not read dropped item — drop a local .mp3 or .flac file", isWarning: true);
        }
#else
        await Task.CompletedTask;
#endif
    }

#if WINDOWS
    private void AttachWindowsClipboardListener()
    {
        if (_clipboardListenerAttached) return;
        try
        {
            Windows.ApplicationModel.DataTransfer.Clipboard.ContentChanged += OnWindowsClipboardContentChanged;
            _clipboardListenerAttached = true;
        }
        catch { }
    }

    private void DetachWindowsClipboardListener()
    {
        if (!_clipboardListenerAttached) return;
        try { Windows.ApplicationModel.DataTransfer.Clipboard.ContentChanged -= OnWindowsClipboardContentChanged; }
        catch { }
        _clipboardListenerAttached = false;
    }

    private void OnWindowsClipboardContentChanged(object? sender, object e)
        => _ = _editViewModel.RefreshClipboardImageStateAsync();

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
                DropZoneBorder.StrokeThickness = 2;
                DropZoneLabel.Text = "Release to open MP3 / FLAC file";
            });
        }
    }

    private void OnWinNativeDragLeave(object sender, Microsoft.UI.Xaml.DragEventArgs e)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            DropZoneBorder.StrokeThickness = 1;
            DropZoneLabel.Text = "Drop MP3 / FLAC file here";
        });
    }

    private async void OnWinNativeDrop(object sender, Microsoft.UI.Xaml.DragEventArgs e)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            DropZoneBorder.StrokeThickness = 1;
            DropZoneLabel.Text = "Drop MP3 / FLAC file here";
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
                    _sourcesViewModel.ResetForTrack(dropped.FilePath);
                    loadedAny = true;
                    break;
                }
            }
        }

        if (!loadedAny)
            ShowToast("⚠ Only .mp3 and .flac files are supported", isWarning: true);
    }

    private static bool IsModifierDown(Windows.System.VirtualKey key)
        => (Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(key) & Windows.UI.Core.CoreVirtualKeyStates.Down) != 0;

    private async void OnWindowsPreviewKeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        bool ctrl = IsModifierDown(Windows.System.VirtualKey.Control);
        bool alt = IsModifierDown(Windows.System.VirtualKey.Menu);

        if (e.Key == Windows.System.VirtualKey.Escape)
        {
            if (CommandPaletteOverlay.IsVisible)
            {
                e.Handled = true;
                CloseCommandPalette();
                return;
            }
            if (_isNarrowMode && _isNarrowDrawerOpen)
            {
                e.Handled = true;
                _isNarrowDrawerOpen = false;
                ApplyResponsiveLayout();
                return;
            }
        }

        if (ctrl)
        {
            switch (e.Key)
            {
                case Windows.System.VirtualKey.K:
                    e.Handled = true;
                    OnOpenCommandPaletteClicked(this, EventArgs.Empty);
                    return;
                case Windows.System.VirtualKey.Enter:
                    e.Handled = true;
                    await _sourcesViewModel.ApplyTopCandidateAsync();
                    return;
                case Windows.System.VirtualKey.Number1:
                    e.Handled = true;
                    EnsureSourcesVisible();
                    _sourcesViewModel.SelectTab("0");
                    return;
                case Windows.System.VirtualKey.Number2:
                    e.Handled = true;
                    EnsureSourcesVisible();
                    _sourcesViewModel.SelectTab("1");
                    return;
                case Windows.System.VirtualKey.Number3:
                    e.Handled = true;
                    EnsureSourcesVisible();
                    _sourcesViewModel.SelectTab("2");
                    return;
            }
        }

        if (alt)
        {
            if (e.Key == Windows.System.VirtualKey.Down)
            {
                e.Handled = true;
                await SelectAdjacentTrackAsync(+1);
                return;
            }
            if (e.Key == Windows.System.VirtualKey.Up)
            {
                e.Handled = true;
                await SelectAdjacentTrackAsync(-1);
                return;
            }
        }

        if (e.Key == Windows.System.VirtualKey.F5)
        {
            e.Handled = true;
            await RefreshLibraryAndCurrentTrackAsync();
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
