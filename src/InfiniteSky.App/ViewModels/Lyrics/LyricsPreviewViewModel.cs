using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Models;

namespace InfiniteSky.App.ViewModels.Lyrics;

/// <summary>
/// ViewModel for the Lyrics Preview Modal (Screen 5 modal overlay).
/// Supports active-line pill highlight, dimmed past lines, tap-to-seek,
/// manual-scroll pause with "Back to current line" chip, and handoff to Sync or Select.
/// </summary>
public partial class LyricsPreviewViewModel : ObservableObject
{
    private readonly ILrcParser _lrcParser;
    private readonly IAudioPlaybackService _audioPlayback;

    private LrcDocument _document = new();
    private LyricCandidate _candidate = new();
    private Action<LyricCandidate>? _onSelected;
    private Action<LyricCandidate>? _onAdjustSyncRequested;
    private Action<LyricCandidate, int>? _onAdjustSyncWithOffsetRequested;
    private bool _isSubscribed;
    private bool _isSeekingFromUser;
    private bool _autoPlayOnLoad;

    public event EventHandler<int>? ScrollToActiveLineRequested;
    public event EventHandler? CloseRequested;

    public LyricsPreviewViewModel(ILrcParser lrcParser, IAudioPlaybackService audioPlayback)
    {
        _lrcParser = lrcParser;
        _audioPlayback = audioPlayback;
    }

    public ObservableCollection<SyncLyricLineItem> Lines { get; } = new();

    [ObservableProperty]
    private string _headerTitle = "Preview";

    [ObservableProperty]
    private string _trackSubtitle = string.Empty;

    [ObservableProperty]
    private string _metadataBadgeText = string.Empty;

    [ObservableProperty]
    private bool _hasFoldedOffsetNotice;

    [ObservableProperty]
    private string _foldedOffsetNotice = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSuggestedOffset))]
    [NotifyPropertyChangedFor(nameof(IsSuggestedOffsetApplied))]
    [NotifyPropertyChangedFor(nameof(SuggestedOffsetBarText))]
    [NotifyPropertyChangedFor(nameof(SuggestedOffsetToggleText))]
    [NotifyPropertyChangedFor(nameof(SelectButtonText))]
    private int? _suggestedOffsetMs;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSuggestedOffsetApplied))]
    [NotifyPropertyChangedFor(nameof(SuggestedOffsetBarText))]
    [NotifyPropertyChangedFor(nameof(SuggestedOffsetToggleText))]
    [NotifyPropertyChangedFor(nameof(SelectButtonText))]
    private int _activePreviewOffsetMs;

    public bool HasSuggestedOffset => IsTimeSynced && SuggestedOffsetMs.HasValue && Math.Abs(SuggestedOffsetMs.Value) >= 500;
    public bool IsSuggestedOffsetApplied => HasSuggestedOffset && ActivePreviewOffsetMs != 0;

    public string SuggestedOffsetBarText
    {
        get
        {
            if (!HasSuggestedOffset) return string.Empty;
            var formatted = LyricCandidateItem.FormatCompactOffset(SuggestedOffsetMs!.Value);
            return IsSuggestedOffsetApplied
                ? $"⚡ Previewing suggested offset ({formatted}) — not saved yet"
                : $"Duration diff detected — suggested offset: {formatted}";
        }
    }

    public string SuggestedOffsetToggleText
    {
        get
        {
            if (!HasSuggestedOffset) return string.Empty;
            var formatted = LyricCandidateItem.FormatCompactOffset(SuggestedOffsetMs!.Value);
            return IsSuggestedOffsetApplied
                ? "↺ Reset (0s)"
                : $"⚡ Apply {formatted} Preview";
        }
    }

    public string SelectButtonText => IsSuggestedOffsetApplied
        ? $"Use ({LyricCandidateItem.FormatCompactOffset(ActivePreviewOffsetMs)})"
        : "Select This";

    [ObservableProperty]
    private string _copyStatusText = string.Empty;

    [ObservableProperty]
    private bool _isTimeSynced;

    [ObservableProperty]
    private string _plainLyricsText = string.Empty;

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
    private bool _isAutoScrollPaused;

    public bool ShowBackToCurrentLine => IsTimeSynced && IsAutoScrollPaused && ActiveLineIndex >= 0;

    public string PlayPauseGlyph => IsPlaying ? "⏸" : "▶";

    public void Initialize(LyricsPreviewRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        _candidate = request.Candidate;
        _onSelected = request.OnSelected;
        _onAdjustSyncRequested = request.OnAdjustSyncRequested;
        _onAdjustSyncWithOffsetRequested = request.OnAdjustSyncWithOffsetRequested;
        _autoPlayOnLoad = request.AutoPlay;

        IsTimeSynced = _candidate.IsTimeSynced && _lrcParser.IsTimeSynced(_candidate.Content);
        SuggestedOffsetMs = IsTimeSynced ? _candidate.SuggestedOffsetMs : null;
        ActivePreviewOffsetMs = IsTimeSynced && request.InitialOffsetMs.HasValue && request.InitialOffsetMs.Value != 0
            ? request.InitialOffsetMs.Value
            : 0;
        var typeLabel = IsTimeSynced ? "Time-Synced" : "Regular";
        var provider = string.IsNullOrWhiteSpace(_candidate.ProviderName) ? "Lyrics" : _candidate.ProviderName;
        HeaderTitle = $"{provider} • {typeLabel}";
        TrackSubtitle = string.IsNullOrWhiteSpace(_candidate.ArtistName)
            ? _candidate.TrackTitle
            : string.IsNullOrWhiteSpace(_candidate.TrackTitle)
                ? _candidate.ArtistName
                : $"{_candidate.TrackTitle} — {_candidate.ArtistName}";
        CopyStatusText = string.Empty;

        Lines.Clear();
        ActiveLineIndex = -1;
        IsAutoScrollPaused = false;

        int lineCount;
        if (IsTimeSynced)
        {
            _document = _lrcParser.Parse(_candidate.Content);
            PlainLyricsText = string.Empty;
            HasFoldedOffsetNotice = _document.HadOffsetHeader;
            FoldedOffsetNotice = _document.HadOffsetHeader
                ? $"Preview includes folded [offset:] header ({_document.FoldedOffsetMs:+#;-#;0} ms)."
                : string.Empty;

            foreach (var line in _document.Lines)
            {
                var item = new SyncLyricLineItem
                {
                    Index = line.Index,
                    BaseTimestamp = line.Timestamp,
                    Text = line.Text
                };
                item.UpdateForOffset(ActivePreviewOffsetMs);
                Lines.Add(item);
            }
            lineCount = Lines.Count;
        }
        else
        {
            _document = new LrcDocument();
            PlainLyricsText = _candidate.Content ?? string.Empty;
            HasFoldedOffsetNotice = false;
            FoldedOffsetNotice = string.Empty;
            lineCount = PlainLyricsText.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Length;
        }

        var parts = new List<string> { $"{lineCount} lines" };
        if (_candidate.DurationSeconds.HasValue && _candidate.DurationSeconds.Value > 0)
        {
            var d = TimeSpan.FromSeconds(_candidate.DurationSeconds.Value);
            parts.Add($"{(int)d.TotalMinutes:D2}:{d.Seconds:D2}");
        }
        if (!string.IsNullOrWhiteSpace(_candidate.LanguageCode))
        {
            parts.Add(_candidate.LanguageCode.ToUpperInvariant());
        }
        MetadataBadgeText = string.Join(" • ", parts);

        if (!string.IsNullOrWhiteSpace(request.TrackFilePath) &&
            !string.Equals(_audioPlayback.CurrentFilePath, request.TrackFilePath, StringComparison.OrdinalIgnoreCase))
        {
            _ = EnsureTrackLoadedAsync(request.TrackFilePath);
        }
        else if (_autoPlayOnLoad && !_audioPlayback.IsPlaying && !string.IsNullOrWhiteSpace(_audioPlayback.CurrentFilePath))
        {
            _ = _audioPlayback.PlayAsync();
        }

        SyncPlaybackStateFromService();
        UpdateActiveLine(_audioPlayback.Position, allowAutoScroll: false);
    }

    private async Task EnsureTrackLoadedAsync(string filePath)
    {
        try
        {
            await _audioPlayback.LoadAsync(filePath);
            if (_autoPlayOnLoad && !_audioPlayback.IsPlaying)
            {
                await _audioPlayback.PlayAsync();
            }
            MainThread.BeginInvokeOnMainThread(SyncPlaybackStateFromService);
        }
        catch { }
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
        if (!IsTimeSynced || Lines.Count == 0) return;
        if (!IsAutoScrollPaused)
        {
            IsAutoScrollPaused = true;
            OnPropertyChanged(nameof(ShowBackToCurrentLine));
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
    private async Task CopyLyricsAsync()
    {
        if (string.IsNullOrWhiteSpace(_candidate.Content)) return;
        await Clipboard.Default.SetTextAsync(_candidate.Content);
        CopyStatusText = "✓ Copied";
    }

    [RelayCommand]
    private async Task SeekToLineAsync(SyncLyricLineItem? line)
    {
        if (line == null || !IsTimeSynced) return;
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

    [RelayCommand]
    private async Task ToggleSuggestedOffsetPreviewAsync()
    {
        if (!HasSuggestedOffset || !SuggestedOffsetMs.HasValue) return;

        ActivePreviewOffsetMs = ActivePreviewOffsetMs == 0 ? SuggestedOffsetMs.Value : 0;
        foreach (var line in Lines)
        {
            line.UpdateForOffset(ActivePreviewOffsetMs);
        }

        UpdateActiveLine(_audioPlayback.Position, allowAutoScroll: !IsAutoScrollPaused);
        if (ActivePreviewOffsetMs != 0 && !_audioPlayback.IsPlaying && !string.IsNullOrWhiteSpace(_audioPlayback.CurrentFilePath))
        {
            await _audioPlayback.PlayAsync();
        }
    }

    [RelayCommand]
    private void SelectThis()
    {
        var candidateToSelect = _candidate;
        if (IsTimeSynced && ActivePreviewOffsetMs != 0 && _document.Lines.Count > 0)
        {
            var shiftedDoc = _lrcParser.ApplyOffset(_document, ActivePreviewOffsetMs);
            var shiftedLrc = _lrcParser.Serialize(shiftedDoc);
            candidateToSelect = new LyricCandidate
            {
                Id = _candidate.Id,
                ProviderName = _candidate.ProviderName,
                AlsoFoundOn = new List<string>(_candidate.AlsoFoundOn),
                TrackTitle = _candidate.TrackTitle,
                ArtistName = _candidate.ArtistName,
                AlbumName = _candidate.AlbumName,
                DurationSeconds = _candidate.DurationSeconds,
                DurationDeltaSeconds = _candidate.DurationDeltaSeconds,
                SignedDurationDeltaSeconds = _candidate.SignedDurationDeltaSeconds,
                SuggestedOffsetMs = null,
                DurationBand = _candidate.DurationBand,
                IsTimeSynced = true,
                IsPartial = _candidate.IsPartial,
                Content = shiftedLrc,
                PlainContent = _candidate.PlainContent,
                LanguageCode = _candidate.LanguageCode,
                LyricistCredit = _candidate.LyricistCredit,
                ComposerCredit = _candidate.ComposerCredit,
                MatchScore = _candidate.MatchScore,
                ProviderPriority = _candidate.ProviderPriority,
                IsBestMatch = _candidate.IsBestMatch,
                IsExistingEmbedded = _candidate.IsExistingEmbedded,
                CachedAtUtc = _candidate.CachedAtUtc
            };
        }

        _onSelected?.Invoke(candidateToSelect);
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void AdjustSync()
    {
        if (!IsTimeSynced) return;
        if (_onAdjustSyncWithOffsetRequested != null)
        {
            _onAdjustSyncWithOffsetRequested.Invoke(_candidate, ActivePreviewOffsetMs);
        }
        else
        {
            _onAdjustSyncRequested?.Invoke(_candidate);
        }
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void Close()
    {
        CloseRequested?.Invoke(this, EventArgs.Empty);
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
        if (!IsTimeSynced || Lines.Count == 0)
            return;

        int newActive = _lrcParser.GetActiveLineIndex(_document, pos, previewOffsetMs: ActivePreviewOffsetMs);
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
}
