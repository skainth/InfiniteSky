using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using InfiniteSky.App.Services;
using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Models;

namespace InfiniteSky.App.ViewModels;

public partial class HomeViewModel : ObservableObject, IQueryAttributable
{
    /// <summary>
    /// Tracks the file path most recently saved so Home / DesktopMainPage can pre-select
    /// and scroll it into view upon returning to //MainPage.
    /// </summary>
    public static string? PendingSelectedFilePath { get; set; }

    public event EventHandler<TrackItem>? ScrollToTrackRequested;
    public event EventHandler<string>? StatusToastRequested;
    private readonly ILibraryScanner _scanner;
    private readonly ISettingsService _settingsService;
    private readonly IPlatformFolderService _platformFolderService;
    private readonly ArtworkVisualService _artworkVisuals;

    private AppSettings _settings = new();
    private CancellationTokenSource? _thumbCts;
    private CancellationTokenSource? _searchDebounceCts;
    private CancellationTokenSource? _queryCts;
    private bool _isInitializing;
    private bool _hasRunStartupScan;

    public ObservableCollection<TrackItem> Tracks { get; } = new();
    public ObservableCollection<SourceFolderConfig> AccessLostFolders { get; } = new();
    public ObservableCollection<string> SourceFolderOptions { get; } = new() { "All" };

    public IReadOnlyList<string> SortDisplayOptions { get; } = new[]
    {
        "Date Added (Newest)",
        "Date Added (Oldest)",
        "File Name (A–Z)",
        "Title (A–Z)",
        "Artist (A–Z)",
        "Date Modified (Newest)"
    };

    [ObservableProperty] private string _searchQuery = string.Empty;
    [ObservableProperty] private string _selectedSourceFolder = "All";
    [ObservableProperty] private string _selectedFormatFilter = "All";
    [ObservableProperty] private string _selectedLyricsFilter = "All";
    [ObservableProperty] private int _selectedSortIndex;
    [ObservableProperty] private bool _isRefreshing;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _fileCountText = "0 files found";
    [ObservableProperty] private string _statusBannerText = string.Empty;
    [ObservableProperty] private bool _hasAccessLostFolders;
    [ObservableProperty] private TrackItem? _selectedTrack;

    public HomeViewModel(
        ILibraryScanner scanner,
        ISettingsService settingsService,
        IPlatformFolderService platformFolderService,
        ArtworkVisualService artworkVisuals)
    {
        _scanner = scanner;
        _settingsService = settingsService;
        _platformFolderService = platformFolderService;
        _artworkVisuals = artworkVisuals;
    }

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
        _ = QueryTracksAsync();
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
        try
        {
            _settings = await _settingsService.LoadAsync();
            SelectedSortIndex = (int)_settings.LastSortOrder;
            RebuildSourceFolderOptions();
            await CheckAllSourceFoldersAccessAsync();
            await QueryTracksAsync();
        }
        finally
        {
            _isInitializing = false;
            IsBusy = false;
        }

        // PRD FR-1.1: Non-blocking incremental background scan once per app launch so
        // deleted, moved, orphaned, or newly added files are reconciled without blocking startup.
        if (!_hasRunStartupScan)
        {
            _hasRunStartupScan = true;
            _ = RunStartupIncrementalScanAsync();
        }
    }

    private async Task RunStartupIncrementalScanAsync()
    {
        if (IsRefreshing) return;
        IsRefreshing = true;
        try
        {
            var progress = new Progress<ScanProgress>(p =>
            {
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    StatusBannerText = $"Scanning… {p.ScannedFiles} files";
                });
            });

            var result = await _scanner.ScanAllFoldersAsync(progress);
            await MainThread.InvokeOnMainThreadAsync(async () =>
            {
                StatusBannerText = string.Empty;
                if (result.AddedFiles > 0 || result.UpdatedFiles > 0 || result.RemovedFiles > 0)
                {
                    await QueryTracksAsync();
                }
            });
        }
        catch
        {
            MainThread.BeginInvokeOnMainThread(() => StatusBannerText = string.Empty);
        }
        finally
        {
            MainThread.BeginInvokeOnMainThread(() => IsRefreshing = false);
        }
    }

    [RelayCommand]
    public async Task RefreshAsync()
    {
        if (IsRefreshing) return;
        IsRefreshing = true;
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
                    StatusBannerText = $"Scanning… {p.ScannedFiles} files";
                });
            });
            var result = await _scanner.ScanAllFoldersAsync(progress);
            StatusBannerText = string.Empty;
            await QueryTracksAsync();

            var summary = (result.AddedFiles == 0 && result.UpdatedFiles == 0 && result.RemovedFiles == 0)
                ? $"✓ Library up to date ({result.ScannedFiles} files)"
                : $"✓ Rescanned: +{result.AddedFiles} added, ~{result.UpdatedFiles} updated, -{result.RemovedFiles} removed";
            StatusToastRequested?.Invoke(this, summary);
        }
        finally
        {
            StatusBannerText = string.Empty;
            IsRefreshing = false;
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
        IsRefreshing = true;
        StatusBannerText = "Scanning added folder…";
        try
        {
            var progress = new Progress<ScanProgress>(p =>
            {
                MainThread.BeginInvokeOnMainThread(() =>
                {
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
            IsRefreshing = false;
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
        if (track == null || !track.IsFolderAccessible) return;
        await Shell.Current.GoToAsync("FileDetailsPage", new Dictionary<string, object>
        {
            ["FilePath"] = track.FilePath
        });
    }

    [RelayCommand]
    public async Task OpenTrackIdentificationAsync(TrackItem? track)
    {
        if (track == null || !track.IsFolderAccessible) return;
        await Shell.Current.GoToAsync("TrackIdentificationPage", new Dictionary<string, object>
        {
            ["FilePath"] = track.FilePath
        });
    }

    [RelayCommand]
    public async Task OpenManualEditAsync(TrackItem? track)
    {
        if (track == null || !track.IsFolderAccessible) return;
        await Shell.Current.GoToAsync("EditMetadataPage", new Dictionary<string, object>
        {
            ["FilePath"] = track.FilePath
        });
    }

    [RelayCommand]
    public async Task ShowTrackQuickMenuAsync(TrackItem? track)
    {
        if (track == null || !track.IsFolderAccessible) return;

        var page = Shell.Current?.CurrentPage;
        if (page == null) return;

        var action = await page.DisplayActionSheetAsync(
            track.FileName,
            "Cancel",
            null,
            "View Details",
            "Edit",
            "Search");

        switch (action)
        {
            case "View Details":
                await OpenTrackDetailsAsync(track);
                break;
            case "Edit":
                await OpenManualEditAsync(track);
                break;
            case "Search":
                await OpenTrackIdentificationAsync(track);
                break;
        }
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

    private async Task QueryTracksAsync()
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

        var folderFilter = string.Equals(SelectedSourceFolder, "All", StringComparison.OrdinalIgnoreCase)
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
                ct);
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
        // when the ordered path list has not changed.
        var previousSelectedPath = SelectedTrack?.FilePath;
        var sameOrder = Tracks.Count == results.Count &&
                        Tracks.Zip(results).All(pair =>
                            string.Equals(pair.First.FilePath, pair.Second.FilePath, StringComparison.OrdinalIgnoreCase));

        if (sameOrder)
        {
            for (int i = 0; i < results.Count; i++)
            {
                var existing = Tracks[i];
                var updated = results[i];
                var metaChanged =
                    existing.FileName != updated.FileName ||
                    existing.Title != updated.Title ||
                    existing.Artists != updated.Artists ||
                    existing.Album != updated.Album ||
                    existing.Genre != updated.Genre ||
                    existing.BitrateKbps != updated.BitrateKbps ||
                    existing.HasEmbeddedArt != updated.HasEmbeddedArt ||
                    existing.HasLyrics != updated.HasLyrics ||
                    existing.HasSyncedLyrics != updated.HasSyncedLyrics ||
                    existing.IsFolderAccessible != updated.IsFolderAccessible ||
                    existing.LastModifiedUtc != updated.LastModifiedUtc;

                if (metaChanged)
                {
                    if (existing.HasEmbeddedArt && updated.HasEmbeddedArt && existing.LastModifiedUtc == updated.LastModifiedUtc)
                    {
                        updated.ThumbnailPath = existing.ThumbnailPath;
                    }
                    Tracks[i] = updated;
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
        }
        else if (!sameOrder && !string.IsNullOrWhiteSpace(previousSelectedPath))
        {
            var restored = Tracks.FirstOrDefault(t =>
                string.Equals(t.FilePath, previousSelectedPath, StringComparison.OrdinalIgnoreCase));
            if (restored != null)
            {
                SelectedTrack = restored;
            }
        }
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
