using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Globalization;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using InfiniteSky.App.ViewModels.Lyrics;
using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Models;
using InfiniteSky.Core.Services.Providers;

namespace InfiniteSky.App.ViewModels;

public sealed class MatchFieldPullRow
{
    public TrackMatchCandidate Candidate { get; init; } = null!;
    public string FieldKey { get; init; } = string.Empty;
    public string Label { get; init; } = string.Empty;
    public string Value { get; init; } = string.Empty;
}

public partial class MatchCandidateCardItem : ObservableObject
{
    public TrackMatchCandidate Candidate { get; }
    public bool IsTop { get; }
    public string Title => Candidate.Title;
    public string Subtitle
    {
        get
        {
            var yr = Candidate.Year.HasValue ? $" ({Candidate.Year})" : string.Empty;
            var alb = string.IsNullOrWhiteSpace(Candidate.Album) ? string.Empty : $" • {Candidate.Album}";
            return $"{Candidate.ArtistsDisplay}{alb}{yr}";
        }
    }

    public string SourceLine => string.IsNullOrWhiteSpace(Candidate.Isrc)
        ? Candidate.MatchSource
        : $"{Candidate.MatchSource} • ISRC {Candidate.Isrc}";

    public string ConfidenceText => Candidate.ConfidenceScore > 0
        ? $"{(int)Math.Round(Candidate.ConfidenceScore * 100)}%"
        : "Match";

    public bool IsHighConfidence => Candidate.ConfidenceScore >= 0.85 || Candidate.ConfidenceScore <= 0;
    public string DurationText { get; }
    public bool HasDurationMismatch { get; }
    public ObservableCollection<MatchFieldPullRow> FieldRows { get; } = new();

    public MatchCandidateCardItem(TrackMatchCandidate candidate, double localDurationSeconds, bool isTop)
    {
        Candidate = candidate;
        IsTop = isTop;

        if (candidate.DurationSeconds.HasValue && localDurationSeconds > 0)
        {
            var delta = candidate.DurationSeconds.Value - localDurationSeconds;
            var ts = TimeSpan.FromSeconds(candidate.DurationSeconds.Value);
            var durText = $"{ts.Minutes:D2}:{ts.Seconds:D2}";
            HasDurationMismatch = Math.Abs(delta) > 5.0;
            DurationText = HasDurationMismatch
                ? $"⚠ {durText} ({(delta >= 0 ? "+" : "")}{(int)Math.Round(delta)}s)"
                : $"{durText} ✓";
        }
        else if (candidate.DurationSeconds.HasValue)
        {
            var ts = TimeSpan.FromSeconds(candidate.DurationSeconds.Value);
            DurationText = $"{ts.Minutes:D2}:{ts.Seconds:D2}";
        }
        else
        {
            DurationText = "—";
        }

        AddRow("title", "Title", candidate.Title);
        if (candidate.Artists.Count > 0)
            AddRow("artists", "Artists", string.Join(" / ", candidate.Artists));
        AddRow("album", "Album", candidate.Album);
        if (candidate.AlbumArtists.Count > 0)
            AddRow("albumArtist", "Album Artist", string.Join(" / ", candidate.AlbumArtists));
        if (candidate.Year.HasValue)
            AddRow("year", "Year", candidate.Year.Value.ToString(CultureInfo.InvariantCulture));
        if (candidate.TrackNumber.HasValue)
            AddRow("track", "Track", candidate.TrackTotal.HasValue
                ? $"{candidate.TrackNumber}/{candidate.TrackTotal}"
                : candidate.TrackNumber.Value.ToString(CultureInfo.InvariantCulture));
        if (candidate.Genres.Count > 0)
            AddRow("genre", "Genre", string.Join(" / ", candidate.Genres));
        AddRow("lyricist", "Lyricist", candidate.Lyricist);
        AddRow("composer", "Composer", candidate.Composer);
    }

    private void AddRow(string key, string label, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        FieldRows.Add(new MatchFieldPullRow
        {
            Candidate = Candidate,
            FieldKey = key,
            Label = label,
            Value = value.Trim()
        });
    }
}

public partial class SourcesInspectorViewModel : ObservableObject
{
    public const int SyncSliderMinMs = -3000;
    public const int SyncSliderMaxMs = 3000;
    public const int SyncSliderTickMs = 500;

    private static readonly Regex OffsetHeaderRegex = new(@"^\s*\[offset\s*:\s*[+-]?\d+\s*\]", RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.Compiled, TimeSpan.FromMilliseconds(500));
    private static readonly Regex LrcTagRegex = new(@"\[\d{1,2}:\d{2}(?:\.\d{1,3})?\]", RegexOptions.Compiled, TimeSpan.FromMilliseconds(500));

    private readonly IFingerprintService _fingerprintService;
    private readonly IMetadataAggregator _metadataAggregator;
    private readonly ITagService _tagService;
    private readonly ISecureKeyStore _keyStore;
    private readonly ILyricsAggregator _lyricsAggregator;
    private readonly ILrcParser _lrcParser;
    private readonly IAudioPlaybackService _audioPlayback;

    private EditMetadataViewModel? _editVm;
    private CancellationTokenSource? _matchCts;
    private CancellationTokenSource? _lyricsCts;
    private bool _isSubscribed;
    private bool _suppressEditSync;
    private bool _suppressOffsetSync;
    private bool _lyricsPreviewDirty;
    private string _loadedTrackPath = string.Empty;

    private LrcDocument _syncBaseDocument = new();
    private List<LyricCandidateItem> _allLyricItems = new();
    private LyricCandidateItem? _selectedLyricCandidate;
    private LyricCandidateItem? _previewingUnstagedCandidate;
    private bool _creditsBannerDismissed;

    public event EventHandler<int>? ScrollSyncLineRequested;
    public event EventHandler<int>? ScrollPreviewLineRequested;

    public EditMetadataViewModel? EditVm => _editVm;

    // ==================== MAIN TABS (0=Match, 1=Art, 2=Lyrics) ====================
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMatchTabActive))]
    [NotifyPropertyChangedFor(nameof(IsArtTabActive))]
    [NotifyPropertyChangedFor(nameof(IsLyricsTabActive))]
    [NotifyPropertyChangedFor(nameof(IsMatchSheetTabOpen))]
    [NotifyPropertyChangedFor(nameof(IsArtSheetTabOpen))]
    [NotifyPropertyChangedFor(nameof(IsLyricsSheetTabOpen))]
    [NotifyPropertyChangedFor(nameof(MatchSheetTabLabel))]
    [NotifyPropertyChangedFor(nameof(ArtSheetTabLabel))]
    [NotifyPropertyChangedFor(nameof(LyricsSheetTabLabel))]
    private int _activeTabIndex;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMatchSheetTabOpen))]
    [NotifyPropertyChangedFor(nameof(IsArtSheetTabOpen))]
    [NotifyPropertyChangedFor(nameof(IsLyricsSheetTabOpen))]
    [NotifyPropertyChangedFor(nameof(MatchSheetTabLabel))]
    [NotifyPropertyChangedFor(nameof(ArtSheetTabLabel))]
    [NotifyPropertyChangedFor(nameof(LyricsSheetTabLabel))]
    private bool _isMobileSheetOpen;

    public bool IsMatchTabActive => ActiveTabIndex == 0;
    public bool IsArtTabActive => ActiveTabIndex == 1;
    public bool IsLyricsTabActive => ActiveTabIndex == 2;

    public bool IsMatchSheetTabOpen => IsMobileSheetOpen && ActiveTabIndex == 0;
    public bool IsArtSheetTabOpen => IsMobileSheetOpen && ActiveTabIndex == 1;
    public bool IsLyricsSheetTabOpen => IsMobileSheetOpen && ActiveTabIndex == 2;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MatchTabLabel))]
    [NotifyPropertyChangedFor(nameof(MatchSheetTabLabel))]
    private string _matchBadgeText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MatchTabLabel))]
    [NotifyPropertyChangedFor(nameof(MatchSheetTabLabel))]
    private bool _hasMatchBadge;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ArtTabLabel))]
    [NotifyPropertyChangedFor(nameof(ArtSheetTabLabel))]
    private string _artBadgeText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ArtTabLabel))]
    [NotifyPropertyChangedFor(nameof(ArtSheetTabLabel))]
    private bool _hasArtBadge;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LyricsTabLabel))]
    [NotifyPropertyChangedFor(nameof(LyricsSheetTabLabel))]
    private string _lyricsBadgeText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LyricsTabLabel))]
    [NotifyPropertyChangedFor(nameof(LyricsSheetTabLabel))]
    private bool _hasLyricsBadge;

    public string MatchTabLabel => HasMatchBadge ? $"Match ({MatchBadgeText})" : "Match";
    public string ArtTabLabel => HasArtBadge ? $"Art ({ArtBadgeText})" : "Art";
    public string LyricsTabLabel => HasLyricsBadge ? $"Lyrics ({LyricsBadgeText})" : "Lyrics";

    public string MatchSheetTabLabel => IsMatchSheetTabOpen ? $"{MatchTabLabel} ▾" : MatchTabLabel;
    public string ArtSheetTabLabel => IsArtSheetTabOpen ? $"{ArtTabLabel} ▾" : ArtTabLabel;
    public string LyricsSheetTabLabel => IsLyricsSheetTabOpen ? $"{LyricsTabLabel} ▾" : LyricsTabLabel;

    // ==================== AUDITION / PLAYBACK STATE ====================
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AuditionPlayGlyph))]
    private bool _isPlaying;

    [ObservableProperty] private string _auditionTimeText = "00:00";
    public string AuditionPlayGlyph => IsPlaying ? "⏸" : "▶";

    // ==================== MATCH TAB ====================
    public ObservableCollection<MatchCandidateCardItem> MatchCandidates { get; } = new();

    [ObservableProperty] private bool _isMatchRunning;
    [ObservableProperty] private string _matchStageText = string.Empty;
    [ObservableProperty] private double _matchProgress;
    [ObservableProperty] private string _matchNoticeText = string.Empty;
    [ObservableProperty] private bool _hasMatchNotice;
    [ObservableProperty] private bool _isMatchIdle = true;
    [ObservableProperty] private string _matchSearchButtonText = "Search Track";
    [ObservableProperty] private bool _isManualMatchOpen;
    [ObservableProperty] private string _manualMatchTitle = string.Empty;
    [ObservableProperty] private string _manualMatchArtist = string.Empty;
    [ObservableProperty] private string _manualMatchAlbum = string.Empty;
    [ObservableProperty] private bool _isManualMatchShowing;
    [ObservableProperty] private string _activeSearchSourcesSummary = string.Empty;

    partial void OnIsManualMatchOpenChanged(bool value)
    {
        if (value)
        {
            _ = RefreshActiveSearchSourcesAsync();
        }
    }

    private async Task RefreshActiveSearchSourcesAsync()
    {
        try
        {
            var providers = await _metadataAggregator.GetActiveSearchProvidersAsync();
            ActiveSearchSourcesSummary = providers.Count > 0
                ? $"Sources: {string.Join(", ", providers)}"
                : "No online metadata sources enabled (check Sources & API Keys).";
        }
        catch
        {
            ActiveSearchSourcesSummary = string.Empty;
        }
    }

    // ==================== LYRICS TAB (Sub-modes: 0=Results, 1=Edit, 2=Sync) ====================
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLyricsResultsMode))]
    [NotifyPropertyChangedFor(nameof(IsLyricsEditMode))]
    [NotifyPropertyChangedFor(nameof(IsLyricsSyncMode))]
    private int _lyricsSubModeIndex;

    public bool IsLyricsResultsMode => LyricsSubModeIndex == 0;
    public bool IsLyricsEditMode => LyricsSubModeIndex == 1;
    public bool IsLyricsSyncMode => LyricsSubModeIndex == 2;

    // Results sub-mode
    public ObservableCollection<LyricCandidateItem> FilteredLyricCandidates { get; } = new();
    public ObservableCollection<LanguageOption> AvailableLanguages { get; }
    public ObservableCollection<SyncLyricLineItem> LivePreviewLines { get; } = new();

    [ObservableProperty] private bool _isLyricsRunning;
    [ObservableProperty] private string _lyricsStatusText = string.Empty;
    [ObservableProperty] private bool _hasLyricsStatus;
    [ObservableProperty] private bool _isLyricsIdle = true;
    [ObservableProperty] private string _lyricsFilter = "All";
    [ObservableProperty] private bool _isManualLyricsOpen;
    [ObservableProperty] private string _manualLyricsTitle = string.Empty;
    [ObservableProperty] private string _manualLyricsArtist = string.Empty;
    [ObservableProperty] private string _manualLyricsAlbum = string.Empty;
    [ObservableProperty] private LanguageOption _selectedLanguage;
    [ObservableProperty] private bool _showLyricsCreditsBanner;
    [ObservableProperty] private string _lyricsCreditsBannerText = string.Empty;
    [ObservableProperty] private bool _hasLivePreviewLyrics;
    [ObservableProperty] private bool _isLivePreviewSynced;
    [ObservableProperty] private bool _isPreviewAutoScrollPaused;
    [ObservableProperty] private int _previewActiveLineIndex = -1;
    public bool ShowPreviewBackToLine => IsPreviewAutoScrollPaused && PreviewActiveLineIndex >= 0;

    // Edit sub-mode
    [ObservableProperty] private string _editableLyricsText = string.Empty;
    [ObservableProperty] private string _editorStatsText = "0 lines";
    [ObservableProperty] private bool _hasUnfoldedOffsetHeader;
    [ObservableProperty] private string _staleLyricNotice = string.Empty;
    [ObservableProperty] private bool _hasStaleLyricNotice;

    // Sync sub-mode
    public ObservableCollection<SyncLyricLineItem> SyncLines { get; } = new();

    [ObservableProperty] private bool _hasSyncLines;
    [ObservableProperty] private bool _hasSuggestedSyncBanner;
    [ObservableProperty] private string _suggestedSyncBannerText = string.Empty;
    [ObservableProperty] private bool _hasFoldedOffsetNotice;
    [ObservableProperty] private string _foldedOffsetNotice = string.Empty;
    [ObservableProperty] private int _syncOffsetMs;
    [ObservableProperty] private double _syncSliderValue;
    [ObservableProperty] private string _customSyncOffsetText = "0";
    [ObservableProperty] private int _targetSyncLineIndex;
    [ObservableProperty] private string _targetSyncLineSummary = "Target: Line 1";
    [ObservableProperty] private int _syncActiveLineIndex = -1;
    [ObservableProperty] private bool _isSyncAutoScrollPaused;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTotalSyncShift))]
    [NotifyPropertyChangedFor(nameof(TotalSyncShiftText))]
    private int _cumulativeSyncOffsetMs;

    public bool HasTotalSyncShift => CumulativeSyncOffsetMs != 0;
    public string TotalSyncShiftText => $"Total shift: {FormatSignedMs(CumulativeSyncOffsetMs)}";
    public bool ShowSyncBackToLine => IsSyncAutoScrollPaused && SyncActiveLineIndex >= 0;
    public string FormattedSyncOffset => SyncOffsetMs switch
    {
        > 0 => $"+{SyncOffsetMs} ms (Later)",
        < 0 => $"{SyncOffsetMs} ms (Earlier)",
        _ => CumulativeSyncOffsetMs != 0
            ? $"0 ms (Total: {FormatSignedMs(CumulativeSyncOffsetMs)})"
            : "0 ms (No shift)"
    };

    public SourcesInspectorViewModel(
        IFingerprintService fingerprintService,
        IMetadataAggregator metadataAggregator,
        ITagService tagService,
        ISecureKeyStore keyStore,
        ILyricsAggregator lyricsAggregator,
        ILrcParser lrcParser,
        IAudioPlaybackService audioPlayback)
    {
        _fingerprintService = fingerprintService;
        _metadataAggregator = metadataAggregator;
        _tagService = tagService;
        _keyStore = keyStore;
        _lyricsAggregator = lyricsAggregator;
        _lrcParser = lrcParser;
        _audioPlayback = audioPlayback;

        AvailableLanguages = new ObservableCollection<LanguageOption>(LanguageOption.StandardOptions);
        SelectedLanguage = AvailableLanguages[0];
    }

    public void AttachEditor(EditMetadataViewModel editVm)
    {
        if (_editVm != null)
        {
            _editVm.ArtCandidates.CollectionChanged -= OnArtCandidatesChanged;
            _editVm.PropertyChanged -= OnEditVmPropertyChanged;
        }

        _editVm = editVm;
        _editVm.ArtCandidates.CollectionChanged += OnArtCandidatesChanged;
        _editVm.PropertyChanged += OnEditVmPropertyChanged;
        OnPropertyChanged(nameof(EditVm));
        RefreshArtBadge();
    }

    public void OnAppearing()
    {
        if (_isSubscribed) return;
        _audioPlayback.PositionChanged += OnAudioPositionChanged;
        _audioPlayback.PlaybackStateChanged += OnAudioPlaybackStateChanged;
        _isSubscribed = true;
        IsPlaying = _audioPlayback.IsPlaying;
        AuditionTimeText = FormatTime(_audioPlayback.Position);
    }

    public void OnDisappearing()
    {
        if (!_isSubscribed) return;
        _audioPlayback.PositionChanged -= OnAudioPositionChanged;
        _audioPlayback.PlaybackStateChanged -= OnAudioPlaybackStateChanged;
        _isSubscribed = false;
    }

    /// <summary>
    /// Resets per-track inspector state when the user selects a different track in the Library.
    /// Does NOT perform any network calls (strictly on-demand per PRD/Design Spec).
    /// </summary>
    public void ResetForTrack(string? filePath)
    {
        CancelInFlight();

        _loadedTrackPath = filePath ?? string.Empty;
        MatchCandidates.Clear();
        IsMatchRunning = false;
        IsMatchIdle = true;
        MatchStageText = string.Empty;
        MatchProgress = 0;
        MatchNoticeText = string.Empty;
        HasMatchNotice = false;
        MatchSearchButtonText = "Search Track";
        IsManualMatchOpen = false;
        IsManualMatchShowing = false;

        _allLyricItems.Clear();
        FilteredLyricCandidates.Clear();
        _selectedLyricCandidate = null;
        _previewingUnstagedCandidate = null;
        HasSuggestedSyncBanner = false;
        SuggestedSyncBannerText = string.Empty;
        _creditsBannerDismissed = false;
        ShowLyricsCreditsBanner = false;
        IsLyricsRunning = false;
        IsLyricsIdle = true;
        LyricsStatusText = string.Empty;
        HasLyricsStatus = false;
        IsManualLyricsOpen = false;

        SyncFromEditorTrack();
        RefreshAllBadges();
    }

    private void SyncFromEditorTrack()
    {
        if (_editVm == null) return;

        ManualMatchTitle = !string.IsNullOrWhiteSpace(_editVm.TitleText)
            ? _editVm.TitleText
            : Path.GetFileNameWithoutExtension(_editVm.FilePath);
        ManualMatchArtist = _editVm.ParsedArtistsCommaList;
        ManualMatchAlbum = _editVm.AlbumText;

        ManualLyricsTitle = ManualMatchTitle;
        ManualLyricsArtist = ManualMatchArtist;
        ManualLyricsAlbum = ManualMatchAlbum;

        _suppressEditSync = true;
        try
        {
            SelectLanguageCode(_editVm.LyricsLanguageCode);
            EditableLyricsText = _editVm.LyricsText ?? string.Empty;
        }
        finally
        {
            _suppressEditSync = false;
        }

        UpdateEditorStats();

        if (IsLyricsTabActive && IsLyricsResultsMode)
        {
            _lyricsPreviewDirty = false;
            RebuildLivePreviewLines(_editVm.LyricsText);
        }
        else
        {
            _lyricsPreviewDirty = true;
            HasLivePreviewLyrics = false;
            if (LivePreviewLines.Count > 0)
                LivePreviewLines.Clear();
        }

        if (IsLyricsTabActive && IsLyricsSyncMode)
        {
            LoadSyncDocument(_editVm.LyricsText);
        }
        else
        {
            if (SyncLines.Count > 0)
                SyncLines.Clear();
            HasSyncLines = false;
        }

        HasStaleLyricNotice = _editVm.ExistingLyricTagCount > 0;
        StaleLyricNotice = _editVm.ExistingLyricTagCount > 1
            ? $"On save: replaces {_editVm.ExistingLyricTagCount} existing lyric tags."
            : _editVm.ExistingLyricTagCount == 1
                ? "On save: replaces 1 existing lyric tag."
                : string.Empty;
    }

    private void OnArtCandidatesChanged(object? sender, NotifyCollectionChangedEventArgs e)
        => RefreshArtBadge();

    private void OnEditVmPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(EditMetadataViewModel.IsFetchingArt))
            RefreshArtBadge();
        else if (e.PropertyName == nameof(EditMetadataViewModel.LyricsText) && !_suppressEditSync && _editVm != null)
        {
            _suppressEditSync = true;
            try { EditableLyricsText = _editVm.LyricsText ?? string.Empty; }
            finally { _suppressEditSync = false; }
            UpdateEditorStats();
            if (IsLyricsTabActive && IsLyricsResultsMode)
            {
                _lyricsPreviewDirty = false;
                RebuildLivePreviewLines(_editVm.LyricsText);
            }
            else
            {
                _lyricsPreviewDirty = true;
            }
        }
    }

    private void RefreshAllBadges()
    {
        RefreshMatchBadge();
        RefreshArtBadge();
        RefreshLyricsBadge();
    }

    private void RefreshMatchBadge()
    {
        if (IsMatchRunning)
        {
            MatchBadgeText = "…";
            HasMatchBadge = true;
        }
        else if (MatchCandidates.Count > 0)
        {
            MatchBadgeText = MatchCandidates.Count.ToString(CultureInfo.InvariantCulture);
            HasMatchBadge = true;
        }
        else
        {
            MatchBadgeText = string.Empty;
            HasMatchBadge = false;
        }
    }

    private void RefreshArtBadge()
    {
        if (_editVm == null)
        {
            HasArtBadge = false;
            ArtBadgeText = string.Empty;
            return;
        }

        if (_editVm.IsFetchingArt)
        {
            ArtBadgeText = "…";
            HasArtBadge = true;
        }
        else if (_editVm.ArtCandidates.Count > 0)
        {
            ArtBadgeText = _editVm.ArtCandidates.Count.ToString(CultureInfo.InvariantCulture);
            HasArtBadge = true;
        }
        else
        {
            ArtBadgeText = string.Empty;
            HasArtBadge = false;
        }
    }

    private void RefreshLyricsBadge()
    {
        if (IsLyricsRunning)
        {
            LyricsBadgeText = "…";
            HasLyricsBadge = true;
        }
        else if (_allLyricItems.Count > 0)
        {
            LyricsBadgeText = _allLyricItems.Count.ToString(CultureInfo.InvariantCulture);
            HasLyricsBadge = true;
        }
        else
        {
            LyricsBadgeText = string.Empty;
            HasLyricsBadge = false;
        }
    }

    private void CancelInFlight()
    {
        _matchCts?.Cancel();
        _matchCts?.Dispose();
        _matchCts = null;

        _lyricsCts?.Cancel();
        _lyricsCts?.Dispose();
        _lyricsCts = null;
    }

    // ==================== TAB & SUB-MODE COMMANDS ====================
    [RelayCommand]
    public void SelectTab(string tabIndexStr)
    {
        if (int.TryParse(tabIndexStr, out var idx) && idx >= 0 && idx <= 2)
        {
            ActiveTabIndex = idx;
            if (idx == 2 && _editVm != null)
            {
                if (LyricsSubModeIndex == 0 && _lyricsPreviewDirty)
                {
                    _lyricsPreviewDirty = false;
                    RebuildLivePreviewLines(_editVm.LyricsText);
                }
                else if (LyricsSubModeIndex == 2)
                {
                    LoadSyncDocument(_editVm.LyricsText);
                }
            }
        }
    }

    [RelayCommand]
    public void SelectLyricsSubMode(string modeStr)
    {
        int idx = modeStr.ToLowerInvariant() switch
        {
            "results" or "0" => 0,
            "edit" or "1" => 1,
            "sync" or "2" => 2,
            _ => 0
        };
        ActiveTabIndex = 2;
        LyricsSubModeIndex = idx;

        if (idx == 0 && _lyricsPreviewDirty && _editVm != null)
        {
            _lyricsPreviewDirty = false;
            RebuildLivePreviewLines(_editVm.LyricsText);
        }
        else if (idx == 2 && _editVm != null)
        {
            LoadSyncDocument(_editVm.LyricsText);
        }
    }

    [RelayCommand]
    private async Task ToggleAuditionAsync()
    {
        await _audioPlayback.TogglePlayPauseAsync();
    }

    // ==================== UNIFIED SEARCH PIPELINE (Match -> Parallel Art + Lyrics) ====================
    [RelayCommand]
    public async Task RunUnifiedSearchAsync()
    {
        if (_editVm == null || string.IsNullOrWhiteSpace(_editVm.FilePath) || _editVm.IsFileMissing)
            return;

        ActiveTabIndex = 0;
        await IdentifyTrackCoreAsync(triggerParallelArtAndLyrics: true);
    }

    private async Task IdentifyTrackCoreAsync(bool triggerParallelArtAndLyrics)
    {
        if (_editVm == null || string.IsNullOrWhiteSpace(_editVm.FilePath))
            return;

        var targetPath = _editVm.FilePath;
        _matchCts?.Cancel();
        _matchCts?.Dispose();
        _matchCts = new CancellationTokenSource();
        var ct = _matchCts.Token;

        IsMatchRunning = true;
        IsMatchIdle = false;
        IsManualMatchShowing = false;
        HasMatchNotice = false;
        MatchNoticeText = string.Empty;
        MatchCandidates.Clear();
        MatchProgress = 0.15;
        MatchStageText = "Preparing audio fingerprint…";
        RefreshMatchBadge();

        var queryTitle = !string.IsNullOrWhiteSpace(_editVm.TitleText)
            ? _editVm.TitleText.Trim()
            : Path.GetFileNameWithoutExtension(targetPath);
        var queryArtist = _editVm.ParsedArtistsCommaList;
        var queryAlbum = _editVm.AlbumText.Trim();
        ManualMatchTitle = queryTitle;
        ManualMatchArtist = queryArtist;
        ManualMatchAlbum = queryAlbum;

        var found = new List<TrackMatchCandidate>();
        bool usedTagsFallback = false;

        try
        {
            FingerprintResult? fp = null;
            var hasAcoustIdKey = await _keyStore.HasKeyAsync("acoustid");

            if (hasAcoustIdKey && _fingerprintService.IsSupported)
            {
                MatchProgress = 0.30;
                MatchStageText = "Decoding first 120s & generating Chromaprint…";
                try
                {
                    fp = await _fingerprintService.GenerateFingerprintAsync(targetPath, ct: ct);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    return;
                }
                catch
                {
                    fp = null;
                }
            }

            if (ct.IsCancellationRequested)
                return;

            MatchProgress = 0.62;
            MatchStageText = fp != null
                ? "Querying AcoustID & online metadata sources…"
                : "Searching online metadata sources…";

            var searchResult = await _metadataAggregator.IdentifyAsync(
                fp,
                queryTitle,
                queryArtist,
                queryAlbum,
                _editVm.OriginalDurationSeconds,
                ct);

            if (ct.IsCancellationRequested || !string.Equals(_editVm.FilePath, targetPath, StringComparison.OrdinalIgnoreCase))
                return;

            found = searchResult.Candidates;
            usedTagsFallback = searchResult.UsedTagFallback;

            MatchProgress = 1.0;
            PopulateMatchCandidates(found, _editVm.OriginalDurationSeconds);
            MatchSearchButtonText = "Re-Identify";

            var sourcesLabel = searchResult.QueriedProviders.Count > 0
                ? string.Join(", ", searchResult.QueriedProviders)
                : "configured sources";

            if (found.Count == 0)
            {
                HasMatchNotice = true;
                MatchNoticeText = $"No online matches found on {sourcesLabel}. Try Manual Search below.";
                IsManualMatchOpen = true;
            }
            else if (usedTagsFallback)
            {
                HasMatchNotice = true;
                MatchNoticeText = hasAcoustIdKey
                    ? $"Fingerprint missed — matched via tags across {sourcesLabel}."
                    : $"Matched via tags across {sourcesLabel} (add a free AcoustID key in Sources for acoustic fingerprinting).";
            }

            // Confidence-gated auto-streaming (FR-3.1, FR-4.1): auto-stream Art & Lyrics in parallel
            // ONLY when Match #1 passes the high-confidence gate (>= 85% confidence and <= 5s duration delta).
            if (triggerParallelArtAndLyrics && !ct.IsCancellationRequested)
            {
                var topCard = MatchCandidates.FirstOrDefault();
                var top = topCard?.Candidate;
                if (MatchAutoStreamPolicy.ShouldAutoStreamMedia(top, _editVm.OriginalDurationSeconds))
                {
                    var artTitle = !string.IsNullOrWhiteSpace(top!.Title) ? top.Title : queryTitle;
                    var artArtist = top.Artists.Count > 0 ? string.Join(", ", top.Artists) : queryArtist;
                    var artAlbum = !string.IsNullOrWhiteSpace(top.Album) ? top.Album : queryAlbum;

                    _ = _editVm.FetchOnlineAlbumArtForQueryAsync(
                        artTitle,
                        artArtist,
                        artAlbum,
                        top.MusicBrainzReleaseId,
                        top.MusicBrainzReleaseGroupId);
                    _ = SearchLyricsInternalAsync(artTitle, artArtist, artAlbum, top.MusicBrainzRecordingId, top.Isrc, forceRefresh: false);
                }
                else if (MatchCandidates.Count > 0)
                {
                    HasLyricsStatus = true;
                    LyricsStatusText = "Top match did not meet high-confidence gate (≥85%, ≤5s) — click Apply All on a match or tap Search Lyrics.";
                }
            }
        }
        finally
        {
            if (string.Equals(_editVm?.FilePath, targetPath, StringComparison.OrdinalIgnoreCase))
            {
                IsMatchRunning = false;
                RefreshMatchBadge();
            }
        }
    }

    private void PopulateMatchCandidates(List<TrackMatchCandidate> raw, double localDurationSeconds)
    {
        MatchCandidates.Clear();
        var deduped = raw
            .OrderByDescending(c => c.ConfidenceScore)
            .GroupBy(c => $"{c.Title}|{c.ArtistsDisplay}|{c.Album}|{c.Year}", StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .Take(12)
            .ToList();

        for (int i = 0; i < deduped.Count; i++)
        {
            MatchCandidates.Add(new MatchCandidateCardItem(deduped[i], localDurationSeconds, isTop: i == 0));
        }
    }

    [RelayCommand]
    private void ToggleManualMatch() => IsManualMatchOpen = !IsManualMatchOpen;

    [RelayCommand]
    private async Task SubmitManualMatchAsync()
    {
        if (_editVm == null || string.IsNullOrWhiteSpace(ManualMatchTitle))
            return;

        var targetPath = _editVm.FilePath;
        _matchCts?.Cancel();
        _matchCts?.Dispose();
        _matchCts = new CancellationTokenSource();
        var ct = _matchCts.Token;

        IsMatchRunning = true;
        IsMatchIdle = false;
        HasMatchNotice = false;
        MatchProgress = 0.5;
        MatchStageText = $"Searching online sources for \"{ManualMatchTitle.Trim()}\"…";
        RefreshMatchBadge();

        try
        {
            var activeProviders = await _metadataAggregator.GetActiveSearchProvidersAsync(ct);
            if (ct.IsCancellationRequested || !string.Equals(_editVm.FilePath, targetPath, StringComparison.OrdinalIgnoreCase))
                return;

            var searchingLabel = activeProviders.Count > 0
                ? string.Join(", ", activeProviders)
                : "online sources";
            ActiveSearchSourcesSummary = activeProviders.Count > 0
                ? $"Sources: {searchingLabel}"
                : "No online metadata sources enabled (check Sources & API Keys).";
            MatchStageText = $"Searching {searchingLabel} for \"{ManualMatchTitle.Trim()}\"…";

            var searchResult = await _metadataAggregator.SearchByTagsAsync(
                ManualMatchTitle.Trim(),
                string.IsNullOrWhiteSpace(ManualMatchArtist) ? null : ManualMatchArtist.Trim(),
                string.IsNullOrWhiteSpace(ManualMatchAlbum) ? null : ManualMatchAlbum.Trim(),
                _editVm.OriginalDurationSeconds,
                ct);

            if (ct.IsCancellationRequested || !string.Equals(_editVm.FilePath, targetPath, StringComparison.OrdinalIgnoreCase))
                return;

            var sourcesLabel = searchResult.QueriedProviders.Count > 0
                ? string.Join(", ", searchResult.QueriedProviders)
                : "configured sources";
            if (searchResult.QueriedProviders.Count > 0)
            {
                ActiveSearchSourcesSummary = $"Sources: {sourcesLabel}";
            }

            PopulateMatchCandidates(searchResult.Candidates, _editVm.OriginalDurationSeconds);
            IsManualMatchShowing = true;
            if (searchResult.Candidates.Count == 0)
            {
                HasMatchNotice = true;
                MatchNoticeText = $"No matches found across {sourcesLabel}. Try shortening the title or omitting album.";
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return;
        }
        finally
        {
            IsMatchRunning = false;
            RefreshMatchBadge();
        }
    }

    [RelayCommand]
    public async Task ApplyCandidateAsync(MatchCandidateCardItem? item)
    {
        if (item == null || _editVm == null) return;

        var candidate = item.Candidate;
        try
        {
            using var enrichCts = new CancellationTokenSource(TimeSpan.FromSeconds(6));
            candidate = await _metadataAggregator.EnrichCandidateAsync(candidate, enrichCts.Token);
        }
        catch
        {
            // Keep original candidate on enrichment timeout
        }

        _editVm.ApplyMatchCandidate(candidate);

        // Explicitly applying a match streams Art & Lyrics for the chosen candidate.
        var chosenTitle = !string.IsNullOrWhiteSpace(candidate.Title) ? candidate.Title : _editVm.TitleText.Trim();
        var chosenArtist = candidate.Artists.Count > 0 ? string.Join(", ", candidate.Artists) : _editVm.ParsedArtistsCommaList;
        var chosenAlbum = !string.IsNullOrWhiteSpace(candidate.Album) ? candidate.Album : _editVm.AlbumText.Trim();

        _ = _editVm.FetchOnlineAlbumArtForQueryAsync(
            chosenTitle,
            chosenArtist,
            chosenAlbum,
            candidate.MusicBrainzReleaseId,
            candidate.MusicBrainzReleaseGroupId);
        _ = SearchLyricsInternalAsync(chosenTitle, chosenArtist, chosenAlbum, candidate.MusicBrainzRecordingId, candidate.Isrc, forceRefresh: false);
    }

    [RelayCommand]
    public Task ApplyTopCandidateAsync()
    {
        var top = MatchCandidates.FirstOrDefault();
        return top != null ? ApplyCandidateAsync(top) : Task.CompletedTask;
    }

    [RelayCommand]
    public void PullField(MatchFieldPullRow? row)
    {
        if (row == null || _editVm == null) return;
        _editVm.ApplySingleField(row.Candidate, row.FieldKey);
    }

    // ==================== LYRICS RESULTS SUB-MODE ====================
    [RelayCommand]
    public Task SearchLyricsAsync()
        => SearchLyricsFromEditorAsync(forceRefresh: false);

    [RelayCommand]
    public Task RefreshLyricsAsync()
        => SearchLyricsFromEditorAsync(forceRefresh: true);

    private Task SearchLyricsFromEditorAsync(bool forceRefresh)
    {
        if (_editVm == null || string.IsNullOrWhiteSpace(_editVm.FilePath))
            return Task.CompletedTask;

        var title = !string.IsNullOrWhiteSpace(_editVm.TitleText)
            ? _editVm.TitleText.Trim()
            : Path.GetFileNameWithoutExtension(_editVm.FilePath);
        return SearchLyricsInternalAsync(
            title,
            _editVm.ParsedArtistsCommaList,
            _editVm.AlbumText.Trim(),
            _editVm.CurrentMusicBrainzRecordingId,
            _editVm.CurrentIsrc,
            forceRefresh);
    }

    [RelayCommand]
    private void ToggleManualLyrics() => IsManualLyricsOpen = !IsManualLyricsOpen;

    [RelayCommand]
    private Task SubmitManualLyricsAsync()
    {
        if (string.IsNullOrWhiteSpace(ManualLyricsTitle))
            return Task.CompletedTask;

        IsManualLyricsOpen = false;
        return SearchLyricsInternalAsync(
            ManualLyricsTitle.Trim(),
            ManualLyricsArtist.Trim(),
            ManualLyricsAlbum.Trim(),
            null,
            null,
            forceRefresh: true);
    }

    private async Task SearchLyricsInternalAsync(
        string title,
        string artist,
        string album,
        string? mbid,
        string? isrc,
        bool forceRefresh)
    {
        if (_editVm == null || string.IsNullOrWhiteSpace(_editVm.FilePath))
            return;

        var targetPath = _editVm.FilePath;
        _lyricsCts?.Cancel();
        _lyricsCts?.Dispose();
        _lyricsCts = new CancellationTokenSource();
        var ct = _lyricsCts.Token;

        IsLyricsRunning = true;
        IsLyricsIdle = false;
        HasLyricsStatus = true;
        LyricsStatusText = forceRefresh
            ? "Bypassing cache — querying LRCLIB & Musixmatch…"
            : "Searching LRCLIB & Musixmatch…";
        RefreshLyricsBadge();

        try
        {
            var query = new LyricsQuery
            {
                Title = title,
                Artist = artist,
                Album = string.IsNullOrWhiteSpace(album) ? null : album,
                DurationSeconds = _editVm.OriginalDurationSeconds > 0 ? _editVm.OriginalDurationSeconds : null,
                MusicBrainzRecordingId = mbid,
                Isrc = isrc,
                BypassCache = forceRefresh
            };

            var result = await _lyricsAggregator.SearchAllAsync(
                query,
                existingEmbeddedLyrics: null,
                existingIsSynced: false,
                ct: ct);
            if (ct.IsCancellationRequested || !string.Equals(_editVm.FilePath, targetPath, StringComparison.OrdinalIgnoreCase))
                return;

            _allLyricItems.Clear();
            foreach (var c in result.TimeSyncedCandidates)
                _allLyricItems.Add(new LyricCandidateItem(c));
            foreach (var c in result.RegularCandidates)
                _allLyricItems.Add(new LyricCandidateItem(c));

            ApplyLyricsFilter();

            var total = _allLyricItems.Count;
            var cacheNote = result.ServedFromCache ? " (cached)" : string.Empty;
            var sources = result.QueriedProviders.Count > 0 ? string.Join(" • ", result.QueriedProviders) : "No enabled providers";
            LyricsStatusText = total > 0
                ? $"{total} result{(total == 1 ? "" : "s")} from {sources}{cacheNote}"
                : $"No lyrics found on {sources}. Try Re-search with simplified title/artist.";
            HasLyricsStatus = true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            LyricsStatusText = $"Lyrics search failed: {ex.Message}";
            HasLyricsStatus = true;
        }
        finally
        {
            if (string.Equals(_editVm?.FilePath, targetPath, StringComparison.OrdinalIgnoreCase))
            {
                IsLyricsRunning = false;
                RefreshLyricsBadge();
            }
        }
    }

    [RelayCommand]
    private void SetLyricsFilter(string filter)
    {
        LyricsFilter = filter;
        ApplyLyricsFilter();
    }

    private void ApplyLyricsFilter()
    {
        FilteredLyricCandidates.Clear();
        foreach (var item in _allLyricItems)
        {
            if (LyricsFilter == "Synced" && !item.IsTimeSynced) continue;
            if (LyricsFilter == "Regular" && item.IsTimeSynced) continue;
            FilteredLyricCandidates.Add(item);
        }
    }

    [RelayCommand]
    private void PickLyricCandidate(LyricCandidateItem? item)
    {
        if (item == null || _editVm == null) return;

        foreach (var c in _allLyricItems)
            c.IsSelected = ReferenceEquals(c, item);
        _selectedLyricCandidate = item;
        _creditsBannerDismissed = false;

        var content = item.Candidate.Content ?? string.Empty;
        var langCode = !string.IsNullOrWhiteSpace(item.Candidate.LanguageCode)
            ? item.Candidate.LanguageCode
            : DetectLanguageCode(content);
        SelectLanguageCode(langCode);

        _suppressEditSync = true;
        try
        {
            EditableLyricsText = content;
        }
        finally
        {
            _suppressEditSync = false;
        }

        _editVm.ApplyInlineLyrics(content, item.IsTimeSynced, langCode);
        UpdateEditorStats();
        RebuildLivePreviewLines(content);
        UpdateLyricsCreditsBanner();
    }

    [RelayCommand]
    private async Task PreviewLyricCandidateAsync(LyricCandidateItem? item)
    {
        if (item == null || _editVm == null) return;

        var page = Shell.Current?.CurrentPage;
        if (page == null)
        {
            PickLyricCandidate(item);
            return;
        }

        var previewVm = new LyricsPreviewViewModel(_lrcParser, _audioPlayback);
        var modal = new Views.Lyrics.LyricsPreviewModal(previewVm);
        modal.Initialize(new LyricsPreviewRequest
        {
            TrackFilePath = _editVm.FilePath,
            Candidate = item.Candidate,
            InitialOffsetMs = item.SuggestedOffsetMs,
            OnSelected = selected =>
            {
                if (!string.Equals(selected.Content, item.Candidate.Content, StringComparison.Ordinal))
                {
                    item.Candidate.Content = selected.Content;
                }
                PickLyricCandidate(item);
            },
            OnAdjustSyncRequested = selected =>
            {
                if (!string.Equals(selected.Content, item.Candidate.Content, StringComparison.Ordinal))
                {
                    item.Candidate.Content = selected.Content;
                }
                PickLyricCandidate(item);
                LyricsSubModeIndex = 2;
            }
        });

        await page.Navigation.PushModalAsync(modal);
    }

    [RelayCommand]
    private async Task PreviewSyncedCandidateAsync(LyricCandidateItem? item)
    {
        if (item == null || !item.IsTimeSynced || _editVm == null) return;

        PickLyricCandidate(item);
        LoadSyncDocument(item.Candidate.Content, initialOffsetMs: 0);
        LyricsSubModeIndex = 2;

        if (SyncActiveLineIndex >= 0)
        {
            ScrollSyncLineRequested?.Invoke(this, SyncActiveLineIndex);
        }

        if (!string.IsNullOrWhiteSpace(_editVm.FilePath) &&
            !string.Equals(_audioPlayback.CurrentFilePath, _editVm.FilePath, StringComparison.OrdinalIgnoreCase))
        {
            await _audioPlayback.LoadAsync(_editVm.FilePath);
        }

        if (!_audioPlayback.IsPlaying && !string.IsNullOrWhiteSpace(_audioPlayback.CurrentFilePath))
        {
            await _audioPlayback.PlayAsync();
        }
    }

    [RelayCommand]
    private async Task PreviewCandidateWithSuggestedOffsetAsync(LyricCandidateItem? item)
    {
        if (item == null || !item.HasSuggestedOffset || !item.SuggestedOffsetMs.HasValue) return;

        _previewingUnstagedCandidate = item;
        var offsetMs = item.SuggestedOffsetMs.Value;
        LoadSyncDocument(item.Candidate.Content, initialOffsetMs: offsetMs);

        HasSuggestedSyncBanner = true;
        SuggestedSyncBannerText = $"⚡ Previewing {item.ProviderName} with suggested offset ({item.FormattedSuggestedOffset}) — not saved yet. Listen to verify, then click Apply Offset.";

        LyricsSubModeIndex = 2;

        if (!_audioPlayback.IsPlaying && !string.IsNullOrWhiteSpace(_audioPlayback.CurrentFilePath))
        {
            await _audioPlayback.PlayAsync();
        }
    }

    [RelayCommand]
    private void KeepExistingLyrics()
    {
        if (_editVm == null) return;

        foreach (var c in _allLyricItems) c.IsSelected = false;
        _selectedLyricCandidate = null;
        ShowLyricsCreditsBanner = false;

        var orig = _editVm.OriginalLyricsText ?? string.Empty;
        var origLang = _editVm.OriginalLyricsLanguageCode;
        SelectLanguageCode(origLang);

        _suppressEditSync = true;
        try { EditableLyricsText = orig; }
        finally { _suppressEditSync = false; }

        _editVm.ApplyInlineLyrics(
            string.IsNullOrWhiteSpace(orig) ? null : orig,
            _editVm.OriginalIsSyncedLyrics,
            origLang,
            clear: string.IsNullOrWhiteSpace(orig));
        UpdateEditorStats();
        RebuildLivePreviewLines(orig);
    }

    [RelayCommand]
    private void ApplyLyricsCredits()
    {
        if (_editVm == null || _selectedLyricCandidate == null) return;
        _editVm.ApplyEmptyCreditsSuggestion(
            _selectedLyricCandidate.Candidate.LyricistCredit,
            _selectedLyricCandidate.Candidate.ComposerCredit);
        _creditsBannerDismissed = true;
        ShowLyricsCreditsBanner = false;
    }

    private void UpdateLyricsCreditsBanner()
    {
        if (_editVm == null || _selectedLyricCandidate == null || _creditsBannerDismissed)
        {
            ShowLyricsCreditsBanner = false;
            return;
        }

        var parts = new List<string>();
        if (string.IsNullOrWhiteSpace(_editVm.LyricistText) && !string.IsNullOrWhiteSpace(_selectedLyricCandidate.Candidate.LyricistCredit))
            parts.Add($"Lyricist: {_selectedLyricCandidate.Candidate.LyricistCredit}");
        if (string.IsNullOrWhiteSpace(_editVm.ComposerText) && !string.IsNullOrWhiteSpace(_selectedLyricCandidate.Candidate.ComposerCredit))
            parts.Add($"Composer: {_selectedLyricCandidate.Candidate.ComposerCredit}");

        ShowLyricsCreditsBanner = parts.Count > 0;
        LyricsCreditsBannerText = parts.Count > 0
            ? $"Credits ({_selectedLyricCandidate.ProviderName}): {string.Join(" • ", parts)}"
            : string.Empty;
    }

    partial void OnSelectedLanguageChanged(LanguageOption value)
    {
        if (_suppressEditSync || value == null || _editVm == null) return;
        if (!string.Equals(_editVm.LyricsLanguageCode, value.Code, StringComparison.OrdinalIgnoreCase))
        {
            _editVm.ApplyInlineLyrics(_editVm.LyricsText, _editVm.IsSyncedLyrics, value.Code);
        }
    }

    private void SelectLanguageCode(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return;
        var norm = code.Trim().ToLowerInvariant();
        var match = AvailableLanguages.FirstOrDefault(l => string.Equals(l.Code, norm, StringComparison.OrdinalIgnoreCase));
        if (match == null)
        {
            match = new LanguageOption(norm, $"Custom ({norm})");
            AvailableLanguages.Add(match);
        }
        SelectedLanguage = match;
    }

    // ==================== LYRICS EDIT SUB-MODE ====================
    partial void OnEditableLyricsTextChanged(string value)
    {
        UpdateEditorStats();
        if (_suppressEditSync || _editVm == null) return;

        // WinUI Editor normalizes \r\n to \r on TwoWay binding updates; ignore no-op line-ending echoes
        if (string.Equals(NormalizeLineEndings(value), NormalizeLineEndings(_editVm.LyricsText), StringComparison.Ordinal))
            return;

        var isSynced = _lrcParser.IsTimeSynced(value);
        _editVm.ApplyInlineLyrics(
            string.IsNullOrWhiteSpace(value) ? null : value,
            isSynced,
            SelectedLanguage?.Code,
            clear: string.IsNullOrWhiteSpace(value));
        RebuildLivePreviewLines(value);
    }

    private static string NormalizeLineEndings(string? text)
        => string.IsNullOrEmpty(text)
            ? string.Empty
            : text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

    private void UpdateEditorStats()
    {
        var text = EditableLyricsText ?? string.Empty;
        var lineCount = string.IsNullOrWhiteSpace(text)
            ? 0
            : text.Split('\n').Count(l => !string.IsNullOrWhiteSpace(l));
        var synced = _lrcParser.IsTimeSynced(text);
        HasUnfoldedOffsetHeader = !string.IsNullOrEmpty(text) && OffsetHeaderRegex.IsMatch(text);
        EditorStatsText = $"{lineCount} lines • {(synced ? "Time-Synced" : "Regular")}";
    }

    [RelayCommand]
    private void StampCurrentTime()
    {
        var pos = _audioPlayback.Position;
        var tag = $"[{(int)pos.TotalMinutes:D2}:{pos.Seconds:D2}.{pos.Milliseconds / 10:D2}] ";
        if (string.IsNullOrEmpty(EditableLyricsText))
        {
            EditableLyricsText = tag;
        }
        else
        {
            var sep = EditableLyricsText.EndsWith('\n') ? string.Empty : "\n";
            EditableLyricsText = $"{EditableLyricsText}{sep}{tag}";
        }
    }

    [RelayCommand]
    private void NormalizeLrc()
    {
        if (string.IsNullOrWhiteSpace(EditableLyricsText)) return;
        var doc = _lrcParser.Parse(EditableLyricsText);
        if (doc.Lines.Count == 0) return;
        EditableLyricsText = _lrcParser.Serialize(doc);
    }

    [RelayCommand]
    private void StripTimestamps()
    {
        if (string.IsNullOrWhiteSpace(EditableLyricsText)) return;
        var stripped = OffsetHeaderRegex.Replace(EditableLyricsText, string.Empty);
        stripped = LrcTagRegex.Replace(stripped, string.Empty);
        EditableLyricsText = stripped.Trim();
    }

    [RelayCommand]
    private void ClearLyrics()
    {
        EditableLyricsText = string.Empty;
    }

    [RelayCommand]
    private async Task CopyLyricsAsync()
    {
        if (string.IsNullOrWhiteSpace(EditableLyricsText)) return;
        await Clipboard.Default.SetTextAsync(EditableLyricsText);
    }

    [RelayCommand]
    private async Task PasteLyricsAsync()
    {
        var text = await Clipboard.Default.GetTextAsync();
        if (!string.IsNullOrWhiteSpace(text))
            EditableLyricsText = text;
    }

    [RelayCommand]
    private void RevertLyrics()
    {
        KeepExistingLyrics();
    }

    // ==================== LIVE LYRICS PREVIEW (Results sub-mode) ====================
    private void RebuildLivePreviewLines(string? lrcText)
    {
        LivePreviewLines.Clear();
        PreviewActiveLineIndex = -1;
        IsPreviewAutoScrollPaused = false;
        OnPropertyChanged(nameof(ShowPreviewBackToLine));

        if (string.IsNullOrWhiteSpace(lrcText))
        {
            HasLivePreviewLyrics = false;
            IsLivePreviewSynced = false;
            return;
        }

        HasLivePreviewLyrics = true;
        var doc = _lrcParser.Parse(lrcText);
        IsLivePreviewSynced = doc.Lines.Count > 0 && _lrcParser.IsTimeSynced(lrcText);

        if (IsLivePreviewSynced)
        {
            foreach (var line in doc.Lines)
            {
                var item = new SyncLyricLineItem
                {
                    Index = line.Index,
                    BaseTimestamp = line.Timestamp,
                    Text = line.Text
                };
                item.UpdateForOffset(0);
                LivePreviewLines.Add(item);
            }
            UpdatePreviewActiveLine(_audioPlayback.Position, allowAutoScroll: false);
        }
        else
        {
            var rawLines = lrcText.Replace("\r\n", "\n").Split('\n');
            int idx = 0;
            foreach (var raw in rawLines)
            {
                LivePreviewLines.Add(new SyncLyricLineItem
                {
                    Index = idx++,
                    BaseTimestamp = TimeSpan.Zero,
                    Text = raw
                });
            }
        }
    }

    [RelayCommand]
    private async Task TapPreviewLineAsync(SyncLyricLineItem? item)
    {
        if (item == null || !IsLivePreviewSynced) return;
        IsPreviewAutoScrollPaused = false;
        OnPropertyChanged(nameof(ShowPreviewBackToLine));
        await _audioPlayback.SeekAsync(item.DisplayTimestamp);
        if (!_audioPlayback.IsPlaying)
            await _audioPlayback.PlayAsync();
    }

    [RelayCommand]
    private void BackToPreviewLine()
    {
        IsPreviewAutoScrollPaused = false;
        OnPropertyChanged(nameof(ShowPreviewBackToLine));
        if (PreviewActiveLineIndex >= 0)
            ScrollPreviewLineRequested?.Invoke(this, PreviewActiveLineIndex);
    }

    public void NotifyPreviewManualScroll()
    {
        if (!IsLivePreviewSynced || LivePreviewLines.Count == 0) return;
        if (!IsPreviewAutoScrollPaused)
        {
            IsPreviewAutoScrollPaused = true;
            OnPropertyChanged(nameof(ShowPreviewBackToLine));
        }
    }

    // ==================== LYRICS SYNC SUB-MODE ====================
    private void LoadSyncDocument(string? lrcText, int initialOffsetMs = 0)
    {
        SyncLines.Clear();
        CumulativeSyncOffsetMs = 0;
        SyncActiveLineIndex = -1;
        IsSyncAutoScrollPaused = false;
        OnPropertyChanged(nameof(ShowSyncBackToLine));
        if (initialOffsetMs == 0)
        {
            _previewingUnstagedCandidate = null;
            HasSuggestedSyncBanner = false;
            SuggestedSyncBannerText = string.Empty;
        }

        if (string.IsNullOrWhiteSpace(lrcText) || !_lrcParser.IsTimeSynced(lrcText))
        {
            _syncBaseDocument = new LrcDocument();
            HasSyncLines = false;
            HasFoldedOffsetNotice = false;
            FoldedOffsetNotice = string.Empty;
            SetSyncOffsetInternal(0, updateSlider: true, updateCustomText: true);
            return;
        }

        _syncBaseDocument = _lrcParser.Parse(lrcText);
        HasFoldedOffsetNotice = _syncBaseDocument.HadOffsetHeader && _syncBaseDocument.FoldedOffsetMs != 0;
        FoldedOffsetNotice = HasFoldedOffsetNotice
            ? $"Applied existing file offset: {FormatSignedMs(_syncBaseDocument.FoldedOffsetMs)}"
            : string.Empty;

        RebuildSyncLinesFromBase();
        SetSyncOffsetInternal(initialOffsetMs, updateSlider: true, updateCustomText: true);
        SetTargetSyncLineIndex(SyncLines.Count > 0 ? 0 : -1);
        UpdateSyncActiveLine(_audioPlayback.Position, allowAutoScroll: false);
    }

    private void RebuildSyncLinesFromBase()
    {
        SyncLines.Clear();
        foreach (var line in _syncBaseDocument.Lines)
        {
            var item = new SyncLyricLineItem
            {
                Index = line.Index,
                BaseTimestamp = line.Timestamp,
                Text = line.Text
            };
            item.UpdateForOffset(0);
            SyncLines.Add(item);
        }
        HasSyncLines = SyncLines.Count > 0;
    }

    public void ApplySyncSliderFromUser(double rawValue)
    {
        if (_suppressOffsetSync) return;
        int snapped = (int)(Math.Round(rawValue / SyncSliderTickMs) * SyncSliderTickMs);
        snapped = Math.Clamp(snapped, SyncSliderMinMs, SyncSliderMaxMs);
        SetSyncOffsetInternal(snapped, updateSlider: true, updateCustomText: true);
    }

    partial void OnCustomSyncOffsetTextChanged(string value)
    {
        if (_suppressOffsetSync) return;
        if (string.IsNullOrWhiteSpace(value)) return;
        var trimmed = value.Trim();
        if (trimmed is "-" or "+") return;
        if (int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            parsed = Math.Clamp(parsed, -600000, 600000);
            SetSyncOffsetInternal(parsed, updateSlider: true, updateCustomText: false);
        }
    }

    private void SetSyncOffsetInternal(int ms, bool updateSlider, bool updateCustomText)
    {
        _suppressOffsetSync = true;
        try
        {
            SyncOffsetMs = ms;
            if (updateSlider)
                SyncSliderValue = Math.Clamp(ms, SyncSliderMinMs, SyncSliderMaxMs);
            if (updateCustomText)
                CustomSyncOffsetText = ms.ToString(CultureInfo.InvariantCulture);

            foreach (var line in SyncLines)
                line.UpdateForOffset(ms);

            OnPropertyChanged(nameof(FormattedSyncOffset));
        }
        finally
        {
            _suppressOffsetSync = false;
        }

        UpdateSyncActiveLine(_audioPlayback.Position, allowAutoScroll: false);
    }

    private void SetTargetSyncLineIndex(int index)
    {
        TargetSyncLineIndex = index;
        for (int i = 0; i < SyncLines.Count; i++)
            SyncLines[i].IsTargetLine = i == index;

        if (index >= 0 && index < SyncLines.Count)
        {
            var line = SyncLines[index];
            var snippet = line.Text.Length > 34 ? line.Text[..34] + "…" : line.Text;
            TargetSyncLineSummary = $"Target #{index + 1}: \"{snippet}\"";
        }
        else
        {
            TargetSyncLineSummary = "Tap a lyric line to target";
        }
    }

    [RelayCommand]
    private async Task TapSyncLineAsync(SyncLyricLineItem? item)
    {
        if (item == null) return;
        var idx = SyncLines.IndexOf(item);
        if (idx >= 0) SetTargetSyncLineIndex(idx);

        IsSyncAutoScrollPaused = false;
        OnPropertyChanged(nameof(ShowSyncBackToLine));
        await _audioPlayback.SeekAsync(item.DisplayTimestamp);
        if (!_audioPlayback.IsPlaying)
            await _audioPlayback.PlayAsync();
    }

    [RelayCommand]
    private async Task SyncNowAsync()
    {
        if (SyncLines.Count == 0) return;
        var idx = Math.Clamp(TargetSyncLineIndex, 0, SyncLines.Count - 1);
        var target = SyncLines[idx];

        var diffMs = (_audioPlayback.Position - target.BaseTimestamp).TotalMilliseconds;
        var rounded = (int)(Math.Round(diffMs / 10.0) * 10);
        SetSyncOffsetInternal(rounded, updateSlider: true, updateCustomText: true);

        // Auto-rewind 2 seconds and keep playing so user verifies sync immediately
        var rewindPos = _audioPlayback.Position - TimeSpan.FromSeconds(2);
        if (rewindPos < TimeSpan.Zero) rewindPos = TimeSpan.Zero;
        await _audioPlayback.SeekAsync(rewindPos);
        if (!_audioPlayback.IsPlaying)
            await _audioPlayback.PlayAsync();
    }

    [RelayCommand]
    private void NudgeSync(string deltaStr)
    {
        if (int.TryParse(deltaStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out var delta))
            SetSyncOffsetInternal(SyncOffsetMs + delta, updateSlider: true, updateCustomText: true);
    }

    [RelayCommand]
    private void ResetSyncOffset()
    {
        SetSyncOffsetInternal(0, updateSlider: true, updateCustomText: true);
    }

    [RelayCommand]
    private void ApplySyncOffset()
    {
        if (_editVm == null || SyncLines.Count == 0) return;
        if (SyncOffsetMs == 0 && !_syncBaseDocument.HadOffsetHeader && _previewingUnstagedCandidate == null) return;

        var shifted = _lrcParser.ApplyOffset(_syncBaseDocument, SyncOffsetMs);
        var serialized = _lrcParser.Serialize(shifted);

        if (_previewingUnstagedCandidate != null)
        {
            var picked = _previewingUnstagedCandidate;
            foreach (var c in _allLyricItems)
                c.IsSelected = ReferenceEquals(c, picked);
            _selectedLyricCandidate = picked;
            _creditsBannerDismissed = false;
            var langCode = !string.IsNullOrWhiteSpace(picked.Candidate.LanguageCode)
                ? picked.Candidate.LanguageCode
                : DetectLanguageCode(serialized);
            SelectLanguageCode(langCode);
            UpdateLyricsCreditsBanner();
            _previewingUnstagedCandidate = null;
        }

        HasSuggestedSyncBanner = false;
        SuggestedSyncBannerText = string.Empty;

        CumulativeSyncOffsetMs += SyncOffsetMs;
        _syncBaseDocument = shifted;
        RebuildSyncLinesFromBase();
        SetSyncOffsetInternal(0, updateSlider: true, updateCustomText: true);

        _suppressEditSync = true;
        try { EditableLyricsText = serialized; }
        finally { _suppressEditSync = false; }

        _editVm.ApplyInlineLyrics(serialized, isSynced: true, SelectedLanguage?.Code);
        UpdateEditorStats();
        RebuildLivePreviewLines(serialized);
        _editVm.RaiseToast($"✓ Sync offset applied to draft ({FormatSignedMs(CumulativeSyncOffsetMs)} total) — click Save to write to file");
    }

    [RelayCommand]
    private void BackToSyncLine()
    {
        IsSyncAutoScrollPaused = false;
        OnPropertyChanged(nameof(ShowSyncBackToLine));
        if (SyncActiveLineIndex >= 0)
            ScrollSyncLineRequested?.Invoke(this, SyncActiveLineIndex);
    }

    public void NotifySyncManualScroll()
    {
        if (SyncLines.Count == 0) return;
        if (!IsSyncAutoScrollPaused)
        {
            IsSyncAutoScrollPaused = true;
            OnPropertyChanged(nameof(ShowSyncBackToLine));
        }
    }

    // ==================== AUDIO PLAYBACK EVENT HANDLERS ====================
    private void OnAudioPositionChanged(object? sender, TimeSpan pos)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            AuditionTimeText = FormatTime(pos);
            if (IsLyricsTabActive && IsLyricsResultsMode && IsLivePreviewSynced)
                UpdatePreviewActiveLine(pos, allowAutoScroll: !IsPreviewAutoScrollPaused);
            else if (IsLyricsTabActive && IsLyricsSyncMode && HasSyncLines)
                UpdateSyncActiveLine(pos, allowAutoScroll: !IsSyncAutoScrollPaused);
        });
    }

    private void OnAudioPlaybackStateChanged(object? sender, bool playing)
    {
        MainThread.BeginInvokeOnMainThread(() => IsPlaying = playing);
    }

    private void UpdatePreviewActiveLine(TimeSpan pos, bool allowAutoScroll)
    {
        int active = FindActiveLineIndex(LivePreviewLines, pos);
        if (active == PreviewActiveLineIndex) return;

        for (int i = 0; i < LivePreviewLines.Count; i++)
        {
            LivePreviewLines[i].VisualState = i == active
                ? LyricLineVisualState.Active
                : (active >= 0 && i < active ? LyricLineVisualState.Past : LyricLineVisualState.Upcoming);
        }
        PreviewActiveLineIndex = active;
        OnPropertyChanged(nameof(ShowPreviewBackToLine));
        if (allowAutoScroll && active >= 0)
            ScrollPreviewLineRequested?.Invoke(this, active);
    }

    private void UpdateSyncActiveLine(TimeSpan pos, bool allowAutoScroll)
    {
        int active = FindActiveLineIndex(SyncLines, pos);
        if (active == SyncActiveLineIndex) return;

        for (int i = 0; i < SyncLines.Count; i++)
        {
            SyncLines[i].VisualState = i == active
                ? LyricLineVisualState.Active
                : (active >= 0 && i < active ? LyricLineVisualState.Past : LyricLineVisualState.Upcoming);
        }
        SyncActiveLineIndex = active;
        OnPropertyChanged(nameof(ShowSyncBackToLine));
        if (allowAutoScroll && active >= 0)
            ScrollSyncLineRequested?.Invoke(this, active);
    }

    private static int FindActiveLineIndex(ObservableCollection<SyncLyricLineItem> lines, TimeSpan pos)
    {
        int active = -1;
        for (int i = 0; i < lines.Count; i++)
        {
            if (lines[i].DisplayTimestamp <= pos) active = i;
            else break;
        }
        return active;
    }

    private static string DetectLanguageCode(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "eng";
        foreach (char ch in text)
        {
            if (ch is >= '\u0900' and <= '\u097F') return "hin";
            if (ch is >= '\u0A00' and <= '\u0A7F') return "pan";
            if (ch is >= '\u3040' and <= '\u30FF') return "jpn";
            if (ch is >= '\uAC00' and <= '\uD7AF') return "kor";
            if (ch is >= '\u0600' and <= '\u06FF') return "ara";
            if (ch is >= '\u0400' and <= '\u04FF') return "rus";
            if (ch is >= '\u4E00' and <= '\u9FFF') return "zho";
            if (ch is >= '\u0B80' and <= '\u0BFF') return "tam";
            if (ch is >= '\u0C00' and <= '\u0C7F') return "tel";
        }
        return "eng";
    }

    private static string FormatTime(TimeSpan ts)
        => $"{(int)ts.TotalMinutes:D2}:{ts.Seconds:D2}";

    private static string FormatSignedMs(int ms)
        => ms > 0 ? $"+{ms} ms" : $"{ms} ms";
}
