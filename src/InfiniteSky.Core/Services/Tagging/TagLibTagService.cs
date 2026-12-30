using System.Text.RegularExpressions;
using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Models;
using TagLib;
using TagLib.Id3v2;
using TagLib.Ogg;
using File = System.IO.File;
using Tag = TagLib.Tag;

namespace InfiniteSky.Core.Services.Tagging;

/// <summary>
/// TagLibSharp-based metadata engine supporting MP3 (ID3v2.4 + UTF-8) and FLAC (Vorbis Comments +
/// METADATA_BLOCK_PICTURE), preserving all unmanaged tags and performing stale lyric frame cleanup.
/// </summary>
public sealed partial class TagLibTagService : ITagService
{
    private const string MusicBrainzUfidOwner = "http://musicbrainz.org";

    private static readonly ByteVector FrameTIT2 = ByteVector.FromString("TIT2", StringType.Latin1);
    private static readonly ByteVector FrameTPE1 = ByteVector.FromString("TPE1", StringType.Latin1);
    private static readonly ByteVector FrameTALB = ByteVector.FromString("TALB", StringType.Latin1);
    private static readonly ByteVector FrameTPE2 = ByteVector.FromString("TPE2", StringType.Latin1);
    private static readonly ByteVector FrameTDRC = ByteVector.FromString("TDRC", StringType.Latin1);
    private static readonly ByteVector FrameTYER = ByteVector.FromString("TYER", StringType.Latin1);
    private static readonly ByteVector FrameTDAT = ByteVector.FromString("TDAT", StringType.Latin1);
    private static readonly ByteVector FrameTRCK = ByteVector.FromString("TRCK", StringType.Latin1);
    private static readonly ByteVector FrameTCON = ByteVector.FromString("TCON", StringType.Latin1);
    private static readonly ByteVector FrameTEXT = ByteVector.FromString("TEXT", StringType.Latin1);
    private static readonly ByteVector FrameTCOM = ByteVector.FromString("TCOM", StringType.Latin1);
    private static readonly ByteVector FrameTSRC = ByteVector.FromString("TSRC", StringType.Latin1);
    private static readonly ByteVector FrameTSSE = ByteVector.FromString("TSSE", StringType.Latin1);
    private static readonly ByteVector FrameUSLT = ByteVector.FromString("USLT", StringType.Latin1);
    private static readonly ByteVector FrameSYLT = ByteVector.FromString("SYLT", StringType.Latin1);
    private static readonly ByteVector FrameCOMM = ByteVector.FromString("COMM", StringType.Latin1);
    private static readonly ByteVector FrameUFID = ByteVector.FromString("UFID", StringType.Latin1);

    private static readonly string[] SlashExceptions =
    {
        "AC/DC",
        "Au/Ra",
        "De/Vision",
        "Love/Hate",
        "Pop/Rock",
        "Hip-Hop/Rap",
        "R&B/Soul",
        "C/O",
        "I/O",
        "S/N",
        "A/B",
        "B/W",
        "N/A"
    };

    private static readonly Regex SlashExceptionsRegex = new(
        $@"(?<![\p{{L}}\p{{N}}])(?:{string.Join("|", SlashExceptions.OrderByDescending(s => s.Length).Select(Regex.Escape))})(?![\p{{L}}\p{{N}}])",
        RegexOptions.IgnoreCase | RegexOptions.Compiled,
        TimeSpan.FromMilliseconds(500));

    private static readonly string[] FlacLyricKeys = { "LYRICS", "UNSYNCEDLYRICS", "UNSYNCED LYRICS" };

    private readonly IImageResizeService _imageResizeService;

    static TagLibTagService()
    {
        // Enforce ID3v2.4 + UTF-8 globally for all MP3 tag writes (PRD Section 4 & Edge Case 10).
        TagLib.Id3v2.Tag.DefaultVersion = 4;
        TagLib.Id3v2.Tag.ForceDefaultVersion = true;
        TagLib.Id3v2.Tag.DefaultEncoding = StringType.UTF8;
        TagLib.Id3v2.Tag.ForceDefaultEncoding = true;
    }

    public TagLibTagService(IImageResizeService imageResizeService)
    {
        _imageResizeService = imageResizeService ?? throw new ArgumentNullException(nameof(imageResizeService));
    }

    [GeneratedRegex(@"\[\d{1,3}:\d{2}(?:[.:]\d{1,3})?\]", RegexOptions.Compiled, matchTimeoutMilliseconds: 500)]
    private static partial Regex LrcTimestampRegex();

    [GeneratedRegex(@"^\s*\[offset\s*:[^\]]*\]\s*(\r?\n)?", RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.Compiled, matchTimeoutMilliseconds: 500)]
    private static partial Regex LrcOffsetHeaderRegex();

    [GeneratedRegex(@"(?<!\d)(\d{4})(?!\d)", RegexOptions.Compiled, matchTimeoutMilliseconds: 500)]
    private static partial Regex FourDigitYearRegex();

    public TrackMetadata ReadMetadata(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            throw new ArgumentException("File path cannot be empty.", nameof(filePath));

        var fileInfo = new FileInfo(filePath);
        if (!fileInfo.Exists)
            throw new FileNotFoundException("Audio file not found.", filePath);

        using var tfile = TagLib.File.Create(filePath);
        var ext = fileInfo.Extension.ToLowerInvariant();
        var format = ext switch
        {
            ".mp3" => AudioFormat.Mp3,
            ".flac" => AudioFormat.Flac,
            _ => AudioFormat.Unknown
        };

        var metadata = new TrackMetadata
        {
            TechDetails = ReadTechDetails(tfile, fileInfo, format)
        };

        if (format == AudioFormat.Mp3)
        {
            ReadMp3Metadata(tfile, metadata);
        }
        else if (format == AudioFormat.Flac)
        {
            ReadFlacMetadata(tfile, metadata);
        }
        else
        {
            ReadGenericMetadata(tfile, metadata);
        }

        // Read embedded album art (APIC FrontCover for MP3 / METADATA_BLOCK_PICTURE for FLAC).
        metadata.AlbumArt = ReadEmbeddedArt(tfile.Tag);

        if (!string.IsNullOrWhiteSpace(metadata.Lyrics))
        {
            metadata.IsSyncedLyrics = LrcTimestampRegex().IsMatch(metadata.Lyrics);
        }

        return metadata;
    }

    public Task<TrackMetadata> ReadMetadataAsync(string filePath, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            return ReadMetadata(filePath);
        }, ct);
    }

    public void WriteMetadata(string filePath, TrackMetadata metadata, string tagSeparator = "/")
    {
        if (string.IsNullOrWhiteSpace(filePath))
            throw new ArgumentException("File path cannot be empty.", nameof(filePath));
        ArgumentNullException.ThrowIfNull(metadata);

        // Re-assert static defaults in case any other component modified them.
        TagLib.Id3v2.Tag.DefaultVersion = 4;
        TagLib.Id3v2.Tag.ForceDefaultVersion = true;
        TagLib.Id3v2.Tag.DefaultEncoding = StringType.UTF8;
        TagLib.Id3v2.Tag.ForceDefaultEncoding = true;

        using var tfile = TagLib.File.Create(filePath);
        var ext = Path.GetExtension(filePath).ToLowerInvariant();

        if (ext == ".mp3")
        {
            WriteMp3Metadata(tfile, metadata, tagSeparator);
        }
        else if (ext == ".flac")
        {
            WriteFlacMetadata(tfile, metadata);
        }
        else
        {
            throw new NotSupportedException($"Unsupported audio file format '{ext}'. Only .mp3 and .flac are supported.");
        }

        tfile.Save();
    }

    public bool VerifyAudioFileIntegrity(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return false;

        try
        {
            var info = new FileInfo(filePath);
            if (info.Length <= 0)
                return false;

            using var tfile = TagLib.File.Create(filePath, ReadStyle.Average);
            if (tfile.Properties is null)
                return false;

            return tfile.Properties.Duration > TimeSpan.Zero
                && tfile.Properties.AudioSampleRate > 0
                && tfile.Properties.AudioChannels > 0;
        }
        catch
        {
            return false;
        }
    }

    public List<string> ParseMultiValueField(string? rawValue)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(rawValue))
            return result;

        var placeholders = new List<(string Token, string Original)>();

        // Protect well-known slash-containing names (e.g., AC/DC, Pop/Rock) before splitting on '/'.
        var working = SlashExceptionsRegex.Replace(rawValue, match =>
        {
            var token = $"\uE000{placeholders.Count}\uE001";
            placeholders.Add((token, match.Value));
            return token;
        });

        var parts = working.Split(new[] { '/', ',', ';' }, StringSplitOptions.RemoveEmptyEntries);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var rawPart in parts)
        {
            var item = rawPart.Trim();
            foreach (var (token, original) in placeholders)
            {
                if (item.Contains(token, StringComparison.Ordinal))
                    item = item.Replace(token, original, StringComparison.Ordinal);
            }

            item = item.Trim();
            if (item.Length > 0 && seen.Add(item))
            {
                result.Add(item);
            }
        }

        return result;
    }

    public string FormatMultiValueField(IEnumerable<string> values, string separator = "/")
    {
        if (values is null)
            return string.Empty;

        var cleaned = values
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Select(v => v.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (cleaned.Count == 0)
            return string.Empty;

        var normalizedSeparator = separator switch
        {
            "/" => "/",
            "," => ", ",
            ";" => "; ",
            null or "" => "/",
            _ => separator
        };

        return string.Join(normalizedSeparator, cleaned);
    }

    // -------------------------------------------------------------------------
    // MP3 (ID3v2.4 + UTF-8) Read & Write
    // -------------------------------------------------------------------------

    private void ReadMp3Metadata(TagLib.File tfile, TrackMetadata metadata)
    {
        var id3v2 = tfile.GetTag(TagTypes.Id3v2, create: false) as TagLib.Id3v2.Tag;
        if (id3v2 is null)
        {
            ReadGenericMetadata(tfile, metadata);
            return;
        }

        metadata.Title = ReadTextFrameJoined(id3v2, FrameTIT2) ?? id3v2.Title ?? string.Empty;
        metadata.Artists = ParseMultiValueEntries(ReadTextFrameValues(id3v2, FrameTPE1));
        metadata.Album = ReadTextFrameJoined(id3v2, FrameTALB) ?? id3v2.Album ?? string.Empty;
        metadata.AlbumArtists = ParseMultiValueEntries(ReadTextFrameValues(id3v2, FrameTPE2));

        var rawDate = ReadTextFrameJoined(id3v2, FrameTDRC) ?? ReadTextFrameJoined(id3v2, FrameTYER);
        metadata.Year = ParseYear(rawDate) ?? (id3v2.Year > 0 ? (int)id3v2.Year : null);

        var rawTrack = ReadTextFrameJoined(id3v2, FrameTRCK);
        ParseTrackString(rawTrack, out var trackNum, out var trackTotal);
        metadata.TrackNumber = trackNum ?? (id3v2.Track > 0 ? (int)id3v2.Track : null);
        metadata.TrackTotal = trackTotal ?? (id3v2.TrackCount > 0 ? (int)id3v2.TrackCount : null);

        // Use id3v2.Genres so numeric ID3v1 genre codes like "(17)" resolve to "Rock".
        metadata.Genres = ParseMultiValueEntries(id3v2.Genres);
        metadata.Lyricist = ReadTextFrameJoined(id3v2, FrameTEXT) ?? string.Empty;
        metadata.Composer = ReadTextFrameJoined(id3v2, FrameTCOM) ?? string.Empty;
        metadata.Comments = ReadMp3UserComment(id3v2);

        // Count ALL existing lyric frames (USLT + SYLT) for stale-lyric replacement reporting.
        var usltFrames = id3v2.GetFrames<UnsynchronisedLyricsFrame>(FrameUSLT).ToList();
        var syltFrames = id3v2.GetFrames(FrameSYLT).ToList();
        metadata.ExistingLyricTagCount = usltFrames.Count + syltFrames.Count;

        var primaryUslt = usltFrames.FirstOrDefault(f => string.IsNullOrEmpty(f.Description) && !string.IsNullOrWhiteSpace(f.Text))
            ?? usltFrames.FirstOrDefault(f => !string.IsNullOrWhiteSpace(f.Text));

        if (primaryUslt is not null)
        {
            metadata.Lyrics = primaryUslt.Text;
            metadata.LyricsLanguageCode = NormalizeLanguageCode(primaryUslt.Language);
        }

        // MusicBrainz Recording ID (UFID http://musicbrainz.org or TXXX fallback)
        var ufid = id3v2.GetFrames<UniqueFileIdentifierFrame>(FrameUFID)
            .FirstOrDefault(f => string.Equals(f.Owner, MusicBrainzUfidOwner, StringComparison.OrdinalIgnoreCase));
        if (ufid?.Identifier is { Count: > 0 })
        {
            metadata.MusicBrainzRecordingId = ufid.Identifier.ToString(StringType.UTF8).Trim();
        }
        else
        {
            metadata.MusicBrainzRecordingId = ReadUserTextFrame(id3v2, "MusicBrainz Recording Id")
                ?? ReadUserTextFrame(id3v2, "MUSICBRAINZ_TRACKID")
                ?? (string.IsNullOrWhiteSpace(id3v2.MusicBrainzTrackId) ? null : id3v2.MusicBrainzTrackId.Trim());
        }

        // AcoustID (TXXX)
        metadata.AcoustId = ReadUserTextFrame(id3v2, "Acoustid Id")
            ?? ReadUserTextFrame(id3v2, "ACOUSTID_ID");

        // ISRC (TSRC)
        var isrc = ReadTextFrameJoined(id3v2, FrameTSRC);
        metadata.Isrc = string.IsNullOrWhiteSpace(isrc) ? null : isrc.Trim();
    }

    private void WriteMp3Metadata(TagLib.File tfile, TrackMetadata metadata, string tagSeparator)
    {
        var id3v2 = (TagLib.Id3v2.Tag)tfile.GetTag(TagTypes.Id3v2, create: true);
        id3v2.Version = 4;

        SetTextFrame(id3v2, FrameTIT2, metadata.Title);
        SetTextFrame(id3v2, FrameTPE1, FormatMultiValueField(metadata.Artists, tagSeparator));
        SetTextFrame(id3v2, FrameTALB, metadata.Album);
        SetTextFrame(id3v2, FrameTPE2, FormatMultiValueField(metadata.AlbumArtists, tagSeparator));

        // Year -> TDRC (and remove legacy ID3v2.3 TYER/TDAT frames on upgrade to v2.4).
        id3v2.RemoveFrames(FrameTYER);
        id3v2.RemoveFrames(FrameTDAT);
        SetTextFrame(id3v2, FrameTDRC, metadata.Year.HasValue && metadata.Year.Value > 0 ? metadata.Year.Value.ToString("D4") : null);

        // Track -> TRCK
        string? trackValue = null;
        if (metadata.TrackNumber.HasValue && metadata.TrackNumber.Value > 0)
        {
            trackValue = metadata.TrackTotal.HasValue && metadata.TrackTotal.Value > 0
                ? $"{metadata.TrackNumber.Value}/{metadata.TrackTotal.Value}"
                : metadata.TrackNumber.Value.ToString();
        }
        SetTextFrame(id3v2, FrameTRCK, trackValue);

        SetTextFrame(id3v2, FrameTCON, FormatMultiValueField(metadata.Genres, tagSeparator));
        SetTextFrame(id3v2, FrameTEXT, metadata.Lyricist);
        SetTextFrame(id3v2, FrameTCOM, metadata.Composer);

        // User comments: update only empty-description COMM frame, preserving iTun* technical comments.
        WriteMp3UserComment(id3v2, metadata.Comments);

        // Stale lyric cleanup (Edge Case 9): remove ALL USLT and SYLT frames, then write exactly one USLT.
        id3v2.RemoveFrames(FrameUSLT);
        id3v2.RemoveFrames(FrameSYLT);

        var cleanedLyrics = SanitizeLyricsForStorage(metadata.Lyrics);
        if (!string.IsNullOrWhiteSpace(cleanedLyrics))
        {
            var lang = NormalizeLanguageCode(metadata.LyricsLanguageCode);
            var uslt = new UnsynchronisedLyricsFrame(string.Empty, lang, StringType.UTF8)
            {
                Text = cleanedLyrics
            };
            id3v2.AddFrame(uslt);
        }

        // MusicBrainz Recording ID -> UFID (http://musicbrainz.org)
        if (!string.IsNullOrWhiteSpace(metadata.MusicBrainzRecordingId))
        {
            var mbid = metadata.MusicBrainzRecordingId.Trim();
            var existingUfids = id3v2.GetFrames<UniqueFileIdentifierFrame>(FrameUFID)
                .Where(f => string.Equals(f.Owner, MusicBrainzUfidOwner, StringComparison.OrdinalIgnoreCase))
                .ToList();
            foreach (var frame in existingUfids)
                id3v2.RemoveFrame(frame);

            id3v2.AddFrame(new UniqueFileIdentifierFrame(MusicBrainzUfidOwner, ByteVector.FromString(mbid, StringType.UTF8)));
        }

        // AcoustID -> TXXX:Acoustid Id
        if (!string.IsNullOrWhiteSpace(metadata.AcoustId))
        {
            WriteUserTextFrame(id3v2, "Acoustid Id", metadata.AcoustId.Trim());
        }

        // ISRC -> TSRC
        if (!string.IsNullOrWhiteSpace(metadata.Isrc))
        {
            SetTextFrame(id3v2, FrameTSRC, metadata.Isrc.Trim());
        }

        // Album Art -> APIC FrontCover
        WriteMp3AlbumArt(id3v2, metadata);
    }

    private static string ReadMp3UserComment(TagLib.Id3v2.Tag id3v2)
    {
        var commFrames = id3v2.GetFrames<CommentsFrame>(FrameCOMM).ToList();
        var emptyDesc = commFrames.FirstOrDefault(f => string.IsNullOrEmpty(f.Description));
        if (emptyDesc is not null)
            return emptyDesc.Text ?? string.Empty;

        var nonTechnical = commFrames.FirstOrDefault(f =>
            !f.Description.StartsWith("iTun", StringComparison.OrdinalIgnoreCase));
        return nonTechnical?.Text ?? string.Empty;
    }

    private static void WriteMp3UserComment(TagLib.Id3v2.Tag id3v2, string? comment)
    {
        var existingEmptyDesc = id3v2.GetFrames<CommentsFrame>(FrameCOMM)
            .Where(f => string.IsNullOrEmpty(f.Description))
            .ToList();

        foreach (var frame in existingEmptyDesc)
            id3v2.RemoveFrame(frame);

        if (!string.IsNullOrWhiteSpace(comment))
        {
            var comm = new CommentsFrame(string.Empty, "eng", StringType.UTF8)
            {
                Text = comment
            };
            id3v2.AddFrame(comm);
        }
    }

    private static void WriteMp3AlbumArt(TagLib.Id3v2.Tag id3v2, TrackMetadata metadata)
    {
        if (metadata.RemoveAlbumArt)
        {
            id3v2.Pictures = Array.Empty<IPicture>();
            return;
        }

        if (metadata.AlbumArt is null || metadata.AlbumArt.Bytes.Length == 0)
            return;

        // Preserve any non-FrontCover pictures while replacing FrontCover with the new art.
        var remainingPictures = id3v2.Pictures
            .Where(p => p.Type != PictureType.FrontCover)
            .ToList();

        var frontCover = new AttachmentFrame
        {
            Type = PictureType.FrontCover,
            MimeType = string.IsNullOrWhiteSpace(metadata.AlbumArt.MimeType) ? "image/jpeg" : metadata.AlbumArt.MimeType,
            Description = string.Empty,
            TextEncoding = StringType.UTF8,
            Data = new ByteVector(metadata.AlbumArt.Bytes)
        };

        remainingPictures.Insert(0, frontCover);
        id3v2.Pictures = remainingPictures.ToArray();
    }

    private static string? ReadTextFrameJoined(TagLib.Id3v2.Tag id3v2, ByteVector frameId)
    {
        var frame = TextInformationFrame.Get(id3v2, frameId, create: false);
        if (frame is null || frame.Text.Length == 0)
            return null;

        var nonEmpty = frame.Text.Where(t => !string.IsNullOrWhiteSpace(t)).ToArray();
        return nonEmpty.Length == 0 ? null : string.Join("/", nonEmpty);
    }

    private static string[] ReadTextFrameValues(TagLib.Id3v2.Tag id3v2, ByteVector frameId)
    {
        var frame = TextInformationFrame.Get(id3v2, frameId, create: false);
        return frame?.Text ?? Array.Empty<string>();
    }

    private static void SetTextFrame(TagLib.Id3v2.Tag id3v2, ByteVector frameId, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            id3v2.RemoveFrames(frameId);
            return;
        }

        var frame = TextInformationFrame.Get(id3v2, frameId, create: true);
        frame.TextEncoding = StringType.UTF8;
        frame.Text = new[] { value.Trim() };
    }

    private static string? ReadUserTextFrame(TagLib.Id3v2.Tag id3v2, string description)
    {
        var frame = UserTextInformationFrame.Get(id3v2, description, StringType.UTF8, create: false, caseSensitive: false);
        var val = frame?.Text.FirstOrDefault(t => !string.IsNullOrWhiteSpace(t));
        return string.IsNullOrWhiteSpace(val) ? null : val.Trim();
    }

    private static void WriteUserTextFrame(TagLib.Id3v2.Tag id3v2, string description, string value)
    {
        var frame = UserTextInformationFrame.Get(id3v2, description, StringType.UTF8, create: true, caseSensitive: false);
        frame.TextEncoding = StringType.UTF8;
        frame.Text = new[] { value };
    }

    // -------------------------------------------------------------------------
    // FLAC (Vorbis Comments + METADATA_BLOCK_PICTURE) Read & Write
    // -------------------------------------------------------------------------

    private void ReadFlacMetadata(TagLib.File tfile, TrackMetadata metadata)
    {
        var xiph = tfile.GetTag(TagTypes.Xiph, create: false) as XiphComment;
        if (xiph is null)
        {
            ReadGenericMetadata(tfile, metadata);
            return;
        }

        metadata.Title = xiph.GetFirstField("TITLE") ?? string.Empty;
        metadata.Artists = ParseMultiValueEntries(xiph.GetField("ARTIST"));
        metadata.Album = xiph.GetFirstField("ALBUM") ?? string.Empty;

        var albumArtistFields = xiph.GetField("ALBUMARTIST");
        if (albumArtistFields.Length == 0)
            albumArtistFields = xiph.GetField("ALBUM ARTIST");
        metadata.AlbumArtists = ParseMultiValueEntries(albumArtistFields);

        var rawDate = xiph.GetFirstField("DATE") ?? xiph.GetFirstField("YEAR");
        metadata.Year = ParseYear(rawDate);

        var rawTrack = xiph.GetFirstField("TRACKNUMBER");
        ParseTrackString(rawTrack, out var trackNum, out var trackTotal);
        metadata.TrackNumber = trackNum;

        var rawTotal = xiph.GetFirstField("TRACKTOTAL") ?? xiph.GetFirstField("TOTALTRACKS");
        if (int.TryParse(rawTotal?.Trim(), out var parsedTotal) && parsedTotal > 0)
            metadata.TrackTotal = parsedTotal;
        else
            metadata.TrackTotal = trackTotal;

        metadata.Genres = ParseMultiValueEntries(xiph.GetField("GENRE"));
        metadata.Lyricist = xiph.GetFirstField("LYRICIST") ?? string.Empty;
        metadata.Composer = xiph.GetFirstField("COMPOSER") ?? string.Empty;
        metadata.Comments = xiph.GetFirstField("COMMENT") ?? xiph.GetFirstField("DESCRIPTION") ?? string.Empty;

        // Count ALL existing lyric tag entries across LYRICS, UNSYNCEDLYRICS, "UNSYNCED LYRICS".
        var lyricCount = 0;
        string? primaryLyrics = null;
        foreach (var key in FlacLyricKeys)
        {
            var values = xiph.GetField(key);
            lyricCount += values.Length;
            if (primaryLyrics is null)
            {
                primaryLyrics = values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));
            }
        }
        metadata.ExistingLyricTagCount = lyricCount;
        metadata.Lyrics = primaryLyrics;

        var mbid = xiph.GetFirstField("MUSICBRAINZ_TRACKID");
        metadata.MusicBrainzRecordingId = string.IsNullOrWhiteSpace(mbid) ? null : mbid.Trim();

        var acoustId = xiph.GetFirstField("ACOUSTID_ID");
        metadata.AcoustId = string.IsNullOrWhiteSpace(acoustId) ? null : acoustId.Trim();

        var isrc = xiph.GetFirstField("ISRC");
        metadata.Isrc = string.IsNullOrWhiteSpace(isrc) ? null : isrc.Trim();
    }

    private void WriteFlacMetadata(TagLib.File tfile, TrackMetadata metadata)
    {
        var xiph = (XiphComment)tfile.GetTag(TagTypes.Xiph, create: true);

        SetXiphSingle(xiph, "TITLE", metadata.Title);
        SetXiphMultiple(xiph, "ARTIST", metadata.Artists);
        SetXiphSingle(xiph, "ALBUM", metadata.Album);
        SetXiphMultiple(xiph, "ALBUMARTIST", metadata.AlbumArtists);
        SetXiphSingle(xiph, "DATE", metadata.Year.HasValue && metadata.Year.Value > 0 ? metadata.Year.Value.ToString("D4") : null);
        SetXiphSingle(xiph, "TRACKNUMBER", metadata.TrackNumber.HasValue && metadata.TrackNumber.Value > 0 ? metadata.TrackNumber.Value.ToString() : null);
        SetXiphSingle(xiph, "TRACKTOTAL", metadata.TrackTotal.HasValue && metadata.TrackTotal.Value > 0 ? metadata.TrackTotal.Value.ToString() : null);
        SetXiphMultiple(xiph, "GENRE", metadata.Genres);
        SetXiphSingle(xiph, "LYRICIST", metadata.Lyricist);
        SetXiphSingle(xiph, "COMPOSER", metadata.Composer);
        SetXiphSingle(xiph, "COMMENT", metadata.Comments);

        // Stale lyric cleanup (Edge Case 9): remove ALL LYRICS, UNSYNCEDLYRICS, "UNSYNCED LYRICS" keys.
        foreach (var key in FlacLyricKeys)
            xiph.RemoveField(key);

        var cleanedLyrics = SanitizeLyricsForStorage(metadata.Lyrics);
        if (!string.IsNullOrWhiteSpace(cleanedLyrics))
            xiph.SetField("LYRICS", cleanedLyrics);

        if (!string.IsNullOrWhiteSpace(metadata.MusicBrainzRecordingId))
            xiph.SetField("MUSICBRAINZ_TRACKID", metadata.MusicBrainzRecordingId.Trim());

        if (!string.IsNullOrWhiteSpace(metadata.AcoustId))
            xiph.SetField("ACOUSTID_ID", metadata.AcoustId.Trim());

        if (!string.IsNullOrWhiteSpace(metadata.Isrc))
            xiph.SetField("ISRC", metadata.Isrc.Trim());

        // Album Art -> METADATA_BLOCK_PICTURE (Type 3: Front Cover)
        WriteFlacAlbumArt(tfile, metadata);
    }

    private static void WriteFlacAlbumArt(TagLib.File tfile, TrackMetadata metadata)
    {
        if (metadata.RemoveAlbumArt)
        {
            tfile.Tag.Pictures = Array.Empty<IPicture>();
            return;
        }

        if (metadata.AlbumArt is null || metadata.AlbumArt.Bytes.Length == 0)
            return;

        var remainingPictures = tfile.Tag.Pictures
            .Where(p => p.Type != PictureType.FrontCover)
            .ToList();

        var frontCover = new Picture
        {
            Type = PictureType.FrontCover,
            MimeType = string.IsNullOrWhiteSpace(metadata.AlbumArt.MimeType) ? "image/jpeg" : metadata.AlbumArt.MimeType,
            Description = string.Empty,
            Data = new ByteVector(metadata.AlbumArt.Bytes)
        };

        remainingPictures.Insert(0, frontCover);
        tfile.Tag.Pictures = remainingPictures.ToArray();
    }

    private static void SetXiphSingle(XiphComment xiph, string key, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            xiph.RemoveField(key);
        else
            xiph.SetField(key, value.Trim());
    }

    private static void SetXiphMultiple(XiphComment xiph, string key, IEnumerable<string>? values)
    {
        var cleaned = (values ?? Enumerable.Empty<string>())
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Select(v => v.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (cleaned.Length == 0)
            xiph.RemoveField(key);
        else
            xiph.SetField(key, cleaned);
    }

    // -------------------------------------------------------------------------
    // Shared Helpers & Technical Details
    // -------------------------------------------------------------------------

    private void ReadGenericMetadata(TagLib.File tfile, TrackMetadata metadata)
    {
        var tag = tfile.Tag;
        if (tag is null)
            return;

        metadata.Title = tag.Title ?? string.Empty;
        metadata.Artists = ParseMultiValueEntries(tag.Performers);
        metadata.Album = tag.Album ?? string.Empty;
        metadata.AlbumArtists = ParseMultiValueEntries(tag.AlbumArtists);
        metadata.Year = tag.Year > 0 ? (int)tag.Year : null;
        metadata.TrackNumber = tag.Track > 0 ? (int)tag.Track : null;
        metadata.TrackTotal = tag.TrackCount > 0 ? (int)tag.TrackCount : null;
        metadata.Genres = ParseMultiValueEntries(tag.Genres);
        metadata.Composer = tag.JoinedComposers ?? string.Empty;
        metadata.Comments = tag.Comment ?? string.Empty;
        metadata.Lyrics = string.IsNullOrWhiteSpace(tag.Lyrics) ? null : tag.Lyrics;
        metadata.ExistingLyricTagCount = string.IsNullOrWhiteSpace(tag.Lyrics) ? 0 : 1;
        metadata.MusicBrainzRecordingId = string.IsNullOrWhiteSpace(tag.MusicBrainzTrackId) ? null : tag.MusicBrainzTrackId.Trim();
    }

    private EmbeddedArtData? ReadEmbeddedArt(Tag? tag)
    {
        if (tag?.Pictures is null || tag.Pictures.Length == 0)
            return null;

        var pic = tag.Pictures.FirstOrDefault(p => p.Type == PictureType.FrontCover)
            ?? tag.Pictures[0];

        if (pic?.Data is null || pic.Data.Count == 0)
            return null;

        var bytes = pic.Data.Data;
        var (width, height) = _imageResizeService.GetImageDimensions(bytes);

        return new EmbeddedArtData
        {
            Bytes = bytes,
            MimeType = string.IsNullOrWhiteSpace(pic.MimeType) ? "image/jpeg" : pic.MimeType,
            Width = width,
            Height = height
        };
    }

    private static AudioTechDetails ReadTechDetails(TagLib.File tfile, FileInfo fileInfo, AudioFormat format)
    {
        var props = tfile.Properties;

        var tagStandard = "None";
        string? encoderTag = null;

        if (format == AudioFormat.Mp3)
        {
            if (tfile.GetTag(TagTypes.Id3v2, false) is TagLib.Id3v2.Tag id3v2)
            {
                tagStandard = $"ID3v2.{id3v2.Version}";
                encoderTag = ReadTextFrameJoined(id3v2, FrameTSSE);
            }
            else if (tfile.GetTag(TagTypes.Id3v1, false) is not null)
            {
                tagStandard = "ID3v1";
            }
        }
        else if (format == AudioFormat.Flac)
        {
            if (tfile.GetTag(TagTypes.Xiph, false) is XiphComment xiph)
            {
                tagStandard = "Vorbis Comments";
                encoderTag = xiph.GetFirstField("ENCODER") ?? xiph.VendorId;
            }
        }

        var codecDesc = props?.Description ?? string.Empty;
        var encoderInfo = !string.IsNullOrWhiteSpace(encoderTag)
            ? encoderTag.Trim()
            : codecDesc.Trim();

        return new AudioTechDetails
        {
            Format = format,
            FormatLabel = format switch
            {
                AudioFormat.Mp3 => "MP3",
                AudioFormat.Flac => "FLAC",
                _ => fileInfo.Extension.TrimStart('.').ToUpperInvariant()
            },
            TagStandard = tagStandard,
            BitrateKbps = props?.AudioBitrate ?? 0,
            SampleRateHz = props?.AudioSampleRate ?? 0,
            BitDepth = props is not null && props.BitsPerSample > 0 ? props.BitsPerSample : null,
            Channels = props?.AudioChannels ?? 0,
            Duration = props?.Duration ?? TimeSpan.Zero,
            EncoderInfo = encoderInfo,
            FileSizeBytes = fileInfo.Length,
            LastModifiedUtc = fileInfo.LastWriteTimeUtc
        };
    }

    private List<string> ParseMultiValueEntries(IEnumerable<string>? entries)
    {
        var result = new List<string>();
        if (entries is null)
            return result;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            foreach (var parsed in ParseMultiValueField(entry))
            {
                if (seen.Add(parsed))
                    result.Add(parsed);
            }
        }

        return result;
    }

    private static int? ParseYear(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        var match = FourDigitYearRegex().Match(raw);
        if (match.Success && int.TryParse(match.Groups[1].Value, out var year) && year is >= 1000 and <= 9999)
            return year;

        return null;
    }

    private static void ParseTrackString(string? raw, out int? trackNumber, out int? trackTotal)
    {
        trackNumber = null;
        trackTotal = null;

        if (string.IsNullOrWhiteSpace(raw))
            return;

        var parts = raw.Split('/', StringSplitOptions.TrimEntries);
        if (parts.Length >= 1 && int.TryParse(parts[0], out var num) && num > 0)
            trackNumber = num;

        if (parts.Length >= 2 && int.TryParse(parts[1], out var total) && total > 0)
            trackTotal = total;
    }

    private static string NormalizeLanguageCode(string? languageCode)
    {
        if (string.IsNullOrWhiteSpace(languageCode))
            return "eng";

        var trimmed = languageCode.Trim().ToLowerInvariant();
        if (trimmed.Length == 3 && trimmed.All(char.IsAsciiLetter))
            return trimmed;

        return "eng";
    }

    private static string? SanitizeLyricsForStorage(string? lyrics)
    {
        if (string.IsNullOrWhiteSpace(lyrics))
            return null;

        // PRD FR-3.2: Never write [offset:] headers into saved tags.
        var stripped = LrcOffsetHeaderRegex().Replace(lyrics, string.Empty);
        return string.IsNullOrWhiteSpace(stripped) ? null : stripped;
    }
}
