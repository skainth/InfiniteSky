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
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ThumbnailPath)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasThumbnail)));
        }
    }

    public bool HasThumbnail => !string.IsNullOrWhiteSpace(_thumbnailPath);
    public bool NeedsTagging => string.IsNullOrWhiteSpace(Title) || string.IsNullOrWhiteSpace(Artists);
    public bool HasRegularLyricsOnly => HasLyrics && !HasSyncedLyrics;
}
