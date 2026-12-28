using System.ComponentModel;

namespace InfiniteSky.Core.Models;

public enum AudioFormat
{
    Unknown = 0,
    Mp3 = 1,
    Flac = 2
}

public enum TrackSortOrder
{
    DateAddedNewest = 0,
    DateAddedOldest = 1,
    FileNameAsc = 2,
    TitleAsc = 3,
    ArtistAsc = 4,
    DateModifiedNewest = 5
}

public enum LyricsFilter
{
    All = 0,
    WithLyrics = 1,
    WithoutLyrics = 2
}

public enum LibraryHealthFilter
{
    All = 0,
    NeedsTags = 1,
    NoArt = 2,
    NoLyrics = 3,
    UnsyncedLyrics = 4
}

public class TrackItem : INotifyPropertyChanged
{
    private string? _thumbnailPath;
    private string _searchMatchedFolderLabel = string.Empty;
    private AudioQualityStatus _qualityStatus = AudioQualityStatus.Unknown;
    private double _qualityCutoffKhz;
    private double _qualityNyquistKhz = 22.05;
    private int _qualityConfidence;
    private string _qualityProbableSource = string.Empty;
    private string _qualityReason = string.Empty;
    private string _qualityTags = string.Empty;
    private string _qualitySpectrumCsv = string.Empty;
    private DateTime? _qualityAnalyzedUtc;

    public event PropertyChangedEventHandler? PropertyChanged;

    public long Id { get; set; }
    public string FilePath { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public string FolderPath { get; set; } = string.Empty;
    public string SourceFolderPath { get; set; } = string.Empty;
    public AudioFormat Format { get; set; }
    public long FileSizeBytes { get; set; }
    public DateTime LastModifiedUtc { get; set; }
    public DateTime DateAddedUtc { get; set; }

    // Cached summary fields from embedded tags for fast search/display
    public string Title { get; set; } = string.Empty;
    public string Artists { get; set; } = string.Empty;
    public string Album { get; set; } = string.Empty;
    public string Genre { get; set; } = string.Empty;
    public int BitrateKbps { get; set; }
    public double DurationSeconds { get; set; }
    public bool HasEmbeddedArt { get; set; }
    public bool HasLyrics { get; set; }
    public bool HasSyncedLyrics { get; set; }
    public string? MusicBrainzRecordingId { get; set; }
    public string? AcoustId { get; set; }

    // Spectral audio quality analysis (persisted in SQLite)
    public AudioQualityStatus QualityStatus
    {
        get => _qualityStatus;
        set
        {
            if (_qualityStatus == value) return;
            _qualityStatus = value;
            NotifyQualityChanged();
        }
    }

    public double QualityCutoffKhz
    {
        get => _qualityCutoffKhz;
        set
        {
            if (Math.Abs(_qualityCutoffKhz - value) < 0.01) return;
            _qualityCutoffKhz = value;
            NotifyQualityChanged();
        }
    }

    public double QualityNyquistKhz
    {
        get => _qualityNyquistKhz;
        set { _qualityNyquistKhz = value; OnPropertyChanged(nameof(QualityNyquistKhz)); }
    }

    public int QualityConfidence
    {
        get => _qualityConfidence;
        set { _qualityConfidence = value; OnPropertyChanged(nameof(QualityConfidence)); }
    }

    public string QualityProbableSource
    {
        get => _qualityProbableSource;
        set { _qualityProbableSource = value; OnPropertyChanged(nameof(QualityProbableSource)); }
    }

    public string QualityReason
    {
        get => _qualityReason;
        set { _qualityReason = value; OnPropertyChanged(nameof(QualityReason)); }
    }

    public string QualityTags
    {
        get => _qualityTags;
        set { _qualityTags = value; OnPropertyChanged(nameof(QualityTags)); }
    }

    public string QualitySpectrumCsv
    {
        get => _qualitySpectrumCsv;
        set { _qualitySpectrumCsv = value; OnPropertyChanged(nameof(QualitySpectrumCsv)); }
    }

    public DateTime? QualityAnalyzedUtc
    {
        get => _qualityAnalyzedUtc;
        set { _qualityAnalyzedUtc = value; OnPropertyChanged(nameof(QualityAnalyzedUtc)); }
    }

    // Runtime UI state (not persisted)
    public bool IsFolderAccessible { get; set; } = true;
    public bool IsReadOnly { get; set; }

    public string? ThumbnailPath
    {
        get => _thumbnailPath;
        set
        {
            if (string.Equals(_thumbnailPath, value, StringComparison.Ordinal))
                return;
            _thumbnailPath = value;
            OnPropertyChanged(nameof(ThumbnailPath));
            OnPropertyChanged(nameof(HasThumbnail));
        }
    }

    public bool HasThumbnail => !string.IsNullOrWhiteSpace(_thumbnailPath);

    /// <summary>
    /// Relative folder label populated only when a track matched an active search query via its folder path.
    /// </summary>
    public string SearchMatchedFolderLabel
    {
        get => _searchMatchedFolderLabel;
        set
        {
            var next = value ?? string.Empty;
            if (string.Equals(_searchMatchedFolderLabel, next, StringComparison.Ordinal))
                return;
            _searchMatchedFolderLabel = next;
            OnPropertyChanged(nameof(SearchMatchedFolderLabel));
            OnPropertyChanged(nameof(HasSearchMatchedFolderLabel));
        }
    }

    public bool HasSearchMatchedFolderLabel => !string.IsNullOrWhiteSpace(_searchMatchedFolderLabel);

    public bool NeedsTagging => string.IsNullOrWhiteSpace(Title) || string.IsNullOrWhiteSpace(Artists);
    public bool HasRegularLyricsOnly => HasLyrics && !HasSyncedLyrics;
    public bool HasQualityResult => QualityStatus != AudioQualityStatus.Unknown;

    public bool IsQualityFail => QualityStatus == AudioQualityStatus.Fail;

    public string QualityBadgeText => QualityStatus switch
    {
        AudioQualityStatus.Pass => $"✓ {QualityCutoffKhz:F1}k",
        AudioQualityStatus.Warn => $"⚠ {QualityCutoffKhz:F1}k",
        AudioQualityStatus.Fail => $"✕ {QualityCutoffKhz:F1}k",
        _ => string.Empty
    };

    public string QualityStatusIcon => QualityStatus switch
    {
        AudioQualityStatus.Pass => "✓",
        AudioQualityStatus.Warn => "⚠",
        AudioQualityStatus.Fail => "✕",
        _ => ""
    };

    public AudioQualityResult? ToQualityResult()
    {
        if (QualityStatus == AudioQualityStatus.Unknown)
            return null;

        return new AudioQualityResult
        {
            Status = QualityStatus,
            CutoffKhz = QualityCutoffKhz,
            NyquistKhz = QualityNyquistKhz > 0 ? QualityNyquistKhz : 22.05,
            ConfidencePercent = QualityConfidence,
            ProbableSource = QualityProbableSource,
            Reason = QualityReason,
            DiagnosticTags = AudioQualityResult.ParseTags(QualityTags),
            SpectrumDb = AudioQualityResult.ParseSpectrumCsv(QualitySpectrumCsv),
            AnalyzedAtUtc = QualityAnalyzedUtc ?? DateTime.UtcNow
        };
    }

    public void ApplyQualityResult(AudioQualityResult? result)
    {
        if (result == null)
        {
            QualityStatus = AudioQualityStatus.Unknown;
            QualityCutoffKhz = 0;
            QualityNyquistKhz = 22.05;
            QualityConfidence = 0;
            QualityProbableSource = string.Empty;
            QualityReason = string.Empty;
            QualityTags = string.Empty;
            QualitySpectrumCsv = string.Empty;
            QualityAnalyzedUtc = null;
            return;
        }

        QualityNyquistKhz = result.NyquistKhz;
        QualityConfidence = result.ConfidencePercent;
        QualityProbableSource = result.ProbableSource;
        QualityReason = result.Reason;
        QualityTags = result.SerializeTags();
        QualitySpectrumCsv = result.SerializeSpectrumCsv();
        QualityAnalyzedUtc = result.AnalyzedAtUtc;
        QualityCutoffKhz = result.CutoffKhz;
        QualityStatus = result.Status;
    }

    private void NotifyQualityChanged()
    {
        OnPropertyChanged(nameof(QualityStatus));
        OnPropertyChanged(nameof(QualityCutoffKhz));
        OnPropertyChanged(nameof(HasQualityResult));
        OnPropertyChanged(nameof(IsQualityFail));
        OnPropertyChanged(nameof(QualityBadgeText));
        OnPropertyChanged(nameof(QualityStatusIcon));
    }

    private void OnPropertyChanged(string propertyName) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
