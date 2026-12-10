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
    private readonly ILibraryScanner _scanner;
    private readonly ISettingsService _settingsService;
    private readonly IPlatformFolderService _platformFolderService;
    private readonly ArtworkVisualService _artworkVisuals;

    private AppSettings _settings = new();
    private CancellationTokenSource? _thumbCts;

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

    partial void OnSearchQueryChanged(string value) => _ = QueryTracksAsync();
    partial void OnSelectedSourceFolderChanged(string value) => _ = QueryTracksAsync();
    partial void OnSelectedFormatFilterChanged(string value) => _ = QueryTracksAsync();

    partial void OnSelectedSortIndexChanged(int value)
    {
        _settings.LastSortOrder = CurrentSortOrder;
        _ = _settingsService.SaveAsync(_settings);
        _ = QueryTracksAsync();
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
            IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task RefreshAsync()
    {
        IsRefreshing = true;
        try
        {
            _settings = await _settingsService.LoadAsync();
            RebuildSourceFolderOptions();
            await CheckAllSourceFoldersAccessAsync();

            var progress = new Progress<ScanProgress>(p =>
            {
                StatusBannerText = $"Scanning… {p.ScannedFiles} files";
            });
            await _scanner.ScanAllFoldersAsync(progress);
            StatusBannerText = string.Empty;
            await QueryTracksAsync();
        }
        finally
        {
            IsRefreshing = false;
        }
    }

    [RelayCommand]
    private void SelectFormatFilter(string format)
    {
        SelectedFormatFilter = format;
    }

    [RelayCommand]
    public async Task AddSourceFolderAsync()
    {
        var picked = await _platformFolderService.PickFolderAsync();
        if (string.IsNullOrWhiteSpace(picked))
            return;

        if (_settings.SourceFolders.Any(f => string.Equals(f.Path, picked, StringComparison.OrdinalIgnoreCase)))
            return;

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
        RebuildSourceFolderOptions();

        IsBusy = true;
        try
        {
            await _scanner.ScanFolderAsync(folder);
            await CheckAllSourceFoldersAccessAsync();
            await QueryTracksAsync();
        }
        finally
        {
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

    [RelayCommand]
    private async Task RemoveLostFolderAsync(SourceFolderConfig folder)
    {
        _settings.SourceFolders.RemoveAll(f => f.Id == folder.Id);
        await _settingsService.SaveAsync(_settings);
        RebuildSourceFolderOptions();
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
        var previous = SelectedSourceFolder;
        SourceFolderOptions.Clear();
        SourceFolderOptions.Add("All");
        foreach (var folder in _settings.SourceFolders)
        {
            SourceFolderOptions.Add(folder.Path);
        }

        SelectedSourceFolder = SourceFolderOptions.Contains(previous) ? previous : "All";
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
        AudioFormat? format = SelectedFormatFilter switch
        {
            "MP3" => AudioFormat.Mp3,
            "FLAC" => AudioFormat.Flac,
            _ => null
        };

        var folderFilter = string.Equals(SelectedSourceFolder, "All", StringComparison.OrdinalIgnoreCase)
            ? null
            : SelectedSourceFolder;

        var results = await _scanner.QueryTracksAsync(
            string.IsNullOrWhiteSpace(SearchQuery) ? null : SearchQuery.Trim(),
            folderFilter,
            format,
            CurrentSortOrder);

        var inaccessiblePaths = new HashSet<string>(
            AccessLostFolders.Select(f => f.Path),
            StringComparer.OrdinalIgnoreCase);

        Tracks.Clear();
        foreach (var track in results)
        {
            track.IsFolderAccessible = !inaccessiblePaths.Contains(track.SourceFolderPath);
            Tracks.Add(track);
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
