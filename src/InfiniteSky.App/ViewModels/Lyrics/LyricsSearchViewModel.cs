using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Models;

namespace InfiniteSky.App.ViewModels.Lyrics;

/// <summary>
/// ViewModel for Screen 5: Lyrics Search, Select &amp; Edit Screen.
/// Tab 1: Multi-source Search &amp; Select (Time-Synced first, Regular below, Keep Existing, custom query, cache bypass Refresh).
/// Tab 2: Edit Text (ISO 639-2 language picker, stale lyric replacement notice, Clear All, Adjust Sync handoff, Use Lyrics).
/// </summary>
public partial class LyricsSearchViewModel : ObservableObject, IQueryAttributable
{
    private readonly ILyricsAggregator _lyricsAggregator;
    private readonly ILrcParser _lrcParser;
    private readonly IAudioPlaybackService _audioPlayback;

    private static readonly Regex OffsetHeaderRegex = new(@"^\s*\[offset\s*:\s*[+-]?\d+\s*\]", RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.Compiled);
    private static readonly Regex LrcTagRegex = new(@"\[\d{1,2}:\d{2}(?:\.\d{1,3})?\]", RegexOptions.Compiled);

    private LyricsSearchRequest _request = new();
    private CancellationTokenSource? _searchCts;
    private bool _isSubscribed;
    private bool _isSeekingFromUser;
    private bool _isCleared;

    // Preserved credits from the selected candidate for FR-3.1 Credits Auto-Fill on Screen 4
    private string? _selectedLyricistCredit;
    private string? _selectedComposerCredit;

    public event EventHandler<LyricsPreviewRequest>? OpenPreviewModalRequested;
    public event EventHandler<LyricsSyncRequest>? OpenSyncPageRequested;
    public event EventHandler? NavigationCloseRequested;

    public LyricsSearchViewModel(
        ILyricsAggregator lyricsAggregator,
        ILrcParser lrcParser,
        IAudioPlaybackService audioPlayback)
    {
        _lyricsAggregator = lyricsAggregator;
        _lrcParser = lrcParser;
        _audioPlayback = audioPlayback;

        AvailableLanguages = new ObservableCollection<LanguageOption>(LanguageOption.StandardOptions);
        SelectedLanguage = AvailableLanguages[0];
    }

    public ObservableCollection<LyricCandidateItem> TimeSyncedCandidates { get; } = new();
    public ObservableCollection<LyricCandidateItem> RegularCandidates { get; } = new();
    public ObservableCollection<LanguageOption> AvailableLanguages { get; }

    // --- Tab State ---
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSearchTabSelected))]
    [NotifyPropertyChangedFor(nameof(IsEditTabSelected))]
    private int _selectedTabIndex;

    public bool IsSearchTabSelected => SelectedTabIndex == 0;
    public bool IsEditTabSelected => SelectedTabIndex == 1;

    [ObservableProperty]
    private string _searchTabTitle = "Search & Select (0)";

    // --- Sticky Audio Scrubber State ---
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlayPauseGlyph))]
    private bool _isPlaying;

    [ObservableProperty]
    private double _playbackPositionSeconds;

    [ObservableProperty]
    private double _playbackDurationSeconds = 1;

    [ObservableProperty]
    private string _formattedPosition = "00:00";

    [ObservableProperty]
    private string _formattedDuration = "00:00";

    public string PlayPauseGlyph => IsPlaying ? "⏸" : "▶";

    // --- Tab 1: Search & Select State ---
    [ObservableProperty]
    private string _searchQueryText = string.Empty;

    [ObservableProperty]
    private bool _isSearching;

    [ObservableProperty]
    private string _metadataSummaryText = string.Empty;

    [ObservableProperty]
    private string _cacheStatusText = string.Empty;

    [ObservableProperty]
    private bool _hasCacheStatus;

    [ObservableProperty]
    private string _queriedSourcesText = string.Empty;

    [ObservableProperty]
    private string _skippedNoticesText = string.Empty;

    [ObservableProperty]
    private bool _hasSkippedNotices;

    [ObservableProperty]
    private string _errorMessage = string.Empty;

    [ObservableProperty]
    private bool _hasError;

    [ObservableProperty]
    private bool _hasNoResults;

    [ObservableProperty]
    private bool _hasTimeSyncedCandidates;

    [ObservableProperty]
    private bool _hasRegularCandidates;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowTimeSyncedSection))]
    [NotifyPropertyChangedFor(nameof(ShowRegularSection))]
    private string _selectedTypeFilter = "All";

    public bool ShowTimeSyncedSection => HasTimeSyncedCandidates && SelectedTypeFilter != "Regular";
    public bool ShowRegularSection => HasRegularCandidates && SelectedTypeFilter != "Synced";

    [ObservableProperty]
    private bool _hasMultipleGroups;

    [ObservableProperty]
    private string _allFilterLabel = "All (0)";

    [ObservableProperty]
    private string _syncedFilterLabel = "Synced (0)";

    [ObservableProperty]
    private string _regularFilterLabel = "Regular (0)";

    [ObservableProperty]
    private string _timeSyncedHeader = "TIME-SYNCED LYRICS (0)";

    [ObservableProperty]
    private string _regularHeader = "REGULAR LYRICS (0)";

    [ObservableProperty]
    private bool _hasExistingLyrics;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(KeepExistingRadioGlyph))]
    private bool _isKeepExistingSelected;

    public string KeepExistingRadioGlyph => IsKeepExistingSelected ? "●" : "○";

    // --- Tab 2: Edit Text State ---
    [ObservableProperty]
    private string _editableLyricsText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EditedTypeBadgeText))]
    private bool _isEditedLyricsTimeSynced;

    public string EditedTypeBadgeText => IsEditedLyricsTimeSynced ? "● Time-Synced" : "○ Regular";

    [ObservableProperty]
    private string _editorStatsText = "0 lines";

    [ObservableProperty]
    private bool _hasUnfoldedOffsetHeader;

    [ObservableProperty]
    private bool _hasEditableLyrics;

    [ObservableProperty]
    private bool _canRevertToExisting;

    [ObservableProperty]
    private string _editorFeedbackText = string.Empty;

    [ObservableProperty]
    private bool _hasEditorFeedback;

    [ObservableProperty]
    private string _selectionSummaryText = "No lyrics selected";

    [ObservableProperty]
    private string _useLyricsButtonText = "Use Selected Lyrics";

    [ObservableProperty]
    private string _selectedSourceName = "None";

    [ObservableProperty]
    private LanguageOption _selectedLanguage;

    [ObservableProperty]
    private bool _isLanguageAutoDetected;

    public string LanguageHintText => IsLanguageAutoDetected ? "(auto-detected)" : "(manual)";

    [ObservableProperty]
    private bool _hasExistingLyricTags;

    [ObservableProperty]
    private string _staleLyricNotice = string.Empty;

    partial void OnHasTimeSyncedCandidatesChanged(bool value) => OnPropertyChanged(nameof(ShowTimeSyncedSection));
    partial void OnHasRegularCandidatesChanged(bool value) => OnPropertyChanged(nameof(ShowRegularSection));

    partial void OnEditableLyricsTextChanged(string value)
    {
        IsEditedLyricsTimeSynced = _lrcParser.IsTimeSynced(value);
        HasEditableLyrics = !string.IsNullOrWhiteSpace(value);
        HasUnfoldedOffsetHeader = !string.IsNullOrEmpty(value) && OffsetHeaderRegex.IsMatch(value);
        if (!string.IsNullOrWhiteSpace(value))
        {
            _isCleared = false;
        }
        UpdateEditorStatsAndSummary();
    }

    partial void OnSelectedSourceNameChanged(string value) => UpdateEditorStatsAndSummary();

    partial void OnSelectedLanguageChanged(LanguageOption value)
    {
        OnPropertyChanged(nameof(LanguageHintText));
        UpdateEditorStatsAndSummary();
    }

    partial void OnIsLanguageAutoDetectedChanged(bool value)
    {
        OnPropertyChanged(nameof(LanguageHintText));
    }

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("Request", out var obj) && obj is LyricsSearchRequest request)
        {
            _ = InitializeAsync(request);
        }
    }

    public async Task InitializeAsync(LyricsSearchRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        _request = request;
        _isCleared = false;
        SelectedTabIndex = 0;

        // Pre-fill query from final edited metadata (FR-3.1)
        SearchQueryText = string.IsNullOrWhiteSpace(request.Artists)
            ? request.Title
            : $"{request.Title} - {request.Artists}";

        string localDur = request.DurationSeconds.HasValue && request.DurationSeconds.Value > 0
            ? FormatMinutesSeconds(TimeSpan.FromSeconds(request.DurationSeconds.Value))
            : "--:--";
        MetadataSummaryText = $"Using final metadata • Local: {localDur}";

        HasExistingLyrics = !string.IsNullOrWhiteSpace(request.ExistingLyrics);
        HasExistingLyricTags = request.ExistingLyricTagCount > 0;
        StaleLyricNotice = request.ExistingLyricTagCount switch
        {
            1 => "On save: replaces 1 existing lyric tag with this version.",
            > 1 => $"On save: replaces {request.ExistingLyricTagCount} existing lyric tags with this version.",
            _ => string.Empty
        };

        // Load existing lyrics into editor initially in case search returns nothing
        if (HasExistingLyrics)
        {
            EditableLyricsText = request.ExistingLyrics ?? string.Empty;
            SelectedSourceName = "Embedded";
            SelectLanguageByCode(request.ExistingLanguageCode, autoDetected: false);
            IsKeepExistingSelected = true;
        }
        else
        {
            EditableLyricsText = string.Empty;
            SelectedSourceName = "None";
            SelectLanguageByCode("eng", autoDetected: false);
            IsKeepExistingSelected = false;
        }

        _ = EnsureTrackLoadedAsync(request.TrackFilePath);
        SyncPlaybackStateFromService();

        await ExecuteSearchAsync(bypassCache: false);
    }

    public void OnAppearing()
    {
        if (_isSubscribed) return;
        _audioPlayback.PositionChanged += OnAudioPositionChanged;
        _audioPlayback.PlaybackStateChanged += OnAudioPlaybackStateChanged;
        _isSubscribed = true;
        SyncPlaybackStateFromService();
    }

    public void OnDisappearing()
    {
        if (!_isSubscribed) return;
        _audioPlayback.PositionChanged -= OnAudioPositionChanged;
        _audioPlayback.PlaybackStateChanged -= OnAudioPlaybackStateChanged;
        _isSubscribed = false;
    }

    public async Task SeekToSecondsAsync(double seconds)
    {
        _isSeekingFromUser = true;
        try
        {
            var clamped = Math.Clamp(seconds, 0, Math.Max(0, _audioPlayback.Duration.TotalSeconds));
            var target = TimeSpan.FromSeconds(clamped);
            await _audioPlayback.SeekAsync(target);
            UpdatePositionDisplay(target);
        }
        finally
        {
            _isSeekingFromUser = false;
        }
    }

    [RelayCommand]
    private void SelectSearchTab() => SelectedTabIndex = 0;

    [RelayCommand]
    private void SelectEditTab() => SelectedTabIndex = 1;

    [RelayCommand]
    private void SelectTypeFilter(string filter)
    {
        SelectedTypeFilter = filter is "Synced" or "Regular" ? filter : "All";
    }

    [RelayCommand]
    private async Task TogglePlayPauseAsync()
    {
        await _audioPlayback.TogglePlayPauseAsync();
        IsPlaying = _audioPlayback.IsPlaying;
    }

    [RelayCommand]
    private async Task SkipBack5sAsync()
    {
        await _audioPlayback.SkipRelativeAsync(TimeSpan.FromSeconds(-5));
        UpdatePositionDisplay(_audioPlayback.Position);
    }

    [RelayCommand]
    private async Task SkipForward5sAsync()
    {
        await _audioPlayback.SkipRelativeAsync(TimeSpan.FromSeconds(5));
        UpdatePositionDisplay(_audioPlayback.Position);
    }

    [RelayCommand]
    private void PreviewEditedLyrics()
    {
        if (string.IsNullOrWhiteSpace(EditableLyricsText)) return;

        var editedCandidate = new LyricCandidate
        {
            ProviderName = string.IsNullOrWhiteSpace(SelectedSourceName) ? "Edited Text" : SelectedSourceName,
            TrackTitle = _request.Title,
            ArtistName = _request.Artists,
            DurationSeconds = _request.DurationSeconds,
            IsTimeSynced = IsEditedLyricsTimeSynced,
            Content = EditableLyricsText,
            LanguageCode = SelectedLanguage?.Code ?? "eng"
        };

        var previewRequest = new LyricsPreviewRequest
        {
            TrackFilePath = _request.TrackFilePath,
            Candidate = editedCandidate,
            OnSelected = selected =>
            {
                EditableLyricsText = selected.Content ?? string.Empty;
            },
            OnAdjustSyncRequested = selected =>
            {
                EditableLyricsText = selected.Content ?? string.Empty;
                OpenSyncScreenForCurrentLyrics();
            }
        };

        OpenPreviewModalRequested?.Invoke(this, previewRequest);
    }

    [RelayCommand]
    private void InsertCurrentTimestamp()
    {
        InsertTimestampAtCursor(cursorPosition: -1);
    }

    public int InsertTimestampAtCursor(int cursorPosition)
    {
        var pos = _audioPlayback.Position;
        if (pos < TimeSpan.Zero) pos = TimeSpan.Zero;
        int mins = (int)pos.TotalMinutes;
        int secs = pos.Seconds;
        int cs = pos.Milliseconds / 10;
        var stamp = $"[{mins:D2}:{secs:D2}.{cs:D2}] ";

        var current = EditableLyricsText ?? string.Empty;
        if (cursorPosition < 0 || cursorPosition > current.Length)
        {
            EditableLyricsText = string.IsNullOrEmpty(current)
                ? stamp
                : current.TrimEnd('\r', '\n') + Environment.NewLine + stamp;
            ShowEditorFeedback($"✓ Appended {stamp.Trim()}");
            return EditableLyricsText.Length;
        }

        // Insert at start of the line containing the cursor (or replace existing leading timestamp cleanly)
        int lineStart = current.LastIndexOf('\n', Math.Max(0, cursorPosition - 1));
        lineStart = lineStart < 0 ? 0 : lineStart + 1;

        var updated = current.Insert(lineStart, stamp);
        EditableLyricsText = updated;
        ShowEditorFeedback($"✓ Inserted {stamp.Trim()}");
        return lineStart + stamp.Length;
    }

    [RelayCommand]
    private void NormalizeLrc()
    {
        if (string.IsNullOrWhiteSpace(EditableLyricsText)) return;

        if (_lrcParser.IsTimeSynced(EditableLyricsText))
        {
            var doc = _lrcParser.Parse(EditableLyricsText);
            var normalized = _lrcParser.Serialize(doc);
            EditableLyricsText = normalized;
            ShowEditorFeedback(doc.HadOffsetHeader
                ? $"✓ Folded [offset:] ({doc.FoldedOffsetMs:+#;-#;0} ms) & normalized LRC"
                : "✓ Normalized LRC timestamps");
        }
        else
        {
            var cleaned = string.Join(Environment.NewLine,
                EditableLyricsText
                    .Replace("\r\n", "\n")
                    .Split('\n')
                    .Select(l => l.TrimEnd()))
                .Trim();
            EditableLyricsText = cleaned;
            ShowEditorFeedback("✓ Cleaned line endings & whitespace");
        }
    }

    [RelayCommand]
    private void StripTimestamps()
    {
        if (string.IsNullOrWhiteSpace(EditableLyricsText)) return;

        var lines = EditableLyricsText
            .Replace("\r\n", "\n")
            .Split('\n')
            .Where(l => !OffsetHeaderRegex.IsMatch(l))
            .Select(l => LrcTagRegex.Replace(l, string.Empty).Trim())
            .ToList();

        // Trim leading/trailing empty lines while preserving verse breaks
        while (lines.Count > 0 && string.IsNullOrEmpty(lines[0])) lines.RemoveAt(0);
        while (lines.Count > 0 && string.IsNullOrEmpty(lines[^1])) lines.RemoveAt(lines.Count - 1);

        EditableLyricsText = string.Join(Environment.NewLine, lines);
        ShowEditorFeedback("✓ Converted to plain regular lyrics");
    }

    [RelayCommand]
    private async Task CopyLyricsAsync()
    {
        if (string.IsNullOrWhiteSpace(EditableLyricsText)) return;
        await Clipboard.Default.SetTextAsync(EditableLyricsText);
        ShowEditorFeedback("✓ Lyrics copied to clipboard");
    }

    [RelayCommand]
    private async Task PasteLyricsAsync()
    {
        var clip = await Clipboard.Default.GetTextAsync();
        if (string.IsNullOrWhiteSpace(clip))
        {
            ShowEditorFeedback("Clipboard is empty");
            return;
        }

        ClearCandidateSelections();
        IsKeepExistingSelected = false;
        _isCleared = false;
        EditableLyricsText = clip.Trim();
        SelectedSourceName = "Pasted";
        var detected = _lyricsAggregator.DetectLanguageCode(EditableLyricsText);
        SelectLanguageByCode(detected, autoDetected: true);
        ShowEditorFeedback("✓ Pasted from clipboard");
    }

    [RelayCommand]
    private void RevertToExisting()
    {
        if (!HasExistingLyrics) return;
        SelectKeepExisting();
        ShowEditorFeedback("↺ Reverted to original embedded lyrics");
    }

    [RelayCommand]
    private async Task SearchAsync()
    {
        await ExecuteSearchAsync(bypassCache: false);
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        await ExecuteSearchAsync(bypassCache: true);
    }

    [RelayCommand]
    private void SelectCandidate(LyricCandidateItem? item)
    {
        if (item == null) return;
        ApplySelectedCandidate(item.Candidate);
    }

    [RelayCommand]
    private void SelectKeepExisting()
    {
        if (!HasExistingLyrics) return;

        ClearCandidateSelections();
        IsKeepExistingSelected = true;
        _isCleared = false;
        EditableLyricsText = _request.ExistingLyrics ?? string.Empty;
        SelectedSourceName = "Embedded";
        _selectedLyricistCredit = null;
        _selectedComposerCredit = null;
        SelectLanguageByCode(_request.ExistingLanguageCode, autoDetected: false);
    }

    [RelayCommand]
    private void PreviewCandidate(LyricCandidateItem? item)
    {
        if (item == null) return;

        if (item.IsTimeSynced)
        {
            ApplySelectedCandidate(item.Candidate);
        }

        var previewRequest = new LyricsPreviewRequest
        {
            TrackFilePath = _request.TrackFilePath,
            Candidate = item.Candidate,
            AutoPlay = item.IsTimeSynced,
            OnSelected = selected =>
            {
                ApplySelectedCandidate(selected);
            },
            OnAdjustSyncRequested = selected =>
            {
                ApplySelectedCandidate(selected);
                OpenSyncScreenForCurrentLyrics();
            },
            OnAdjustSyncWithOffsetRequested = (selected, offsetMs) =>
            {
                ApplySelectedCandidate(selected);
                OpenSyncScreenForCurrentLyrics(offsetMs);
            }
        };

        OpenPreviewModalRequested?.Invoke(this, previewRequest);
    }

    [RelayCommand]
    private void PreviewWithSuggestedOffset(LyricCandidateItem? item)
    {
        if (item == null || !item.HasSuggestedOffset || !item.SuggestedOffsetMs.HasValue) return;

        var previewRequest = new LyricsPreviewRequest
        {
            TrackFilePath = _request.TrackFilePath,
            Candidate = item.Candidate,
            InitialOffsetMs = item.SuggestedOffsetMs.Value,
            AutoPlay = true,
            OnSelected = selected =>
            {
                ApplySelectedCandidate(selected);
            },
            OnAdjustSyncRequested = selected =>
            {
                ApplySelectedCandidate(selected);
                OpenSyncScreenForCurrentLyrics(item.SuggestedOffsetMs.Value);
            },
            OnAdjustSyncWithOffsetRequested = (selected, offsetMs) =>
            {
                ApplySelectedCandidate(selected);
                OpenSyncScreenForCurrentLyrics(offsetMs);
            }
        };

        OpenPreviewModalRequested?.Invoke(this, previewRequest);
    }

    [RelayCommand]
    private void AdjustSyncForCandidate(LyricCandidateItem? item)
    {
        if (item == null || !item.IsTimeSynced) return;
        ApplySelectedCandidate(item.Candidate);
        OpenSyncScreenForCurrentLyrics();
    }

    [RelayCommand]
    private void AdjustSync()
    {
        if (!IsEditedLyricsTimeSynced) return;
        OpenSyncScreenForCurrentLyrics();
    }

    [RelayCommand]
    private void ClearAll()
    {
        ClearCandidateSelections();
        IsKeepExistingSelected = false;
        _isCleared = true;
        EditableLyricsText = string.Empty;
        SelectedSourceName = "Cleared";
        _selectedLyricistCredit = null;
        _selectedComposerCredit = null;
    }

    [RelayCommand]
    private async Task UseLyricsAsync()
    {
        var text = string.IsNullOrWhiteSpace(EditableLyricsText) ? null : EditableLyricsText;
        bool isSynced = text != null && _lrcParser.IsTimeSynced(text);

        var result = new LyricsSelectionResult
        {
            Lyrics = text,
            IsTimeSynced = isSynced,
            LanguageCode = SelectedLanguage?.Code ?? "eng",
            SourceProviderName = SelectedSourceName,
            LyricistCredit = _selectedLyricistCredit,
            ComposerCredit = _selectedComposerCredit,
            Cleared = _isCleared || text == null
        };

        _request.OnLyricsSelected?.Invoke(result);
        await CloseNavigationAsync();
    }

    [RelayCommand]
    private async Task CancelAsync()
    {
        await CloseNavigationAsync();
    }

    private async Task ExecuteSearchAsync(bool bypassCache)
    {
        _searchCts?.Cancel();
        _searchCts?.Dispose();
        _searchCts = new CancellationTokenSource();
        var ct = _searchCts.Token;

        IsSearching = true;
        HasError = false;
        ErrorMessage = string.Empty;
        HasNoResults = false;

        try
        {
            var (queryTitle, queryArtist) = ParseCustomQuery(SearchQueryText, _request.Title, _request.Artists);

            var query = new LyricsQuery
            {
                Title = queryTitle,
                Artist = queryArtist,
                Album = _request.Album,
                DurationSeconds = _request.DurationSeconds,
                MusicBrainzRecordingId = _request.MusicBrainzRecordingId,
                Isrc = _request.Isrc,
                BypassCache = bypassCache
            };

            var result = await _lyricsAggregator.SearchAllAsync(
                query,
                existingEmbeddedLyrics: null, // Rendered via dedicated Keep Existing card
                existingIsSynced: false,
                ct: ct);

            if (ct.IsCancellationRequested) return;

            TimeSyncedCandidates.Clear();
            RegularCandidates.Clear();

            LyricCandidateItem? preselected = null;

            foreach (var c in result.TimeSyncedCandidates.Where(x => !x.IsExistingEmbedded))
            {
                var item = new LyricCandidateItem(c);
                TimeSyncedCandidates.Add(item);
                if (preselected == null && c.IsBestMatch)
                    preselected = item;
            }

            foreach (var c in result.RegularCandidates.Where(x => !x.IsExistingEmbedded))
            {
                var item = new LyricCandidateItem(c);
                RegularCandidates.Add(item);
                if (preselected == null && c.IsBestMatch)
                    preselected = item;
            }

            int totalCount = TimeSyncedCandidates.Count + RegularCandidates.Count;
            SearchTabTitle = $"Search & Select ({totalCount})";
            AllFilterLabel = $"All ({totalCount})";
            SyncedFilterLabel = $"Synced ({TimeSyncedCandidates.Count})";
            RegularFilterLabel = $"Regular ({RegularCandidates.Count})";
            HasMultipleGroups = TimeSyncedCandidates.Count > 0 && RegularCandidates.Count > 0;
            if (!HasMultipleGroups)
            {
                SelectedTypeFilter = "All";
            }
            TimeSyncedHeader = $"TIME-SYNCED LYRICS ({TimeSyncedCandidates.Count})";
            RegularHeader = $"REGULAR LYRICS ({RegularCandidates.Count})";
            HasTimeSyncedCandidates = TimeSyncedCandidates.Count > 0;
            HasRegularCandidates = RegularCandidates.Count > 0;
            HasNoResults = totalCount == 0;

            QueriedSourcesText = result.QueriedProviders.Count > 0
                ? $"Sources: {string.Join(" • ", result.QueriedProviders)}"
                : "Sources: None enabled";

            HasSkippedNotices = result.SkippedProviderNotices.Count > 0;
            SkippedNoticesText = HasSkippedNotices
                ? string.Join(" • ", result.SkippedProviderNotices)
                : string.Empty;

            if (result.ServedFromCache && result.CachedAtUtc.HasValue)
            {
                HasCacheStatus = true;
                CacheStatusText = $"Cached ({FormatRelativeAge(result.CachedAtUtc.Value)})";
            }
            else
            {
                HasCacheStatus = true;
                CacheStatusText = bypassCache ? "Refreshed just now" : "Live results";
            }

            // Pre-select the top-ranked best match if available (FR-3.1)
            if (preselected != null)
            {
                ApplySelectedCandidate(preselected.Candidate);
            }
            else if (TimeSyncedCandidates.Count > 0 && !TimeSyncedCandidates[0].IsPartial)
            {
                ApplySelectedCandidate(TimeSyncedCandidates[0].Candidate);
            }
            else if (RegularCandidates.Count > 0 && !RegularCandidates[0].IsPartial)
            {
                ApplySelectedCandidate(RegularCandidates[0].Candidate);
            }
        }
        catch (OperationCanceledException)
        {
            // Ignore superseded searches
        }
        catch (Exception ex)
        {
            HasError = true;
            ErrorMessage = $"Lyrics search failed: {ex.Message}";
        }
        finally
        {
            IsSearching = false;
        }
    }

    private void ApplySelectedCandidate(LyricCandidate candidate)
    {
        ClearCandidateSelections();
        IsKeepExistingSelected = false;
        _isCleared = false;

        foreach (var item in TimeSyncedCandidates)
        {
            if (item.Candidate.Id == candidate.Id)
                item.IsSelected = true;
        }

        foreach (var item in RegularCandidates)
        {
            if (item.Candidate.Id == candidate.Id)
                item.IsSelected = true;
        }

        EditableLyricsText = candidate.Content ?? string.Empty;
        SelectedSourceName = string.IsNullOrWhiteSpace(candidate.ProviderName)
            ? "Online"
            : candidate.ProviderName;
        _selectedLyricistCredit = candidate.LyricistCredit;
        _selectedComposerCredit = candidate.ComposerCredit;

        var detectedCode = !string.IsNullOrWhiteSpace(candidate.LanguageCode)
            ? candidate.LanguageCode
            : _lyricsAggregator.DetectLanguageCode(EditableLyricsText);
        SelectLanguageByCode(detectedCode, autoDetected: true);
    }

    private void ClearCandidateSelections()
    {
        foreach (var item in TimeSyncedCandidates)
            item.IsSelected = false;
        foreach (var item in RegularCandidates)
            item.IsSelected = false;
    }

    private void SelectLanguageByCode(string? code, bool autoDetected)
    {
        var normalized = string.IsNullOrWhiteSpace(code) ? "eng" : code.Trim().ToLowerInvariant();
        var existing = AvailableLanguages.FirstOrDefault(
            l => string.Equals(l.Code, normalized, StringComparison.OrdinalIgnoreCase));

        if (existing == null)
        {
            existing = new LanguageOption(normalized, normalized.ToUpperInvariant());
            AvailableLanguages.Add(existing);
        }

        SelectedLanguage = existing;
        IsLanguageAutoDetected = autoDetected;
    }

    private void OpenSyncScreenForCurrentLyrics(int? initialOffsetMs = null)
    {
        if (string.IsNullOrWhiteSpace(EditableLyricsText)) return;

        var syncRequest = new LyricsSyncRequest
        {
            TrackFilePath = _request.TrackFilePath,
            TrackTitle = _request.Title,
            ArtistName = _request.Artists,
            LrcText = EditableLyricsText,
            LanguageCode = SelectedLanguage?.Code ?? _request.ExistingLanguageCode,
            InitialOffsetMs = initialOffsetMs,
            OnSyncApplied = syncResult =>
            {
                EditableLyricsText = syncResult.SyncedLrcText;
                SelectedTabIndex = 1; // Show updated timestamps in Edit Text tab
            }
        };

        OpenSyncPageRequested?.Invoke(this, syncRequest);
    }

    private static (string Title, string Artist) ParseCustomQuery(string queryText, string fallbackTitle, string fallbackArtist)
    {
        if (string.IsNullOrWhiteSpace(queryText))
            return (fallbackTitle, fallbackArtist);

        var trimmed = queryText.Trim();
        int sepIdx = trimmed.IndexOf(" - ", StringComparison.Ordinal);
        if (sepIdx > 0)
        {
            var left = trimmed[..sepIdx].Trim();
            var right = trimmed[(sepIdx + 3)..].Trim();
            return (left, right);
        }

        return (trimmed, fallbackArtist);
    }

    private async Task EnsureTrackLoadedAsync(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return;
        if (string.Equals(_audioPlayback.CurrentFilePath, filePath, StringComparison.OrdinalIgnoreCase))
            return;

        try
        {
            await _audioPlayback.LoadAsync(filePath);
            MainThread.BeginInvokeOnMainThread(SyncPlaybackStateFromService);
        }
        catch
        {
            // Keep screen usable even if audio file cannot be loaded
        }
    }

    private void SyncPlaybackStateFromService()
    {
        IsPlaying = _audioPlayback.IsPlaying;
        var dur = _audioPlayback.Duration;
        PlaybackDurationSeconds = dur.TotalSeconds > 0 ? dur.TotalSeconds : 1;
        FormattedDuration = FormatMinutesSeconds(dur);
        UpdatePositionDisplay(_audioPlayback.Position);
    }

    private void UpdatePositionDisplay(TimeSpan pos)
    {
        if (!_isSeekingFromUser)
        {
            PlaybackPositionSeconds = pos.TotalSeconds;
        }
        FormattedPosition = FormatMinutesSeconds(pos);
    }

    private void OnAudioPositionChanged(object? sender, TimeSpan pos)
    {
        MainThread.BeginInvokeOnMainThread(() => UpdatePositionDisplay(pos));
    }

    private void OnAudioPlaybackStateChanged(object? sender, bool playing)
    {
        MainThread.BeginInvokeOnMainThread(() => IsPlaying = playing);
    }

    private async Task CloseNavigationAsync()
    {
        if (NavigationCloseRequested != null)
        {
            NavigationCloseRequested.Invoke(this, EventArgs.Empty);
            return;
        }

        if (Shell.Current != null)
        {
            await Shell.Current.GoToAsync("..");
        }
    }

    private void ShowEditorFeedback(string message)
    {
        EditorFeedbackText = message;
        HasEditorFeedback = !string.IsNullOrWhiteSpace(message);
    }

    private void UpdateEditorStatsAndSummary()
    {
        var text = EditableLyricsText ?? string.Empty;
        if (string.IsNullOrWhiteSpace(text))
        {
            EditorStatsText = "0 lines";
            CanRevertToExisting = HasExistingLyrics;
            SelectionSummaryText = _isCleared ? "Lyrics cleared (will remove on save)" : "No lyrics selected";
            UseLyricsButtonText = _isCleared ? "Clear Lyrics" : "Use Lyrics";
            return;
        }

        var nonEmptyLines = text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        int timestampedCount = nonEmptyLines.Count(l => LrcTagRegex.IsMatch(l));
        EditorStatsText = timestampedCount > 0
            ? $"{nonEmptyLines.Length} lines • {timestampedCount} timestamped"
            : $"{nonEmptyLines.Length} lines • plain text";

        CanRevertToExisting = HasExistingLyrics &&
                              !string.Equals(text, _request.ExistingLyrics ?? string.Empty, StringComparison.Ordinal);

        var typeLabel = IsEditedLyricsTimeSynced ? "Time-Synced" : "Regular";
        var lang = SelectedLanguage?.Code ?? "eng";
        SelectionSummaryText = $"{SelectedSourceName} • {typeLabel} • {nonEmptyLines.Length} lines ({lang})";
        UseLyricsButtonText = "Use Selected Lyrics";
    }

    private static string FormatMinutesSeconds(TimeSpan ts)
    {
        if (ts < TimeSpan.Zero) ts = TimeSpan.Zero;
        return $"{(int)ts.TotalMinutes:D2}:{ts.Seconds:D2}";
    }

    private static string FormatRelativeAge(DateTime cachedAtUtc)
    {
        var age = DateTime.UtcNow - cachedAtUtc;
        if (age.TotalMinutes < 1) return "just now";
        if (age.TotalHours < 1) return $"{(int)age.TotalMinutes}m ago";
        if (age.TotalDays < 1) return $"{(int)age.TotalHours}h ago";
        return $"{(int)age.TotalDays}d ago";
    }
}
