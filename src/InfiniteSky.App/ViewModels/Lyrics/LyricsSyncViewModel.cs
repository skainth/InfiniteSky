using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Models;

namespace InfiniteSky.App.ViewModels.Lyrics;

/// <summary>
/// ViewModel for Screen 6: Lyrics Sync Adjustment Screen.
/// Supports live auto-scrolling highlighted preview, tap-to-seek, [-5s]/Play/[+5s],
/// Now! tap-to-align with 2s auto-rewind, -3.0s..+3.0s 500ms tick slider,
/// [-100ms]/[+100ms] nudges, arbitrary custom ms Entry, and folded [offset:] header notice.
/// </summary>
public partial class LyricsSyncViewModel : ObservableObject, IQueryAttributable
{
    public const int SliderMinMs = -3000;
    public const int SliderMaxMs = 3000;
    public const int SliderTickMs = 500;

    private readonly ILrcParser _lrcParser;
    private readonly IAudioPlaybackService _audioPlayback;
    private readonly ITagService? _tagService;
    private readonly IFileWriteService? _fileWriteService;
    private readonly ISettingsService? _settingsService;

    private LrcDocument _originalDocument = new();
    private LrcDocument _baseDocument = new();
    private string? _trackFilePath;
    private string? _languageCode;
    private Action<LyricsSyncResult>? _onSyncApplied;
    private bool _isSubscribed;
    private bool _suppressOffsetSync;
    private bool _isSeekingFromUser;

    public event EventHandler<int>? ScrollToActiveLineRequested;
    public event EventHandler? NavigationCloseRequested;
    public event EventHandler? NavigateHomeRequested;

    public LyricsSyncViewModel(
        ILrcParser lrcParser,
        IAudioPlaybackService audioPlayback,
        ITagService? tagService = null,
        IFileWriteService? fileWriteService = null,
        ISettingsService? settingsService = null)
    {
        _lrcParser = lrcParser;
        _audioPlayback = audioPlayback;
        _tagService = tagService;
        _fileWriteService = fileWriteService;
        _settingsService = settingsService;
    }

    public ObservableCollection<SyncLyricLineItem> Lines { get; } = new();

    [ObservableProperty]
    private string _trackHeaderText = string.Empty;

    [ObservableProperty]
    private bool _isPlaying;

    [ObservableProperty]
    private double _playbackPositionSeconds;

    [ObservableProperty]
    private double _playbackDurationSeconds = 1;

    [ObservableProperty]
    private string _formattedPosition = "00:00.0";

    [ObservableProperty]
    private string _formattedDuration = "00:00";

    [ObservableProperty]
    private int _activeLineIndex = -1;

    [ObservableProperty]
    private int _targetLineIndex;

    [ObservableProperty]
    private string _targetLineSummary = "Target: Line 1";

    [ObservableProperty]
    private bool _isAutoScrollPaused;

    [ObservableProperty]
    private int _offsetMs;

    [ObservableProperty]
    private double _sliderValue;

    [ObservableProperty]
    private string _customOffsetText = "0";

    partial void OnCustomOffsetTextChanged(string value)
    {
        ApplyCustomOffsetText(value);
    }

    [ObservableProperty]
    private bool _hasFoldedOffsetNotice;

    [ObservableProperty]
    private string _foldedOffsetNotice = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTotalShiftBadge))]
    [NotifyPropertyChangedFor(nameof(TotalShiftBadgeText))]
    private int _cumulativeAppliedOffsetMs;

    public bool HasTotalShiftBadge => CumulativeAppliedOffsetMs != 0;
    public string TotalShiftBadgeText => $"Total shift: {FormatSignedMs(CumulativeAppliedOffsetMs)}";

    [ObservableProperty]
    private bool _isSaving;

    [ObservableProperty]
    private string _previewStatusBanner = string.Empty;

    [ObservableProperty]
    private bool _hasPreviewStatusBanner;

    [ObservableProperty]
    private bool _isPreviewBannerError;

    public int TotalEffectiveOffsetMs => CumulativeAppliedOffsetMs + OffsetMs;
    public bool HasUnsavedSyncChanges => TotalEffectiveOffsetMs != 0 || _baseDocument.HadOffsetHeader;
    public string PrimaryCommitButtonText => _onSyncApplied != null ? "Apply to Editor" : "Save to File";

    public string PlayPauseGlyph => IsPlaying ? "⏸" : "▶";
    public bool ShowBackToCurrentLine => IsAutoScrollPaused && ActiveLineIndex >= 0;
    public bool IsOffsetBeyondSliderRange => OffsetMs < SliderMinMs || OffsetMs > SliderMaxMs;

    public string FormattedOffsetDirection => OffsetMs switch
    {
        > 0 => $"+{OffsetMs} ms (Later)",
        < 0 => $"{OffsetMs} ms (Earlier)",
        _ => CumulativeAppliedOffsetMs != 0
            ? $"0 ms (Total preview: {FormatSignedMs(CumulativeAppliedOffsetMs)})"
            : "0 ms (No shift)"
    };

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("Request", out var obj) && obj is LyricsSyncRequest request)
        {
            Initialize(request);
        }
    }

    public void Initialize(LyricsSyncRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        _onSyncApplied = request.OnSyncApplied;
        OnPropertyChanged(nameof(PrimaryCommitButtonText));
        _trackFilePath = request.TrackFilePath;
        _languageCode = string.IsNullOrWhiteSpace(request.LanguageCode) ? null : request.LanguageCode.Trim();

        TrackHeaderText = string.IsNullOrWhiteSpace(request.ArtistName)
            ? request.TrackTitle
            : $"{request.TrackTitle} — {request.ArtistName}";

        // Parse LRC and fold any existing [offset:] header automatically
        _originalDocument = _lrcParser.Parse(request.LrcText);
        _baseDocument = _originalDocument;
        CumulativeAppliedOffsetMs = 0;
        HasPreviewStatusBanner = false;
        PreviewStatusBanner = string.Empty;
        IsPreviewBannerError = false;

        HasFoldedOffsetNotice = _baseDocument.HadOffsetHeader && _baseDocument.FoldedOffsetMs != 0;
        FoldedOffsetNotice = HasFoldedOffsetNotice
            ? $"Applied existing file offset: {FormatSignedMs(_baseDocument.FoldedOffsetMs)}"
            : string.Empty;

        RebuildLinesFromWorkingDocument();

        int initialOffset = request.InitialOffsetMs ?? 0;
        SetOffsetInternal(initialOffset, updateSlider: true, updateCustomText: true);
        if (initialOffset != 0)
        {
            PreviewStatusBanner = $"Suggested duration offset ({FormatSignedMs(initialOffset)}) pre-applied — play audio to verify, then tap {PrimaryCommitButtonText}.";
            HasPreviewStatusBanner = true;
            IsPreviewBannerError = false;
        }
        SetTargetLineIndex(Lines.Count > 0 ? 0 : -1);
        IsAutoScrollPaused = false;
        ActiveLineIndex = -1;

        _ = EnsureTrackLoadedAsync(request.TrackFilePath);
        SyncPlaybackStateFromService();
        UpdateActiveLine(_audioPlayback.Position, allowAutoScroll: false);
    }

    private void RebuildLinesFromWorkingDocument()
    {
        Lines.Clear();
        foreach (var line in _baseDocument.Lines)
        {
            var item = new SyncLyricLineItem
            {
                Index = line.Index,
                BaseTimestamp = line.Timestamp,
                Text = line.Text
            };
            item.UpdateForOffset(0);
            Lines.Add(item);
        }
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

    public void NotifyUserManualScroll()
    {
        if (Lines.Count == 0) return;
        if (!IsAutoScrollPaused)
        {
            IsAutoScrollPaused = true;
            OnPropertyChanged(nameof(ShowBackToCurrentLine));
        }
    }

    /// <summary>
    /// Called when the user drags the -3.0s..+3.0s slider; snaps to 500 ms ticks.
    /// </summary>
    public void ApplySliderValueFromUser(double rawValue)
    {
        if (_suppressOffsetSync) return;

        int snapped = (int)(Math.Round(rawValue / SliderTickMs) * SliderTickMs);
        snapped = Math.Clamp(snapped, SliderMinMs, SliderMaxMs);

        SetOffsetInternal(snapped, updateSlider: true, updateCustomText: true);
    }

    /// <summary>
    /// Called when the user types/commits a custom millisecond value in the Entry.
    /// Supports offsets beyond ±3000 ms.
    /// </summary>
    public void ApplyCustomOffsetText(string? text)
    {
        if (_suppressOffsetSync) return;
        if (string.IsNullOrWhiteSpace(text)) return;

        var trimmed = text.Trim();
        if (int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedMs))
        {
            // Keep arbitrary precision and range beyond ±3s
            SetOffsetInternal(parsedMs, updateSlider: true, updateCustomText: false);
        }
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
            UpdateActiveLine(target, allowAutoScroll: !IsAutoScrollPaused);
        }
        finally
        {
            _isSeekingFromUser = false;
        }
    }

    [RelayCommand]
    private async Task TogglePlayPauseAsync()
    {
        await _audioPlayback.TogglePlayPauseAsync();
        IsPlaying = _audioPlayback.IsPlaying;
        OnPropertyChanged(nameof(PlayPauseGlyph));
    }

    [RelayCommand]
    private async Task SkipBack5sAsync()
    {
        await _audioPlayback.SkipRelativeAsync(TimeSpan.FromSeconds(-5));
        UpdatePositionDisplay(_audioPlayback.Position);
        UpdateActiveLine(_audioPlayback.Position, allowAutoScroll: !IsAutoScrollPaused);
    }

    [RelayCommand]
    private async Task SkipForward5sAsync()
    {
        await _audioPlayback.SkipRelativeAsync(TimeSpan.FromSeconds(5));
        UpdatePositionDisplay(_audioPlayback.Position);
        UpdateActiveLine(_audioPlayback.Position, allowAutoScroll: !IsAutoScrollPaused);
    }

    [RelayCommand]
    private async Task SeekToLineAsync(SyncLyricLineItem? line)
    {
        if (line == null) return;

        SetTargetLineIndex(line.Index);
        await _audioPlayback.SeekAsync(line.DisplayTimestamp);
        UpdatePositionDisplay(line.DisplayTimestamp);
        UpdateActiveLine(line.DisplayTimestamp, allowAutoScroll: false);
    }

    [RelayCommand]
    private void BackToCurrentLine()
    {
        IsAutoScrollPaused = false;
        OnPropertyChanged(nameof(ShowBackToCurrentLine));
        if (ActiveLineIndex >= 0 && ActiveLineIndex < Lines.Count)
        {
            ScrollToActiveLineRequested?.Invoke(this, ActiveLineIndex);
        }
    }

    /// <summary>
    /// Tap-to-align ("Now!"): computes offset = playbackPosition - targetLine.BaseTimestamp,
    /// rounds to nearest 10 ms, applies offset, and automatically rewinds 2 seconds while continuing playback.
    /// </summary>
    [RelayCommand]
    private async Task TapToAlignNowAsync()
    {
        if (Lines.Count == 0) return;

        int idx = (TargetLineIndex >= 0 && TargetLineIndex < Lines.Count) ? TargetLineIndex : 0;
        var targetLine = Lines[idx];

        var currentPosition = _audioPlayback.Position;
        double rawOffsetMs = (currentPosition - targetLine.BaseTimestamp).TotalMilliseconds;
        int roundedOffsetMs = (int)(Math.Round(rawOffsetMs / 10.0, MidpointRounding.AwayFromZero) * 10);

        SetOffsetInternal(roundedOffsetMs, updateSlider: true, updateCustomText: true);

        // Auto-rewind ~2 seconds and continue playing so user verifies sync immediately
        var rewindPosition = currentPosition - TimeSpan.FromSeconds(2);
        if (rewindPosition < TimeSpan.Zero)
            rewindPosition = TimeSpan.Zero;

        await _audioPlayback.SeekAsync(rewindPosition);
        if (!_audioPlayback.IsPlaying)
        {
            await _audioPlayback.PlayAsync();
        }

        IsPlaying = _audioPlayback.IsPlaying;
        OnPropertyChanged(nameof(PlayPauseGlyph));
        UpdatePositionDisplay(rewindPosition);
        IsAutoScrollPaused = false;
        OnPropertyChanged(nameof(ShowBackToCurrentLine));
        UpdateActiveLine(rewindPosition, allowAutoScroll: true);
    }

    [RelayCommand]
    private void NudgeEarlier100Ms()
    {
        SetOffsetInternal(OffsetMs - 100, updateSlider: true, updateCustomText: true);
    }

    [RelayCommand]
    private void NudgeLater100Ms()
    {
        SetOffsetInternal(OffsetMs + 100, updateSlider: true, updateCustomText: true);
    }

    [RelayCommand]
    private void ResetOffset()
    {
        // Restore original loaded timestamps and clear all uncommitted preview shifts (stays on Screen 6)
        _baseDocument = _originalDocument;
        CumulativeAppliedOffsetMs = 0;
        RebuildLinesFromWorkingDocument();
        SetOffsetInternal(0, updateSlider: true, updateCustomText: true);
        SetTargetLineIndex(Lines.Count > 0 ? Math.Clamp(TargetLineIndex, 0, Lines.Count - 1) : -1);
        IsPreviewBannerError = false;
        PreviewStatusBanner = "Reset to original lyrics timing (not saved).";
        HasPreviewStatusBanner = true;
    }

    [RelayCommand]
    private async Task CancelAsync()
    {
        if (HasUnsavedSyncChanges)
        {
            var page = Shell.Current?.CurrentPage;
            if (page != null)
            {
                bool discard = await page.DisplayAlertAsync(
                    "Discard Sync Changes?",
                    "You have unsaved lyric timing adjustments. Discard them and go back?",
                    "Discard",
                    "Keep Previewing");
                if (!discard)
                    return;
            }
        }

        await CloseNavigationAsync();
    }

    /// <summary>
    /// Applies the current offset to the live preview timestamps WITHOUT saving to disk
    /// and WITHOUT leaving the Lyrics Sync screen, so the user can keep testing offsets iteratively.
    /// </summary>
    [RelayCommand]
    private void ApplyOffset()
    {
        if (OffsetMs != 0)
        {
            _baseDocument = _lrcParser.ApplyOffset(_baseDocument, OffsetMs);
            CumulativeAppliedOffsetMs += OffsetMs;
            RebuildLinesFromWorkingDocument();
            SetOffsetInternal(0, updateSlider: true, updateCustomText: true);
            SetTargetLineIndex(Lines.Count > 0 ? Math.Clamp(TargetLineIndex, 0, Lines.Count - 1) : -1);
        }

        IsPreviewBannerError = false;
        PreviewStatusBanner = CumulativeAppliedOffsetMs != 0
            ? $"Preview applied ({FormatSignedMs(CumulativeAppliedOffsetMs)} total, not saved yet) — keep testing or click Save to File."
            : "Preview updated (0 ms shift, not saved yet).";
        HasPreviewStatusBanner = true;
    }

    /// <summary>
    /// Writes the final synced lyrics to the audio file on disk (via the 4-step Safe Write protocol)
    /// and returns to the Home screen only after saving succeeds.
    /// </summary>
    [RelayCommand]
    private async Task SaveToFileAsync()
    {
        if (IsSaving) return;
        IsSaving = true;
        IsPreviewBannerError = false;
        PreviewStatusBanner = "Saving synced lyrics to file…";
        HasPreviewStatusBanner = true;

        try
        {
            var finalDoc = _lrcParser.ApplyOffset(_baseDocument, OffsetMs);
            var serialized = _lrcParser.Serialize(finalDoc);
            int totalOffset = CumulativeAppliedOffsetMs + OffsetMs;

            // Unified Editor-Draft Save Model (FR-3.2): when opened from an active Editor,
            // stage the shifted timestamps back into the Editor draft without writing to disk
            // separately, so metadata, art, lyrics, rename, and move commit in one atomic Safe Write.
            if (_onSyncApplied != null)
            {
                _onSyncApplied.Invoke(new LyricsSyncResult
                {
                    SyncedLrcText = serialized,
                    AppliedOffsetMs = totalOffset,
                    FoldedOffsetMs = _originalDocument.FoldedOffsetMs
                });

                await CloseNavigationAsync();
                return;
            }

            if (!string.IsNullOrWhiteSpace(_trackFilePath) &&
                File.Exists(_trackFilePath) &&
                _tagService != null &&
                _fileWriteService != null)
            {
                var fileInfo = new FileInfo(_trackFilePath);
                var metadata = await _tagService.ReadMetadataAsync(_trackFilePath);
                metadata.Lyrics = serialized;
                metadata.IsSyncedLyrics = true;
                if (!string.IsNullOrWhiteSpace(_languageCode))
                {
                    metadata.LyricsLanguageCode = _languageCode;
                }

                var settings = _settingsService != null ? await _settingsService.LoadAsync() : new AppSettings();
                var writeRequest = new FileWriteRequest
                {
                    OriginalFilePath = _trackFilePath,
                    OpenedFileLastModifiedUtc = fileInfo.LastWriteTimeUtc,
                    OpenedFileSizeBytes = fileInfo.Length,
                    Metadata = metadata,
                    DestinationFolderPath = null,
                    RenameFile = false,
                    TagSeparator = settings.TagSeparator,
                    InvalidCharStrategy = settings.InvalidCharStrategy
                };

                var writeResult = await _fileWriteService.SaveAndMoveAsync(writeRequest);
                if (writeResult.Status != FileWriteStatus.Success)
                {
                    IsPreviewBannerError = true;
                    PreviewStatusBanner = writeResult.ErrorMessage ?? $"Could not save lyrics ({writeResult.Status}).";
                    HasPreviewStatusBanner = true;
                    return;
                }
            }

            if (!string.IsNullOrWhiteSpace(_trackFilePath))
            {
                HomeViewModel.PendingSelectedFilePath = _trackFilePath;
            }

            await NavigateToHomeAsync();
        }
        catch (Exception ex)
        {
            IsPreviewBannerError = true;
            PreviewStatusBanner = $"Save failed: {ex.Message}";
            HasPreviewStatusBanner = true;
        }
        finally
        {
            IsSaving = false;
        }
    }

    private void SetOffsetInternal(int newOffsetMs, bool updateSlider, bool updateCustomText)
    {
        _suppressOffsetSync = true;
        try
        {
            OffsetMs = newOffsetMs;

            if (updateSlider)
            {
                SliderValue = Math.Clamp(newOffsetMs, SliderMinMs, SliderMaxMs);
            }

            if (updateCustomText)
            {
                CustomOffsetText = newOffsetMs > 0
                    ? $"+{newOffsetMs}"
                    : newOffsetMs.ToString(CultureInfo.InvariantCulture);
            }

            foreach (var line in Lines)
            {
                line.UpdateForOffset(newOffsetMs);
            }

            UpdateTargetLineSummary();
            OnPropertyChanged(nameof(FormattedOffsetDirection));
            OnPropertyChanged(nameof(IsOffsetBeyondSliderRange));
            OnPropertyChanged(nameof(TotalEffectiveOffsetMs));
            OnPropertyChanged(nameof(HasUnsavedSyncChanges));
            UpdateActiveLine(_audioPlayback.Position, allowAutoScroll: !IsAutoScrollPaused);
        }
        finally
        {
            _suppressOffsetSync = false;
        }
    }

    private void SetTargetLineIndex(int index)
    {
        TargetLineIndex = index;
        for (int i = 0; i < Lines.Count; i++)
        {
            Lines[i].IsTargetLine = (i == index);
        }
        UpdateTargetLineSummary();
    }

    private void UpdateTargetLineSummary()
    {
        if (TargetLineIndex >= 0 && TargetLineIndex < Lines.Count)
        {
            var line = Lines[TargetLineIndex];
            TargetLineSummary = $"Target: Line {line.LineNumber} @ {line.FormattedTimestamp}";
        }
        else
        {
            TargetLineSummary = "No synced lines";
        }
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
        OnPropertyChanged(nameof(PlayPauseGlyph));

        var dur = _audioPlayback.Duration;
        PlaybackDurationSeconds = dur.TotalSeconds > 0 ? dur.TotalSeconds : 1;
        FormattedDuration = $"{(int)dur.TotalMinutes:D2}:{dur.Seconds:D2}";
        UpdatePositionDisplay(_audioPlayback.Position);
    }

    private void UpdatePositionDisplay(TimeSpan pos)
    {
        if (!_isSeekingFromUser)
        {
            PlaybackPositionSeconds = pos.TotalSeconds;
        }
        FormattedPosition = SyncLyricLineItem.FormatDisplayTimestamp(pos);
    }

    private void UpdateActiveLine(TimeSpan pos, bool allowAutoScroll)
    {
        if (Lines.Count == 0)
            return;

        int newActive = _lrcParser.GetActiveLineIndex(_baseDocument, pos, OffsetMs);
        bool changed = newActive != ActiveLineIndex;
        ActiveLineIndex = newActive;

        for (int i = 0; i < Lines.Count; i++)
        {
            var state = i < newActive
                ? LyricLineVisualState.Past
                : i == newActive
                    ? LyricLineVisualState.Active
                    : LyricLineVisualState.Upcoming;

            if (Lines[i].VisualState != state)
                Lines[i].VisualState = state;
        }

        OnPropertyChanged(nameof(ShowBackToCurrentLine));

        if (changed && allowAutoScroll && !IsAutoScrollPaused && newActive >= 0)
        {
            ScrollToActiveLineRequested?.Invoke(this, newActive);
        }
    }

    private void OnAudioPositionChanged(object? sender, TimeSpan pos)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            UpdatePositionDisplay(pos);
            UpdateActiveLine(pos, allowAutoScroll: true);
        });
    }

    private void OnAudioPlaybackStateChanged(object? sender, bool playing)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            IsPlaying = playing;
            OnPropertyChanged(nameof(PlayPauseGlyph));
        });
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

    private async Task NavigateToHomeAsync()
    {
        if (NavigateHomeRequested != null)
        {
            NavigateHomeRequested.Invoke(this, EventArgs.Empty);
            return;
        }

        if (Shell.Current != null)
        {
            await Shell.Current.GoToAsync("//MainPage");
        }
    }

    private static string FormatSignedMs(int ms) => ms >= 0 ? $"+{ms} ms" : $"{ms} ms";
}
