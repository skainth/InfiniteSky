namespace InfiniteSky.Core.Models;

public class EmbeddedArtData
{
    public byte[] Bytes { get; set; } = Array.Empty<byte>();
    public string MimeType { get; set; } = "image/jpeg";
    public int Width { get; set; }
    public int Height { get; set; }
    public long SizeBytes => Bytes.LongLength;
}

public class TrackMetadata
{
    public string Title { get; set; } = string.Empty;
    public List<string> Artists { get; set; } = new();
    public string Album { get; set; } = string.Empty;
    public List<string> AlbumArtists { get; set; } = new();
    public int? Year { get; set; }
    public int? TrackNumber { get; set; }
    public int? TrackTotal { get; set; }
    public List<string> Genres { get; set; } = new();
    public string Lyricist { get; set; } = string.Empty;
    public string Composer { get; set; } = string.Empty;
    public string Comments { get; set; } = string.Empty;

    public string? Lyrics { get; set; }
    public bool IsSyncedLyrics { get; set; }
    public string LyricsLanguageCode { get; set; } = "eng";
    public int ExistingLyricTagCount { get; set; }

    public EmbeddedArtData? AlbumArt { get; set; }
    public bool RemoveAlbumArt { get; set; }

    // Standard recording IDs preserved/written so future edits skip fingerprinting
    public string? MusicBrainzRecordingId { get; set; }
    public string? AcoustId { get; set; }
    public string? Isrc { get; set; }

    public AudioTechDetails TechDetails { get; set; } = new();

    public TrackMetadata Clone()
    {
        return new TrackMetadata
        {
            Title = Title,
            Artists = new List<string>(Artists),
            Album = Album,
            AlbumArtists = new List<string>(AlbumArtists),
            Year = Year,
            TrackNumber = TrackNumber,
            TrackTotal = TrackTotal,
            Genres = new List<string>(Genres),
            Lyricist = Lyricist,
            Composer = Composer,
            Comments = Comments,
            Lyrics = Lyrics,
            IsSyncedLyrics = IsSyncedLyrics,
            LyricsLanguageCode = LyricsLanguageCode,
            ExistingLyricTagCount = ExistingLyricTagCount,
            AlbumArt = AlbumArt == null ? null : new EmbeddedArtData
            {
                Bytes = AlbumArt.Bytes.ToArray(),
                MimeType = AlbumArt.MimeType,
                Width = AlbumArt.Width,
                Height = AlbumArt.Height
            },
            RemoveAlbumArt = RemoveAlbumArt,
            MusicBrainzRecordingId = MusicBrainzRecordingId,
            AcoustId = AcoustId,
            Isrc = Isrc,
            TechDetails = TechDetails.Clone()
        };
    }
}

public class AudioTechDetails
{
    public AudioFormat Format { get; set; }
    public string FormatLabel { get; set; } = string.Empty;
    public string TagStandard { get; set; } = string.Empty;
    public int BitrateKbps { get; set; }
    public int SampleRateHz { get; set; }
    public int? BitDepth { get; set; }
    public int Channels { get; set; }
    public TimeSpan Duration { get; set; }
    public string EncoderInfo { get; set; } = string.Empty;
    public long FileSizeBytes { get; set; }
    public DateTime LastModifiedUtc { get; set; }

    public string ChannelsLabel => Channels switch
    {
        1 => "Mono",
        2 => "Stereo",
        > 2 => $"{Channels} ch",
        _ => "Unknown"
    };

    public AudioTechDetails Clone() => (AudioTechDetails)MemberwiseClone();
}
