using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Models;
using InfiniteSky.Core.Services.Providers;

namespace InfiniteSky.App.ViewModels;

public partial class TrackCandidateDisplayItem : ObservableObject
{
    public TrackMatchCandidate Candidate { get; }
    public string Title => Candidate.Title;
    public string ArtistsDisplay => Candidate.ArtistsDisplay;
    public string AlbumYearDisplay => Candidate.Year.HasValue
        ? (string.IsNullOrWhiteSpace(Candidate.Album) ? $"({Candidate.Year})" : $"{Candidate.Album} ({Candidate.Year})")
        : Candidate.Album;

    public string MatchBadgeText => Candidate.ConfidenceScore > 0
        ? $"{(int)Math.Round(Candidate.ConfidenceScore * 100)}% • {Candidate.MatchSource}"
        : Candidate.MatchSource;
    public bool HasMatchBadge => !string.IsNullOrWhiteSpace(MatchBadgeText);

    public string AlbumArtistDisplay => Candidate.AlbumArtists.Count > 0 ? string.Join(", ", Candidate.AlbumArtists) : string.Empty;
    public bool HasAlbumArtist => !string.IsNullOrWhiteSpace(AlbumArtistDisplay);

    public string TrackNumberDisplay => Candidate.TrackNumber.HasValue
        ? (Candidate.TrackTotal.HasValue ? $"{Candidate.TrackNumber}/{Candidate.TrackTotal}" : Candidate.TrackNumber.Value.ToString())
        : string.Empty;
    public bool HasTrackNumber => !string.IsNullOrWhiteSpace(TrackNumberDisplay);

    public string GenresDisplay => Candidate.Genres.Count > 0 ? string.Join(", ", Candidate.Genres) : string.Empty;
    public bool HasGenres => !string.IsNullOrWhiteSpace(GenresDisplay);

    public string ComposerDisplay => Candidate.Composer?.Trim() ?? string.Empty;
    public bool HasComposer => !string.IsNullOrWhiteSpace(ComposerDisplay);

    public string LyricistDisplay => Candidate.Lyricist?.Trim() ?? string.Empty;
    public bool HasLyricist => !string.IsNullOrWhiteSpace(LyricistDisplay);

    public string IsrcDisplay => Candidate.Isrc?.Trim() ?? string.Empty;
    public bool HasIsrc => !string.IsNullOrWhiteSpace(IsrcDisplay);

    public bool HasExtraMetadata => HasAlbumArtist || HasTrackNumber || HasGenres || HasComposer || HasLyricist || HasIsrc;

    public string DurationComparisonText { get; }
    public bool HasDurationMismatch { get; }
    public Color DurationTextColor => HasDurationMismatch ? Color.FromArgb("#D97706") : Color.FromArgb("#16A34A");

    [ObservableProperty] private bool _isSelected;

    public TrackCandidateDisplayItem(TrackMatchCandidate candidate, double localDurationSeconds)
    {
        Candidate = candidate;
        if (candidate.DurationSeconds.HasValue && localDurationSeconds > 0)
        {
            var delta = candidate.DurationSeconds.Value - localDurationSeconds;
            var absDelta = Math.Abs(delta);
            var ts = TimeSpan.FromSeconds(candidate.DurationSeconds.Value);
            var durText = $"{ts.Minutes:D2}:{ts.Seconds:D2}";
            HasDurationMismatch = absDelta > 5.0;
            DurationComparisonText = HasDurationMismatch
                ? $"⚠ {durText} ({(delta >= 0 ? "+" : "")}{(int)Math.Round(delta)}s duration mismatch)"
                : $"{durText} ✓";
        }
        else if (candidate.DurationSeconds.HasValue)
        {
            var ts = TimeSpan.FromSeconds(candidate.DurationSeconds.Value);
            DurationComparisonText = $"{ts.Minutes:D2}:{ts.Seconds:D2}";
        }
        else
        {
            DurationComparisonText = "Duration unknown";
        }
    }
}

public partial class TrackIdentificationViewModel : ObservableObject, IQueryAttributable
{
    private readonly IFingerprintService _fingerprintService;
    private readonly IReadOnlyList<IMetadataProvider> _metadataProviders;
    private readonly ITagService _tagService;
    private readonly IAudioPlaybackService _playbackService;
    private readonly ISecureKeyStore _keyStore;

    private CancellationTokenSource? _cts;
    private double _localDurationSeconds;
    private Action<TrackMatchCandidate>? _onCandidateSelected;

    public IAudioPlaybackService PlaybackService => _playbackService;

    public ObservableCollection<TrackCandidateDisplayItem> Candidates { get; } = new();

    [ObservableProperty] private string _filePath = string.Empty;
    [ObservableProperty] private string _fileName = string.Empty;
    [ObservableProperty] private string _localDurationText = "00:00";

    // State flags: A = Progress, B = Candidate Picker, C = Manual Search
    [ObservableProperty] private bool _isStateA = true;
    [ObservableProperty] private bool _isStateB;
    [ObservableProperty] private bool _isStateC;

    [ObservableProperty] private string _progressTitle = "Generating audio fingerprint…";
    [ObservableProperty] private string _progressSubtitle = "Querying AcoustID & MusicBrainz";
    [ObservableProperty] private string _acoustIdNotice = string.Empty;
    [ObservableProperty] private bool _hasAcoustIdNotice;
    [ObservableProperty] private string _matchedViaSummary = string.Empty;
    [ObservableProperty] private TrackCandidateDisplayItem? _selectedCandidate;

    // State C manual search inputs
    [ObservableProperty] private string _manualTitle = string.Empty;
    [ObservableProperty] private string _manualArtist = string.Empty;
    [ObservableProperty] private string _manualAlbum = string.Empty;
    [ObservableProperty] private bool _isSearchingManual;
    [ObservableProperty] private string _manualSearchStatus = string.Empty;
    [ObservableProperty] private bool _isEnrichingCandidate;
    [ObservableProperty] private string _errorBannerText = string.Empty;
    [ObservableProperty] private bool _hasErrorBanner;

    public TrackIdentificationViewModel(
        IFingerprintService fingerprintService,
        IEnumerable<IMetadataProvider> metadataProviders,
        ITagService tagService,
        IAudioPlaybackService playbackService,
        ISecureKeyStore keyStore)
    {
        _fingerprintService = fingerprintService;
        _metadataProviders = metadataProviders.ToList();
        _tagService = tagService;
        _playbackService = playbackService;
        _keyStore = keyStore;
    }

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        _onCandidateSelected = query.TryGetValue("OnCandidateSelected", out var cbObj) &&
                               cbObj is Action<TrackMatchCandidate> callback
            ? callback
            : null;

        if (query.TryGetValue("FilePath", out var pathObj) && pathObj is string path && !string.IsNullOrWhiteSpace(path))
        {
            _ = StartIdentificationAsync(path);
        }
    }

    public async Task StartIdentificationAsync(string path)
    {
        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;

        FilePath = path;
        FileName = Path.GetFileName(path);
        ErrorBannerText = string.Empty;
        HasErrorBanner = false;
        ManualSearchStatus = string.Empty;
        SetState(stateA: true, stateB: false, stateC: false);

        TrackMetadata? existing = null;
        try
        {
            existing = await _tagService.ReadMetadataAsync(path, ct);
            _localDurationSeconds = existing.TechDetails.Duration.TotalSeconds;
            var ts = existing.TechDetails.Duration;
            LocalDurationText = $"{ts.Minutes:D2}:{ts.Seconds:D2}";

            ManualTitle = !string.IsNullOrWhiteSpace(existing.Title)
                ? existing.Title
                : Path.GetFileNameWithoutExtension(path);
            ManualArtist = existing.Artists.Count > 0 ? existing.Artists[0] : string.Empty;
            ManualAlbum = existing.Album;
        }
        catch
        {
            ManualTitle = Path.GetFileNameWithoutExtension(path);
        }

        await _playbackService.LoadAsync(path, existing?.TechDetails.Duration, ct);

        var hasAcoustIdKey = await _keyStore.HasKeyAsync("acoustid");
        if (!hasAcoustIdKey)
        {
            HasAcoustIdNotice = true;
            AcoustIdNotice = "AcoustID API key is not set — skipping audio fingerprint and searching by existing tags. Add a free key in Sources & API Keys for acoustic matching.";
        }
        else
        {
            HasAcoustIdNotice = false;
            AcoustIdNotice = string.Empty;
        }

        var found = new List<TrackMatchCandidate>();
        var diagnosticErrors = new List<string>();

        // Step 1: Audio Fingerprint lookup
        if (hasAcoustIdKey && _fingerprintService.IsSupported && _metadataProviders.Count > 0)
        {
            ProgressTitle = "Generating audio fingerprint…";
            ProgressSubtitle = "Querying AcoustID & MusicBrainz";

            try
            {
                var fp = await _fingerprintService.GenerateFingerprintAsync(path, ct: ct);
                if (fp != null && !ct.IsCancellationRequested)
                {
                    foreach (var provider in _metadataProviders)
                    {
                        var matches = await provider.LookupByFingerprintAsync(fp, ct);
                        found.AddRange(matches);
                        CollectProviderError(provider, diagnosticErrors);
                    }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                diagnosticErrors.Add(FormatFriendlyNetworkError("AcoustID", ex));
            }
        }

        // Step 2: Auto-fallback to tag search
        if (found.Count == 0 && !ct.IsCancellationRequested && _metadataProviders.Count > 0)
        {
            ProgressTitle = hasAcoustIdKey
                ? "No fingerprint match — searching using existing tags…"
                : "Searching online using existing tags…";
            ProgressSubtitle = $"{ManualTitle} {(string.IsNullOrWhiteSpace(ManualArtist) ? "" : "— " + ManualArtist)}";

            try
            {
                foreach (var provider in _metadataProviders)
                {
                    var matches = await provider.SearchAsync(ManualTitle, ManualArtist, ManualAlbum, ct);
                    found.AddRange(matches);
                    CollectProviderError(provider, diagnosticErrors);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                diagnosticErrors.Add(FormatFriendlyNetworkError("MusicBrainz", ex));
            }
        }

        if (ct.IsCancellationRequested)
            return;

        if (diagnosticErrors.Count > 0)
        {
            ErrorBannerText = string.Join(" ", diagnosticErrors.Distinct(StringComparer.OrdinalIgnoreCase));
            HasErrorBanner = true;
        }

        if (found.Count > 0)
        {
            PopulateCandidates(found);
            SetState(stateA: false, stateB: true, stateC: false);
        }
        else
        {
            ManualSearchStatus = diagnosticErrors.Count > 0
                ? string.Join(" ", diagnosticErrors.Distinct(StringComparer.OrdinalIgnoreCase))
                : "No automatic matches found. Edit the query below to search manually.";
            SetState(stateA: false, stateB: false, stateC: true);
        }
    }

    private void PopulateCandidates(List<TrackMatchCandidate> matches)
    {
        Candidates.Clear();
        var ordered = matches
            .OrderByDescending(m => m.ConfidenceScore)
            .ToList();

        foreach (var match in ordered)
        {
            Candidates.Add(new TrackCandidateDisplayItem(match, _localDurationSeconds));
        }

        if (Candidates.Count > 0)
        {
            SelectCandidate(Candidates[0]);
            var top = ordered[0];
            var pct = top.ConfidenceScore > 0 ? $" ({(int)Math.Round(top.ConfidenceScore * 100)}%)" : string.Empty;
            MatchedViaSummary = $"Matched via: {top.MatchSource}{pct}";
        }
    }

    [RelayCommand]
    private void SelectCandidate(TrackCandidateDisplayItem? item)
    {
        if (item == null) return;
        foreach (var c in Candidates)
            c.IsSelected = ReferenceEquals(c, item);
        SelectedCandidate = item;
    }

    [RelayCommand]
    private void SkipToManualSearch()
    {
        _cts?.Cancel();
        SetState(stateA: false, stateB: false, stateC: true);
    }

    [RelayCommand]
    private async Task RunManualSearchAsync()
    {
        if (string.IsNullOrWhiteSpace(ManualTitle) && string.IsNullOrWhiteSpace(ManualArtist))
        {
            ManualSearchStatus = "Enter at least a title or artist to search.";
            return;
        }

        IsSearchingManual = true;
        ManualSearchStatus = "Searching…";
        try
        {
            var found = new List<TrackMatchCandidate>();
            var errors = new List<string>();
            foreach (var provider in _metadataProviders)
            {
                try
                {
                    var matches = await provider.SearchAsync(
                        string.IsNullOrWhiteSpace(ManualTitle) ? null : ManualTitle.Trim(),
                        string.IsNullOrWhiteSpace(ManualArtist) ? null : ManualArtist.Trim(),
                        string.IsNullOrWhiteSpace(ManualAlbum) ? null : ManualAlbum.Trim());
                    found.AddRange(matches);
                    CollectProviderError(provider, errors);
                }
                catch (Exception ex)
                {
                    errors.Add(FormatFriendlyNetworkError(provider.DisplayName, ex));
                }
            }

            if (found.Count > 0)
            {
                PopulateCandidates(found);
                SetState(stateA: false, stateB: true, stateC: false);
                ManualSearchStatus = string.Empty;
            }
            else if (errors.Count > 0)
            {
                ManualSearchStatus = string.Join(" ", errors.Distinct(StringComparer.OrdinalIgnoreCase));
            }
            else
            {
                ManualSearchStatus = "No matches found. Try simplifying the title or artist.";
            }
        }
        finally
        {
            IsSearchingManual = false;
        }
    }

    [RelayCommand]
    private async Task LoadSelectedMetadataAsync()
    {
        if (SelectedCandidate == null || IsEnrichingCandidate) return;

        IsEnrichingCandidate = true;
        try
        {
            var candidate = SelectedCandidate.Candidate;
            var primaryProvider = _metadataProviders.FirstOrDefault();
            if (primaryProvider != null)
            {
                try
                {
                    var enriched = await primaryProvider.EnrichCandidateAsync(candidate);
                    if (enriched != null)
                        candidate = enriched;
                }
                catch
                {
                    // Proceed with base candidate.
                }
            }

            // Desktop two-pane mode: apply directly into the right-hand inspector pane and pop back
            // without pushing a duplicate full-screen EditMetadataPage.
            if (_onCandidateSelected != null)
            {
                _onCandidateSelected.Invoke(candidate);
                await Shell.Current.GoToAsync("..");
                return;
            }

            // Android / full-screen flow: navigate to EditMetadataPage with selected candidate.
            await Shell.Current.GoToAsync("EditMetadataPage", new Dictionary<string, object>
            {
                ["FilePath"] = FilePath,
                ["Candidate"] = candidate
            });
        }
        finally
        {
            IsEnrichingCandidate = false;
        }
    }

    [RelayCommand]
    private Task SkipToManualEditAsync()
    {
        _cts?.Cancel();
        if (_onCandidateSelected != null)
        {
            return Shell.Current.GoToAsync("..");
        }

        return Shell.Current.GoToAsync("EditMetadataPage", new Dictionary<string, object>
        {
            ["FilePath"] = FilePath
        });
    }

    private static void CollectProviderError(IMetadataProvider provider, List<string> errors)
    {
        if (provider is AcoustIdMetadataProvider acoust && !string.IsNullOrWhiteSpace(acoust.LastError))
            errors.Add(acoust.LastError);
        else if (provider is MusicBrainzMetadataProvider mb && !string.IsNullOrWhiteSpace(mb.LastError))
            errors.Add(mb.LastError);
    }

    private static string FormatFriendlyNetworkError(string providerName, Exception ex)
    {
        if (ex is TaskCanceledException or TimeoutException)
            return $"{providerName} timed out — check your internet connection and retry.";
        if (ex is HttpRequestException)
            return $"Couldn't reach {providerName} — check your internet connection.";
        return $"{providerName} error: {ex.Message}";
    }

    [RelayCommand]
    private Task CancelAsync()
    {
        _cts?.Cancel();
        return Shell.Current.GoToAsync("..");
    }

    private void SetState(bool stateA, bool stateB, bool stateC)
    {
        IsStateA = stateA;
        IsStateB = stateB;
        IsStateC = stateC;
    }
}
