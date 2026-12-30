using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Models;
using SkiaSharp;

namespace InfiniteSky.Core.Services.Tagging;

/// <summary>
/// Uses SkiaSharp to inspect album art dimensions and enforce the 3 MB embedded album art limit
/// by resizing width to &lt;= 1200px proportionally and compressing as JPEG iteratively.
/// </summary>
public sealed class SkiaImageResizeService : IImageResizeService
{
    public const int MaxImageDimensionPx = 12_000;
    public const long MaxImagePixels = 64_000_000L;
    public const long MaxInputImageBytes = 25L * 1024 * 1024;

    private static readonly int[] JpegQualitySteps = { 92, 85, 78, 70, 62, 54, 45, 35 };

    public static bool IsSafeImageDimensions(int width, int height)
    {
        return width > 0
            && height > 0
            && width <= MaxImageDimensionPx
            && height <= MaxImageDimensionPx
            && (long)width * height <= MaxImagePixels;
    }

    public (int Width, int Height) GetImageDimensions(byte[] imageBytes)
    {
        if (imageBytes is null || imageBytes.Length == 0)
            return (0, 0);

        try
        {
            using var ms = new MemoryStream(imageBytes, writable: false);
            using var codec = SKCodec.Create(ms);
            if (codec is not null)
                return (codec.Info.Width, codec.Info.Height);
        }
        catch
        {
            // Fall through to DecodeBounds fallback.
        }

        try
        {
            var info = SKBitmap.DecodeBounds(imageBytes);
            return (info.Width, info.Height);
        }
        catch
        {
            return (0, 0);
        }
    }

    public (byte[] Bytes, string MimeType, string FormatLabel, int Width, int Height)? NormalizeToEmbeddableImage(byte[] rawBytes)
    {
        if (rawBytes is null || rawBytes.Length == 0 || rawBytes.LongLength > MaxInputImageBytes)
            return null;

        var (w, h) = GetImageDimensions(rawBytes);
        if (!IsSafeImageDimensions(w, h))
            return null;

        // Already standard JPEG -> preserve original bytes untouched
        if (rawBytes.Length >= 3 && rawBytes[0] == 0xFF && rawBytes[1] == 0xD8 && rawBytes[2] == 0xFF)
            return (rawBytes, "image/jpeg", "JPG", w, h);

        // Already standard PNG -> preserve original bytes untouched
        if (rawBytes.Length >= 8 &&
            rawBytes[0] == 0x89 && rawBytes[1] == 0x50 && rawBytes[2] == 0x4E && rawBytes[3] == 0x47)
            return (rawBytes, "image/png", "PNG", w, h);

        // Convert BMP / DIB (Windows clipboard), WebP, GIF, etc. to clean PNG or JPEG for universal player compatibility
        try
        {
            using var bitmap = SKBitmap.Decode(rawBytes);
            if (bitmap is null || bitmap.Width <= 0 || bitmap.Height <= 0)
                return null;

            using var image = SKImage.FromBitmap(bitmap);
            bool hasTransparency = bitmap.AlphaType != SKAlphaType.Opaque && HasNonOpaquePixels(bitmap);
            if (hasTransparency)
            {
                using var png = image.Encode(SKEncodedImageFormat.Png, 100);
                if (png is not null)
                    return (png.ToArray(), "image/png", "PNG", bitmap.Width, bitmap.Height);
            }

            using var jpg = image.Encode(SKEncodedImageFormat.Jpeg, 92);
            if (jpg is not null)
                return (jpg.ToArray(), "image/jpeg", "JPG", bitmap.Width, bitmap.Height);
        }
        catch
        {
            return null;
        }

        return null;
    }

    private static bool HasNonOpaquePixels(SKBitmap bitmap)
    {
        // Sample up to 64x64 grid to check whether alpha channel actually uses transparency
        int stepX = Math.Max(1, bitmap.Width / 64);
        int stepY = Math.Max(1, bitmap.Height / 64);
        for (int y = 0; y < bitmap.Height; y += stepY)
        {
            for (int x = 0; x < bitmap.Width; x += stepX)
            {
                if (bitmap.GetPixel(x, y).Alpha < 250)
                    return true;
            }
        }
        return false;
    }

    public ImageResizeResult EnsureWithinLimit(
        byte[] imageBytes,
        string mimeType,
        int maxBytes = 3 * 1024 * 1024,
        int maxWidthPx = 1200)
    {
        if (imageBytes is null || imageBytes.Length == 0)
        {
            return new ImageResizeResult
            {
                Bytes = Array.Empty<byte>(),
                MimeType = string.IsNullOrWhiteSpace(mimeType) ? "image/jpeg" : mimeType,
                Width = 0,
                Height = 0,
                WasResized = false,
                OriginalSizeBytes = 0
            };
        }

        if (imageBytes.LongLength > MaxInputImageBytes)
            throw new InvalidOperationException("Album art image exceeds the maximum supported input size (25 MB).");

        var originalSize = imageBytes.LongLength;
        var (origWidth, origHeight) = GetImageDimensions(imageBytes);
        if (!IsSafeImageDimensions(origWidth, origHeight))
            throw new InvalidOperationException("Album art image dimensions exceed safe decoding limits.");

        var normalizedMime = NormalizeMimeType(mimeType, imageBytes);

        if (imageBytes.Length <= maxBytes)
        {
            return new ImageResizeResult
            {
                Bytes = imageBytes,
                MimeType = normalizedMime,
                Width = origWidth,
                Height = origHeight,
                WasResized = false,
                OriginalSizeBytes = originalSize,
                NoticeMessage = null
            };
        }

        using var sourceBitmap = SKBitmap.Decode(imageBytes)
            ?? throw new InvalidOperationException("Unable to decode album art image for resizing.");

        var targetWidth = sourceBitmap.Width;
        var targetHeight = sourceBitmap.Height;

        if (targetWidth > maxWidthPx && maxWidthPx > 0)
        {
            targetHeight = Math.Max(1, (int)Math.Round(sourceBitmap.Height * ((double)maxWidthPx / sourceBitmap.Width)));
            targetWidth = maxWidthPx;
        }

        var sampling = new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear);
        byte[]? bestBytes = null;
        var finalWidth = targetWidth;
        var finalHeight = targetHeight;

        // First try at targetWidth (<= maxWidthPx) across quality steps; if still > maxBytes
        // (e.g., extremely tall aspect ratio), scale down by 75% per pass until within limit.
        for (var scalePass = 0; scalePass < 5; scalePass++)
        {
            using var workingBitmap = (finalWidth == sourceBitmap.Width && finalHeight == sourceBitmap.Height)
                ? sourceBitmap.Copy()
                : sourceBitmap.Resize(new SKImageInfo(finalWidth, finalHeight), sampling);

            if (workingBitmap is null)
                throw new InvalidOperationException("Failed to resize album art bitmap.");

            using var image = SKImage.FromBitmap(workingBitmap);

            foreach (var quality in JpegQualitySteps)
            {
                using var encoded = image.Encode(SKEncodedImageFormat.Jpeg, quality);
                if (encoded is null)
                    continue;

                var candidate = encoded.ToArray();
                bestBytes = candidate;

                if (candidate.Length <= maxBytes)
                {
                    return new ImageResizeResult
                    {
                        Bytes = candidate,
                        MimeType = "image/jpeg",
                        Width = finalWidth,
                        Height = finalHeight,
                        WasResized = true,
                        OriginalSizeBytes = originalSize,
                        NoticeMessage = BuildNoticeMessage(finalWidth, finalHeight, candidate.Length, maxBytes)
                    };
                }
            }

            if (finalWidth <= 300 && finalHeight <= 300)
                break;

            finalWidth = Math.Max(1, (int)Math.Round(finalWidth * 0.75));
            finalHeight = Math.Max(1, (int)Math.Round(finalHeight * 0.75));
        }

        bestBytes ??= imageBytes;
        return new ImageResizeResult
        {
            Bytes = bestBytes,
            MimeType = "image/jpeg",
            Width = finalWidth,
            Height = finalHeight,
            WasResized = true,
            OriginalSizeBytes = originalSize,
            NoticeMessage = BuildNoticeMessage(finalWidth, finalHeight, bestBytes.Length, maxBytes)
        };
    }

    private static string BuildNoticeMessage(int width, int height, long finalBytes, int maxBytes)
    {
        var sizeText = FormatCompactBytes(finalBytes);
        var limitText = FormatLimitBytes(maxBytes);
        return $"Auto-resized to {width}×{height} (~{sizeText}) to stay under {limitText}";
    }

    private static string FormatCompactBytes(long bytes)
    {
        if (bytes >= 1024 * 1024)
            return $"{bytes / (1024.0 * 1024.0):0.0} MB";

        var kb = Math.Max(1, (int)Math.Round(bytes / 1024.0));
        return $"{kb} KB";
    }

    private static string FormatLimitBytes(int maxBytes)
    {
        if (maxBytes % (1024 * 1024) == 0)
            return $"{maxBytes / (1024 * 1024)} MB";

        if (maxBytes >= 1024 * 1024)
            return $"{maxBytes / (1024.0 * 1024.0):0.0} MB";

        return $"{Math.Max(1, maxBytes / 1024)} KB";
    }

    private static string NormalizeMimeType(string? mimeType, byte[] imageBytes)
    {
        if (!string.IsNullOrWhiteSpace(mimeType))
            return mimeType.Trim().ToLowerInvariant();

        if (imageBytes.Length >= 8 &&
            imageBytes[0] == 0x89 && imageBytes[1] == 0x50 && imageBytes[2] == 0x4E && imageBytes[3] == 0x47)
            return "image/png";

        if (imageBytes.Length >= 12 &&
            imageBytes[0] == 0x52 && imageBytes[1] == 0x49 && imageBytes[2] == 0x46 && imageBytes[3] == 0x46 &&
            imageBytes[8] == 0x57 && imageBytes[9] == 0x45 && imageBytes[10] == 0x42 && imageBytes[11] == 0x50)
            return "image/webp";

        return "image/jpeg";
    }
}
