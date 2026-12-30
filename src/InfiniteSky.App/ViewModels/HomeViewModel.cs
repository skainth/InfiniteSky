using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using InfiniteSky.App.Services;
using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Models;
using InfiniteSky.Core.Services.Scanner;

namespace InfiniteSky.App.ViewModels;

public sealed class SubfolderFilterOption
{
    public string DisplayName { get; init; } = "All subfolders";
    public string? FolderPath { get; init; }
    public override string ToString() => DisplayName;
}

public partial class HomeViewModel : ObservableObject, IQueryAttributable
{
    /// <summary>
    /// Tracks the file path most recently saved so Home / DesktopMainPage can pre-select
    /// and scroll it into view upon returning to //MainPage.
    /// </summary>
    public static string? PendingSelectedFilePath { get; set; }

    public event EventHandler<TrackItem>? ScrollToTrackRequested;
    public event EventHandler<string>? StatusToastRequested;
    public event EventHandler<IReadOnlyList<TrackItem>>? MissingTracksPruned;
    private readonly ILibraryScanner _scanner;
    private readonly ISettingsService _settingsService;
    private readonly IPlatformFolderService _platformFolderService;
    private readonly IAudioPlaybackService _playbackService;
    private readonly ArtworkVisualService _artworkVisuals;
    private readonly TrackPreloadService _trackPreloadService;

    private AppSettings _settings = new();
    private CancellationTokenSource? _thumbCts;
    private CancellationTokenSource? _searchDebounceCts;
    private CancellationTokenSource? _queryCts;
    private CancellationTokenSource? _startupScanCts;
    private Task? _startupScanTask;
    private bool _isInitializing;
    private bool _hasPrunedOnLaunch;
    private int _launchPrunedCount;
    private bool _hasRunStartupScan;
    private bool _isRefreshRunning;
    private bool _isNavigating;
    private SubfolderTreeNode _subfolderTreeRoot = new() { Name = "All" };
    private int _subfolderLeafCount;

    public string AppVersionBadge => AppVersionInfo.ShortVersion;
    public string AppVersionTooltip => AppVersionInfo.TooltipText;

    public ObservableCollection<TrackItem> Tracks { get; } = new();
    public ObservableCollection<SourceFolderConfig> AccessLostFolders { get; } = new();
    public ObservableCollection<string> SourceFolderOptions { get; } = new() { "All" };
    public ObservableCollection<SubfolderFilterOption> SubfolderOptions { get; } = new() { new SubfolderFilterOption() };
    public ObservableCollection<string> RecentSearches { get; } = new();

    public IReadOnlyList<string> SortDisplayOptions { get; } = new[]
    {
        "Date Added (Newest)",
        "Date Added (Oldest)",
        "File Name (A–Z)",
        "Title (A–Z)",
        "Artist (A–Z)",
        "Date Modified (Newest)"
    };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowRecentSearches))]
    private string _searchQuery = string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedSourceFolderShortLabel))]
    [NotifyPropertyChangedFor(nameof(IsSourceFilterActive))]
    private string _selectedSourceFolder = "All";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSubfolderFilterActive))]
    [NotifyPropertyChangedFor(nameof(SelectedSubfolderShortLabel))]
    [NotifyPropertyChangedFor(nameof(SelectedSubfolderDesktopLabel))]
    [NotifyPropertyChangedFor(nameof(SelectedSubfolderTooltip))]
    private SubfolderFilterOption? _selectedSubfolderOption;
    [ObservableProperty] private bool _hasSubfolders;
    [ObservableProperty] private string _selectedFormatFilter = "All";
    [ObservableProperty] private string _selectedLyricsFilter = "All";
    [ObservableProperty] private string _selectedHealthFilter = "All";
    [ObservableProperty] private string _selectedQualityFilter = "All";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsScanningOrAnalyzing))]
    [NotifyPropertyChangedFor(nameof(IsBackgroundProcessing))]
    private bool _isAnalyzingQuality;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedSortShortLabel))]
    private int _selectedSortIndex;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsScanningOrAnalyzing))]
    private bool _isRefreshing;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsScanningOrAnalyzing))]
    [NotifyPropertyChangedFor(nameof(IsBackgroundProcessing))]
    private bool _isScanning;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _fileCountText = "0 files found";
    [ObservableProperty] private string _statusBannerText = string.Empty;
    [ObservableProperty] private bool _hasAccessLostFolders;
    [ObservableProperty] private TrackItem? _selectedTrack;

    public HomeViewModel(
        ILibraryScanner scanner,
        ISettingsService settingsService,
        IPlatformFolderService platformFolderService,
        IAudioPlaybackService playbackService,
        ArtworkVisualService artworkVisuals,
        TrackPreloadService trackPreloadService)
    {
        _scanner = scanner;
        _settingsService = settingsService;
        _platformFolderService = platformFolderService;
        _playbackService = playbackService;
        _artworkVisuals = artworkVisuals;
        _trackPreloadService = trackPreloadService;
    }

    public bool IsScanningOrAnalyzing => IsRefreshing || IsScanning || IsAnalyzingQuality;
    public bool IsBackgroundProcessing => IsScanning || IsAnalyzingQuality;

    public bool IsSourceFilterActive =>
        !string.IsNullOrWhiteSpace(SelectedSourceFolder) &&
        !string.Equals(SelectedSourceFolder, "All", StringComparison.OrdinalIgnoreCase);

    public bool IsSubfolderFilterActive =>
        !string.IsNullOrWhiteSpace(SelectedSubfolderOption?.FolderPath);

    public string SelectedSubfolderShortLabel
    {
        get
        {
            if (!IsSubfolderFilterActive)
                return "Subfolders ▾";

            var path = SelectedSubfolderOption!.FolderPath!;
            var trimmed = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var leaf = Path.GetFileName(trimmed);
            var label = string.IsNullOrWhiteSpace(leaf) ? SelectedSubfolderOption.DisplayName : leaf;
            return $"{label} ▾";
        }
    }

    public string SelectedSubfolderDesktopLabel =>
        IsSubfolderFilterActive
            ? SelectedSubfolderOption!.DisplayName
            : "All subfolders";

    public string SelectedSubfolderTooltip =>
        IsSubfolderFilterActive
            ? SelectedSubfolderOption!.FolderPath!
            : "Filter library by subfolder";

    public bool HasRecentSearches => RecentSearches.Count > 0;

    public bool ShowRecentSearches => HasRecentSearches && string.IsNullOrWhiteSpace(SearchQuery);

    public string SelectedSourceFolderShortLabel
    {
        get
        {
            if (!IsSourceFilterActive) return "All ▾";
            var trimmed = SelectedSourceFolder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var name = Path.GetFileName(trimmed);
            return string.IsNullOrWhiteSpace(name) ? $"{trimmed} ▾" : $"{name} ▾";
        }
    }

    public string SelectedSortShortLabel => SelectedSortIndex switch
    {
        0 => "Newest ▾",
        1 => "Oldest ▾",
        2 => "A–Z ▾",
        3 => "Title ▾",
        4 => "Artist ▾",
        5 => "Modified ▾",
        _ => "Newest ▾"
    };

    public TrackSortOrder CurrentSortOrder => SelectedSortIndex switch
    {
        0 => TrackSortOrder.DateAddedNewest,
        1 => TrackSortOrder.DateAddedOldest,
        2 => TrackSortOrder.FileNameAsc,
        3 => TrackSortOrder.TitleAsc,
        4 => TrackSortOrder.ArtistAsc,
        5 => TrackSortOrder.DateModifiedNewest,
        _ => TrackSortOrder.DateAddedNewest
    };

    partial void OnSearchQueryChanged(string value)
    {
        if (_isInitializing) return;
        DebouncedQueryTracks();
    }

    partial void OnSelectedSourceFolderChanged(string value)
    {
        if (_isInitializing) return;
        _ = RefreshSubfoldersAndQueryAsync();
    }

    partial void OnSelectedSubfolderOptionChanged(SubfolderFilterOption? value)
    {
        if (_isInitializing) return;
        _ = QueryTracksAsync();
    }

    partial void OnSelectedTrackChanged(TrackItem? value)
    {
        if (_isInitializing || value == null) return;
        if (!string.IsNullOrWhiteSpace(SearchQuery) && SearchQuery.Trim().Length >= 2)
        {
            _ = RecordRecentSearchAsync(SearchQuery);
        }
    }

    partial void OnSelectedFormatFilterChanged(string value)
    {
        if (_isInitializing) return;
        _ = QueryTracksAsync();
    }

    partial void OnSelectedLyricsFilterChanged(string value)
    {
        if (_isInitializing) return;
        _ = QueryTracksAsync();
    }

    partial void OnSelectedHealthFilterChanged(string value)
    {
        if (_isInitializing) return;
        _ = QueryTracksAsync();
    }

    partial void OnSelectedQualityFilterChanged(string value)
    {
        if (_isInitializing) return;
        _ = QueryTracksAsync();
    }

    partial void OnSelectedSortIndexChanged(int value)
    {
        if (_isInitializing) return;
        _settings.LastSortOrder = CurrentSortOrder;
        _ = _settingsService.SaveAsync(_settings);
        _ = QueryTracksAsync();
    }

    private void DebouncedQueryTracks()
    {
        _searchDebounceCts?.Cancel();
        _searchDebounceCts?.Dispose();
        _searchDebounceCts = new CancellationTokenSource();
        var ct = _searchDebounceCts.Token;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(160, ct);
                if (!ct.IsCancellationRequested)
                {
                    await MainThread.InvokeOnMainThreadAsync(() => QueryTracksAsync());
                }
            }
            catch (OperationCanceledException)
            {
                // Superseded by newer keystroke.
            }
        }, ct);
    }

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("SelectedFilePath", out var pathObj) &&
            pathObj is string filePath &&
            !string.IsNullOrWhiteSpace(filePath))
        {
            PendingSelectedFilePath = filePath;
        }
    }

    public async Task<TrackItem?> RefreshAndSelectTrackAsync(string filePath)
    {
        PendingSelectedFilePath = filePath;
        await QueryTracksAsync();
        return SelectedTrack;
    }

    [RelayCommand]
    public async Task InitializeAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        _isInitializing = true;
        var prunedOnLaunch = new List<TrackItem>();
        try
        {
            _settings = await _settingsService.LoadAsync();
            SelectedSortIndex = (int)_settings.LastSortOrder;
            RebuildSourceFolderOptions();
            LoadRecentSearchesFromSettings();
            await CheckAllSourceFoldersAccessAsync();

            // Reconcile externally removed files immediately at launch (Windows & Android)
            // before querying SQLite so deleted files never appear as ghost entries.
            if (!_hasPrunedOnLaunch)
            {
                _hasPrunedOnLaunch = true;
                try
                {
                    prunedOnLaunch = await Task.Run(() => _scanner.PruneMissingTracksAsync());
                    foreach (var removed in prunedOnLaunch)
                    {
                        _artworkVisuals.InvalidateThumbnail(removed);
                    }
                }
                catch
                {
                    // Non-fatal; startup incremental scan will retry reconciliation.
                }
            }

            await RefreshSubfolderOptionsAsync();
            await QueryTracksAsync();
        }
        finally
        {
            _isInitializing = false;
            IsBusy = false;
        }

        if (prunedOnLaunch.Count > 0)
        {
            Interlocked.Add(ref _launchPrunedCount, prunedOnLaunch.Count);
            MissingTracksPruned?.Invoke(this, prunedOnLaunch);
        }

        // PRD FR-1.1: Non-blocking incremental background scan once per app launch so
        // deleted, moved, orphaned, or newly added files are reconciled without blocking startup.
        if (!_hasRunStartupScan)
        {
            _hasRunStartupScan = true;
            _startupScanTask = RunStartupIncrementalScanAsync();
        }
    }

    private void SetIsRefreshingOnMainThread(bool value)
    {
        if (MainThread.IsMainThread)
            IsRefreshing = value;
        else
            MainThread.BeginInvokeOnMainThread(() => IsRefreshing = value);
    }

    private void SetIsScanningOnMainThread(bool value)
    {
        if (MainThread.IsMainThread)
            IsScanning = value;
        else
            MainThread.BeginInvokeOnMainThread(() => IsScanning = value);
    }

    private async Task RunStartupIncrementalScanAsync()
    {
        if (IsScanning || _isRefreshRunning) return;
        SetIsScanningOnMainThread(true);
        _startupScanCts?.Cancel();
        _startupScanCts?.Dispose();
        _startupScanCts = new CancellationTokenSource();
        var ct = _startupScanCts.Token;
        int totalRemoved = 0;
        bool completedNormally = false;
        try
        {
            var progress = new Progress<ScanProgress>(p =>
            {
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    if (!ct.IsCancellationRequested && IsScanning)
                        StatusBannerText = $"Scanning… {p.ScannedFiles} files";
                });
            });

            var result = await _scanner.ScanAllFoldersAsync(progress, ct);
            if (ct.IsCancellationRequested)
                return;

            completedNormally = true;
            totalRemoved = result.RemovedFiles + Interlocked.Exchange(ref _launchPrunedCount, 0);

            await MainThread.InvokeOnMainThreadAsync(async () =>
            {
                StatusBannerText = string.Empty;
                if (result.AddedFiles > 0 || result.UpdatedFiles > 0 || result.RemovedFiles > 0)
                {
                    await RefreshSubfolderOptionsAsync();
                    await QueryTracksAsync();
                }
            });
        }
        catch (OperationCanceledException)
        {
            MainThread.BeginInvokeOnMainThread(() => StatusBannerText = string.Empty);
        }
        catch
        {
            MainThread.BeginInvokeOnMainThread(() => StatusBannerText = string.Empty);
        }
        finally
        {
            SetIsScanningOnMainThread(false);
        }

        if (completedNormally && totalRemoved > 0)
        {
            var toast = totalRemoved == 1
                ? "✓ Removed 1 missing file from library"
                : $"✓ Removed {totalRemoved} missing files from library";
            MainThread.BeginInvokeOnMainThread(() => StatusToastRequested?.Invoke(this, toast));
        }
    }

    public async Task<TrackItem?> RefreshTrackFromDiskAsync(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return null;

        var updated = await _scanner.RefreshTrackFromDiskAsync(filePath);
        if (updated == null)
            return null;

        _artworkVisuals.InvalidateThumbnail(updated);

        for (int i = 0; i < Tracks.Count; i++)
        {
            if (string.Equals(Tracks[i].FilePath, updated.FilePath, StringComparison.OrdinalIgnoreCase) ||
                (Tracks[i].Id > 0 && Tracks[i].Id == updated.Id))
            {
                var wasSelected = ReferenceEquals(SelectedTrack, Tracks[i]) ||
                    string.Equals(SelectedTrack?.FilePath, Tracks[i].FilePath, StringComparison.OrdinalIgnoreCase);
                Tracks[i] = updated;
                if (wasSelected)
                    SelectedTrack = updated;
                StartThumbnailHydration(new List<TrackItem> { updated });
                break;
            }
        }

        return updated;
    }

    [RelayCommand]
    public async Task RefreshAsync()
    {
        // Note: On Android, MAUI RefreshView sets IsRefreshing = true via TwoWay binding
        // BEFORE invoking RefreshCommand, so re-entrancy must be guarded by _isRefreshRunning
        // (never `if (IsRefreshing) return;`, which deadlocks the pull-to-refresh spinner).
        if (_isRefreshRunning) return;

        // If the startup background scan is still running, cancel it so explicit Refresh runs immediately.
        if (_startupScanTask is { IsCompleted: false })
        {
            _startupScanCts?.Cancel();
            try { await _startupScanTask; } catch { }
        }

        if (IsScanning)
        {
            SetIsRefreshingOnMainThread(false);
            return;
        }

        _isRefreshRunning = true;
        SetIsRefreshingOnMainThread(true);
        StatusBannerText = "Scanning folders…";
        try
        {
            _settings = await _settingsService.LoadAsync();
            _isInitializing = true;
            try
            {
                RebuildSourceFolderOptions();
            }
            finally
            {
                _isInitializing = false;
            }
            await CheckAllSourceFoldersAccessAsync();

            var progress = new Progress<ScanProgress>(p =>
            {
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    if (_isRefreshRunning)
                        StatusBannerText = $"Scanning… {p.ScannedFiles} files";
                });
            });
            var result = await _scanner.ScanAllFoldersAsync(progress, forceRescan: false);
            StatusBannerText = string.Empty;
            await QueryTracksAsync(forceRefreshThumbnails: true);

            var summary = (result.AddedFiles == 0 && result.UpdatedFiles == 0 && result.RemovedFiles == 0)
                ? $"✓ Library up to date ({result.ScannedFiles} files)"
                : $"✓ Rescanned: +{result.AddedFiles} added, ~{result.UpdatedFiles} updated, -{result.RemovedFiles} removed";
            StatusToastRequested?.Invoke(this, summary);
        }
        finally
        {
            StatusBannerText = string.Empty;
            _isRefreshRunning = false;
            SetIsRefreshingOnMainThread(false);
        }
    }

    public async Task RemoveStaleTrackAsync(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return;
        await _scanner.RemoveTrackByPathAsync(filePath);
        var match = Tracks.FirstOrDefault(t => string.Equals(t.FilePath, filePath, StringComparison.OrdinalIgnoreCase));
        if (match != null)
        {
            if (ReferenceEquals(SelectedTrack, match))
                SelectedTrack = null;
            Tracks.Remove(match);
            FileCountText = Tracks.Count == 1 ? "1 file found" : $"{Tracks.Count} files found";
        }
    }

    [RelayCommand]
    private void SelectFormatFilter(string format)
    {
        SelectedFormatFilter = format;
    }

    [RelayCommand]
    private void SelectLyricsFilter(string filter)
    {
        SelectedLyricsFilter = filter;
    }

    [RelayCommand]
    private void SelectHealthFilter(string filter)
    {
        SelectedHealthFilter = string.IsNullOrWhiteSpace(filter) ? "All" : filter;
    }

    [RelayCommand]
    private void ToggleHealthFilter(string filter)
    {
        if (string.IsNullOrWhiteSpace(filter))
        {
            SelectedHealthFilter = "All";
            return;
        }

        SelectedHealthFilter = string.Equals(SelectedHealthFilter, filter, StringComparison.OrdinalIgnoreCase)
            ? "All"
            : filter;
    }

    [RelayCommand]
    private void SelectQualityFilter(string filter)
    {
        SelectedQualityFilter = string.IsNullOrWhiteSpace(filter) ? "All" : filter;
    }

    [RelayCommand]
    private void ToggleQualityFilter(string filter)
    {
        if (string.IsNullOrWhiteSpace(filter))
        {
            SelectedQualityFilter = "All";
            return;
        }

        SelectedQualityFilter = string.Equals(SelectedQualityFilter, filter, StringComparison.OrdinalIgnoreCase)
            ? "All"
            : filter;
    }

    [RelayCommand]
    public async Task AnalyzeLibraryQualityAsync()
    {
        if (IsAnalyzingQuality || IsRefreshing || IsScanning) return;
        IsAnalyzingQuality = true;
        StatusBannerText = "Analyzing audio quality…";
        try
        {
            var progress = new Progress<ScanProgress>(p =>
            {
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    if (!IsAnalyzingQuality) return;
                    StatusBannerText = p.TotalFiles > 0
                        ? $"Analyzing audio quality… {p.ScannedFiles} / {p.TotalFiles} files"
                        : $"Analyzing audio quality… {p.ScannedFiles} files";
                });
            });

            // Analyze unanalyzed tracks first; if all tracks already have results, re-analyze all.
            var analyzed = await _scanner.AnalyzeAllTracksQualityAsync(progress, forceReanalyze: false);
            if (analyzed == 0 && Tracks.Count > 0)
            {
                analyzed = await _scanner.AnalyzeAllTracksQualityAsync(progress, forceReanalyze: true);
            }

            await QueryTracksAsync();
            StatusToastRequested?.Invoke(this, analyzed > 0
                ? $"✓ Audio quality analyzed ({analyzed} file{(analyzed == 1 ? "" : "s")})"
                : "✓ Audio quality check complete");
        }
        finally
        {
            StatusBannerText = string.Empty;
            IsAnalyzingQuality = false;
        }
    }

    public void UpdateTrackQualityInPlace(TrackItem updated)
    {
        if (updated == null) return;
        for (int i = 0; i < Tracks.Count; i++)
        {
            if (string.Equals(Tracks[i].FilePath, updated.FilePath, StringComparison.OrdinalIgnoreCase) ||
                (Tracks[i].Id > 0 && Tracks[i].Id == updated.Id))
            {
                Tracks[i].ApplyQualityResult(updated.ToQualityResult());
                break;
            }
        }
    }

    [RelayCommand]
    private async Task ChooseSubfolderFilterAsync()
    {
        if (!HasSubfolders && SubfolderOptions.Count <= 1)
            return;

        var request = new SubfolderPickerRequest
        {
            Title = "Subfolders",
            RootNode = _subfolderTreeRoot,
            SelectedFolderPath = SelectedSubfolderOption?.FolderPath,
            InitialCrumbPath = SubfolderTreeBuilder.ComputeInitialCrumbPath(
                _subfolderTreeRoot,
                SelectedSubfolderOption?.FolderPath),
            TotalLeafFolderCount = _subfolderLeafCount
        };

        var result = await _platformFolderService.PickSubfolderAsync(request);
        if (result != null)
        {
            if (result.Cancelled)
                return;

            if (result.IsAllSubfolders || string.IsNullOrWhiteSpace(result.SelectedFolderPath))
            {
                SelectedSubfolderOption = SubfolderOptions.FirstOrDefault()
                    ?? new SubfolderFilterOption { DisplayName = "All subfolders", FolderPath = null };
                return;
            }

            var existing = SubfolderOptions.FirstOrDefault(o =>
                !string.IsNullOrWhiteSpace(o.FolderPath) &&
                string.Equals(o.FolderPath, result.SelectedFolderPath, StringComparison.OrdinalIgnoreCase));

            if (existing != null)
            {
                SelectedSubfolderOption = existing;
            }
            else
            {
                var sourceFilter = string.Equals(SelectedSourceFolder, "All", StringComparison.OrdinalIgnoreCase)
                    ? null
                    : SelectedSourceFolder;
                SelectedSubfolderOption = new SubfolderFilterOption
                {
                    DisplayName = FormatSubfolderDisplayLabel(result.SelectedFolderPath, sourceFilter),
                    FolderPath = result.SelectedFolderPath
                };
            }
            return;
        }

        // Fallback if platform does not provide a native Breadcrumb Drill-Down picker
        var page = Shell.Current?.CurrentPage;
        if (page == null || SubfolderOptions.Count <= 1) return;

        var options = SubfolderOptions.Select(o => o.DisplayName).ToArray();
        var picked = await page.DisplayActionSheetAsync("Jump to Subfolder", "Cancel", null, options);
        if (string.IsNullOrWhiteSpace(picked) || picked == "Cancel") return;

        var match = SubfolderOptions.FirstOrDefault(o => string.Equals(o.DisplayName, picked, StringComparison.Ordinal));
        if (match != null)
        {
            SelectedSubfolderOption = match;
        }
    }

    [RelayCommand]
    private void ClearSubfolderFilter()
    {
        SelectedSubfolderOption = SubfolderOptions.FirstOrDefault();
    }

    [RelayCommand]
    private async Task SubmitSearchAsync()
    {
        _searchDebounceCts?.Cancel();
        if (!string.IsNullOrWhiteSpace(SearchQuery) && SearchQuery.Trim().Length >= 2)
        {
            await RecordRecentSearchAsync(SearchQuery);
        }
        await QueryTracksAsync();
    }

    [RelayCommand]
    private void ApplyRecentSearch(string? term)
    {
        if (string.IsNullOrWhiteSpace(term)) return;
        SearchQuery = term.Trim();
    }

    [RelayCommand]
    private async Task ClearRecentSearchesAsync()
    {
        if (RecentSearches.Count == 0) return;
        RecentSearches.Clear();
        OnPropertyChanged(nameof(HasRecentSearches));
        OnPropertyChanged(nameof(ShowRecentSearches));
        _settings.RecentSearches.Clear();
        await _settingsService.SaveAsync(_settings);
    }

    private void LoadRecentSearchesFromSettings()
    {
        RecentSearches.Clear();
        foreach (var item in _settings.RecentSearches.Take(6))
        {
            if (!string.IsNullOrWhiteSpace(item))
                RecentSearches.Add(item.Trim());
        }
        OnPropertyChanged(nameof(HasRecentSearches));
        OnPropertyChanged(nameof(ShowRecentSearches));
    }

    private async Task RecordRecentSearchAsync(string? rawQuery)
    {
        var trimmed = rawQuery?.Trim();
        if (string.IsNullOrWhiteSpace(trimmed) || trimmed.Length < 2)
            return;

        await MainThread.InvokeOnMainThreadAsync(() =>
        {
            for (int i = RecentSearches.Count - 1; i >= 0; i--)
            {
                if (string.Equals(RecentSearches[i], trimmed, StringComparison.OrdinalIgnoreCase))
                    RecentSearches.RemoveAt(i);
            }
            RecentSearches.Insert(0, trimmed);
            while (RecentSearches.Count > 6)
            {
                RecentSearches.RemoveAt(RecentSearches.Count - 1);
            }
            OnPropertyChanged(nameof(HasRecentSearches));
            OnPropertyChanged(nameof(ShowRecentSearches));
        });

        _settings.RecentSearches = RecentSearches.ToList();
        try
        {
            await _settingsService.SaveAsync(_settings);
        }
        catch
        {
            // Non-fatal persistence error.
        }
    }

    private async Task RefreshSubfoldersAndQueryAsync()
    {
        await RefreshSubfolderOptionsAsync();
        await QueryTracksAsync();
    }

    private async Task RefreshSubfolderOptionsAsync()
    {
        var sourceFilter = string.Equals(SelectedSourceFolder, "All", StringComparison.OrdinalIgnoreCase)
            ? null
            : SelectedSourceFolder;

        SubfolderDiscoveryResult discovery;
        try
        {
            discovery = await _scanner.GetSubfolderSummaryAsync(sourceFilter);
        }
        catch
        {
            return;
        }

        var treeRoot = SubfolderTreeBuilder.Build(discovery, _settings.SourceFolders, sourceFilter);
        var leafCount = SubfolderTreeBuilder.CountFoldersWithTracks(treeRoot);

        var previousPath = SelectedSubfolderOption?.FolderPath;
        var allOption = new SubfolderFilterOption { DisplayName = "All subfolders", FolderPath = null };
        var desired = new List<SubfolderFilterOption> { allOption };

        var rawLabels = discovery.Subfolders
            .Select(info => (Path: info.FolderPath, Label: FormatSubfolderDisplayLabel(info.FolderPath, sourceFilter)))
            .ToList();
        var duplicateLabels = rawLabels
            .GroupBy(x => x.Label, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var item in rawLabels)
        {
            var label = item.Label;
            if (duplicateLabels.Contains(label))
            {
                var owner = FindOwningSourceRoot(item.Path);
                var ownerLeaf = !string.IsNullOrWhiteSpace(owner)
                    ? Path.GetFileName(owner.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
                    : null;
                if (!string.IsNullOrWhiteSpace(ownerLeaf))
                    label = $"{ownerLeaf} / {label}";
            }

            desired.Add(new SubfolderFilterOption
            {
                DisplayName = label,
                FolderPath = item.Path
            });
        }

        var prevInit = _isInitializing;
        _isInitializing = true;
        try
        {
            _subfolderTreeRoot = treeRoot;
            _subfolderLeafCount = leafCount;

            SubfolderOptions.Clear();
            foreach (var opt in desired)
            {
                SubfolderOptions.Add(opt);
            }

            HasSubfolders = treeRoot.Children.Count > 0;
            SubfolderFilterOption? matched = null;
            if (!string.IsNullOrWhiteSpace(previousPath))
            {
                matched = desired.FirstOrDefault(o => string.Equals(o.FolderPath, previousPath, StringComparison.OrdinalIgnoreCase));
                if (matched == null)
                {
                    // Preserve intermediate parent folder selection (e.g., "Albums") if it still exists in the tree.
                    var treeNode = SubfolderTreeBuilder.FindNodeByPath(treeRoot, previousPath);
                    if (treeNode != null && !string.IsNullOrWhiteSpace(treeNode.FullPath))
                    {
                        matched = new SubfolderFilterOption
                        {
                            DisplayName = FormatSubfolderDisplayLabel(treeNode.FullPath, sourceFilter),
                            FolderPath = treeNode.FullPath
                        };
                    }
                }
            }

            SelectedSubfolderOption = matched ?? allOption;
        }
        finally
        {
            _isInitializing = prevInit;
        }
    }

    private string FormatSubfolderDisplayLabel(string folderPath, string? activeSourceFilter)
    {
        var root = !string.IsNullOrWhiteSpace(activeSourceFilter)
            ? activeSourceFilter
            : FindOwningSourceRoot(folderPath);

        if (!string.IsNullOrWhiteSpace(root))
        {
            var trimmedRoot = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var trimmedFolder = folderPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (trimmedFolder.StartsWith(trimmedRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
                trimmedFolder.StartsWith(trimmedRoot + Path.AltDirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                var rel = trimmedFolder.Substring(trimmedRoot.Length + 1);
                if (!string.IsNullOrWhiteSpace(rel))
                {
                    return rel.Replace('\\', '/').Replace("/", " / ");
                }
            }
        }

        var leaf = Path.GetFileName(folderPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        return string.IsNullOrWhiteSpace(leaf) ? folderPath : leaf;
    }

    private string? FindOwningSourceRoot(string folderPath)
    {
        string? best = null;
        foreach (var sf in _settings.SourceFolders)
        {
            if (string.IsNullOrWhiteSpace(sf.Path)) continue;
            var root = sf.Path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (folderPath.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
                folderPath.StartsWith(root + Path.AltDirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                if (best == null || root.Length > best.Length)
                    best = root;
            }
        }
        return best;
    }

    [RelayCommand]
    private async Task ChooseSourceFolderFilterAsync()
    {
        var page = Shell.Current?.CurrentPage;
        if (page == null || SourceFolderOptions.Count == 0) return;

        var options = SourceFolderOptions.ToArray();
        var picked = await page.DisplayActionSheetAsync("Filter by Source Folder", "Cancel", null, options);
        if (string.IsNullOrWhiteSpace(picked) || picked == "Cancel") return;
        SelectedSourceFolder = picked;
    }

    [RelayCommand]
    private async Task ChooseSortOrderAsync()
    {
        var page = Shell.Current?.CurrentPage;
        if (page == null) return;

        var options = SortDisplayOptions.ToArray();
        var picked = await page.DisplayActionSheetAsync("Sort Library", "Cancel", null, options);
        if (string.IsNullOrWhiteSpace(picked) || picked == "Cancel") return;

        for (int i = 0; i < options.Length; i++)
        {
            if (string.Equals(options[i], picked, StringComparison.Ordinal))
            {
                SelectedSortIndex = i;
                break;
            }
        }
    }

    [RelayCommand]
    public async Task AddSourceFolderAsync()
    {
        var picked = await _platformFolderService.PickFolderAsync();
        if (string.IsNullOrWhiteSpace(picked))
            return;

        _settings = await _settingsService.LoadAsync();
        if (_settings.SourceFolders.Any(f => string.Equals(f.Path, picked, StringComparison.OrdinalIgnoreCase)))
        {
            StatusToastRequested?.Invoke(this, $"Folder already added: {Path.GetFileName(picked)}");
            return;
        }

        var access = await _platformFolderService.CheckFolderAccessAsync(picked);
        var folder = new SourceFolderConfig
        {
            Path = picked,
            CanRead = access.CanRead,
            CanWrite = access.CanWrite,
            IsAccessible = access.Exists && access.CanRead
        };

        _settings.SourceFolders.Add(folder);
        await _settingsService.SaveAsync(_settings);

        _isInitializing = true;
        try
        {
            RebuildSourceFolderOptions();
            SelectedSourceFolder = "All";
        }
        finally
        {
            _isInitializing = false;
        }

        IsBusy = true;
        SetIsScanningOnMainThread(true);
        StatusBannerText = "Scanning added folder…";
        try
        {
            var progress = new Progress<ScanProgress>(p =>
            {
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    if (IsScanning)
                        StatusBannerText = $"Scanning… {p.ScannedFiles} files";
                });
            });
            var result = await _scanner.ScanFolderAsync(folder, progress);
            await CheckAllSourceFoldersAccessAsync();
            await QueryTracksAsync();
            StatusToastRequested?.Invoke(this, $"✓ Added folder: +{result.AddedFiles} file{(result.AddedFiles == 1 ? "" : "s")}");
        }
        finally
        {
            StatusBannerText = string.Empty;
            SetIsScanningOnMainThread(false);
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task RegrantFolderAsync(SourceFolderConfig folder)
    {
        if (_platformFolderService.IsAndroid && !_platformFolderService.HasAllFilesAccess())
        {
            await _platformFolderService.OpenAllFilesAccessSettingsAsync();
            return;
        }

        var picked = await _platformFolderService.PickFolderAsync();
        if (!string.IsNullOrWhiteSpace(picked))
        {
            folder.Path = picked;
            await _settingsService.SaveAsync(_settings);
            await RetryFolderAsync(folder);
        }
    }

    [RelayCommand]
    private async Task RetryFolderAsync(SourceFolderConfig folder)
    {
        var access = await _platformFolderService.CheckFolderAccessAsync(folder.Path);
        folder.CanRead = access.CanRead;
        folder.CanWrite = access.CanWrite;
        folder.IsAccessible = access.Exists && access.CanRead;
        await _settingsService.SaveAsync(_settings);

        await CheckAllSourceFoldersAccessAsync();
        if (folder.IsAccessible)
        {
            await _scanner.ScanFolderAsync(folder);
        }
        await QueryTracksAsync();
    }

    public async Task RefreshAccessLostFoldersOnResumeAsync()
    {
        if (IsBusy || !HasAccessLostFolders)
            return;

        var previouslyLost = AccessLostFolders.Select(f => f.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        _settings = await _settingsService.LoadAsync();
        await CheckAllSourceFoldersAccessAsync();

        foreach (var folder in _settings.SourceFolders)
        {
            if (folder.IsAccessible && previouslyLost.Contains(folder.Path))
            {
                await _scanner.ScanFolderAsync(folder);
            }
        }

        await _settingsService.SaveAsync(_settings);
        await QueryTracksAsync();
    }

    [RelayCommand]
    private async Task RemoveLostFolderAsync(SourceFolderConfig folder)
    {
        _settings = await _settingsService.LoadAsync();
        _settings.SourceFolders.RemoveAll(f =>
            f.Id == folder.Id ||
            string.Equals(f.Path, folder.Path, StringComparison.OrdinalIgnoreCase));
        await _settingsService.SaveAsync(_settings);
        await _scanner.RemoveTracksForFolderAsync(folder.Path);

        _isInitializing = true;
        try
        {
            RebuildSourceFolderOptions();
            SelectedSourceFolder = "All";
        }
        finally
        {
            _isInitializing = false;
        }
        await CheckAllSourceFoldersAccessAsync();
        await QueryTracksAsync();
    }

    [RelayCommand]
    public async Task OpenTrackDetailsAsync(TrackItem? track)
    {
        if (track == null || !track.IsFolderAccessible || _isNavigating) return;
        _isNavigating = true;
        try
        {
            var isDark = Application.Current?.RequestedTheme == AppTheme.Dark;
            var preloadTask = _trackPreloadService.StartPreload(track, isDark);
            await Shell.Current.GoToAsync("FileDetailsPage", new ShellNavigationQueryParameters
            {
                ["FilePath"] = track.FilePath,
                ["Track"] = track,
                ["PreloadTask"] = preloadTask
            });
        }
        finally
        {
            _isNavigating = false;
        }
    }

    [RelayCommand]
    public async Task OpenTrackIdentificationAsync(TrackItem? track)
    {
        if (track == null || !track.IsFolderAccessible || _isNavigating) return;
        _isNavigating = true;
        try
        {
            // Prototype B (Android 2-screen flow): open Always-Visible Editor and immediately
            // snap the peeking bottom Sources sheet to half-height + run unified Search.
            var isDark = Application.Current?.RequestedTheme == AppTheme.Dark;
            var preloadTask = _trackPreloadService.StartPreload(track, isDark);
            await Shell.Current.GoToAsync("EditMetadataPage", new ShellNavigationQueryParameters
            {
                ["FilePath"] = track.FilePath,
                ["Track"] = track,
                ["PreloadTask"] = preloadTask,
                ["AutoSearch"] = true
            });
        }
        finally
        {
            _isNavigating = false;
        }
    }

    [RelayCommand]
    public async Task OpenManualEditAsync(TrackItem? track)
    {
        if (track == null || !track.IsFolderAccessible || _isNavigating) return;
        _isNavigating = true;
        try
        {
            var isDark = Application.Current?.RequestedTheme == AppTheme.Dark;
            var preloadTask = _trackPreloadService.StartPreload(track, isDark);
            await Shell.Current.GoToAsync("EditMetadataPage", new ShellNavigationQueryParameters
            {
                ["FilePath"] = track.FilePath,
                ["Track"] = track,
                ["PreloadTask"] = preloadTask
            });
        }
        finally
        {
            _isNavigating = false;
        }
    }

    public bool IsWindowsPlatform => _platformFolderService.IsWindows;

    public string BuildDeleteConfirmationMessage(TrackItem track, bool hasUnsavedEdits = false)
    {
        var sizeText = FormatFileSize(track.FileSizeBytes);
        var folder = string.IsNullOrWhiteSpace(track.FolderPath)
            ? Path.GetDirectoryName(track.FilePath) ?? string.Empty
            : track.FolderPath;

        var lines = new List<string>
        {
            track.FileName,
            $"{folder} ({sizeText})"
        };

        if (track.HasQualityResult && !string.IsNullOrWhiteSpace(track.QualityBadgeText))
        {
            lines.Add($"Audio quality: {track.QualityBadgeText}");
        }

        if (hasUnsavedEdits)
        {
            lines.Add(string.Empty);
            lines.Add("Unsaved edits for this track will be discarded.");
        }

        lines.Add(string.Empty);
        lines.Add(_platformFolderService.IsWindows
            ? "This file will be moved to the Windows Recycle Bin."
            : "This file will be permanently deleted from device storage and cannot be undone.");

        return string.Join(Environment.NewLine, lines);
    }

    public async Task<FileDeleteResult> DeleteTrackAsync(TrackItem? track)
    {
        if (track == null || string.IsNullOrWhiteSpace(track.FilePath))
            return new FileDeleteResult { Success = false, ErrorMessage = "No track selected." };

        // Release any active playback handle before deleting on disk (prevents Windows file locks).
        if (!string.IsNullOrWhiteSpace(_playbackService.CurrentFilePath) &&
            string.Equals(_playbackService.CurrentFilePath, track.FilePath, StringComparison.OrdinalIgnoreCase))
        {
            await _playbackService.ReleaseFileHandleAsync();
        }

        var result = await _platformFolderService.DeleteFileAsync(track.FilePath);
        if (!result.Success)
            return result;

        _artworkVisuals.InvalidateThumbnail(track);
        await _scanner.RemoveTrackByPathAsync(track.FilePath);

        for (int i = Tracks.Count - 1; i >= 0; i--)
        {
            if (IsSameTrackIdentity(Tracks[i], track))
            {
                if (SelectedTrack != null && IsSameTrackIdentity(SelectedTrack, Tracks[i]))
                {
                    SelectedTrack = null;
                }
                Tracks.RemoveAt(i);
            }
        }

        FileCountText = Tracks.Count == 1 ? "1 file found" : $"{Tracks.Count} files found";
        var toast = result.MovedToRecycleBin
            ? $"✓ Moved {track.FileName} to Recycle Bin"
            : $"✓ Deleted {track.FileName}";
        StatusToastRequested?.Invoke(this, toast);

        return result;
    }

    public Task RevealTrackInExplorerAsync(TrackItem? track)
    {
        if (track == null || string.IsNullOrWhiteSpace(track.FilePath))
            return Task.CompletedTask;
        return _platformFolderService.RevealInFileExplorerAsync(track.FilePath);
    }

    private static string FormatFileSize(long bytes)
    {
        if (bytes <= 0) return "0 B";
        string[] units = { "B", "KB", "MB", "GB" };
        double size = bytes;
        int unit = 0;
        while (size >= 1024 && unit < units.Length - 1)
        {
            size /= 1024;
            unit++;
        }
        return unit == 0 ? $"{bytes} B" : $"{size:0.#} {units[unit]}";
    }

    [RelayCommand]
    public Task OpenSettingsAsync()
        => Shell.Current.GoToAsync("SettingsPage");

    [RelayCommand]
    public Task OpenSourcesAsync()
        => Shell.Current.GoToAsync("SourcesPage");

    public async Task<TrackItem?> HandleDroppedFileAsync(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return null;

        var ext = Path.GetExtension(filePath).ToLowerInvariant();
        if (ext != ".mp3" && ext != ".flac")
            return null;

        var existing = await _scanner.GetTrackByPathAsync(filePath);
        if (existing != null)
        {
            SelectedTrack = existing;
            return existing;
        }

        var folder = Path.GetDirectoryName(filePath) ?? string.Empty;
        var item = new TrackItem
        {
            FilePath = filePath,
            FileName = Path.GetFileName(filePath),
            FolderPath = folder,
            SourceFolderPath = folder,
            Format = ext == ".flac" ? AudioFormat.Flac : AudioFormat.Mp3,
            FileSizeBytes = new FileInfo(filePath).Length,
            DateAddedUtc = DateTime.UtcNow,
            LastModifiedUtc = File.GetLastWriteTimeUtc(filePath),
            IsFolderAccessible = true
        };

        Tracks.Insert(0, item);
        FileCountText = $"{Tracks.Count} files found";
        SelectedTrack = item;

        // Run local spectral quality analysis for newly dropped file
        _ = Task.Run(async () =>
        {
            var analyzed = await _scanner.AnalyzeTrackQualityAsync(filePath, forceReanalyze: false);
            if (analyzed != null)
            {
                MainThread.BeginInvokeOnMainThread(() => item.ApplyQualityResult(analyzed.ToQualityResult()));
            }
        });

        return item;
    }

    private void RebuildSourceFolderOptions()
    {
        var previous = string.IsNullOrWhiteSpace(SelectedSourceFolder) ? "All" : SelectedSourceFolder;
        var desired = new List<string> { "All" };
        foreach (var folder in _settings.SourceFolders)
        {
            if (!string.IsNullOrWhiteSpace(folder.Path))
                desired.Add(folder.Path);
        }

        if (!SourceFolderOptions.SequenceEqual(desired, StringComparer.OrdinalIgnoreCase))
        {
            SourceFolderOptions.Clear();
            foreach (var option in desired)
            {
                SourceFolderOptions.Add(option);
            }
        }

        var nextSelection = desired.FirstOrDefault(d => string.Equals(d, previous, StringComparison.OrdinalIgnoreCase)) ?? "All";
        SelectedSourceFolder = nextSelection;
    }

    private async Task CheckAllSourceFoldersAccessAsync()
    {
        AccessLostFolders.Clear();
        foreach (var folder in _settings.SourceFolders)
        {
            var access = await _platformFolderService.CheckFolderAccessAsync(folder.Path);
            folder.CanRead = access.CanRead;
            folder.CanWrite = access.CanWrite;
            folder.IsAccessible = access.Exists && access.CanRead;
            if (!folder.IsAccessible)
            {
                AccessLostFolders.Add(folder);
            }
        }

        HasAccessLostFolders = AccessLostFolders.Count > 0;
    }

    private async Task QueryTracksAsync(bool forceRefreshThumbnails = false)
    {
        _queryCts?.Cancel();
        _queryCts?.Dispose();
        _queryCts = new CancellationTokenSource();
        var ct = _queryCts.Token;

        AudioFormat? format = SelectedFormatFilter switch
        {
            "MP3" => AudioFormat.Mp3,
            "FLAC" => AudioFormat.Flac,
            _ => null
        };

        LyricsFilter lyricsFilter = SelectedLyricsFilter switch
        {
            "WithLyrics" => LyricsFilter.WithLyrics,
            "WithoutLyrics" => LyricsFilter.WithoutLyrics,
            _ => LyricsFilter.All
        };

        LibraryHealthFilter healthFilter = SelectedHealthFilter switch
        {
            "NeedsTags" => LibraryHealthFilter.NeedsTags,
            "NoArt" => LibraryHealthFilter.NoArt,
            "NoLyrics" => LibraryHealthFilter.NoLyrics,
            "UnsyncedLyrics" => LibraryHealthFilter.UnsyncedLyrics,
            _ => LibraryHealthFilter.All
        };

        QualityFilter qualityFilter = SelectedQualityFilter switch
        {
            "Fail" => QualityFilter.Fail,
            "Warn" => QualityFilter.Warn,
            "Pass" => QualityFilter.Pass,
            _ => QualityFilter.All
        };

        var folderFilter = !string.IsNullOrWhiteSpace(SelectedSubfolderOption?.FolderPath)
            ? SelectedSubfolderOption.FolderPath
            : string.Equals(SelectedSourceFolder, "All", StringComparison.OrdinalIgnoreCase)
                ? null
                : SelectedSourceFolder;

        List<TrackItem> results;
        try
        {
            results = await _scanner.QueryTracksAsync(
                string.IsNullOrWhiteSpace(SearchQuery) ? null : SearchQuery.Trim(),
                folderFilter,
                format,
                CurrentSortOrder,
                lyricsFilter,
                ct,
                healthFilter,
                qualityFilter);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (ct.IsCancellationRequested)
            return;

        var inaccessiblePaths = new HashSet<string>(
            AccessLostFolders.Select(f => f.Path),
            StringComparer.OrdinalIgnoreCase);

        foreach (var track in results)
        {
            track.IsFolderAccessible = !inaccessiblePaths.Contains(track.SourceFolderPath);
        }

        // Preserve existing TrackItem instances (and CollectionView scroll position & thumbnails)
        // when the ordered track list has not changed (matching by FilePath or stable SQLite Id across renames),
        // or when items were only removed in-place (e.g., a saved track no longer matches active filter criteria).
        var previousSelectedPath = SelectedTrack?.FilePath;
        var sameOrder = Tracks.Count == results.Count &&
                        Tracks.Zip(results).All(pair => IsSameTrackIdentity(pair.First, pair.Second));
        var removedIndices = !sameOrder ? TryFindRemovedIndices(Tracks, results) : null;

        if (sameOrder || removedIndices != null)
        {
            if (removedIndices != null)
            {
                for (int r = removedIndices.Count - 1; r >= 0; r--)
                {
                    int removeIdx = removedIndices[r];
                    if (SelectedTrack != null && ReferenceEquals(SelectedTrack, Tracks[removeIdx]))
                    {
                        SelectedTrack = null;
                    }
                    Tracks.RemoveAt(removeIdx);
                }
            }

            for (int i = 0; i < results.Count; i++)
            {
                var existing = Tracks[i];
                var updated = results[i];
                var metaChanged =
                    !string.Equals(existing.FilePath, updated.FilePath, StringComparison.Ordinal) ||
                    !string.Equals(existing.FileName, updated.FileName, StringComparison.Ordinal) ||
                    existing.Title != updated.Title ||
                    existing.Artists != updated.Artists ||
                    existing.Album != updated.Album ||
                    existing.Genre != updated.Genre ||
                    existing.BitrateKbps != updated.BitrateKbps ||
                    existing.HasEmbeddedArt != updated.HasEmbeddedArt ||
                    existing.HasLyrics != updated.HasLyrics ||
                    existing.HasSyncedLyrics != updated.HasSyncedLyrics ||
                    existing.IsFolderAccessible != updated.IsFolderAccessible ||
                    existing.FileSizeBytes != updated.FileSizeBytes ||
                    existing.LastModifiedUtc != updated.LastModifiedUtc ||
                    existing.QualityStatus != updated.QualityStatus ||
                    Math.Abs(existing.QualityCutoffKhz - updated.QualityCutoffKhz) > 0.05;

                if (metaChanged)
                {
                    if (forceRefreshThumbnails)
                    {
                        _artworkVisuals.InvalidateThumbnail(updated);
                    }
                    else if (existing.HasEmbeddedArt && updated.HasEmbeddedArt && existing.LastModifiedUtc == updated.LastModifiedUtc)
                    {
                        updated.ThumbnailPath = existing.ThumbnailPath;
                    }
                    Tracks[i] = updated;
                    if (!string.IsNullOrWhiteSpace(previousSelectedPath) &&
                        string.Equals(updated.FilePath, previousSelectedPath, StringComparison.OrdinalIgnoreCase))
                    {
                        SelectedTrack = updated;
                    }
                }
                else
                {
                    existing.SearchMatchedFolderLabel = updated.SearchMatchedFolderLabel;
                }
            }
        }
        else
        {
            // Carry over cached thumbnail paths for unchanged files so icons don't flicker.
            var thumbByKey = new Dictionary<string, (DateTime ModUtc, string? Thumb)>(StringComparer.OrdinalIgnoreCase);
            foreach (var old in Tracks)
            {
                if (old.HasThumbnail)
                    thumbByKey[old.FilePath] = (old.LastModifiedUtc, old.ThumbnailPath);
            }

            Tracks.Clear();
            foreach (var track in results)
            {
                if (track.HasEmbeddedArt &&
                    thumbByKey.TryGetValue(track.FilePath, out var cached) &&
                    cached.ModUtc == track.LastModifiedUtc)
                {
                    track.ThumbnailPath = cached.Thumb;
                }
                Tracks.Add(track);
            }
        }

        FileCountText = Tracks.Count == 1 ? "1 file found" : $"{Tracks.Count} files found";
        StartThumbnailHydration(Tracks.ToList());

        if (!string.IsNullOrWhiteSpace(PendingSelectedFilePath))
        {
            var targetPath = PendingSelectedFilePath;
            PendingSelectedFilePath = null;
            var match = Tracks.FirstOrDefault(t =>
                string.Equals(t.FilePath, targetPath, StringComparison.OrdinalIgnoreCase));
            if (match != null)
            {
                SelectedTrack = match;
                ScrollToTrackRequested?.Invoke(this, match);
            }
            else
            {
                // Saved track no longer matches active search/filter criteria.
                SelectedTrack = null;
            }
        }
        else if (!sameOrder && removedIndices == null && !string.IsNullOrWhiteSpace(previousSelectedPath))
        {
            var restored = Tracks.FirstOrDefault(t =>
                string.Equals(t.FilePath, previousSelectedPath, StringComparison.OrdinalIgnoreCase));
            SelectedTrack = restored;
        }
    }

    private static bool IsSameTrackIdentity(TrackItem a, TrackItem b) =>
        string.Equals(a.FilePath, b.FilePath, StringComparison.OrdinalIgnoreCase) ||
        (a.Id > 0 && a.Id == b.Id);

    private static List<int>? TryFindRemovedIndices(ObservableCollection<TrackItem> current, List<TrackItem> updated)
    {
        if (updated.Count >= current.Count || updated.Count == 0)
            return null;

        var removed = new List<int>(current.Count - updated.Count);
        int j = 0;
        for (int i = 0; i < current.Count; i++)
        {
            if (j < updated.Count && IsSameTrackIdentity(current[i], updated[j]))
            {
                j++;
            }
            else
            {
                removed.Add(i);
            }
        }

        return j == updated.Count ? removed : null;
    }

    private void StartThumbnailHydration(List<TrackItem> snapshot)
    {
        _thumbCts?.Cancel();
        _thumbCts?.Dispose();
        _thumbCts = new CancellationTokenSource();
        var ct = _thumbCts.Token;

        _ = Task.Run(async () =>
        {
            foreach (var track in snapshot)
            {
                if (ct.IsCancellationRequested) break;
                if (!track.HasEmbeddedArt || track.HasThumbnail) continue;

                var thumbPath = await _artworkVisuals.GetOrCreateThumbnailAsync(track, ct);
                if (!string.IsNullOrWhiteSpace(thumbPath) && !ct.IsCancellationRequested)
                {
                    MainThread.BeginInvokeOnMainThread(() => track.ThumbnailPath = thumbPath);
                }
            }
        }, ct);
    }
}
