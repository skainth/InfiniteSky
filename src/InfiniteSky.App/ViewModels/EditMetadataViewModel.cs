using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using InfiniteSky.App.Services;
using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Models;
using InfiniteSky.Core.Services.Scanner;
using InfiniteSky.Core.Services.Tagging;

namespace InfiniteSky.App.ViewModels;

public sealed record QualityDiagnosticTagItem(AudioQualityStatus Status, string Text);

public partial class ArtCandidateDisplayItem : ObservableObject
{
    public AlbumArtCandidate Candidate { get; }
    public ImageSource? ThumbnailImage { get; }
    public string DimensionsBadge => Candidate.DimensionsBadge;
    public string SourceName => string.IsNullOrWhiteSpace(Candidate.ProviderName) ? "Cover" : Candidate.ProviderName;
    public string FormatSizeBadge { get; }

    [ObservableProperty] private bool _isSelected;

    public ArtCandidateDisplayItem(AlbumArtCandidate candidate)
    {
        Candidate = candidate;
        if (candidate.LoadedBytes is { Length: > 0 } bytes)
        {
            ThumbnailImage = ImageSource.FromStream(() => new MemoryStream(bytes));
        }
        else if (!string.IsNullOrWhiteSpace(candidate.ThumbnailUrl))
        {
            ThumbnailImage = ImageSource.FromUri(new Uri(candidate.ThumbnailUrl));
        }
        else if (!string.IsNullOrWhiteSpace(candidate.ImageUrl))
        {
            ThumbnailImage = ImageSource.FromUri(new Uri(candidate.ImageUrl));
        }

        var size = candidate.FileSizeBytes ?? candidate.LoadedBytes?.LongLength ?? 0;
        var sizeText = size <= 0
            ? candidate.Format
            : size >= 1024 * 1024
                ? $"{size / (1024.0 * 1024.0):F1}MB {candidate.Format}"
                : $"{size / 1024.0:F0}KB {candidate.Format}";
        FormatSizeBadge = sizeText;
    }
}

public partial class EditMetadataViewModel : ObservableObject, IQueryAttributable
{
    private readonly ITagService _tagService;
    private readonly IFileWriteService _fileWriteService;
    private readonly IFileNameService _fileNameService;
    private readonly ILibraryScanner _scanner;
    private readonly ISettingsService _settingsService;
    private readonly ISmartFolderRuleEvaluator _ruleEvaluator;
    private readonly IImageResizeService _imageResizeService;
    private readonly IPlatformFolderService _platformFolderService;
    private readonly IAudioPlaybackService _playbackService;
    private readonly ArtworkVisualService _artworkVisuals;
    private readonly TrackPreloadService _trackPreloadService;
    private readonly IReadOnlyList<IAlbumArtProvider> _artProviders;
    private readonly ISecureKeyStore _keyStore;

    private AppSettings _settings = new();
    private TrackMetadata _originalMetadata = new();
    private DateTime _openedLastModifiedUtc;
    private static volatile IReadOnlyList<string>? _sharedGenreCache;

    private static readonly string[] BuiltInStandardGenres =
    {
        "Pop", "Rock", "Hip-Hop", "Electronic", "R&B", "Bollywood", "Punjabi",
        "Indie", "Alternative", "Jazz", "Classical", "Soundtrack", "Folk",
        "Country", "Metal", "Soul", "Reggae", "Blues", "Dance", "Ambient",
        "Acoustic", "Lo-Fi", "Devotional", "Instrumental"
    };
    private long _openedFileSizeBytes;
    private string? _selectedDestinationPath;
    private string? _selectedDestinationLabel;
    private bool _destinationOverriddenByUser;
    private bool _isLoading;
    private bool _isSourceFileReadOnly;
    private bool _isSourceFolderReadOnly;
    private CancellationTokenSource? _artFetchCts;
    private int _tintVersion;
    private int _diskPathVersion;
    private string? _pendingNavigationPath;
    private TrackMatchCandidate? _pendingNavigationCandidate;
    private bool _pendingNavigationAutoSearch;
    private Task<TrackPreloadResult>? _pendingPreloadTask;
    private Task? _diskPathResolutionTask;
    private string? _lastAppliedNavigationPath;
    private TrackMatchCandidate? _lastAppliedNavigationCandidate;
    private string? _cachedThumbPath;
    private string? _activeHeroArtPath;
    private string? _activeBlurBackdropPath;
    private string? _prepopulatedQualityPath;

    /// <summary>
    /// True when hosted inline in the Windows DesktopMainPage right pane so Search returns
    /// directly to this inspector instead of pushing a duplicate EditMetadataPage.
    /// </summary>
    public bool IsInlineDesktopMode { get; set; }

    public IAudioPlaybackService PlaybackService => _playbackService;

    /// <summary>
    /// Raised after a file is saved so an inline host (such as DesktopMainPage) can refresh
    /// the library list, keep the saved track selected, and display a confirmation toast.
    /// </summary>
    public event EventHandler<string>? FileSaved;
    public event EventHandler<string>? FileLoaded;
    public event EventHandler<string>? ToastRequested;
    public event EventHandler<string>? RemoveMissingTrackRequested;
    public event EventHandler? RescanLibraryRequested;
    public event EventHandler? InlineSearchRequested;
    public event EventHandler<bool>? InlineOpenArtRequested;
    public event EventHandler<string>? InlineOpenLyricsRequested;
    public event EventHandler<TrackItem>? TrackQualityUpdated;

    public double OriginalDurationSeconds => _originalMetadata.TechDetails.Duration.TotalSeconds;
    public string? OriginalLyricsText => _originalMetadata.Lyrics;
    public bool OriginalIsSyncedLyrics => _originalMetadata.IsSyncedLyrics;
    public string OriginalLyricsLanguageCode => string.IsNullOrWhiteSpace(_originalMetadata.LyricsLanguageCode) ? "eng" : _originalMetadata.LyricsLanguageCode;
    public int ExistingLyricTagCount => _originalMetadata.ExistingLyricTagCount;
    public string? CurrentMusicBrainzRecordingId => _musicBrainzRecordingId;
    public string? CurrentIsrc => _isrc;
    public string ParsedArtistsCommaList
    {
        get
        {
            var artists = _tagService.ParseMultiValueField(ArtistsText);
            return artists.Count > 0 ? string.Join(", ", artists) : ArtistsText;
        }
    }

    public ObservableCollection<ArtCandidateDisplayItem> ArtCandidates { get; } = new();
    public ObservableCollection<string> ArtistSuggestions { get; } = new();
    public ObservableCollection<string> AlbumArtistSuggestions { get; } = new();
    public ObservableCollection<DestinationFolderConfig> SmartMatchedFolders { get; } = new();

    [ObservableProperty] private string _filePath = string.Empty;
    [ObservableProperty] private string _originalExtension = ".mp3";
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSaveChanges))]
    [NotifyPropertyChangedFor(nameof(DesktopSaveButtonText))]
    [NotifyPropertyChangedFor(nameof(MobileSaveButtonText))]
    private bool _isSaving;
    [ObservableProperty] private string _saveProgressText = string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSaveChanges))]
    private bool _hasUnsavedChanges;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSaveChanges))]
    private bool _isReadOnlyBlocked;
    [ObservableProperty] private string _readOnlyWarningText = string.Empty;
    [ObservableProperty] private bool _isFileMissing;
    [ObservableProperty] private string _missingFileMessage = string.Empty;
    [ObservableProperty] private string _loadErrorMessage = string.Empty;
    [ObservableProperty] private string _yearValidationError = string.Empty;
    [ObservableProperty] private string _trackValidationError = string.Empty;
    [ObservableProperty] private string _renameSkippedHint = string.Empty;

    public bool CanSaveChanges => HasUnsavedChanges && !IsReadOnlyBlocked && !IsSaving;
    public string DesktopSaveButtonText => IsSaving ? "Saving…" : "Save (Ctrl+S)";
    public string MobileSaveButtonText => IsSaving ? "Saving…" : "Save";

    [ObservableProperty] private string _topBarTitle = "Edit Track";
    [ObservableProperty] private string _topBarSubtitle = string.Empty;

    // Essential fields
    [ObservableProperty] private string _titleText = string.Empty;
    [ObservableProperty] private string _artistsText = string.Empty;
    [ObservableProperty] private string _albumText = string.Empty;
    [ObservableProperty] private string _yearText = string.Empty;
    [ObservableProperty] private string _genreText = string.Empty;

    // Collapsible Credits & More
    [ObservableProperty] private string _albumArtistText = string.Empty;
    [ObservableProperty] private string _trackNumberText = string.Empty;
    [ObservableProperty] private string _trackTotalText = string.Empty;
    [ObservableProperty] private string _lyricistText = string.Empty;
    [ObservableProperty] private string _composerText = string.Empty;
    [ObservableProperty] private string _commentsText = string.Empty;
    [ObservableProperty] private bool _isCreditsExpanded = true;
    [ObservableProperty] private int _creditsChangedCount;
    [ObservableProperty] private string _creditsHeaderText = "CREDITS & MORE";

    // Collapsible File Info & Audio Technical Details (for Windows two-pane parity)
    [ObservableProperty] private bool _isTechDetailsExpanded;
    [ObservableProperty] private string _fileNameDisplay = string.Empty;
    [ObservableProperty] private string _folderPathDisplay = string.Empty;
    [ObservableProperty] private string _fileSizeDisplay = "—";
    [ObservableProperty] private string _formatStandardDisplay = "—";
    [ObservableProperty] private string _modifiedDisplay = "—";
    [ObservableProperty] private string _bitrateDisplay = "—";
    [ObservableProperty] private string _sampleRateDisplay = "—";
    [ObservableProperty] private string _bitDepthDisplay = "—";
    [ObservableProperty] private string _channelsDisplay = "—";
    [ObservableProperty] private string _durationDisplay = "00:00";
    [ObservableProperty] private string _encoderDisplay = "—";

    // Forensic Audio Quality Analysis (Mock C)
    [ObservableProperty] private AudioQualityStatus _qualityStatus = AudioQualityStatus.Unknown;
    [ObservableProperty] private bool _hasQualityResult;
    [ObservableProperty] private bool _isAnalyzingQuality;
    [ObservableProperty] private double _qualityCutoffKhz;
    [ObservableProperty] private double _qualityNyquistKhz = 22.05;
    [ObservableProperty] private int _qualityConfidence;
    [ObservableProperty] private string _qualityBadgeText = string.Empty;
    [ObservableProperty] private string _qualityCompactBadgeText = string.Empty;
    [ObservableProperty] private string _qualityHeaderPillText = string.Empty;
    [ObservableProperty] private string _qualityVerdictTitle = string.Empty;
    [ObservableProperty] private string _qualityProbableSource = string.Empty;
    [ObservableProperty] private string _qualityReason = string.Empty;
    [ObservableProperty] private double[] _qualitySpectrumDb = Array.Empty<double>();
    public ObservableCollection<QualityDiagnosticTagItem> QualityDiagnosticTags { get; } = new();

    // Per-field diff flags
    [ObservableProperty] private bool _isTitleChanged;
    [ObservableProperty] private bool _isArtistsChanged;
    [ObservableProperty] private bool _isAlbumChanged;
    [ObservableProperty] private bool _isYearChanged;
    [ObservableProperty] private bool _isGenreChanged;
    [ObservableProperty] private bool _isAlbumArtistChanged;
    [ObservableProperty] private bool _isTrackChanged;
    [ObservableProperty] private bool _isLyricistChanged;
    [ObservableProperty] private bool _isComposerChanged;
    [ObservableProperty] private bool _isCommentsChanged;

    // Parsed artists preview & auto-suggest visibility
    [ObservableProperty] private string _parsedArtistsPreview = string.Empty;
    [ObservableProperty] private bool _showArtistSuggestions;
    [ObservableProperty] private bool _showAlbumArtistSuggestions;

    // In-memory cached genre list for native GenreAutoCompleteView
    [ObservableProperty] private IReadOnlyList<string> _cachedGenreSuggestions = Array.Empty<string>();

    // Album art state
    [ObservableProperty] private ArtCandidateDisplayItem? _selectedArtCandidate;
    [ObservableProperty] private ImageSource? _selectedArtImage;
    [ObservableProperty] private ImageSource? _headerArtImage;
    [ObservableProperty] private ImageSource? _bannerBlurImage;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowNoArtPlaceholder))]
    private bool _hasSelectedArt;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowNoArtPlaceholder))]
    private bool _isInitialArtPending;
    public bool ShowNoArtPlaceholder => !HasSelectedArt && !IsInitialArtPending;
    [ObservableProperty] private string _selectedArtBadgeText = "No embedded album art";
    [ObservableProperty] private string _headerAlbumYearText = string.Empty;
    [ObservableProperty] private string _headerFormatBadge = string.Empty;
    [ObservableProperty] private string _headerTechSummary = string.Empty;
    [ObservableProperty] private string _mobileFileCompactSummary = string.Empty;
    [ObservableProperty] private string _mobileSpecsFooterSummary = string.Empty;
    [ObservableProperty] private Color _headerTintBackground = Color.FromArgb("#FFFFFF");
    [ObservableProperty] private Color _headerTintBorder = Color.FromArgb("#D8E1EC");
    [ObservableProperty] private Color _artworkAccentColor = Color.FromArgb("#0D9488");
    [ObservableProperty] private bool _keepExistingArt = true;
    [ObservableProperty] private bool _removeAlbumArt;
    [ObservableProperty] private bool _showAutoResizeNotice;
    [ObservableProperty] private string _artSectionHeader = "ALBUM ART";
    [ObservableProperty] private bool _isFetchingArt;
    [ObservableProperty] private string _artFetchStatus = string.Empty;
    [ObservableProperty] private bool _hasOnlineArtCandidates;
    [ObservableProperty] private bool _hasClipboardImage;

    private static readonly HttpClient ArtUrlHttpClient = new()
    {
        Timeout = TimeSpan.FromSeconds(20)
    };
    private const long MaxArtUrlDownloadBytes = 25L * 1024 * 1024;

    // Lyrics summary
    [ObservableProperty] private string? _lyricsText;
    [ObservableProperty] private bool _isSyncedLyrics;
    [ObservableProperty] private string _lyricsLanguageCode = "eng";
    [ObservableProperty] private string _lyricsStatusBadge = "No lyrics";
    [ObservableProperty] private string _mobileLyricsPillText = "No Lyrics";
    [ObservableProperty] private int _mobileLyricsState;
    [ObservableProperty] private string _lyricsPreviewSnippet = "(Tap Search / Choose to find or edit lyrics)";

    // Sticky bottom save & destination bar
    [ObservableProperty] private string _destinationPillText = "In-place ▾";
    [ObservableProperty] private string _liveResultFileName = string.Empty;
    [ObservableProperty] private string _currentFileFullPath = string.Empty;
    [ObservableProperty] private string _targetSaveFullPath = string.Empty;
    [ObservableProperty] private bool _isTargetPathChanged;
    [ObservableProperty] private bool _isBottomBarVisible = true;

    // Preserved recording IDs
    private string? _musicBrainzRecordingId;
    private string? _musicBrainzReleaseId;
    private string? _musicBrainzReleaseGroupId;
    private string? _acoustId;
    private string? _isrc;

    public EditMetadataViewModel(
        ITagService tagService,
        IFileWriteService fileWriteService,
        IFileNameService fileNameService,
        ILibraryScanner scanner,
        ISettingsService settingsService,
        ISmartFolderRuleEvaluator ruleEvaluator,
        IImageResizeService imageResizeService,
        IPlatformFolderService platformFolderService,
        IAudioPlaybackService playbackService,
        ArtworkVisualService artworkVisuals,
        TrackPreloadService trackPreloadService,
        IEnumerable<IAlbumArtProvider> artProviders,
        ISecureKeyStore keyStore)
    {
        _tagService = tagService;
        _fileWriteService = fileWriteService;
        _fileNameService = fileNameService;
        _scanner = scanner;
        _settingsService = settingsService;
        _ruleEvaluator = ruleEvaluator;
        _imageResizeService = imageResizeService;
        _platformFolderService = platformFolderService;
        _playbackService = playbackService;
        _artworkVisuals = artworkVisuals;
        _trackPreloadService = trackPreloadService;
        _artProviders = artProviders.ToList();
        _keyStore = keyStore;
        if (_sharedGenreCache is { Count: > 0 } cachedGenres)
        {
            _cachedGenreSuggestions = cachedGenres;
        }
        ApplyArtworkTint(null);
    }

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("UpdatedLyrics", out var lyricsObj))
        {
            LyricsText = lyricsObj as string;
            if (query.TryGetValue("UpdatedIsSynced", out var syncedObj) && syncedObj is bool synced)
                IsSyncedLyrics = synced;
            if (query.TryGetValue("UpdatedLanguageCode", out var langObj) && langObj is string lang && !string.IsNullOrWhiteSpace(lang))
                LyricsLanguageCode = lang;
            if (query.TryGetValue("SuggestedLyricist", out var lyrObj) && lyrObj is string lyricist &&
                string.IsNullOrWhiteSpace(LyricistText) && !string.IsNullOrWhiteSpace(lyricist))
                LyricistText = lyricist;
            if (query.TryGetValue("SuggestedComposer", out var compObj) && compObj is string composer &&
                string.IsNullOrWhiteSpace(ComposerText) && !string.IsNullOrWhiteSpace(composer))
                ComposerText = composer;

            UpdateLyricsDisplay();
            RecomputeDiffAndPreviews();
            return;
        }

        query.TryGetValue("FilePath", out var pathObj);
        var path = pathObj as string;
        TrackMatchCandidate? candidate = null;
        if (query.TryGetValue("Candidate", out var candObj) && candObj is TrackMatchCandidate c)
            candidate = c;

        // Ignore stale Shell route query replays (e.g., when dismissing AlbumArtLightboxPage modal).
        if (!string.IsNullOrWhiteSpace(path) &&
            string.Equals(_lastAppliedNavigationPath, path, StringComparison.OrdinalIgnoreCase) &&
            ReferenceEquals(_lastAppliedNavigationCandidate, candidate))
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
            var autoSearch = query.TryGetValue("AutoSearch", out var autoObj) && autoObj is true;
            _lastAppliedNavigationPath = path;
            _lastAppliedNavigationCandidate = candidate;
            _pendingNavigationPath = path;
            _pendingNavigationCandidate = candidate;
            _pendingNavigationAutoSearch = autoSearch;
            _pendingPreloadTask = preloadTask;
        }
    }

    public Task BeginPendingLoadAsync()
    {
        var path = _pendingNavigationPath;
        if (string.IsNullOrWhiteSpace(path))
            return Task.CompletedTask;

        var candidate = _pendingNavigationCandidate;
        var autoSearch = _pendingNavigationAutoSearch;
        var preloadTask = _pendingPreloadTask;
        _pendingNavigationPath = null;
        _pendingNavigationCandidate = null;
        _pendingNavigationAutoSearch = false;
        _pendingPreloadTask = null;

        return LoadAndOptionallyAutoSearchAsync(path, candidate, autoSearch, preloadTask);
    }

    private void PrepopulateFromTrackItem(TrackItem track, Task<TrackPreloadResult>? preloadTask = null)
    {
        _isLoading = true;
        try
        {
            FilePath = track.FilePath;
            FileNameDisplay = track.FileName;
            FolderPathDisplay = track.FolderPath;
            OriginalExtension = Path.GetExtension(track.FilePath).ToLowerInvariant();
            TitleText = track.Title ?? string.Empty;
            ArtistsText = track.Artists ?? string.Empty;
            AlbumText = track.Album ?? string.Empty;
            _openedFileSizeBytes = track.FileSizeBytes;
            FileSizeDisplay = FormatFileSizeDetailed(track.FileSizeBytes);
            BitrateDisplay = track.BitrateKbps > 0 ? $"{track.BitrateKbps} kbps" : "—";
            HeaderFormatBadge = track.Format == AudioFormat.Flac ? "FLAC" : "MP3";
            HeaderTechSummary = track.BitrateKbps > 0
                ? $"{HeaderFormatBadge} • {track.BitrateKbps} kbps"
                : HeaderFormatBadge;

            MobileLyricsState = !track.HasLyrics ? 0 : (track.HasSyncedLyrics ? 2 : 1);
            MobileLyricsPillText = MobileLyricsState switch
            {
                2 => "Time-Synced ♪",
                1 => "Regular Lyrics",
                _ => "No Lyrics"
            };

            _activeHeroArtPath = null;
            _activeBlurBackdropPath = null;
            _prepopulatedQualityPath = null;

            // Never stretch the tiny 80x80 Home list thumbnail into the full-size hero frame.
            // Keep it solely for the compact Windows HeaderArtImage icon.
            if (track.HasThumbnail && !string.IsNullOrWhiteSpace(track.ThumbnailPath) && File.Exists(track.ThumbnailPath))
            {
                _cachedThumbPath = track.ThumbnailPath;
                HeaderArtImage = ImageSource.FromFile(track.ThumbnailPath);
            }
            else
            {
                _cachedThumbPath = null;
            }

            var isDark = Application.Current?.RequestedTheme == AppTheme.Dark;
            HeroArtworkVisuals? readyVisuals = preloadTask is { IsCompletedSuccessfully: true, Result.HeroVisuals: { } pv }
                ? pv
                : _artworkVisuals.TryGetCachedHeroVisuals(track, isDark);

            if (readyVisuals != null)
            {
                SelectedArtImage = ImageSource.FromFile(readyVisuals.HeroArtPath);
                _activeHeroArtPath = readyVisuals.HeroArtPath;
                HasSelectedArt = true;
                IsInitialArtPending = false;

                if (!string.IsNullOrWhiteSpace(readyVisuals.BlurBackdropPath))
                {
                    BannerBlurImage = ImageSource.FromFile(readyVisuals.BlurBackdropPath);
                    _activeBlurBackdropPath = readyVisuals.BlurBackdropPath;
                }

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
                SelectedArtImage = null;
                BannerBlurImage = null;
                HasSelectedArt = false;
                IsInitialArtPending = true;
            }
            else
            {
                SelectedArtImage = null;
                BannerBlurImage = null;
                HasSelectedArt = false;
                IsInitialArtPending = false;
            }

            if (track.HasQualityResult)
            {
                ApplyQualityToUi(track.ToQualityResult());
                _prepopulatedQualityPath = track.FilePath;
            }

            UpdateMobileSummaryDisplays();
        }
        finally
        {
            _isLoading = false;
        }
        _ = EnsureGenreCacheLoadedAsync();
    }

    private async Task LoadAndOptionallyAutoSearchAsync(
        string path,
        TrackMatchCandidate? candidate,
        bool autoSearch,
        Task<TrackPreloadResult>? preloadTask)
    {
        await LoadFileAsync(path, candidate, preloadTask);
        if (autoSearch && !IsFileMissing && string.IsNullOrWhiteSpace(LoadErrorMessage))
        {
            InlineSearchRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    public async Task LoadFileAsync(
        string path,
        TrackMatchCandidate? candidate = null,
        Task<TrackPreloadResult>? preloadTask = null)
    {
        // Cancel any in-flight online album art lookup for a previously selected track.
        _artFetchCts?.Cancel();
        _artFetchCts?.Dispose();
        _artFetchCts = null;
        Interlocked.Increment(ref _diskPathVersion);
        _diskPathResolutionTask = null;
        IsFetchingArt = false;
        ArtFetchStatus = string.Empty;
        HasOnlineArtCandidates = false;
        IsFileMissing = false;
        MissingFileMessage = string.Empty;
        LoadErrorMessage = string.Empty;
        _isSourceFileReadOnly = false;
        _isSourceFolderReadOnly = false;
        IsReadOnlyBlocked = false;
        ReadOnlyWarningText = string.Empty;

        _isLoading = true;
        IsBusy = true;
        HeroArtworkVisuals? preloadedVisuals = null;
        try
        {
            if (!string.Equals(FilePath, path, StringComparison.OrdinalIgnoreCase))
            {
                _cachedThumbPath = null;
                _activeHeroArtPath = null;
                _activeBlurBackdropPath = null;
                _prepopulatedQualityPath = null;
            }
            FilePath = path;
            OriginalExtension = Path.GetExtension(path).ToLowerInvariant();
            _destinationOverriddenByUser = false;
            _selectedDestinationPath = null;
            _selectedDestinationLabel = null;

            if (string.IsNullOrWhiteSpace(path))
            {
                _settings = await _settingsService.LoadAsync();
                await HandleMissingFileAsync(path);
                return;
            }

            var isDark = Application.Current?.RequestedTheme == AppTheme.Dark;
            var settingsTask = _settingsService.LoadAsync();
            var effectivePreloadTask = preloadTask ?? _trackPreloadService.PreloadPathAsync(path, isDark);

            await Task.WhenAll(settingsTask, effectivePreloadTask);
            _settings = settingsTask.Result;
            var preload = effectivePreloadTask.Result;

            if (!preload.Exists)
            {
                await HandleMissingFileAsync(path);
                return;
            }

            _ = EnsureGenreCacheLoadedAsync();

            var owningFolder = FindOwningSourceFolder(path, _settings.SourceFolders);
            _isSourceFolderReadOnly = owningFolder is { CanWrite: false };
            _isSourceFileReadOnly = preload.IsReadOnly;

            if (!string.IsNullOrWhiteSpace(preload.ReadErrorMessage) || preload.Metadata == null)
            {
                await _playbackService.ReleaseFileHandleAsync();
                IsInitialArtPending = false;
                LoadErrorMessage = $"Could not read audio tags: {preload.ReadErrorMessage ?? "Unknown error."}";
                HasUnsavedChanges = false;
                return;
            }

            var meta = preload.Metadata;
            preloadedVisuals = preload.HeroVisuals;
            _originalMetadata = meta.Clone();

            _openedLastModifiedUtc = preload.LastModifiedUtc != default ? preload.LastModifiedUtc : meta.TechDetails.LastModifiedUtc;
            _openedFileSizeBytes = preload.FileSizeBytes > 0 ? preload.FileSizeBytes : meta.TechDetails.FileSizeBytes;
            PopulateTechAndFileDisplays(path, meta);

            // Populate from existing metadata first
            TitleText = meta.Title;
            ArtistsText = _tagService.FormatMultiValueField(meta.Artists, _settings.TagSeparator);
            AlbumText = meta.Album;
            YearText = meta.Year?.ToString() ?? string.Empty;
            GenreText = _tagService.FormatMultiValueField(meta.Genres, _settings.TagSeparator);
            AlbumArtistText = _tagService.FormatMultiValueField(meta.AlbumArtists, _settings.TagSeparator);
            TrackNumberText = meta.TrackNumber?.ToString() ?? string.Empty;
            TrackTotalText = meta.TrackTotal?.ToString() ?? string.Empty;
            LyricistText = meta.Lyricist;
            ComposerText = meta.Composer;
            CommentsText = meta.Comments;

            LyricsText = meta.Lyrics;
            IsSyncedLyrics = meta.IsSyncedLyrics;
            LyricsLanguageCode = string.IsNullOrWhiteSpace(meta.LyricsLanguageCode) ? "eng" : meta.LyricsLanguageCode;

            _musicBrainzRecordingId = meta.MusicBrainzRecordingId;
            _musicBrainzReleaseId = null;
            _musicBrainzReleaseGroupId = null;
            _acoustId = meta.AcoustId;
            _isrc = meta.Isrc;

            // Overlay candidate if one was selected from TrackIdentificationPage
            if (candidate != null)
            {
                ApplyCandidateFieldsCore(candidate);
            }

            // Populate album art candidates (embedded only; online art is fetched explicitly on demand)
            ArtCandidates.Clear();
            SelectedArtCandidate = null;
            KeepExistingArt = true;
            RemoveAlbumArt = false;

            if (meta.AlbumArt is { Bytes.Length: > 0 } existingArt)
            {
                var embeddedCandidate = new AlbumArtCandidate
                {
                    ProviderName = "Existing Embedded",
                    LoadedBytes = existingArt.Bytes,
                    Width = existingArt.Width,
                    Height = existingArt.Height,
                    FileSizeBytes = existingArt.SizeBytes,
                    MimeType = existingArt.MimeType,
                    Format = existingArt.MimeType.Contains("png", StringComparison.OrdinalIgnoreCase) ? "PNG" : "JPG",
                    IsExistingEmbedded = true
                };
                var item = new ArtCandidateDisplayItem(embeddedCandidate) { IsSelected = true };
                ArtCandidates.Add(item);
                SelectedArtCandidate = item;
                ShowAutoResizeNotice = embeddedCandidate.NeedsAutoResize;
                ArtSectionHeader = "ALBUM ART (1 embedded)";
            }
            else
            {
                ShowAutoResizeNotice = false;
                ArtSectionHeader = "ALBUM ART";
            }

            RefreshSelectedArtPreview(preloadedVisuals);
            UpdateLyricsDisplay();
            _ = PreloadPlaybackAsync(path, meta.TechDetails.Duration);
        }
        finally
        {
            _isLoading = false;
            IsBusy = false;
        }

        if (!IsFileMissing && string.IsNullOrWhiteSpace(LoadErrorMessage))
        {
            RecomputeDiffAndPreviews();
            IsCreditsExpanded = true;
            _diskPathResolutionTask = ReconcileActualDiskPathInBackgroundAsync(path);
            if (!_platformFolderService.IsAndroid)
            {
                _ = RefreshClipboardImageStateAsync();
            }
            _ = LoadTrackQualityAsync(path);
            FileLoaded?.Invoke(this, path);
        }
    }

    private async Task ReconcileActualDiskPathInBackgroundAsync(string requestedPath)
    {
        var version = Interlocked.Increment(ref _diskPathVersion);
        var resolved = await _trackPreloadService.ResolveActualDiskPathAsync(requestedPath).ConfigureAwait(false);
        if (string.Equals(resolved, requestedPath, StringComparison.Ordinal))
            return;

        await MainThread.InvokeOnMainThreadAsync(() =>
        {
            if (Volatile.Read(ref _diskPathVersion) != version ||
                !string.Equals(FilePath, requestedPath, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            FilePath = resolved;
            OriginalExtension = Path.GetExtension(resolved).ToLowerInvariant();
            FileNameDisplay = Path.GetFileName(resolved);
            FolderPathDisplay = Path.GetDirectoryName(resolved) ?? string.Empty;
            RecomputeDiffAndPreviews();
        });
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

    private async Task LoadTrackQualityAsync(string path)
    {
        if (HasQualityResult && string.Equals(_prepopulatedQualityPath, path, StringComparison.OrdinalIgnoreCase))
            return;

        var indexed = await _scanner.GetTrackByPathAsync(path);
        if (!string.Equals(FilePath, path, StringComparison.OrdinalIgnoreCase))
            return;

        if (indexed is { HasQualityResult: true })
        {
            ApplyQualityToUi(indexed.ToQualityResult());
            _prepopulatedQualityPath = path;
            return;
        }

        ApplyQualityToUi(null);

        // Defer on-demand MediaCodec/FFTW spectral analysis briefly so page navigation settles first.
        await Task.Delay(250);
        if (!string.Equals(FilePath, path, StringComparison.OrdinalIgnoreCase))
            return;

        // Track not yet analyzed (e.g., transient dropped file or brand new file) — analyze immediately.
        await AnalyzeCurrentTrackQualityCoreAsync(path, forceReanalyze: false);
    }

    [RelayCommand]
    public async Task ReanalyzeQualityAsync()
    {
        if (string.IsNullOrWhiteSpace(FilePath) || IsFileMissing || IsAnalyzingQuality)
            return;

        await AnalyzeCurrentTrackQualityCoreAsync(FilePath, forceReanalyze: true);
    }

    private async Task AnalyzeCurrentTrackQualityCoreAsync(string targetPath, bool forceReanalyze)
    {
        IsAnalyzingQuality = true;
        try
        {
            var analyzed = await _scanner.AnalyzeTrackQualityAsync(targetPath, forceReanalyze);
            if (!string.Equals(FilePath, targetPath, StringComparison.OrdinalIgnoreCase))
                return;

            if (analyzed is { HasQualityResult: true })
            {
                ApplyQualityToUi(analyzed.ToQualityResult());
                TrackQualityUpdated?.Invoke(this, analyzed);
                if (forceReanalyze)
                {
                    ToastRequested?.Invoke(this, $"Audio quality: {QualityHeaderPillText}");
                }
            }
        }
        finally
        {
            if (string.Equals(FilePath, targetPath, StringComparison.OrdinalIgnoreCase))
            {
                IsAnalyzingQuality = false;
            }
        }
    }

    private void ApplyQualityToUi(AudioQualityResult? q)
    {
        QualityDiagnosticTags.Clear();
        if (q == null || q.Status == AudioQualityStatus.Unknown)
        {
            QualityStatus = AudioQualityStatus.Unknown;
            HasQualityResult = false;
            QualityCutoffKhz = 0;
            QualityNyquistKhz = 22.05;
            QualityConfidence = 0;
            QualityBadgeText = string.Empty;
            QualityCompactBadgeText = string.Empty;
            QualityHeaderPillText = string.Empty;
            QualityVerdictTitle = string.Empty;
            QualityProbableSource = string.Empty;
            QualityReason = string.Empty;
            QualitySpectrumDb = Array.Empty<double>();
            UpdateMobileSummaryDisplays();
            return;
        }

        QualityStatus = q.Status;
        HasQualityResult = true;
        QualityCutoffKhz = q.CutoffKhz;
        QualityNyquistKhz = q.NyquistKhz;
        QualityConfidence = q.ConfidencePercent;
        QualityProbableSource = q.ProbableSource;
        QualityReason = q.Reason;
        QualitySpectrumDb = q.SpectrumDb;

        var (icon, label, verdict) = q.Status switch
        {
            AudioQualityStatus.Pass => ("✓", "PASS", "Genuine Audio"),
            AudioQualityStatus.Warn => ("⚠", "WARN", "Suspect / Review"),
            AudioQualityStatus.Fail => ("✕", "FAIL", "Likely Fake / Upscaled"),
            _ => ("", "", "")
        };

        QualityBadgeText = $"{icon} {label}";
        QualityCompactBadgeText = $"{icon}{q.CutoffKhz:F1}k";
        QualityHeaderPillText = $"{icon} {label} · {q.CutoffKhz:F1} kHz";
        QualityVerdictTitle = verdict;
        UpdateMobileSummaryDisplays();

        foreach (var raw in q.DiagnosticTags)
        {
            var parts = raw.Split('|', 2);
            if (parts.Length == 2)
            {
                var st = parts[0].ToUpperInvariant() switch
                {
                    "PASS" => AudioQualityStatus.Pass,
                    "WARN" => AudioQualityStatus.Warn,
                    "FAIL" => AudioQualityStatus.Fail,
                    _ => AudioQualityStatus.Unknown
                };
                var tagIcon = st switch
                {
                    AudioQualityStatus.Pass => "✓",
                    AudioQualityStatus.Warn => "⚠",
                    AudioQualityStatus.Fail => "✕",
                    _ => "•"
                };
                QualityDiagnosticTags.Add(new QualityDiagnosticTagItem(st, $"{tagIcon} {parts[1]}"));
            }
            else if (!string.IsNullOrWhiteSpace(raw))
            {
                QualityDiagnosticTags.Add(new QualityDiagnosticTagItem(q.Status, raw));
            }
        }
    }

    /// <summary>
    /// Applies a selected online match candidate directly into the currently loaded track's editor,
    /// preserving _originalMetadata so changed-field indicators, Revert buttons, and Save highlight update immediately.
    /// </summary>
    public void ApplyMatchCandidate(TrackMatchCandidate candidate)
    {
        if (candidate == null || string.IsNullOrWhiteSpace(FilePath) || IsFileMissing)
            return;

        _isLoading = true;
        try
        {
            ApplyCandidateFieldsCore(candidate);
        }
        finally
        {
            _isLoading = false;
        }

        RecomputeDiffAndPreviews();
        var src = string.IsNullOrWhiteSpace(candidate.MatchSource) ? "Online Search" : candidate.MatchSource;
        ToastRequested?.Invoke(this, $"✓ Metadata loaded from {src} — review changes & save");
    }

    /// <summary>
    /// Pulls a single field from an online match candidate into the Editor without overwriting other fields (Prototype B per-field →).
    /// </summary>
    public void ApplySingleField(TrackMatchCandidate candidate, string fieldKey)
    {
        if (candidate == null || string.IsNullOrWhiteSpace(FilePath) || IsFileMissing)
            return;

        _isLoading = true;
        try
        {
            switch (fieldKey.ToLowerInvariant())
            {
                case "title":
                    if (!string.IsNullOrWhiteSpace(candidate.Title)) TitleText = candidate.Title;
                    break;
                case "artists":
                    if (candidate.Artists.Count > 0) ArtistsText = _tagService.FormatMultiValueField(candidate.Artists, _settings.TagSeparator);
                    break;
                case "album":
                    if (!string.IsNullOrWhiteSpace(candidate.Album)) AlbumText = candidate.Album;
                    break;
                case "albumartist":
                    if (candidate.AlbumArtists.Count > 0) AlbumArtistText = _tagService.FormatMultiValueField(candidate.AlbumArtists, _settings.TagSeparator);
                    break;
                case "year":
                    if (candidate.Year.HasValue) YearText = candidate.Year.Value.ToString();
                    break;
                case "track":
                    if (candidate.TrackNumber.HasValue) TrackNumberText = candidate.TrackNumber.Value.ToString();
                    if (candidate.TrackTotal.HasValue) TrackTotalText = candidate.TrackTotal.Value.ToString();
                    break;
                case "genre":
                    if (candidate.Genres.Count > 0) GenreText = _tagService.FormatMultiValueField(candidate.Genres, _settings.TagSeparator);
                    break;
                case "lyricist":
                    if (!string.IsNullOrWhiteSpace(candidate.Lyricist)) LyricistText = candidate.Lyricist;
                    break;
                case "composer":
                    if (!string.IsNullOrWhiteSpace(candidate.Composer)) ComposerText = candidate.Composer;
                    break;
            }

            _musicBrainzRecordingId = candidate.MusicBrainzRecordingId ?? _musicBrainzRecordingId;
            _musicBrainzReleaseId = candidate.MusicBrainzReleaseId ?? _musicBrainzReleaseId;
            _musicBrainzReleaseGroupId = candidate.MusicBrainzReleaseGroupId ?? _musicBrainzReleaseGroupId;
            _acoustId = candidate.AcoustId ?? _acoustId;
            _isrc = candidate.Isrc ?? _isrc;
        }
        finally
        {
            _isLoading = false;
        }

        RecomputeDiffAndPreviews();
        ToastRequested?.Invoke(this, $"→ Pulled {fieldKey} into editor");
    }

    /// <summary>
    /// Applies lyrics edits/selection/sync from the inline Sources Inspector directly to the draft metadata.
    /// </summary>
    public void ApplyInlineLyrics(string? lyricsText, bool isSynced, string? languageCode = null, bool clear = false)
    {
        if (string.IsNullOrWhiteSpace(FilePath) || IsFileMissing)
            return;

        if (clear)
        {
            LyricsText = null;
            IsSyncedLyrics = false;
        }
        else
        {
            LyricsText = lyricsText;
            IsSyncedLyrics = isSynced;
            if (!string.IsNullOrWhiteSpace(languageCode))
                LyricsLanguageCode = languageCode.Trim().ToLowerInvariant();
        }

        UpdateLyricsDisplay();
        RecomputeDiffAndPreviews();
    }

    public void ApplyEmptyCreditsSuggestion(string? lyricist, string? composer)
    {
        if (string.IsNullOrWhiteSpace(FilePath) || IsFileMissing)
            return;

        bool changed = false;
        if (string.IsNullOrWhiteSpace(LyricistText) && !string.IsNullOrWhiteSpace(lyricist))
        {
            LyricistText = lyricist.Trim();
            changed = true;
        }
        if (string.IsNullOrWhiteSpace(ComposerText) && !string.IsNullOrWhiteSpace(composer))
        {
            ComposerText = composer.Trim();
            changed = true;
        }

        if (changed)
        {
            RecomputeDiffAndPreviews();
            ToastRequested?.Invoke(this, "✓ Filled empty Lyricist/Composer credits");
        }
    }

    [RelayCommand]
    private void SelectKeepExistingArt()
    {
        KeepExistingArt = true;
    }

    [RelayCommand]
    private void OpenInlineArtTab()
    {
        if (IsInlineDesktopMode)
            InlineOpenArtRequested?.Invoke(this, false);
    }

    [RelayCommand]
    private void FindArtInline()
    {
        if (IsInlineDesktopMode)
            InlineOpenArtRequested?.Invoke(this, true);
        else
            _ = FetchOnlineAlbumArtAsync();
    }

    [RelayCommand]
    private void OpenInlineLyricsEdit()
    {
        if (IsInlineDesktopMode)
            InlineOpenLyricsRequested?.Invoke(this, "edit");
        else
            _ = OpenLyricsSearchAsync();
    }

    private void ApplyCandidateFieldsCore(TrackMatchCandidate candidate)
    {
        if (!string.IsNullOrWhiteSpace(candidate.Title)) TitleText = candidate.Title;
        if (candidate.Artists.Count > 0) ArtistsText = _tagService.FormatMultiValueField(candidate.Artists, _settings.TagSeparator);
        if (!string.IsNullOrWhiteSpace(candidate.Album)) AlbumText = candidate.Album;
        if (candidate.Year.HasValue) YearText = candidate.Year.Value.ToString();
        if (candidate.Genres.Count > 0) GenreText = _tagService.FormatMultiValueField(candidate.Genres, _settings.TagSeparator);
        if (candidate.AlbumArtists.Count > 0) AlbumArtistText = _tagService.FormatMultiValueField(candidate.AlbumArtists, _settings.TagSeparator);
        if (candidate.TrackNumber.HasValue) TrackNumberText = candidate.TrackNumber.Value.ToString();
        if (candidate.TrackTotal.HasValue) TrackTotalText = candidate.TrackTotal.Value.ToString();
        if (!string.IsNullOrWhiteSpace(candidate.Lyricist)) LyricistText = candidate.Lyricist;
        if (!string.IsNullOrWhiteSpace(candidate.Composer)) ComposerText = candidate.Composer;

        _musicBrainzRecordingId = candidate.MusicBrainzRecordingId ?? _musicBrainzRecordingId;
        _musicBrainzReleaseId = candidate.MusicBrainzReleaseId ?? _musicBrainzReleaseId;
        _musicBrainzReleaseGroupId = candidate.MusicBrainzReleaseGroupId ?? _musicBrainzReleaseGroupId;
        _acoustId = candidate.AcoustId ?? _acoustId;
        _isrc = candidate.Isrc ?? _isrc;
    }

    private async Task HandleMissingFileAsync(string path)
    {
        await _playbackService.ReleaseFileHandleAsync();
        _originalMetadata = new TrackMetadata();
        TitleText = string.Empty;
        ArtistsText = string.Empty;
        AlbumText = string.Empty;
        YearText = string.Empty;
        GenreText = string.Empty;
        AlbumArtistText = string.Empty;
        TrackNumberText = string.Empty;
        TrackTotalText = string.Empty;
        LyricistText = string.Empty;
        ComposerText = string.Empty;
        CommentsText = string.Empty;
        LyricsText = null;
        IsSyncedLyrics = false;
        ArtCandidates.Clear();
        SelectedArtCandidate = null;
        IsInitialArtPending = false;
        RefreshSelectedArtPreview();
        UpdateLyricsDisplay();
        HasUnsavedChanges = false;
        _isSourceFileReadOnly = false;
        _isSourceFolderReadOnly = false;
        IsReadOnlyBlocked = false;
        ReadOnlyWarningText = string.Empty;
        IsFileMissing = true;
        MissingFileMessage = $"This file no longer exists on disk:\n{path}\n\nIt may have been moved, renamed, or deleted outside InfiniteSky.";
    }

    [RelayCommand]
    private void RequestRemoveMissingTrack()
    {
        if (string.IsNullOrWhiteSpace(FilePath)) return;
        var missingPath = FilePath;
        IsFileMissing = false;
        MissingFileMessage = string.Empty;
        FilePath = string.Empty;
        RemoveMissingTrackRequested?.Invoke(this, missingPath);
    }

    [RelayCommand]
    private void RequestRescanLibrary()
    {
        RescanLibraryRequested?.Invoke(this, EventArgs.Empty);
    }

    public async Task ClearSelectionAsync()
    {
        _artFetchCts?.Cancel();
        _artFetchCts?.Dispose();
        _artFetchCts = null;
        Interlocked.Increment(ref _diskPathVersion);
        _diskPathResolutionTask = null;
        _activeHeroArtPath = null;
        _activeBlurBackdropPath = null;
        _prepopulatedQualityPath = null;
        IsInitialArtPending = false;
        await _playbackService.ReleaseFileHandleAsync();

        _isLoading = true;
        try
        {
            FilePath = string.Empty;
            IsFileMissing = false;
            MissingFileMessage = string.Empty;
            LoadErrorMessage = string.Empty;
            _isSourceFileReadOnly = false;
            _isSourceFolderReadOnly = false;
            IsReadOnlyBlocked = false;
            ReadOnlyWarningText = string.Empty;
            IsFetchingArt = false;
            ArtFetchStatus = string.Empty;
            HasOnlineArtCandidates = false;
            _originalMetadata = new TrackMetadata();
            TitleText = string.Empty;
            ArtistsText = string.Empty;
            AlbumText = string.Empty;
            YearText = string.Empty;
            GenreText = string.Empty;
            AlbumArtistText = string.Empty;
            TrackNumberText = string.Empty;
            TrackTotalText = string.Empty;
            LyricistText = string.Empty;
            ComposerText = string.Empty;
            CommentsText = string.Empty;
            LyricsText = null;
            IsSyncedLyrics = false;
            ArtCandidates.Clear();
            SelectedArtCandidate = null;
            RefreshSelectedArtPreview();
            UpdateLyricsDisplay();
            LiveResultFileName = string.Empty;
            CurrentFileFullPath = string.Empty;
            TargetSaveFullPath = string.Empty;
            IsTargetPathChanged = false;
            HasUnsavedChanges = false;
        }
        finally
        {
            _isLoading = false;
        }
    }

    partial void OnTitleTextChanged(string value) => RecomputeDiffAndPreviews();
    partial void OnAlbumTextChanged(string value) => RecomputeDiffAndPreviews();
    partial void OnYearTextChanged(string value) => RecomputeDiffAndPreviews();
    partial void OnTrackNumberTextChanged(string value) => RecomputeDiffAndPreviews();
    partial void OnTrackTotalTextChanged(string value) => RecomputeDiffAndPreviews();
    partial void OnLyricistTextChanged(string value) => RecomputeDiffAndPreviews();
    partial void OnComposerTextChanged(string value) => RecomputeDiffAndPreviews();
    partial void OnCommentsTextChanged(string value) => RecomputeDiffAndPreviews();

    partial void OnArtistsTextChanged(string value)
    {
        RecomputeDiffAndPreviews();
        if (!_isLoading)
            _ = UpdateMultiValueSuggestionsAsync(value, targetCollection: ArtistSuggestions, v => ShowArtistSuggestions = v);
    }

    partial void OnAlbumArtistTextChanged(string value)
    {
        RecomputeDiffAndPreviews();
        if (!_isLoading)
            _ = UpdateMultiValueSuggestionsAsync(value, targetCollection: AlbumArtistSuggestions, v => ShowAlbumArtistSuggestions = v);
    }

    partial void OnGenreTextChanged(string value) => RecomputeDiffAndPreviews();

    public async Task EnsureGenreCacheLoadedAsync(bool forceRefresh = false)
    {
        if (!forceRefresh && _sharedGenreCache is { Count: > 0 } cached)
        {
            if (!ReferenceEquals(CachedGenreSuggestions, cached))
            {
                MainThread.BeginInvokeOnMainThread(() => CachedGenreSuggestions = cached);
            }
            return;
        }

        List<string> merged;
        try
        {
            var libraryGenres = await _scanner.SuggestGenresAsync(string.Empty, 500).ConfigureAwait(false);
            merged = new List<string>(libraryGenres.Count + BuiltInStandardGenres.Length);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var g in libraryGenres)
            {
                var clean = g?.Trim();
                if (!string.IsNullOrEmpty(clean) && seen.Add(clean))
                    merged.Add(clean);
            }

            foreach (var g in BuiltInStandardGenres)
            {
                if (seen.Add(g))
                    merged.Add(g);
            }
        }
        catch
        {
            merged = new List<string>(BuiltInStandardGenres);
        }

        _sharedGenreCache = merged;
        MainThread.BeginInvokeOnMainThread(() => CachedGenreSuggestions = merged);
    }

    partial void OnLyricsLanguageCodeChanged(string value) => RecomputeDiffAndPreviews();

    partial void OnKeepExistingArtChanged(bool value)
    {
        if (value)
        {
            RemoveAlbumArt = false;
            var embedded = ArtCandidates.FirstOrDefault(c => c.Candidate.IsExistingEmbedded);
            if (embedded != null)
            {
                foreach (var c in ArtCandidates) c.IsSelected = ReferenceEquals(c, embedded);
                SelectedArtCandidate = embedded;
                ShowAutoResizeNotice = embedded.Candidate.NeedsAutoResize;
            }
            else
            {
                ShowAutoResizeNotice = false;
            }
        }
        RefreshSelectedArtPreview();
        RecomputeDiffAndPreviews();
    }

    partial void OnRemoveAlbumArtChanged(bool value)
    {
        if (value)
        {
            KeepExistingArt = false;
            SelectedArtCandidate = null;
            foreach (var item in ArtCandidates) item.IsSelected = false;
            ShowAutoResizeNotice = false;
        }
        RefreshSelectedArtPreview();
        RecomputeDiffAndPreviews();
    }

    private async Task UpdateMultiValueSuggestionsAsync(
        string fullText,
        ObservableCollection<string> targetCollection,
        Action<bool> setVisible)
    {
        var activeToken = ExtractActiveSegment(fullText);
        if (activeToken.Length < 1)
        {
            targetCollection.Clear();
            setVisible(false);
            return;
        }

        try
        {
            var suggestions = await _scanner.SuggestArtistsAsync(activeToken, 8);

            targetCollection.Clear();
            foreach (var s in suggestions)
            {
                if (!string.Equals(s, activeToken, StringComparison.OrdinalIgnoreCase))
                    targetCollection.Add(s);
            }

            setVisible(targetCollection.Count > 0);
        }
        catch
        {
            setVisible(false);
        }
    }

    private static string ExtractActiveSegment(string text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        var lastSep = text.LastIndexOfAny(new[] { '/', ',', ';' });
        var seg = lastSep >= 0 ? text[(lastSep + 1)..] : text;
        return seg.Trim();
    }

    private static string ReplaceActiveSegment(string text, string suggestion)
    {
        var lastSep = text.LastIndexOfAny(new[] { '/', ',', ';' });
        if (lastSep < 0)
            return suggestion;

        var prefix = text[..(lastSep + 1)];
        return prefix.EndsWith(' ') ? $"{prefix}{suggestion}" : $"{prefix} {suggestion}";
    }

    [RelayCommand]
    private void AcceptArtistSuggestion(string suggestion)
    {
        ArtistsText = ReplaceActiveSegment(ArtistsText, suggestion);
        ShowArtistSuggestions = false;
    }

    [RelayCommand]
    private void AcceptAlbumArtistSuggestion(string suggestion)
    {
        AlbumArtistText = ReplaceActiveSegment(AlbumArtistText, suggestion);
        ShowAlbumArtistSuggestions = false;
    }

    [RelayCommand]
    private void ToggleCreditsExpanded()
    {
        IsCreditsExpanded = !IsCreditsExpanded;
    }

    [RelayCommand]
    private void ToggleTechDetails()
    {
        IsTechDetailsExpanded = !IsTechDetailsExpanded;
    }

    private void PopulateTechAndFileDisplays(string path, TrackMetadata meta)
    {
        FileNameDisplay = Path.GetFileName(path);
        FolderPathDisplay = Path.GetDirectoryName(path) ?? string.Empty;

        long size = _openedFileSizeBytes > 0 ? _openedFileSizeBytes : meta.TechDetails.FileSizeBytes;
        FileSizeDisplay = FormatFileSizeDetailed(size);

        var tech = meta.TechDetails;
        var fmt = string.IsNullOrWhiteSpace(tech.FormatLabel)
            ? (tech.Format == AudioFormat.Flac ? "FLAC" : tech.Format == AudioFormat.Mp3 ? "MP3" : OriginalExtension.TrimStart('.').ToUpperInvariant())
            : tech.FormatLabel;
        FormatStandardDisplay = string.IsNullOrWhiteSpace(tech.TagStandard) ? fmt : $"{fmt} ({tech.TagStandard})";

        var modifiedLocal = (_openedLastModifiedUtc == default ? DateTime.UtcNow : _openedLastModifiedUtc).ToLocalTime();
        ModifiedDisplay = modifiedLocal.ToString("yyyy-MM-dd HH:mm");

        BitrateDisplay = tech.BitrateKbps > 0 ? $"{tech.BitrateKbps} kbps" : "—";
        SampleRateDisplay = tech.SampleRateHz > 0 ? $"{tech.SampleRateHz / 1000.0:0.#} kHz" : "—";
        BitDepthDisplay = tech.BitDepth.HasValue ? $"{tech.BitDepth.Value}-bit" : "—";
        ChannelsDisplay = tech.ChannelsLabel;
        DurationDisplay = tech.Duration.TotalHours >= 1
            ? $"{(int)tech.Duration.TotalHours}:{tech.Duration.Minutes:D2}:{tech.Duration.Seconds:D2}"
            : $"{tech.Duration.Minutes:D2}:{tech.Duration.Seconds:D2}";
        EncoderDisplay = string.IsNullOrWhiteSpace(tech.EncoderInfo) ? "—" : tech.EncoderInfo;
        UpdateMobileSummaryDisplays();
    }

    private static string FormatFileSizeDetailed(long size)
        => size >= 1024 * 1024
            ? $"{size / (1024.0 * 1024.0):F2} MB"
            : size >= 1024
                ? $"{size / 1024.0:F0} KB"
                : size > 0 ? $"{size} B" : "—";

    private static string FormatFileSizeTight(long size)
        => size >= 1024 * 1024
            ? $"{size / (1024.0 * 1024.0):F1}MB"
            : size >= 1024
                ? $"{size / 1024.0:F0}KB"
                : size > 0 ? $"{size}B" : string.Empty;

    private void UpdateMobileSummaryDisplays()
    {
        var parts = new List<string>(3);
        var fmt = string.IsNullOrWhiteSpace(HeaderFormatBadge)
            ? (_originalMetadata.TechDetails.Format == AudioFormat.Flac
                ? "FLAC"
                : _originalMetadata.TechDetails.Format == AudioFormat.Mp3
                    ? "MP3"
                    : OriginalExtension.TrimStart('.').ToUpperInvariant())
            : HeaderFormatBadge;
        if (!string.IsNullOrWhiteSpace(fmt))
            parts.Add(fmt);

        var kbps = _originalMetadata.TechDetails.BitrateKbps;
        if (kbps > 0)
        {
            parts.Add($"{kbps}k");
        }
        else if (!string.IsNullOrWhiteSpace(BitrateDisplay) && BitrateDisplay != "—")
        {
            var compactBitrate = BitrateDisplay.Replace(" kbps", "k", StringComparison.OrdinalIgnoreCase);
            parts.Add(compactBitrate);
        }

        var sizeBytes = _openedFileSizeBytes > 0 ? _openedFileSizeBytes : _originalMetadata.TechDetails.FileSizeBytes;
        var tightSize = FormatFileSizeTight(sizeBytes);
        if (!string.IsNullOrWhiteSpace(tightSize))
            parts.Add(tightSize);
        else if (!string.IsNullOrWhiteSpace(FileSizeDisplay) && FileSizeDisplay != "—")
            parts.Add(FileSizeDisplay.Replace(" ", string.Empty, StringComparison.Ordinal));

        MobileFileCompactSummary = string.Join(" ", parts);

        var footerParts = new List<string>(4);
        if (HasQualityResult)
        {
            var shortVerdict = QualityStatus switch
            {
                AudioQualityStatus.Pass => "Genuine Audio",
                AudioQualityStatus.Warn => "Suspect / Review",
                AudioQualityStatus.Fail => "Likely Fake",
                _ => string.Empty
            };
            if (!string.IsNullOrWhiteSpace(shortVerdict))
                footerParts.Add(shortVerdict);
            if (QualityCutoffKhz > 0)
                footerParts.Add($"{QualityCutoffKhz:F1} kHz");
        }

        if (!string.IsNullOrWhiteSpace(SampleRateDisplay) && SampleRateDisplay != "—")
        {
            var sr = !string.IsNullOrWhiteSpace(BitDepthDisplay) && BitDepthDisplay != "—"
                ? $"{SampleRateDisplay} / {BitDepthDisplay}"
                : SampleRateDisplay;
            footerParts.Add(sr);
        }

        if (!HasQualityResult && !string.IsNullOrWhiteSpace(FileSizeDisplay) && FileSizeDisplay != "—")
            footerParts.Add(FileSizeDisplay);

        MobileSpecsFooterSummary = footerParts.Count > 0 ? string.Join(" · ", footerParts) : "Tap to inspect file details";
    }

    [RelayCommand]
    private void RevertField(string fieldName)
    {
        switch (fieldName)
        {
            case "Title": TitleText = _originalMetadata.Title; break;
            case "Artists": ArtistsText = _tagService.FormatMultiValueField(_originalMetadata.Artists, _settings.TagSeparator); break;
            case "Album": AlbumText = _originalMetadata.Album; break;
            case "Year": YearText = _originalMetadata.Year?.ToString() ?? string.Empty; break;
            case "Genre": GenreText = _tagService.FormatMultiValueField(_originalMetadata.Genres, _settings.TagSeparator); break;
            case "AlbumArtist": AlbumArtistText = _tagService.FormatMultiValueField(_originalMetadata.AlbumArtists, _settings.TagSeparator); break;
            case "Track":
                TrackNumberText = _originalMetadata.TrackNumber?.ToString() ?? string.Empty;
                TrackTotalText = _originalMetadata.TrackTotal?.ToString() ?? string.Empty;
                break;
            case "Lyricist": LyricistText = _originalMetadata.Lyricist; break;
            case "Composer": ComposerText = _originalMetadata.Composer; break;
            case "Comments": CommentsText = _originalMetadata.Comments; break;
        }
    }

    [RelayCommand]
    public void SelectArtCandidate(ArtCandidateDisplayItem? item)
    {
        if (item == null) return;
        if (ReferenceEquals(SelectedArtCandidate, item) && !RemoveAlbumArt && HasSelectedArt)
            return;

        foreach (var c in ArtCandidates)
            c.IsSelected = ReferenceEquals(c, item);

        SelectedArtCandidate = item;
        KeepExistingArt = item.Candidate.IsExistingEmbedded;
        RemoveAlbumArt = false;
        ShowAutoResizeNotice = item.Candidate.NeedsAutoResize;
        RefreshSelectedArtPreview();
        RecomputeDiffAndPreviews();
    }

    [RelayCommand]
    public void ClearAlbumArt()
    {
        RemoveAlbumArt = true;
    }

    [RelayCommand]
    public async Task OpenSelectedArtLightboxAsync()
    {
        var page = Shell.Current?.CurrentPage;
        if (page == null || ArtCandidates.Count == 0)
            return;

        var candidates = ArtCandidates.Select(c => c.Candidate).ToList();
        var startIndex = SelectedArtCandidate != null ? ArtCandidates.IndexOf(SelectedArtCandidate) : 0;
        if (startIndex < 0) startIndex = 0;

        var lightbox = new Views.Controls.AlbumArtLightboxPage(
            candidates,
            startIndex,
            selected =>
            {
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    var match = ArtCandidates.FirstOrDefault(a => ReferenceEquals(a.Candidate, selected));
                    if (match != null)
                        SelectArtCandidate(match);
                });
            });

        await page.Navigation.PushModalAsync(lightbox);
    }

    private void RefreshSelectedArtPreview(HeroArtworkVisuals? preloadedVisuals = null)
    {
        IsInitialArtPending = false;

        if (RemoveAlbumArt || SelectedArtCandidate == null)
        {
            _activeHeroArtPath = null;
            _activeBlurBackdropPath = null;
            SelectedArtImage = null;
            HeaderArtImage = null;
            BannerBlurImage = null;
            HasSelectedArt = false;
            SelectedArtBadgeText = RemoveAlbumArt ? "Album art will be removed on save" : "No embedded album art";
            ApplyArtworkTint(null);
            return;
        }

        var cand = SelectedArtCandidate.Candidate;
        if (cand.IsExistingEmbedded && preloadedVisuals != null)
        {
            if (!string.Equals(_activeHeroArtPath, preloadedVisuals.HeroArtPath, StringComparison.Ordinal))
            {
#if WINDOWS
                SelectedArtImage = null;
#endif
                SelectedArtImage = ImageSource.FromFile(preloadedVisuals.HeroArtPath);
                _activeHeroArtPath = preloadedVisuals.HeroArtPath;
            }

#if WINDOWS
            HeaderArtImage = null;
#endif
            HeaderArtImage = !string.IsNullOrWhiteSpace(_cachedThumbPath) && File.Exists(_cachedThumbPath)
                ? ImageSource.FromFile(_cachedThumbPath)
                : ImageSource.FromFile(preloadedVisuals.HeroArtPath);

            if (!string.IsNullOrWhiteSpace(preloadedVisuals.BlurBackdropPath))
            {
                if (!string.Equals(_activeBlurBackdropPath, preloadedVisuals.BlurBackdropPath, StringComparison.Ordinal))
                {
#if WINDOWS
                    BannerBlurImage = null;
#endif
                    BannerBlurImage = ImageSource.FromFile(preloadedVisuals.BlurBackdropPath);
                    _activeBlurBackdropPath = preloadedVisuals.BlurBackdropPath;
                }
            }
            else
            {
                _activeBlurBackdropPath = null;
                BannerBlurImage = null;
            }

            HasSelectedArt = SelectedArtImage != null || HeaderArtImage != null;
            var preDims = cand.DimensionsBadge;
            var preSizeFmt = SelectedArtCandidate.FormatSizeBadge;
            SelectedArtBadgeText = string.IsNullOrWhiteSpace(preSizeFmt) ? preDims : $"{preDims} • {preSizeFmt}";

            if (preloadedVisuals.Palette is { } readyPalette)
            {
                Interlocked.Increment(ref _tintVersion);
                ArtworkAccentColor = readyPalette.AccentColor;
                HeaderTintBackground = readyPalette.CardTintBackground;
                HeaderTintBorder = readyPalette.CardTintBorder;
            }
            else
            {
                ApplyArtworkTint(cand.LoadedBytes, updateBlur: string.IsNullOrWhiteSpace(_activeBlurBackdropPath));
            }
            return;
        }

        _activeHeroArtPath = null;
        _activeBlurBackdropPath = null;
#if WINDOWS
        // Reset to null first so WinUI ImageHandler flushes any cached BitmapImage on track switch.
        SelectedArtImage = null;
        HeaderArtImage = null;
        BannerBlurImage = null;
#endif

        // Create distinct ImageSource instances per Image host (sharing one ImageSource across multiple
        // MAUI Image controls reparents the BindableObject and stalls WinUI 3 ImageHandler updates).
        SelectedArtImage = CreateFreshImageSource(cand);
        // For the compact 54x54 header thumbnail, reuse the pre-scaled 80x80 disk cache when showing
        // existing embedded art so Android doesn't decode a multi-MB full-res bitmap just for a tiny icon.
        HeaderArtImage = cand.IsExistingEmbedded && !string.IsNullOrWhiteSpace(_cachedThumbPath) && File.Exists(_cachedThumbPath)
            ? ImageSource.FromFile(_cachedThumbPath)
            : CreateFreshImageSource(cand);
        HasSelectedArt = SelectedArtImage != null || HeaderArtImage != null;
        var dims = cand.DimensionsBadge;
        var sizeFmt = SelectedArtCandidate.FormatSizeBadge;
        SelectedArtBadgeText = string.IsNullOrWhiteSpace(sizeFmt) ? dims : $"{dims} • {sizeFmt}";
        ApplyArtworkTint(cand.LoadedBytes);
    }

    private static ImageSource? CreateFreshImageSource(AlbumArtCandidate candidate)
    {
        if (candidate.LoadedBytes is { Length: > 0 } bytes)
            return ImageSource.FromStream(() => new MemoryStream(bytes));
        if (!string.IsNullOrWhiteSpace(candidate.ThumbnailUrl))
            return ImageSource.FromUri(new Uri(candidate.ThumbnailUrl));
        if (!string.IsNullOrWhiteSpace(candidate.ImageUrl))
            return ImageSource.FromUri(new Uri(candidate.ImageUrl));
        return null;
    }

    private void ApplyArtworkTint(byte[]? imageBytes, bool updateBlur = true)
    {
        var version = Interlocked.Increment(ref _tintVersion);
        var isDark = Application.Current?.RequestedTheme == AppTheme.Dark;
        if (imageBytes == null || imageBytes.Length == 0)
        {
            var fallback = _artworkVisuals.ExtractTintPalette(null, isDark);
            ArtworkAccentColor = fallback.AccentColor;
            HeaderTintBackground = fallback.CardTintBackground;
            HeaderTintBorder = fallback.CardTintBorder;
            if (updateBlur)
                BannerBlurImage = null;
            return;
        }

        _ = Task.Run(() => updateBlur
                ? _artworkVisuals.ExtractTintAndBlur(imageBytes, isDark)
                : (_artworkVisuals.ExtractTintPalette(imageBytes, isDark), null))
            .ContinueWith(t =>
            {
                if (!t.IsCompletedSuccessfully || Volatile.Read(ref _tintVersion) != version)
                    return;

                var (palette, blurred) = t.Result;
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    if (Volatile.Read(ref _tintVersion) != version)
                        return;
                    ArtworkAccentColor = palette.AccentColor;
                    HeaderTintBackground = palette.CardTintBackground;
                    HeaderTintBorder = palette.CardTintBorder;
                    if (updateBlur)
                    {
                        BannerBlurImage = blurred is { Length: > 0 }
                            ? ImageSource.FromStream(() => new MemoryStream(blurred))
                            : null;
                    }
                });
            }, TaskScheduler.Default);
    }

    [RelayCommand]
    public async Task PickLocalArtAsync()
    {
        var imagePath = await _platformFolderService.PickImageFileAsync();
        if (string.IsNullOrWhiteSpace(imagePath) || !File.Exists(imagePath))
            return;

        var bytes = await File.ReadAllBytesAsync(imagePath);
        var normalized = _imageResizeService.NormalizeToEmbeddableImage(bytes);
        if (normalized == null)
        {
            ArtFetchStatus = "Selected file is not a valid image.";
            ToastRequested?.Invoke(this, "⚠ Selected file is not a valid image.");
            return;
        }

        AddCustomArtCandidate(
            normalized.Value.Bytes,
            normalized.Value.MimeType,
            normalized.Value.FormatLabel,
            normalized.Value.Width,
            normalized.Value.Height,
            providerName: "Local Gallery");
    }

    public async Task RefreshClipboardImageStateAsync()
    {
        try
        {
            var hasImage = await _platformFolderService.HasClipboardImageAsync();
            MainThread.BeginInvokeOnMainThread(() => HasClipboardImage = hasImage);
        }
        catch
        {
            MainThread.BeginInvokeOnMainThread(() => HasClipboardImage = false);
        }
    }

    [RelayCommand]
    public async Task PasteArtUrlAsync()
    {
        if (string.IsNullOrWhiteSpace(FilePath) || IsFileMissing)
            return;

        var page = Shell.Current?.CurrentPage;
        if (page == null)
            return;

        string initialUrl = string.Empty;
        try
        {
            var clipText = await Clipboard.Default.GetTextAsync();
            if (!string.IsNullOrWhiteSpace(clipText))
            {
                var trimmedClip = clipText.Trim();
                if (Uri.TryCreate(trimmedClip, UriKind.Absolute, out var clipUri) &&
                    (clipUri.Scheme == Uri.UriSchemeHttp || clipUri.Scheme == Uri.UriSchemeHttps))
                {
                    initialUrl = trimmedClip;
                }
            }
        }
        catch
        {
            // Ignore clipboard text read errors; user can still type/paste manually in the prompt.
        }

        var input = await page.DisplayPromptAsync(
            "Paste Album Art URL",
            "Enter or confirm an image URL (HTTP / HTTPS):",
            accept: "Download",
            cancel: "Cancel",
            placeholder: "https://example.com/cover.jpg",
            maxLength: 2048,
            keyboard: Keyboard.Url,
            initialValue: initialUrl);

        if (string.IsNullOrWhiteSpace(input))
            return;

        var trimmed = input.Trim();
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            ArtFetchStatus = "Please enter a valid http:// or https:// image URL.";
            ToastRequested?.Invoke(this, "⚠ Invalid image URL (must start with http:// or https://).");
            return;
        }

        IsFetchingArt = true;
        ArtFetchStatus = "Downloading album art from URL…";
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, uri);
            req.Headers.UserAgent.ParseAdd("InfiniteSky/1.0 (+https://github.com/infinitesky)");
            req.Headers.Accept.ParseAdd("image/*,*/*;q=0.8");

            using var resp = await ArtUrlHttpClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
            if (!resp.IsSuccessStatusCode)
            {
                ArtFetchStatus = $"Download failed (HTTP {(int)resp.StatusCode}).";
                ToastRequested?.Invoke(this, $"⚠ Could not download image (HTTP {(int)resp.StatusCode}).");
                return;
            }

            if (resp.Content.Headers.ContentLength is long contentLen && contentLen > MaxArtUrlDownloadBytes)
            {
                ArtFetchStatus = "Image URL exceeds 25 MB download limit.";
                ToastRequested?.Invoke(this, "⚠ Image URL is too large (>25 MB).");
                return;
            }

            await using var stream = await resp.Content.ReadAsStreamAsync();
            using var ms = new MemoryStream();
            var buffer = new byte[81920];
            long totalRead = 0;
            int read;
            while ((read = await stream.ReadAsync(buffer)) > 0)
            {
                totalRead += read;
                if (totalRead > MaxArtUrlDownloadBytes)
                {
                    ArtFetchStatus = "Image URL exceeds 25 MB download limit.";
                    ToastRequested?.Invoke(this, "⚠ Image URL is too large (>25 MB).");
                    return;
                }
                ms.Write(buffer, 0, read);
            }

            var rawBytes = ms.ToArray();
            var normalized = _imageResizeService.NormalizeToEmbeddableImage(rawBytes);
            if (normalized == null)
            {
                ArtFetchStatus = "URL did not return a valid image.";
                ToastRequested?.Invoke(this, "⚠ URL did not return a valid image.");
                return;
            }

            AddCustomArtCandidate(
                normalized.Value.Bytes,
                normalized.Value.MimeType,
                normalized.Value.FormatLabel,
                normalized.Value.Width,
                normalized.Value.Height,
                providerName: "Pasted URL",
                imageUrl: uri.AbsoluteUri);

            ArtFetchStatus = $"Loaded {normalized.Value.Width}×{normalized.Value.Height} {normalized.Value.FormatLabel} from URL.";
            ToastRequested?.Invoke(this, $"✓ Album art loaded from URL ({normalized.Value.Width}×{normalized.Value.Height})");
        }
        catch (TaskCanceledException)
        {
            ArtFetchStatus = "Timed out downloading image URL.";
            ToastRequested?.Invoke(this, "⚠ Timed out downloading image URL.");
        }
        catch (Exception ex)
        {
            ArtFetchStatus = $"Failed to download URL: {ex.Message}";
            ToastRequested?.Invoke(this, $"⚠ Failed to download URL: {ex.Message}");
        }
        finally
        {
            IsFetchingArt = false;
        }
    }

    [RelayCommand]
    public async Task PasteClipboardImageAsync()
    {
        if (string.IsNullOrWhiteSpace(FilePath) || IsFileMissing)
            return;

        var rawBytes = await _platformFolderService.GetClipboardImageBytesAsync();
        if (rawBytes == null || rawBytes.Length == 0)
        {
            HasClipboardImage = false;
            ArtFetchStatus = "No image found in clipboard.";
            ToastRequested?.Invoke(this, "⚠ No image found in clipboard.");
            return;
        }

        var normalized = _imageResizeService.NormalizeToEmbeddableImage(rawBytes);
        if (normalized == null)
        {
            ArtFetchStatus = "Clipboard image format could not be decoded.";
            ToastRequested?.Invoke(this, "⚠ Clipboard image could not be decoded.");
            return;
        }

        AddCustomArtCandidate(
            normalized.Value.Bytes,
            normalized.Value.MimeType,
            normalized.Value.FormatLabel,
            normalized.Value.Width,
            normalized.Value.Height,
            providerName: "Clipboard");

        ArtFetchStatus = $"Pasted {normalized.Value.Width}×{normalized.Value.Height} {normalized.Value.FormatLabel} from clipboard.";
        ToastRequested?.Invoke(this, $"✓ Pasted album art from clipboard ({normalized.Value.Width}×{normalized.Value.Height})");
    }

    private void AddCustomArtCandidate(
        byte[] bytes,
        string mimeType,
        string formatLabel,
        int width,
        int height,
        string providerName,
        string? imageUrl = null)
    {
        var candidate = new AlbumArtCandidate
        {
            ProviderName = providerName,
            ImageUrl = imageUrl ?? string.Empty,
            LoadedBytes = bytes,
            Width = width,
            Height = height,
            FileSizeBytes = bytes.LongLength,
            MimeType = mimeType,
            Format = formatLabel,
            IsLocalCustom = true
        };

        var displayItem = new ArtCandidateDisplayItem(candidate);
        ArtCandidates.Insert(0, displayItem);
        SelectArtCandidate(displayItem);
        HasOnlineArtCandidates = ArtCandidates.Any(a => !a.Candidate.IsExistingEmbedded);
        ArtSectionHeader = $"ALBUM ART ({ArtCandidates.Count})";
    }

    public void RaiseToast(string message)
    {
        if (!string.IsNullOrWhiteSpace(message))
            ToastRequested?.Invoke(this, message);
    }

    [RelayCommand]
    public Task FetchOnlineAlbumArtAsync()
    {
        var artists = _tagService.ParseMultiValueField(ArtistsText);
        return FetchOnlineAlbumArtForQueryAsync(
            TitleText.Trim(),
            artists.FirstOrDefault() ?? string.Empty,
            AlbumText.Trim(),
            _musicBrainzReleaseId,
            _musicBrainzReleaseGroupId);
    }

    public async Task FetchOnlineAlbumArtForQueryAsync(
        string title,
        string artist,
        string album,
        string? releaseId = null,
        string? releaseGroupId = null)
    {
        if (_artProviders.Count == 0 || string.IsNullOrWhiteSpace(FilePath) || IsFileMissing)
            return;

        var query = new AlbumArtQuery
        {
            Title = title.Trim(),
            Artist = artist.Trim(),
            Album = album.Trim(),
            MusicBrainzRecordingId = _musicBrainzRecordingId,
            MusicBrainzReleaseId = releaseId ?? _musicBrainzReleaseId,
            MusicBrainzReleaseGroupId = releaseGroupId ?? _musicBrainzReleaseGroupId
        };

        if (string.IsNullOrWhiteSpace(query.Title) && string.IsNullOrWhiteSpace(query.Album))
        {
            ArtFetchStatus = "Enter a Title or Album first to search online cover art.";
            return;
        }

        _artFetchCts?.Cancel();
        _artFetchCts?.Dispose();
        _artFetchCts = new CancellationTokenSource();
        var ct = _artFetchCts.Token;
        var targetPath = FilePath;

        IsFetchingArt = true;
        ArtFetchStatus = "Searching online album art…";
        try
        {
            var latestSettings = await _settingsService.LoadAsync(ct);
            // Look up by Id across ALL categories so Discogs & Last.fm (Category=Metadata)
            // properly respect their IsEnabled toggle and Priority order.
            var providerConfigs = latestSettings.Providers
                .Where(p => !string.IsNullOrWhiteSpace(p.Id))
                .GroupBy(p => p.Id, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

            var enabledProviders = new List<IAlbumArtProvider>();
            foreach (var provider in _artProviders
                         .OrderBy(p => providerConfigs.TryGetValue(p.ProviderId, out var cfg) ? cfg.Priority : 99))
            {
                if (providerConfigs.TryGetValue(provider.ProviderId, out var cfg) && !cfg.IsEnabled)
                    continue;

                if (provider.RequiresApiKey && !await _keyStore.HasKeyAsync(provider.ProviderId))
                    continue;

                enabledProviders.Add(provider);
            }

            if (enabledProviders.Count == 0)
            {
                ArtFetchStatus = "All album art providers are disabled in Sources & API Keys.";
                return;
            }

            var hadNetworkError = false;
            var tasks = enabledProviders.Select(async (provider, idx) =>
            {
                try
                {
                    var results = await provider.SearchArtAsync(query, ct);
                    foreach (var r in results)
                        r.ProviderPriority = idx;
                    return results;
                }
                catch (OperationCanceledException)
                {
                    return new List<AlbumArtCandidate>();
                }
                catch
                {
                    hadNetworkError = true;
                    return new List<AlbumArtCandidate>();
                }
            }).ToList();

            var batches = await Task.WhenAll(tasks);
            if (ct.IsCancellationRequested || !string.Equals(FilePath, targetPath, StringComparison.OrdinalIgnoreCase))
                return;

            // Resolution-aware ranking: verified reachable covers first -> high-res tier (>=1000px, >=500px) -> provider priority -> pixel area
            static int ResolutionTier(AlbumArtCandidate a)
            {
                var maxDim = Math.Max(a.Width, a.Height);
                if (maxDim >= 1000) return 0;
                if (maxDim >= 500) return 1;
                if (maxDim > 0) return 2;
                return 3;
            }

            var fetched = batches
                .SelectMany(b => b)
                .OrderBy(a => a.FileSizeBytes is > 0 ? 0 : 1)
                .ThenBy(ResolutionTier)
                .ThenBy(a => a.ProviderPriority)
                .ThenByDescending(a => (long)a.Width * a.Height)
                .ToList();

            var existingUrls = new HashSet<string>(
                ArtCandidates
                    .Select(a => a.Candidate.ImageUrl)
                    .Where(u => !string.IsNullOrWhiteSpace(u))!,
                StringComparer.OrdinalIgnoreCase);

            var addedCount = 0;
            foreach (var art in fetched)
            {
                if (!string.IsNullOrWhiteSpace(art.ImageUrl) && !existingUrls.Add(art.ImageUrl))
                    continue;

                ArtCandidates.Add(new ArtCandidateDisplayItem(art));
                addedCount++;
            }

            HasOnlineArtCandidates = ArtCandidates.Any(a => !a.Candidate.IsExistingEmbedded);
            ArtSectionHeader = $"ALBUM ART ({ArtCandidates.Count} available)";

            if (addedCount > 0)
            {
                var sources = fetched
                    .Select(a => a.ProviderName)
                    .Where(n => !string.IsNullOrWhiteSpace(n))
                    .Distinct(StringComparer.OrdinalIgnoreCase);
                ArtFetchStatus = $"Found {addedCount} cover{(addedCount == 1 ? "" : "s")} ({string.Join(", ", sources)}) — click a tile to apply.";
            }
            else if (HasOnlineArtCandidates)
            {
                ArtFetchStatus = "Online covers already loaded below.";
            }
            else
            {
                ArtFetchStatus = hadNetworkError
                    ? "Could not reach some cover art servers — check your connection or pick a local image."
                    : "No online cover art found — try refining Title/Album or use Change Art.";
            }
        }
        catch (OperationCanceledException)
        {
            // Switched tracks or restarted art search.
        }
        finally
        {
            if (string.Equals(FilePath, targetPath, StringComparison.OrdinalIgnoreCase))
            {
                IsFetchingArt = false;
            }
        }
    }

    /// <summary>
    /// Reloads AppSettings (destination folders, smart folder rules, source folder permissions,
    /// tag separator, filename rules) for the currently loaded track without discarding unsaved edits.
    /// </summary>
    public async Task RefreshSettingsAsync()
    {
        _settings = await _settingsService.LoadAsync();
        if (string.IsNullOrWhiteSpace(FilePath) || IsFileMissing)
            return;

        var owningFolder = FindOwningSourceFolder(FilePath, _settings.SourceFolders);
        _isSourceFolderReadOnly = owningFolder is { CanWrite: false };

        if (_destinationOverriddenByUser && !string.IsNullOrWhiteSpace(_selectedDestinationPath))
        {
            var comparison = OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;
            var normalizedSelected = NormalizePath(_selectedDestinationPath);
            var matchingDest = _settings.DestinationFolders.FirstOrDefault(d =>
                string.Equals(NormalizePath(d.LocalPath), normalizedSelected, comparison));

            if (matchingDest == null)
            {
                _destinationOverriddenByUser = false;
                _selectedDestinationPath = null;
                _selectedDestinationLabel = null;
            }
            else
            {
                _selectedDestinationLabel = matchingDest.Label;
                var probeMeta = new TrackMetadata
                {
                    Title = TitleText,
                    Artists = _tagService.ParseMultiValueField(ArtistsText),
                    Album = AlbumText,
                    AlbumArtists = _tagService.ParseMultiValueField(AlbumArtistText),
                    Genres = _tagService.ParseMultiValueField(GenreText)
                };
                var isSmart = _ruleEvaluator
                    .EvaluateMatches(probeMeta, _settings.SmartFolderRules, _settings.DestinationFolders)
                    .Any(m => m.Id == matchingDest.Id);
                DestinationPillText = isSmart ? $"★ {matchingDest.Label} ▾" : $"{matchingDest.Label} ▾";
            }
        }

        RecomputeDiffAndPreviews();
    }

    [RelayCommand]
    private async Task ChooseDestinationAsync()
    {
        // Always reload settings so destination folders or smart rules added in Settings appear immediately.
        await RefreshSettingsAsync();

        var ordered = _settings.DestinationFolders.OrderBy(d => d.SortOrder).ToList();
        var smartMatchedIds = SmartMatchedFolders
            .Select(m => m.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        string? currentSelectedDestId = null;
        if (_destinationOverriddenByUser && !string.IsNullOrWhiteSpace(_selectedDestinationPath))
        {
            var comparison = OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;
            var normalizedSelected = NormalizePath(_selectedDestinationPath);
            currentSelectedDestId = ordered
                .FirstOrDefault(d => string.Equals(NormalizePath(d.LocalPath), normalizedSelected, comparison))
                ?.Id;
        }

        var request = DestinationFolderGrouper.BuildRequest(
            currentTrackFolderPath: string.IsNullOrWhiteSpace(FilePath) ? null : Path.GetDirectoryName(FilePath),
            destinations: ordered,
            smartMatchedIds: smartMatchedIds,
            selectedDestinationId: currentSelectedDestId,
            isAndroid: _platformFolderService.IsAndroid);

        var pickerResult = await _platformFolderService.PickDestinationFolderAsync(request);
        if (pickerResult != null)
        {
            if (pickerResult.Cancelled)
                return;

            _destinationOverriddenByUser = true;
            if (pickerResult.IsInPlace)
            {
                _selectedDestinationPath = null;
                _selectedDestinationLabel = null;
                DestinationPillText = "In-place ▾";
                RecomputeDiffAndPreviews();
                return;
            }

            var picked = ordered.FirstOrDefault(d =>
                string.Equals(d.Id, pickerResult.SelectedDestinationId, StringComparison.OrdinalIgnoreCase));
            if (picked != null)
            {
                _selectedDestinationPath = picked.LocalPath;
                _selectedDestinationLabel = picked.Label;
                var isSmart = smartMatchedIds.Contains(picked.Id);
                DestinationPillText = isSmart ? $"★ {picked.Label} ▾" : $"{picked.Label} ▾";
                RecomputeDiffAndPreviews();
            }
            return;
        }

        var page = Shell.Current?.CurrentPage;
        if (page == null) return;

        var options = new List<string> { "📁 In-place (keep current folder)" };
        foreach (var dest in ordered)
        {
            var isSmart = smartMatchedIds.Contains(dest.Id);
            options.Add(isSmart ? $"✨ {dest.Label} ({dest.LocalPath})" : $"📁 {dest.Label} ({dest.LocalPath})");
        }

        var chosen = await page.DisplayActionSheetAsync("Save Destination", "Cancel", null, options.ToArray());
        if (string.IsNullOrWhiteSpace(chosen) || chosen == "Cancel")
            return;

        _destinationOverriddenByUser = true;
        if (chosen.StartsWith("📁 In-place", StringComparison.Ordinal))
        {
            _selectedDestinationPath = null;
            _selectedDestinationLabel = null;
            DestinationPillText = "In-place ▾";
            RecomputeDiffAndPreviews();
            return;
        }

        var idx = options.IndexOf(chosen) - 1;
        if (idx >= 0 && idx < ordered.Count)
        {
            var dest = ordered[idx];
            _selectedDestinationPath = dest.LocalPath;
            _selectedDestinationLabel = dest.Label;
            var isSmart = smartMatchedIds.Contains(dest.Id);
            DestinationPillText = isSmart ? $"★ {dest.Label} ▾" : $"{dest.Label} ▾";
            RecomputeDiffAndPreviews();
        }
    }

    [RelayCommand]
    public Task ReSearchAsync()
    {
        if (IsInlineDesktopMode)
        {
            InlineSearchRequested?.Invoke(this, EventArgs.Empty);
            return Task.CompletedTask;
        }

        var navParams = new Dictionary<string, object>
        {
            ["FilePath"] = FilePath
        };

        return Shell.Current.GoToAsync("TrackIdentificationPage", navParams);
    }

    [RelayCommand]
    public Task OpenLyricsSearchAsync()
    {
        if (IsInlineDesktopMode)
        {
            InlineOpenLyricsRequested?.Invoke(this, "results");
            return Task.CompletedTask;
        }

        var artists = _tagService.ParseMultiValueField(ArtistsText);
        var request = new InfiniteSky.App.ViewModels.Lyrics.LyricsSearchRequest
        {
            TrackFilePath = FilePath,
            Title = TitleText,
            Artists = artists.Count > 0 ? string.Join(", ", artists) : ArtistsText,
            Album = AlbumText,
            DurationSeconds = _originalMetadata.TechDetails.Duration.TotalSeconds,
            MusicBrainzRecordingId = _musicBrainzRecordingId,
            Isrc = _isrc,
            ExistingLyrics = LyricsText,
            ExistingIsSynced = IsSyncedLyrics,
            ExistingLanguageCode = LyricsLanguageCode,
            ExistingLyricTagCount = _originalMetadata.ExistingLyricTagCount,
            OnLyricsSelected = result =>
            {
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    if (result.Cleared)
                    {
                        LyricsText = null;
                        IsSyncedLyrics = false;
                    }
                    else
                    {
                        LyricsText = result.Lyrics;
                        IsSyncedLyrics = result.IsTimeSynced;
                        if (!string.IsNullOrWhiteSpace(result.LanguageCode))
                            LyricsLanguageCode = result.LanguageCode;

                        // FR-3.1: Auto-fill empty Lyricist/Composer credits as suggestions without overwriting existing values
                        if (string.IsNullOrWhiteSpace(LyricistText) && !string.IsNullOrWhiteSpace(result.LyricistCredit))
                            LyricistText = result.LyricistCredit;
                        if (string.IsNullOrWhiteSpace(ComposerText) && !string.IsNullOrWhiteSpace(result.ComposerCredit))
                            ComposerText = result.ComposerCredit;
                    }

                    UpdateLyricsDisplay();
                    RecomputeDiffAndPreviews();
                });
            }
        };

        return Shell.Current.GoToAsync("LyricsSearchPage", new Dictionary<string, object>
        {
            ["Request"] = request
        });
    }

    [RelayCommand]
    public Task OpenLyricsSyncAsync()
    {
        if (IsInlineDesktopMode)
        {
            InlineOpenLyricsRequested?.Invoke(this, "sync");
            return Task.CompletedTask;
        }

        var request = new InfiniteSky.App.ViewModels.Lyrics.LyricsSyncRequest
        {
            TrackFilePath = FilePath,
            TrackTitle = TitleText,
            ArtistName = ArtistsText,
            LrcText = LyricsText ?? string.Empty,
            LanguageCode = LyricsLanguageCode,
            OnSyncApplied = result =>
            {
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    LyricsText = result.SyncedLrcText;
                    IsSyncedLyrics = true;
                    UpdateLyricsDisplay();
                    RecomputeDiffAndPreviews();
                });
            }
        };

        return Shell.Current.GoToAsync("LyricsSyncPage", new Dictionary<string, object>
        {
            ["Request"] = request
        });
    }

    [RelayCommand]
    public async Task SaveChangesAsync()
    {
        if (IsBusy || IsReadOnlyBlocked) return;
        var page = Shell.Current?.CurrentPage;

        // Require explicit user confirmation before moving a file to a different folder.
        var currentDir = Path.GetDirectoryName(FilePath) ?? string.Empty;
        var pathComparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        var willMoveFolder = !string.IsNullOrWhiteSpace(_selectedDestinationPath) &&
                             !string.Equals(NormalizePath(_selectedDestinationPath), NormalizePath(currentDir), pathComparison);
        if (willMoveFolder && page != null)
        {
            var confirmed = await page.DisplayAlertAsync(
                "Confirm File Move",
                $"Move and save this file to the selected destination folder?\n\nCurrent:\n{CurrentFileFullPath}\n\nMove to:\n{TargetSaveFullPath}",
                "Move & Save",
                "Cancel");
            if (!confirmed)
                return;
        }

        IsBusy = true;
        IsSaving = true;
        SaveProgressText = "Preparing metadata & releasing audio handle…";
        try
        {
            if (_diskPathResolutionTask is { IsCompleted: false } pendingDiskTask)
            {
                try
                {
                    await pendingDiskTask.WaitAsync(TimeSpan.FromSeconds(1));
                }
                catch
                {
                    // Proceed with current path if background resolution times out.
                }
            }

            var oldPath = FilePath;
            var oldMtimeTicks = _openedLastModifiedUtc.Ticks;
            var oldSizeBytes = _openedFileSizeBytes;

            await _playbackService.ReleaseFileHandleAsync();

            SaveProgressText = "Preparing tags & artwork…";
            var metadataToWrite = await BuildMetadataForSaveAsync();
            var request = new FileWriteRequest
            {
                OriginalFilePath = FilePath,
                OpenedFileLastModifiedUtc = _openedLastModifiedUtc,
                OpenedFileSizeBytes = _openedFileSizeBytes,
                Metadata = metadataToWrite,
                DestinationFolderPath = _selectedDestinationPath,
                RenameFile = _fileNameService.HasRequiredRenameFields(metadataToWrite.Title, metadataToWrite.Artists),
                CollisionAction = FileCollisionAction.Prompt,
                ExternalChangeAction = ExternalChangeResolution.Abort,
                TagSeparator = _settings.TagSeparator,
                InvalidCharStrategy = _settings.InvalidCharStrategy
            };

            SaveProgressText = willMoveFolder
                ? "Safe write: writing tags, verifying & moving file…"
                : "Safe write: writing tags & verifying file integrity…";
            var result = await _fileWriteService.SaveAndMoveAsync(request);

            // Handle collision prompt loop (supports repeated custom-filename retries, capped at 5 attempts)
            const int maxCollisionAttempts = 5;
            int collisionAttempts = 0;
            while (result.Status == FileWriteStatus.CollisionDetected && page != null && collisionAttempts < maxCollisionAttempts)
            {
                collisionAttempts++;
                var conflictingName = !string.IsNullOrWhiteSpace(request.CustomTargetFileName)
                    ? request.CustomTargetFileName
                    : LiveResultFileName;
                var action = await page.DisplayActionSheetAsync(
                    $"A file named \"{conflictingName}\" already exists.",
                    "Cancel",
                    null,
                    $"Append Number ({result.SuggestedCollisionFileName})",
                    "Enter Custom Filename",
                    "Overwrite Existing File");

                if (action == "Cancel" || string.IsNullOrWhiteSpace(action))
                    return;

                if (action.StartsWith("Append Number", StringComparison.Ordinal))
                {
                    request.CollisionAction = FileCollisionAction.AppendNumber;
                }
                else if (action == "Enter Custom Filename")
                {
                    var customName = await page.DisplayPromptAsync(
                        "Custom Filename",
                        "Enter target filename:",
                        initialValue: result.SuggestedCollisionFileName ?? conflictingName);
                    if (string.IsNullOrWhiteSpace(customName)) return;
                    request.CollisionAction = FileCollisionAction.CustomFileName;
                    request.CustomTargetFileName = customName;
                }
                else if (action == "Overwrite Existing File")
                {
                    request.CollisionAction = FileCollisionAction.Overwrite;
                }

                result = await _fileWriteService.SaveAndMoveAsync(request);
            }

            // Handle external change conflict
            if (result.Status == FileWriteStatus.ExternalChangeDetected && page != null)
            {
                var saveCopy = await page.DisplayAlertAsync(
                    "File Modified Externally",
                    "This audio file was modified by another app while you were editing it. Save your edits as a new copy instead?",
                    "Save as Copy",
                    "Cancel");

                if (!saveCopy) return;
                request.ExternalChangeAction = ExternalChangeResolution.SaveAsCopy;
                result = await _fileWriteService.SaveAndMoveAsync(request);
            }

            if (result.Status == FileWriteStatus.Success && !string.IsNullOrWhiteSpace(result.FinalFilePath))
            {
                // SafeFileWriteService.SaveAndMoveAsync already updates the library index & suggestion cache.
                HasUnsavedChanges = false;
                _artworkVisuals.InvalidateByFileInfo(oldPath, oldMtimeTicks, oldSizeBytes);
                _ = EnsureGenreCacheLoadedAsync(forceRefresh: true);

                if (result.AlbumArtResizeInfo?.WasResized == true && page != null)
                {
                    await page.DisplayAlertAsync(
                        "Album Art Resized",
                        result.AlbumArtResizeInfo.NoticeMessage ?? "Album art was automatically resized to stay under 3 MB.",
                        "OK");
                }

                HomeViewModel.PendingSelectedFilePath = result.FinalFilePath;
                var savedName = Path.GetFileName(result.FinalFilePath);
                string toastMsg;
                if (!string.IsNullOrWhiteSpace(_selectedDestinationLabel))
                {
                    var isInConfiguredSource = FindOwningSourceFolder(result.FinalFilePath, _settings.SourceFolders) != null;
                    toastMsg = isInConfiguredSource
                        ? $"✓ Saved & moved to {_selectedDestinationLabel}: {savedName}"
                        : $"✓ Saved & moved to {_selectedDestinationLabel} (folder not in Source Folders)";
                }
                else
                {
                    toastMsg = $"✓ Saved: {savedName}";
                }
                ToastRequested?.Invoke(this, toastMsg);
                FileSaved?.Invoke(this, result.FinalFilePath);

                // Navigate back to Home screen with the recently edited file pre-selected (FR-6.5)
                if (Shell.Current != null && page is not Views.DesktopMainPage)
                {
                    await Shell.Current.GoToAsync("//MainPage", new Dictionary<string, object>
                    {
                        ["SelectedFilePath"] = result.FinalFilePath
                    });
                }
            }
            else if (page != null)
            {
                var title = result.Status switch
                {
                    FileWriteStatus.ControlledFolderAccessBlocked => "Controlled Folder Access Blocked",
                    FileWriteStatus.ReadOnlyOrAccessDenied => "Folder Read-Only / Access Denied",
                    FileWriteStatus.FileDeletedExternally => "File No Longer Exists",
                    _ => "Save Failed"
                };

                await page.DisplayAlertAsync(title, result.ErrorMessage ?? $"Could not save file ({result.Status}).", "OK");
            }
        }
        finally
        {
            IsSaving = false;
            SaveProgressText = string.Empty;
            IsBusy = false;
        }
    }

    public async Task<bool> ConfirmDiscardIfDirtyAsync()
    {
        if (!HasUnsavedChanges)
            return true;

        var page = Shell.Current?.CurrentPage;
        if (page == null)
            return true;

        return await page.DisplayAlertAsync(
            "Discard unsaved changes?",
            "You have unsaved metadata edits for this track.",
            "Discard",
            "Keep Editing");
    }

    private async Task<TrackMetadata> BuildMetadataForSaveAsync()
    {
        var artists = _tagService.ParseMultiValueField(ArtistsText);
        var albumArtists = _tagService.ParseMultiValueField(AlbumArtistText);
        var genres = _tagService.ParseMultiValueField(GenreText);

        var meta = _originalMetadata.Clone();
        meta.Title = TitleText.Trim();
        meta.Artists = artists;
        meta.Album = AlbumText.Trim();
        meta.AlbumArtists = albumArtists;
        meta.Year = int.TryParse(YearText.Trim(), out var y) && y >= 1000 && y <= 2100 ? y : null;
        var trackValidation = TrackFieldValidator.Validate(TrackNumberText, TrackTotalText);
        meta.TrackNumber = trackValidation.IsValid ? trackValidation.TrackNumber : null;
        meta.TrackTotal = trackValidation.IsValid ? trackValidation.TrackTotal : null;
        meta.Genres = genres;
        meta.Lyricist = LyricistText.Trim();
        meta.Composer = ComposerText.Trim();
        meta.Comments = CommentsText.Trim();
        meta.Lyrics = LyricsText;
        meta.IsSyncedLyrics = IsSyncedLyrics;
        meta.LyricsLanguageCode = LyricsLanguageCode;
        meta.MusicBrainzRecordingId = _musicBrainzRecordingId;
        meta.AcoustId = _acoustId;
        meta.Isrc = _isrc;
        meta.RemoveAlbumArt = RemoveAlbumArt;

        if (RemoveAlbumArt)
        {
            meta.AlbumArt = null;
        }
        else if (!KeepExistingArt && SelectedArtCandidate != null)
        {
            var artCand = SelectedArtCandidate.Candidate;
            byte[]? bytes = artCand.LoadedBytes;
            if ((bytes == null || bytes.Length == 0) && !string.IsNullOrWhiteSpace(artCand.ImageUrl))
            {
                try
                {
                    using var http = new HttpClient();
                    bytes = await http.GetByteArrayAsync(artCand.ImageUrl);
                    artCand.LoadedBytes = bytes;
                }
                catch
                {
                    bytes = null;
                }
            }

            if (bytes is { Length: > 0 })
            {
                var (w, h) = _imageResizeService.GetImageDimensions(bytes);
                meta.AlbumArt = new EmbeddedArtData
                {
                    Bytes = bytes,
                    MimeType = artCand.MimeType,
                    Width = w > 0 ? w : artCand.Width,
                    Height = h > 0 ? h : artCand.Height
                };
            }
        }

        return meta;
    }

    private void UpdateLyricsDisplay()
    {
        if (string.IsNullOrWhiteSpace(LyricsText))
        {
            LyricsStatusBadge = "No lyrics";
            MobileLyricsPillText = "No Lyrics";
            MobileLyricsState = 0;
            LyricsPreviewSnippet = "(Tap Search / Choose to find or edit lyrics)";
            return;
        }

        LyricsStatusBadge = IsSyncedLyrics ? "● Time-Synced" : "● Regular";
        MobileLyricsPillText = IsSyncedLyrics ? "Time-Synced ♪" : "Regular Lyrics";
        MobileLyricsState = IsSyncedLyrics ? 2 : 1;
        var lines = LyricsText.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        LyricsPreviewSnippet = string.Join(Environment.NewLine, lines.Take(2));
    }

    private void RecomputeDiffAndPreviews()
    {
        if (_isLoading) return;

        var parsedArtists = _tagService.ParseMultiValueField(ArtistsText);
        ParsedArtistsPreview = parsedArtists.Count > 0
            ? "Will save as: " + string.Join(" • ", parsedArtists.Select(a => $"[{a}]"))
            : "Will save as: (none)";

        var albumDisplay = string.IsNullOrWhiteSpace(AlbumText) ? "(No album)" : AlbumText.Trim();
        HeaderAlbumYearText = string.IsNullOrWhiteSpace(YearText) ? albumDisplay : $"{albumDisplay} ({YearText.Trim()})";
        var tech = _originalMetadata.TechDetails;
        HeaderFormatBadge = tech.Format == AudioFormat.Flac ? "FLAC" : tech.Format == AudioFormat.Mp3 ? "MP3" : OriginalExtension.TrimStart('.').ToUpperInvariant();
        var techParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(HeaderFormatBadge)) techParts.Add(HeaderFormatBadge);
        if (tech.BitrateKbps > 0) techParts.Add($"{tech.BitrateKbps} kbps");
        if (tech.SampleRateHz > 0) techParts.Add($"{tech.SampleRateHz / 1000.0:0.#} kHz");
        if (tech.BitDepth.HasValue) techParts.Add($"{tech.BitDepth.Value}-bit");
        if (tech.Channels > 0) techParts.Add(tech.ChannelsLabel);
        HeaderTechSummary = string.Join(" • ", techParts);

        var origArtists = _tagService.FormatMultiValueField(_originalMetadata.Artists, _settings.TagSeparator);
        var origAlbumArtists = _tagService.FormatMultiValueField(_originalMetadata.AlbumArtists, _settings.TagSeparator);
        var origGenres = _tagService.FormatMultiValueField(_originalMetadata.Genres, _settings.TagSeparator);

        IsTitleChanged = !string.Equals((TitleText ?? string.Empty).Trim(), (_originalMetadata.Title ?? string.Empty).Trim(), StringComparison.Ordinal);
        IsArtistsChanged = !string.Equals((ArtistsText ?? string.Empty).Trim(), (origArtists ?? string.Empty).Trim(), StringComparison.Ordinal);
        IsAlbumChanged = !string.Equals((AlbumText ?? string.Empty).Trim(), (_originalMetadata.Album ?? string.Empty).Trim(), StringComparison.Ordinal);
        IsYearChanged = !string.Equals((YearText ?? string.Empty).Trim(), _originalMetadata.Year?.ToString() ?? string.Empty, StringComparison.Ordinal);
        IsGenreChanged = !string.Equals((GenreText ?? string.Empty).Trim(), (origGenres ?? string.Empty).Trim(), StringComparison.Ordinal);

        IsAlbumArtistChanged = !string.Equals((AlbumArtistText ?? string.Empty).Trim(), (origAlbumArtists ?? string.Empty).Trim(), StringComparison.Ordinal);
        IsTrackChanged = !string.Equals((TrackNumberText ?? string.Empty).Trim(), _originalMetadata.TrackNumber?.ToString() ?? string.Empty, StringComparison.Ordinal)
                      || !string.Equals((TrackTotalText ?? string.Empty).Trim(), _originalMetadata.TrackTotal?.ToString() ?? string.Empty, StringComparison.Ordinal);
        IsLyricistChanged = !string.Equals((LyricistText ?? string.Empty).Trim(), (_originalMetadata.Lyricist ?? string.Empty).Trim(), StringComparison.Ordinal);
        IsComposerChanged = !string.Equals((ComposerText ?? string.Empty).Trim(), (_originalMetadata.Composer ?? string.Empty).Trim(), StringComparison.Ordinal);
        IsCommentsChanged = !string.Equals((CommentsText ?? string.Empty).Trim(), (_originalMetadata.Comments ?? string.Empty).Trim(), StringComparison.Ordinal);

        CreditsChangedCount = (IsAlbumArtistChanged ? 1 : 0)
                            + (IsTrackChanged ? 1 : 0)
                            + (IsLyricistChanged ? 1 : 0)
                            + (IsComposerChanged ? 1 : 0)
                            + (IsCommentsChanged ? 1 : 0);

        CreditsHeaderText = CreditsChangedCount > 0
            ? $"CREDITS & MORE ({CreditsChangedCount} changed)"
            : "CREDITS & MORE";

        var origLang = OriginalLyricsLanguageCode;
        var curLang = string.IsNullOrWhiteSpace(LyricsLanguageCode) ? "eng" : LyricsLanguageCode.Trim();
        var lyricsChanged = !string.Equals(
                NormalizeLineEndings(LyricsText),
                NormalizeLineEndings(_originalMetadata.Lyrics),
                StringComparison.Ordinal)
            || (!string.IsNullOrWhiteSpace(LyricsText) && !string.Equals(curLang, origLang, StringComparison.OrdinalIgnoreCase));
        var artChanged = RemoveAlbumArt || (!KeepExistingArt && SelectedArtCandidate != null && !SelectedArtCandidate.Candidate.IsExistingEmbedded);
        var metadataChanged = IsTitleChanged || IsArtistsChanged || IsAlbumChanged || IsYearChanged || IsGenreChanged
                           || CreditsChangedCount > 0;

        HasUnsavedChanges = metadataChanged || lyricsChanged || artChanged;

        // Inline validation hints
        var trimmedYear = YearText.Trim();
        if (!string.IsNullOrEmpty(trimmedYear) && (!int.TryParse(trimmedYear, out var parsedYr) || parsedYr < 1000 || parsedYr > 2100))
        {
            YearValidationError = "Enter a 4-digit year (e.g. 1998) — invalid text will not be saved.";
        }
        else
        {
            YearValidationError = string.Empty;
        }

        var trackCheck = TrackFieldValidator.Validate(TrackNumberText, TrackTotalText);
        TrackValidationError = trackCheck.IsValid ? string.Empty : trackCheck.ErrorMessage;

        // Live resulting filename
        if (_fileNameService.HasRequiredRenameFields(TitleText, parsedArtists))
        {
            LiveResultFileName = _fileNameService.BuildStandardFileName(
                TitleText.Trim(),
                parsedArtists,
                OriginalExtension,
                _settings.InvalidCharStrategy);
            RenameSkippedHint = string.Empty;
        }
        else
        {
            LiveResultFileName = Path.GetFileName(FilePath);
            RenameSkippedHint = "Fill both Title and Artists to auto-rename file on save.";
        }

        // Smart Folder Rule evaluation
        var probeMeta = new TrackMetadata
        {
            Title = TitleText,
            Artists = parsedArtists,
            Album = AlbumText,
            AlbumArtists = _tagService.ParseMultiValueField(AlbumArtistText),
            Genres = _tagService.ParseMultiValueField(GenreText)
        };

        var matches = _ruleEvaluator.EvaluateMatches(probeMeta, _settings.SmartFolderRules, _settings.DestinationFolders);
        SmartMatchedFolders.Clear();
        foreach (var m in matches)
            SmartMatchedFolders.Add(m);

        // Never auto-move files to a destination folder: always default to In-place and only
        // display Smart Folder matches as passive suggestions until the user explicitly picks one.
        if (!_destinationOverriddenByUser)
        {
            _selectedDestinationPath = null;
            _selectedDestinationLabel = null;

            if (matches.Count == 1)
            {
                DestinationPillText = $"In-place (Suggest: {matches[0].Label}) ▾";
            }
            else if (matches.Count > 1)
            {
                DestinationPillText = $"In-place ({matches.Count} suggested) ▾";
            }
            else
            {
                DestinationPillText = "In-place ▾";
            }
        }

        // Compute complete Current and Save-to file paths
        CurrentFileFullPath = string.IsNullOrWhiteSpace(FilePath) ? string.Empty : FilePath;
        var currentDir = Path.GetDirectoryName(FilePath) ?? string.Empty;
        var targetDir = !string.IsNullOrWhiteSpace(_selectedDestinationPath)
            ? _selectedDestinationPath
            : currentDir;
        var targetFileName = string.IsNullOrWhiteSpace(LiveResultFileName)
            ? Path.GetFileName(FilePath)
            : LiveResultFileName;
        TargetSaveFullPath = string.IsNullOrWhiteSpace(targetFileName)
            ? string.Empty
            : (string.IsNullOrWhiteSpace(targetDir) ? targetFileName : Path.Combine(targetDir, targetFileName));

        var pathComparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        IsTargetPathChanged = !string.IsNullOrWhiteSpace(CurrentFileFullPath) &&
                              !string.IsNullOrWhiteSpace(TargetSaveFullPath) &&
                              !string.Equals(CurrentFileFullPath, TargetSaveFullPath, pathComparison);

        var destinationFolderChangedByUser = _destinationOverriddenByUser &&
                                             !string.IsNullOrWhiteSpace(_selectedDestinationPath) &&
                                             !string.Equals(NormalizePath(_selectedDestinationPath), NormalizePath(currentDir), pathComparison);
        if (destinationFolderChangedByUser)
        {
            HasUnsavedChanges = true;
        }

        TopBarTitle = !string.IsNullOrWhiteSpace(TitleText)
            ? TitleText.Trim()
            : (!string.IsNullOrWhiteSpace(FileNameDisplay) ? FileNameDisplay : "Edit Track");

        var dirtyParts = new List<string>(4);
        if (metadataChanged) dirtyParts.Add("Metadata");
        if (artChanged) dirtyParts.Add("Art");
        if (lyricsChanged) dirtyParts.Add("Lyrics");
        if (destinationFolderChangedByUser) dirtyParts.Add("Move");

        TopBarSubtitle = dirtyParts.Count > 0
            ? $"Unsaved: {string.Join(", ", dirtyParts)}"
            : (!string.IsNullOrWhiteSpace(ArtistsText)
                ? ArtistsText.Trim()
                : (!string.IsNullOrWhiteSpace(HeaderTechSummary) ? HeaderTechSummary : FileNameDisplay));

        UpdateMobileSummaryDisplays();
        UpdateReadOnlyStatus();
    }

    private void UpdateReadOnlyStatus()
    {
        if (string.IsNullOrWhiteSpace(FilePath) || IsFileMissing)
        {
            IsReadOnlyBlocked = false;
            ReadOnlyWarningText = string.Empty;
            return;
        }

        var fileDir = Path.GetDirectoryName(FilePath) ?? string.Empty;
        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        var hasWritableDestination = false;
        var selectedDestIsReadOnly = false;

        if (!string.IsNullOrWhiteSpace(_selectedDestinationPath))
        {
            var normalizedSelected = NormalizePath(_selectedDestinationPath);
            var normalizedFileDir = NormalizePath(fileDir);
            if (!string.Equals(normalizedSelected, normalizedFileDir, comparison))
            {
                var destConfig = _settings.DestinationFolders.FirstOrDefault(d =>
                    string.Equals(NormalizePath(d.LocalPath), normalizedSelected, comparison));
                if (destConfig is { CanWrite: false })
                {
                    selectedDestIsReadOnly = true;
                }
                else
                {
                    hasWritableDestination = true;
                }
            }
        }

        if (selectedDestIsReadOnly)
        {
            IsReadOnlyBlocked = true;
            ReadOnlyWarningText = "⚠ Selected destination folder is read-only — choose another writable destination folder to save.";
        }
        else if (hasWritableDestination)
        {
            IsReadOnlyBlocked = false;
            ReadOnlyWarningText = string.Empty;
        }
        else if (_isSourceFolderReadOnly)
        {
            IsReadOnlyBlocked = true;
            ReadOnlyWarningText = "⚠ Read-only source folder — in-place saving is disabled. Choose a writable Destination Folder below to save.";
        }
        else if (_isSourceFileReadOnly)
        {
            IsReadOnlyBlocked = true;
            ReadOnlyWarningText = "⚠ This file is marked read-only — in-place saving is disabled. Choose a writable Destination Folder below or clear its read-only attribute.";
        }
        else
        {
            IsReadOnlyBlocked = false;
            ReadOnlyWarningText = string.Empty;
        }
    }

    private static SourceFolderConfig? FindOwningSourceFolder(string filePath, IEnumerable<SourceFolderConfig> sourceFolders)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return null;

        var normalizedFile = NormalizePath(filePath);
        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        SourceFolderConfig? bestMatch = null;
        int bestLength = -1;

        foreach (var sf in sourceFolders)
        {
            if (string.IsNullOrWhiteSpace(sf.Path))
                continue;

            var normalizedSf = NormalizePath(sf.Path);
            var prefix = normalizedSf.EndsWith(Path.DirectorySeparatorChar)
                ? normalizedSf
                : normalizedSf + Path.DirectorySeparatorChar;

            if (normalizedFile.StartsWith(prefix, comparison) && normalizedSf.Length > bestLength)
            {
                bestMatch = sf;
                bestLength = normalizedSf.Length;
            }
        }

        return bestMatch;
    }

    private static string NormalizeLineEndings(string? text)
        => string.IsNullOrEmpty(text)
            ? string.Empty
            : text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

    private static string NormalizePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return string.Empty;

        try
        {
            var full = Path.GetFullPath(path);
            if (full.Length > 3)
            {
                full = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            }
            return full;
        }
        catch
        {
            return path.Trim();
        }
    }
}
