using InfiniteSky.Core.Models;

namespace InfiniteSky.Core.Interfaces;

public interface ITagService
{
    TrackMetadata ReadMetadata(string filePath);
    Task<TrackMetadata> ReadMetadataAsync(string filePath, CancellationToken ct = default);
    void WriteMetadata(string filePath, TrackMetadata metadata, string tagSeparator = "/");
    bool VerifyAudioFileIntegrity(string filePath);
    List<string> ParseMultiValueField(string? rawValue);
    string FormatMultiValueField(IEnumerable<string> values, string separator = "/");
}

public interface IImageResizeService
{
    /// <summary>
    /// Ensures album art is <= 2 MB (2,097,152 bytes). If larger, resizes width to <= 1200px
    /// proportionally and compresses as needed.
    /// </summary>
    ImageResizeResult EnsureWithinLimit(byte[] imageBytes, string mimeType, int maxBytes = 2 * 1024 * 1024, int maxWidthPx = 1200);
    (int Width, int Height) GetImageDimensions(byte[] imageBytes);

    /// <summary>
    /// Validates arbitrary image bytes (JPEG, PNG, WebP, BMP, GIF, clipboard DIB) and returns
    /// standard embeddable JPEG or PNG bytes along with MIME type, format label, and dimensions.
    /// Returns null if the bytes are not a valid decodable image.
    /// </summary>
    (byte[] Bytes, string MimeType, string FormatLabel, int Width, int Height)? NormalizeToEmbeddableImage(byte[] rawBytes)
    {
        var (w, h) = GetImageDimensions(rawBytes);
        if (w <= 0 || h <= 0) return null;
        return (rawBytes, "image/jpeg", "JPG", w, h);
    }
}

public interface IFileNameService
{
    string SanitizeSegment(string value, InvalidCharStrategy strategy = InvalidCharStrategy.ReplaceWithUnderscore);
    string BuildStandardFileName(string title, IEnumerable<string> artists, string originalExtension, InvalidCharStrategy strategy = InvalidCharStrategy.ReplaceWithUnderscore);
    string GenerateCollisionSafeFileName(string directoryPath, string desiredFileName);
    bool HasRequiredRenameFields(string? title, IEnumerable<string>? artists);
}

public interface IFileWriteService
{
    /// <summary>
    /// Executes the 4-step Safe Write & Move Protocol, including external-change detection,
    /// collision detection, 2 MB art guardrail, audio verification, and MediaStore refresh notification.
    /// </summary>
    Task<FileWriteResult> SaveAndMoveAsync(FileWriteRequest request, CancellationToken ct = default);
}
