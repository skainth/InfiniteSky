namespace InfiniteSky.Core.Models;

public class AlbumArtCandidate
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string ProviderName { get; set; } = string.Empty;
    public string ImageUrl { get; set; } = string.Empty;
    public string ThumbnailUrl { get; set; } = string.Empty;
    public int Width { get; set; }
    public int Height { get; set; }
    public long? FileSizeBytes { get; set; }
    public string Format { get; set; } = "JPG";
    public string MimeType { get; set; } = "image/jpeg";
    public int ProviderPriority { get; set; }
    public bool IsExistingEmbedded { get; set; }
    public bool IsLocalCustom { get; set; }
    public byte[]? LoadedBytes { get; set; }
    public bool NeedsAutoResize => (FileSizeBytes ?? LoadedBytes?.LongLength ?? 0) > 3 * 1024 * 1024;

    public string DimensionsBadge => Width > 0 && Height > 0 ? $"{Width} × {Height}" : "Unknown";
}

public class ImageResizeResult
{
    public byte[] Bytes { get; set; } = Array.Empty<byte>();
    public string MimeType { get; set; } = "image/jpeg";
    public int Width { get; set; }
    public int Height { get; set; }
    public bool WasResized { get; set; }
    public long OriginalSizeBytes { get; set; }
    public long FinalSizeBytes => Bytes.LongLength;
    public string? NoticeMessage { get; set; }
}

public class FingerprintResult
{
    public string Fingerprint { get; set; } = string.Empty;
    public double DurationSeconds { get; set; }
}

public class TrackMatchCandidate
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = string.Empty;
    public List<string> Artists { get; set; } = new();
    public string Album { get; set; } = string.Empty;
    public List<string> AlbumArtists { get; set; } = new();
    public int? Year { get; set; }
    public int? TrackNumber { get; set; }
    public int? TrackTotal { get; set; }
    public List<string> Genres { get; set; } = new();
    public string? Lyricist { get; set; }
    public string? Composer { get; set; }
    public double? DurationSeconds { get; set; }
    public double ConfidenceScore { get; set; }
    public string MatchSource { get; set; } = string.Empty; // "Audio Fingerprint", "MusicBrainz", "Deezer", "iTunes", "Discogs", "Last.fm"
    public string ProviderId { get; set; } = string.Empty;
    public string? ProviderTrackId { get; set; }
    public string? CoverArtUrl { get; set; }
    public string? MusicBrainzRecordingId { get; set; }
    public string? MusicBrainzReleaseId { get; set; }
    public string? MusicBrainzReleaseGroupId { get; set; }
    public string? AcoustId { get; set; }
    public string? Isrc { get; set; }

    public string ArtistsDisplay => string.Join(", ", Artists);
}
