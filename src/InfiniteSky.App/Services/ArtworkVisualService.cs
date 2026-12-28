using System.Security.Cryptography;
using System.Text;
using InfiniteSky.Core.Models;
using SkiaSharp;

namespace InfiniteSky.App.Services;

public readonly record struct ArtworkTintPalette(
    Color AccentColor,
    Color CardTintBackground,
    Color CardTintBorder);

/// <summary>
/// Generates fast disk-cached 80x80 album art thumbnails for track lists and extracts
/// dominant artwork accent colors via SkiaSharp for subtle UI tinting.
/// </summary>
public class ArtworkVisualService
{
    private readonly string _thumbCacheDir;
    private readonly SemaphoreSlim _thumbGate = new(4, 4);

    public ArtworkVisualService()
    {
        _thumbCacheDir = Path.Combine(FileSystem.CacheDirectory, "thumbs");
        Directory.CreateDirectory(_thumbCacheDir);
    }

    public void InvalidateThumbnail(TrackItem track)
    {
        if (string.IsNullOrWhiteSpace(track.FilePath))
            return;

        try
        {
            var cacheKey = ComputeCacheKey(track.FilePath, track.LastModifiedUtc.Ticks, track.FileSizeBytes);
            var thumbPath = Path.Combine(_thumbCacheDir, $"{cacheKey}.jpg");
            if (File.Exists(thumbPath))
                File.Delete(thumbPath);
        }
        catch
        {
            // Non-fatal cache invalidation error.
        }
    }

    public async Task<string?> GetOrCreateThumbnailAsync(TrackItem track, CancellationToken ct = default)
    {
        if (!track.HasEmbeddedArt || string.IsNullOrWhiteSpace(track.FilePath))
            return null;

        var cacheKey = ComputeCacheKey(track.FilePath, track.LastModifiedUtc.Ticks, track.FileSizeBytes);
        var thumbPath = Path.Combine(_thumbCacheDir, $"{cacheKey}.jpg");
        if (File.Exists(thumbPath))
            return thumbPath;

        await _thumbGate.WaitAsync(ct);
        try
        {
            if (File.Exists(thumbPath))
                return thumbPath;

            if (!File.Exists(track.FilePath))
                return null;

            return await Task.Run(() =>
            {
                try
                {
                    using var tfile = TagLib.File.Create(track.FilePath);
                    var pic = tfile.Tag?.Pictures?.FirstOrDefault(p => p?.Data is { Count: > 0 });
                    if (pic?.Data is not { Count: > 0 })
                        return null;

                    var rawBytes = pic.Data.Data;
                    using var bitmap = SKBitmap.Decode(rawBytes);
                    if (bitmap == null || bitmap.Width <= 0 || bitmap.Height <= 0)
                        return null;

                    const int targetSize = 80;
                    int cropSize = Math.Min(bitmap.Width, bitmap.Height);
                    int cropX = (bitmap.Width - cropSize) / 2;
                    int cropY = (bitmap.Height - cropSize) / 2;

                    using var surface = SKSurface.Create(new SKImageInfo(targetSize, targetSize));
                    var canvas = surface.Canvas;
                    canvas.Clear(SKColors.Transparent);

                    var srcRect = new SKRect(cropX, cropY, cropX + cropSize, cropY + cropSize);
                    var dstRect = new SKRect(0, 0, targetSize, targetSize);
                    using var img = SKImage.FromBitmap(bitmap);
                    canvas.DrawImage(img, srcRect, dstRect, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));

                    using var snapshot = surface.Snapshot();
                    using var encoded = snapshot.Encode(SKEncodedImageFormat.Jpeg, 82);
                    if (encoded == null)
                        return null;

                    var tempPath = thumbPath + ".tmp";
                    using (var fs = File.Open(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        encoded.SaveTo(fs);
                    }
                    File.Move(tempPath, thumbPath, overwrite: true);
                    return thumbPath;
                }
                catch
                {
                    return null;
                }
            }, ct);
        }
        finally
        {
            _thumbGate.Release();
        }
    }

    public byte[]? CreateBlurredBackdropBytes(byte[]? imageBytes)
    {
        if (imageBytes == null || imageBytes.Length == 0)
            return null;

        try
        {
            using var small = DecodeDownsampledForTint(imageBytes, targetMaxDim: 72);
            if (small == null || small.Width <= 0 || small.Height <= 0)
                return null;

            const int targetSize = 72;
            using var surface = SKSurface.Create(new SKImageInfo(targetSize, targetSize));
            var canvas = surface.Canvas;
            canvas.Clear(SKColors.Transparent);

            using var img = SKImage.FromBitmap(small);
            using var paint = new SKPaint
            {
                ImageFilter = SKImageFilter.CreateBlur(6f, 6f),
                IsAntialias = true
            };

            var dstRect = new SKRect(0, 0, targetSize, targetSize);
            canvas.DrawImage(img, dstRect, new SKSamplingOptions(SKFilterMode.Linear), paint);

            using var snapshot = surface.Snapshot();
            using var encoded = snapshot.Encode(SKEncodedImageFormat.Jpeg, 72);
            return encoded?.ToArray();
        }
        catch
        {
            return null;
        }
    }

    public Task<ArtworkTintPalette> ExtractTintPaletteAsync(byte[]? imageBytes, bool isDarkTheme, CancellationToken ct = default)
    {
        if (imageBytes == null || imageBytes.Length == 0)
            return Task.FromResult(ExtractTintPalette(null, isDarkTheme));

        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            return ExtractTintPalette(imageBytes, isDarkTheme);
        }, ct);
    }

    public ArtworkTintPalette ExtractTintPalette(byte[]? imageBytes, bool isDarkTheme)
    {
        var defaultAccent = isDarkTheme ? Color.FromArgb("#818CF8") : Color.FromArgb("#6366F1");
        var defaultCard = isDarkTheme ? Color.FromArgb("#1E293B") : Color.FromArgb("#FFFFFF");
        var defaultBorder = isDarkTheme ? Color.FromArgb("#334155") : Color.FromArgb("#E2E8F0");

        if (imageBytes == null || imageBytes.Length == 0)
            return new ArtworkTintPalette(defaultAccent, defaultCard, defaultBorder);

        try
        {
            using var bitmap = DecodeDownsampledForTint(imageBytes, targetMaxDim: 64);
            if (bitmap == null || bitmap.Width <= 0 || bitmap.Height <= 0)
                return new ArtworkTintPalette(defaultAccent, defaultCard, defaultBorder);

            using var small = bitmap.Width <= 16 && bitmap.Height <= 16
                ? bitmap.Copy()
                : bitmap.Resize(new SKImageInfo(16, 16), new SKSamplingOptions(SKFilterMode.Linear));
            if (small == null)
                return new ArtworkTintPalette(defaultAccent, defaultCard, defaultBorder);

            double rSum = 0, gSum = 0, bSum = 0, weightSum = 0;

            for (int y = 0; y < small.Height; y++)
            {
                for (int x = 0; x < small.Width; x++)
                {
                    var px = small.GetPixel(x, y);
                    if (px.Alpha < 128) continue;

                    px.ToHsl(out _, out float sat, out float light);
                    // Skip near-black, near-white, and dull grey pixels
                    if (light < 14f || light > 88f || sat < 18f)
                        continue;

                    // Prefer vibrant mid-tones
                    double weight = (sat / 100.0) * (1.0 - Math.Abs(light - 50.0) / 60.0);
                    if (weight <= 0.05) continue;

                    rSum += px.Red * weight;
                    gSum += px.Green * weight;
                    bSum += px.Blue * weight;
                    weightSum += weight;
                }
            }

            if (weightSum <= 0.01)
                return new ArtworkTintPalette(defaultAccent, defaultCard, defaultBorder);

            var r = (byte)Math.Clamp(rSum / weightSum, 0, 255);
            var g = (byte)Math.Clamp(gSum / weightSum, 0, 255);
            var b = (byte)Math.Clamp(bSum / weightSum, 0, 255);

            // Normalize brightness so the accent stays legible in both themes
            var skColor = new SKColor(r, g, b);
            skColor.ToHsl(out float hue, out float saturation, out float lightness);
            float adjustedSat = Math.Clamp(saturation, 42f, 78f);
            float adjustedLight = isDarkTheme ? Math.Clamp(lightness, 58f, 72f) : Math.Clamp(lightness, 40f, 54f);
            var accentSk = SKColor.FromHsl(hue, adjustedSat, adjustedLight);
            var accent = Color.FromRgb(accentSk.Red, accentSk.Green, accentSk.Blue);

            // Blend subtle tint onto base card surface (10% in light mode, 16% in dark mode)
            float blend = isDarkTheme ? 0.16f : 0.08f;
            var tintBg = BlendColors(defaultCard, accent, blend);
            var tintBorder = BlendColors(defaultBorder, accent, isDarkTheme ? 0.42f : 0.35f);

            return new ArtworkTintPalette(accent, tintBg, tintBorder);
        }
        catch
        {
            return new ArtworkTintPalette(defaultAccent, defaultCard, defaultBorder);
        }
    }

    private static SKBitmap? DecodeDownsampledForTint(byte[] imageBytes, int targetMaxDim)
    {
        try
        {
            using var ms = new MemoryStream(imageBytes, writable: false);
            using var codec = SKCodec.Create(ms);
            if (codec != null && codec.Info.Width > 0 && codec.Info.Height > 0)
            {
                var maxSide = Math.Max(codec.Info.Width, codec.Info.Height);
                if (maxSide > targetMaxDim)
                {
                    var scale = (float)targetMaxDim / maxSide;
                    var scaled = codec.GetScaledDimensions(scale);
                    var info = new SKImageInfo(Math.Max(1, scaled.Width), Math.Max(1, scaled.Height));
                    var bmp = new SKBitmap(info);
                    if (codec.GetPixels(info, bmp.GetPixels()) == SKCodecResult.Success)
                        return bmp;
                    bmp.Dispose();
                }
            }
        }
        catch
        {
            // Fall through to full decode fallback.
        }

        return SKBitmap.Decode(imageBytes);
    }

    private static Color BlendColors(Color baseColor, Color overlay, float amount)
    {
        float inv = 1f - amount;
        return new Color(
            baseColor.Red * inv + overlay.Red * amount,
            baseColor.Green * inv + overlay.Green * amount,
            baseColor.Blue * inv + overlay.Blue * amount,
            1f);
    }

    private static string ComputeCacheKey(string filePath, long mtimeTicks, long sizeBytes)
    {
        var raw = $"{filePath.ToLowerInvariant()}|{mtimeTicks}|{sizeBytes}";
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        return Convert.ToHexString(bytes)[..16].ToLowerInvariant();
    }
}
