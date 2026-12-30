using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using InfiniteSky.App.Services;
using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Models;

namespace InfiniteSky.App.ViewModels;

public partial class DisplayLyricLine : ObservableObject
{
    public int Index { get; set; }
    public TimeSpan Timestamp { get; set; }
    public string TimestampText => $"{Timestamp.Minutes:D2}:{Timestamp.Seconds:D2}.{Timestamp.Milliseconds / 100}";
    public string Text { get; set; } = string.Empty;

    [ObservableProperty] private bool _isActive;
    [ObservableProperty] private bool _isPast;
}

public partial class FileDetailsViewModel : ObservableObject, IQueryAttributable
{
    private readonly ITagService _tagService;
    private readonly IAudioPlaybackService _playbackService;
    private readonly ILrcParser _lrcParser;
    private readonly ArtworkVisualService _artworkVisuals;
    private readonly TrackPreloadService _trackPreloadService;

    private LrcDocument? _lrcDocument;
    private int _lastActiveLineIndex = -1;
    private bool _isSubscribed;
    private int _tintVersion;
    private string? _pendingNavigationPath;
    private Task<TrackPreloadResult>? _pendingPreloadTask;
    private string? _lastAppliedNavigationPath;
    private string? _activeHeroArtPath;

    public IAudioPlaybackService PlaybackService => _playbackService;

    public ObservableCollection<DisplayLyricLine> SyncedLyricLines { get; } = new();

    [ObservableProperty] private string _filePath = string.Empty;
    [ObservableProperty] private string _fileName = string.Empty;
    [ObservableProperty] private string _folderPath = string.Empty;
    [ObservableProperty] private TrackMetadata _metadata = new();
    [ObservableProperty] private ImageSource? _albumArtImage;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowNoArtPlaceholder))]
    private bool _hasAlbumArt;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowNoArtPlaceholder))]
    private bool _isInitialArtPending;
    public bool ShowNoArtPlaceholder => !HasAlbumArt && !IsInitialArtPending;
    [ObservableProperty] private string _albumArtSummary = "None";
    [ObservableProperty] private Color _headerTintBackground = Color.FromArgb("#FFFFFF");
    [ObservableProperty] private Color _headerTintBorder = Color.FromArgb("#E2E8F0");
    [ObservableProperty] private Color _artworkAccentColor = Color.FromArgb("#6366F1");

    [ObservableProperty] private string _titleDisplay = string.Empty;
    [ObservableProperty] private string _artistsDisplay = string.Empty;
    [ObservableProperty] private string _albumDisplay = string.Empty;
    [ObservableProperty] private string _albumArtistsDisplay = string.Empty;
    [ObservableProperty] private string _yearDisplay = "—";
    [ObservableProperty] private string _trackDisplay = "—";
    [ObservableProperty] private string _genresDisplay = "—";
    [ObservableProperty] private string _lyricistDisplay = "—";
    [ObservableProperty] private string _composerDisplay = "—";
    [ObservableProperty] private string _commentsDisplay = "—";

    [ObservableProperty] private bool _hasLyrics;
    [ObservableProperty] private bool _isSyncedLyrics;
    [ObservableProperty] private string _lyricsBadgeText = "None";
    [ObservableProperty] private bool _isLyricsExpanded;
    [ObservableProperty] private string _plainLyricsText = string.Empty;

    [ObservableProperty] private long _fileSizeBytes;
    [ObservableProperty] private string _formatDisplay = string.Empty;
    [ObservableProperty] private string _modifiedDisplay = string.Empty;
    [ObservableProperty] private string _bitrateDisplay = string.Empty;
    [ObservableProperty] private string _sampleRateDisplay = string.Empty;
    [ObservableProperty] private string _bitDepthDisplay = "—";
    [ObservableProperty] private string _channelsDisplay = string.Empty;
    [ObservableProperty] private string _durationDisplay = "00:00";
    [ObservableProperty] private string _encoderDisplay = "—";
    [ObservableProperty] private bool _isBusy;

    public FileDetailsViewModel(
        ITagService tagService,
        IAudioPlaybackService playbackService,
        ILrcParser lrcParser,
        ArtworkVisualService artworkVisuals,
        TrackPreloadService trackPreloadService)
    {
        _tagService = tagService;
        _playbackService = playbackService;
        _lrcParser = lrcParser;
        _artworkVisuals = artworkVisuals;
        _trackPreloadService = trackPreloadService;

        ApplyArtworkTint(null);
    }

    public void OnAppearing()
    {
        if (_isSubscribed) return;
        _playbackService.PositionChanged += OnPlaybackPositionChanged;
        _isSubscribed = true;
    }

    public void OnDisappearing()
    {
        if (!_isSubscribed) return;
        _playbackService.PositionChanged -= OnPlaybackPositionChanged;
        _isSubscribed = false;
    }

    private void ApplyArtworkTint(byte[]? imageBytes)
    {
        var version = Interlocked.Increment(ref _tintVersion);
        var isDark = Application.Current?.RequestedTheme == AppTheme.Dark;
        if (imageBytes == null || imageBytes.Length == 0)
        {
            var fallback = _artworkVisuals.ExtractTintPalette(null, isDark);
            ArtworkAccentColor = fallback.AccentColor;
            HeaderTintBackground = fallback.CardTintBackground;
            HeaderTintBorder = fallback.CardTintBorder;
            return;
        }

        _ = Task.Run(() => _artworkVisuals.ExtractTintPalette(imageBytes, isDark))
            .ContinueWith(t =>
            {
                if (!t.IsCompletedSuccessfully || Volatile.Read(ref _tintVersion) != version)
                    return;

                var palette = t.Result;
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    if (Volatile.Read(ref _tintVersion) != version)
                        return;
                    ArtworkAccentColor = palette.AccentColor;
                    HeaderTintBackground = palette.CardTintBackground;
                    HeaderTintBorder = palette.CardTintBorder;
                });
            }, TaskScheduler.Default);
    }

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        query.TryGetValue("FilePath", out var pathObj);
        var path = pathObj as string;

        // Ignore stale Shell route query replays (e.g., when dismissing AlbumArtLightboxPage modal).
        if (!string.IsNullOrWhiteSpace(path) &&
            string.Equals(_lastAppliedNavigationPath, path, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        Task<TrackPreloadResult>? preloadTask = null;
        if (query.TryGetValue("PreloadTask", out var preloadObj) && preloadObj is Task<TrackPreloadResult> pt)
            preloadTask = pt;

        if (query.TryGetValue("Track", out var trackObj) && trackObj is TrackItem track)
        {
            if (string.IsNullOrWhiteSpace(path) &&
                string.Equals(_lastAppliedNavigationPath, track.FilePath, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            PrepopulateFromTrackItem(track, preloadTask);
        }

        if (!string.IsNullOrWhiteSpace(path))
        {
            _lastAppliedNavigationPath = path;
            _pendingNavigationPath = path;
            _pendingPreloadTask = preloadTask;
        }
    }

    public Task BeginPendingLoadAsync()
    {
        var path = _pendingNavigationPath;
        if (string.IsNullOrWhiteSpace(path))
            return Task.CompletedTask;

        var preloadTask = _pendingPreloadTask;
        _pendingNavigationPath = null;
        _pendingPreloadTask = null;
        return LoadFileAsync(path, preloadTask);
    }

    private void PrepopulateFromTrackItem(TrackItem track, Task<TrackPreloadResult>? preloadTask = null)
    {
        FilePath = track.FilePath;
        FileName = track.FileName;
        FolderPath = track.FolderPath;
        TitleDisplay = string.IsNullOrWhiteSpace(track.Title) ? track.FileName : track.Title;
        ArtistsDisplay = string.IsNullOrWhiteSpace(track.Artists) ? "Unknown Artist" : track.Artists;
        AlbumDisplay = string.IsNullOrWhiteSpace(track.Album) ? "—" : track.Album;
        FileSizeBytes = track.FileSizeBytes;
        FormatDisplay = track.Format == AudioFormat.Flac ? "FLAC" : "MP3";
        BitrateDisplay = track.BitrateKbps > 0 ? $"{track.BitrateKbps} kbps" : "—";

        _activeHeroArtPath = null;

        // Never stretch the tiny 80x80 Home list thumbnail into the 180x180 hero art frame.
        var isDark = Application.Current?.RequestedTheme == AppTheme.Dark;
        HeroArtworkVisuals? readyVisuals = preloadTask is { IsCompletedSuccessfully: true, Result.HeroVisuals: { } pv }
            ? pv
            : _artworkVisuals.TryGetCachedHeroVisuals(track, isDark);

        if (readyVisuals != null)
        {
            AlbumArtImage = ImageSource.FromFile(readyVisuals.HeroArtPath);
            _activeHeroArtPath = readyVisuals.HeroArtPath;
            HasAlbumArt = true;
            IsInitialArtPending = false;

            if (readyVisuals.Palette is { } palette)
            {
                Interlocked.Increment(ref _tintVersion);
                ArtworkAccentColor = palette.AccentColor;
                HeaderTintBackground = palette.CardTintBackground;
                HeaderTintBorder = palette.CardTintBorder;
            }
        }
        else if (track.HasEmbeddedArt)
        {
            AlbumArtImage = null;
            HasAlbumArt = false;
            IsInitialArtPending = true;
        }
        else
        {
            AlbumArtImage = null;
            HasAlbumArt = false;
            IsInitialArtPending = false;
        }
    }

    public async Task LoadFileAsync(string path, Task<TrackPreloadResult>? preloadTask = null)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        IsBusy = true;
        try
        {
            FilePath = path;
            FileName = Path.GetFileName(path);
            FolderPath = Path.GetDirectoryName(path) ?? string.Empty;

            var isDark = Application.Current?.RequestedTheme == AppTheme.Dark;
            var preload = await (preloadTask ?? _trackPreloadService.PreloadPathAsync(path, isDark));

            if (!preload.Exists)
            {
                IsInitialArtPending = false;
                var page = Shell.Current?.CurrentPage;
                if (page != null)
                {
                    await page.DisplayAlertAsync("File Not Found", $"This file no longer exists on disk:\n{path}", "OK");
                }
                if (Shell.Current != null)
                {
                    await Shell.Current.GoToAsync("..");
                }
                return;
            }

            if (!string.IsNullOrWhiteSpace(preload.ReadErrorMessage) || preload.Metadata == null)
            {
                IsInitialArtPending = false;
                var page = Shell.Current?.CurrentPage;
                if (page != null)
                {
                    await page.DisplayAlertAsync("Could Not Read File", preload.ReadErrorMessage ?? "Unknown read error.", "OK");
                }
                return;
            }

            var meta = preload.Metadata;
            Metadata = meta;

            TitleDisplay = string.IsNullOrWhiteSpace(meta.Title) ? FileName : meta.Title;
            ArtistsDisplay = meta.Artists.Count > 0 ? string.Join(" / ", meta.Artists) : "Unknown Artist";
            AlbumDisplay = string.IsNullOrWhiteSpace(meta.Album) ? "—" : meta.Album;
            AlbumArtistsDisplay = meta.AlbumArtists.Count > 0 ? string.Join(" / ", meta.AlbumArtists) : "—";
            YearDisplay = meta.Year.HasValue ? meta.Year.Value.ToString() : "—";
            TrackDisplay = meta.TrackNumber.HasValue
                ? (meta.TrackTotal.HasValue ? $"{meta.TrackNumber}/{meta.TrackTotal}" : meta.TrackNumber.Value.ToString())
                : "—";
            GenresDisplay = meta.Genres.Count > 0 ? string.Join(" / ", meta.Genres) : "—";
            LyricistDisplay = string.IsNullOrWhiteSpace(meta.Lyricist) ? "—" : meta.Lyricist;
            ComposerDisplay = string.IsNullOrWhiteSpace(meta.Composer) ? "—" : meta.Composer;
            CommentsDisplay = string.IsNullOrWhiteSpace(meta.Comments) ? "—" : meta.Comments;

            IsInitialArtPending = false;
            if (meta.AlbumArt is { Bytes.Length: > 0 } art)
            {
                HasAlbumArt = true;
                var artBytes = art.Bytes;

                if (preload.HeroVisuals is { } hero)
                {
                    if (!string.Equals(_activeHeroArtPath, hero.HeroArtPath, StringComparison.Ordinal))
                    {
#if WINDOWS
                        AlbumArtImage = null;
#endif
                        AlbumArtImage = ImageSource.FromFile(hero.HeroArtPath);
                        _activeHeroArtPath = hero.HeroArtPath;
                    }

                    if (hero.Palette is { } palette)
                    {
                        Interlocked.Increment(ref _tintVersion);
                        ArtworkAccentColor = palette.AccentColor;
                        HeaderTintBackground = palette.CardTintBackground;
                        HeaderTintBorder = palette.CardTintBorder;
                    }
                    else
                    {
                        ApplyArtworkTint(artBytes);
                    }
                }
                else
                {
                    _activeHeroArtPath = null;
                    AlbumArtImage = ImageSource.FromStream(() => new MemoryStream(artBytes));
                    ApplyArtworkTint(artBytes);
                }

                var fmt = art.MimeType.Contains("png", StringComparison.OrdinalIgnoreCase) ? "PNG" : "JPG";
                var kb = art.SizeBytes / 1024.0;
                var sizeText = kb >= 1024 ? $"{kb / 1024.0:F1} MB" : $"{kb:F0} KB";
                AlbumArtSummary = art.Width > 0 && art.Height > 0
                    ? $"{art.Width}×{art.Height} px • {fmt} • {sizeText}"
                    : $"{fmt} • {sizeText}";
            }
            else
            {
                _activeHeroArtPath = null;
                HasAlbumArt = false;
                AlbumArtImage = null;
                AlbumArtSummary = "No embedded art";
                ApplyArtworkTint(null);
            }

            HasLyrics = !string.IsNullOrWhiteSpace(meta.Lyrics);
            IsSyncedLyrics = HasLyrics && (meta.IsSyncedLyrics || _lrcParser.IsTimeSynced(meta.Lyrics));
            LyricsBadgeText = !HasLyrics ? "None" : (IsSyncedLyrics ? "Time-Synced" : "Regular");
            PlainLyricsText = meta.Lyrics ?? string.Empty;

            SyncedLyricLines.Clear();
            _lrcDocument = null;
            _lastActiveLineIndex = -1;

            if (IsSyncedLyrics && !string.IsNullOrWhiteSpace(meta.Lyrics))
            {
                _lrcDocument = _lrcParser.Parse(meta.Lyrics);
                foreach (var line in _lrcDocument.Lines)
                {
                    SyncedLyricLines.Add(new DisplayLyricLine
                    {
                        Index = line.Index,
                        Timestamp = line.Timestamp,
                        Text = line.Text
                    });
                }
            }

            var tech = meta.TechDetails;
            FileSizeBytes = preload.FileSizeBytes > 0 ? preload.FileSizeBytes : tech.FileSizeBytes;
            FormatDisplay = string.IsNullOrWhiteSpace(tech.TagStandard)
                ? tech.FormatLabel
                : $"{tech.FormatLabel} ({tech.TagStandard})";
            ModifiedDisplay = tech.LastModifiedUtc == default
                ? "—"
                : tech.LastModifiedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
            BitrateDisplay = tech.BitrateKbps > 0 ? $"{tech.BitrateKbps} kbps" : "—";
            SampleRateDisplay = tech.SampleRateHz > 0 ? $"{tech.SampleRateHz / 1000.0:0.#} kHz" : "—";
            BitDepthDisplay = tech.BitDepth.HasValue ? $"{tech.BitDepth.Value}-bit" : "—";
            ChannelsDisplay = tech.ChannelsLabel;
            DurationDisplay = tech.Duration.TotalHours >= 1
                ? $"{(int)tech.Duration.TotalHours}:{tech.Duration.Minutes:D2}:{tech.Duration.Seconds:D2}"
                : $"{tech.Duration.Minutes:D2}:{tech.Duration.Seconds:D2}";
            EncoderDisplay = string.IsNullOrWhiteSpace(tech.EncoderInfo) ? "—" : tech.EncoderInfo;

            _ = PreloadPlaybackAsync(path, tech.Duration);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task PreloadPlaybackAsync(string path, TimeSpan duration)
    {
        try
        {
#if ANDROID
            // Let initial frame & artwork decode finish before initializing native MediaPlayer.
            await Task.Delay(150);
            if (!string.Equals(FilePath, path, StringComparison.OrdinalIgnoreCase))
                return;
#endif
            await _playbackService.LoadAsync(path, duration);
        }
        catch
        {
            // Playback preload is best-effort; user tap will retry if needed.
        }
    }

    public AlbumArtCandidate? CreateEmbeddedArtCandidate()
    {
        if (Metadata.AlbumArt is not { Bytes.Length: > 0 } art)
            return null;

        return new AlbumArtCandidate
        {
            ProviderName = "Embedded Art",
            LoadedBytes = art.Bytes,
            Width = art.Width,
            Height = art.Height,
            FileSizeBytes = art.SizeBytes,
            MimeType = art.MimeType,
            Format = art.MimeType.Contains("png", StringComparison.OrdinalIgnoreCase) ? "PNG" : "JPG",
            IsExistingEmbedded = true
        };
    }

    [RelayCommand]
    private void ToggleLyricsExpanded()
    {
        IsLyricsExpanded = !IsLyricsExpanded;
    }

    [RelayCommand]
    private Task SeekToLyricLineAsync(DisplayLyricLine? line)
    {
        if (line == null) return Task.CompletedTask;
        return _playbackService.SeekAsync(line.Timestamp);
    }

    [RelayCommand]
    public Task EditTagAsync()
        => Shell.Current.GoToAsync("TrackIdentificationPage", new Dictionary<string, object>
        {
            ["FilePath"] = FilePath
        });

    [RelayCommand]
    public Task ManualEditAsync()
        => Shell.Current.GoToAsync("EditMetadataPage", new ShellNavigationQueryParameters
        {
            ["FilePath"] = FilePath
        });

    private void OnPlaybackPositionChanged(object? sender, TimeSpan position)
    {
        if (_lrcDocument == null || !_lrcDocument.IsSynced || SyncedLyricLines.Count == 0)
            return;

        if (!string.Equals(_playbackService.CurrentFilePath, FilePath, StringComparison.OrdinalIgnoreCase))
            return;

        var activeIndex = _lrcParser.GetActiveLineIndex(_lrcDocument, position);
        if (activeIndex == _lastActiveLineIndex)
            return;

        _lastActiveLineIndex = activeIndex;
        MainThread.BeginInvokeOnMainThread(() =>
        {
            for (int i = 0; i < SyncedLyricLines.Count; i++)
            {
                SyncedLyricLines[i].IsActive = i == activeIndex;
                SyncedLyricLines[i].IsPast = activeIndex >= 0 && i < activeIndex;
            }
        });
    }
}
