using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using InfiniteSky.Core.Models;
using SkiaSharp;

namespace InfiniteSky.App.Services;

public readonly record struct ArtworkTintPalette(
    Color AccentColor,
    Color CardTintBackground,
    Color CardTintBorder);

public sealed record HeroArtworkVisuals(
    string HeroArtPath,
    string? BlurBackdropPath,
    ArtworkTintPalette? Palette);

/// <summary>
/// Generates fast disk-cached 80x80 album art thumbnails for track lists, crisp hero art previews
/// (preserving aspect ratio, &lt;=900px) and blurred backdrops for detail/editor screens, and extracts
/// dominant artwork accent colors via SkiaSharp for subtle UI tinting.
/// </summary>
public class ArtworkVisualService
{
    private const int MaxHeroMemoryCacheEntries = 256;
    private const int MaxHeroDimensionPx = 900;
    private const int MaxHeroDirectCopyBytes = 512 * 1024;
    private const int BlurTargetSize = 72;

    private sealed record CachedHeroEntry(
        string HeroArtPath,
        string? BlurBackdropPath,
        ArtworkTintPalette LightPalette,
        ArtworkTintPalette DarkPalette,
        long LastAccessTicks);

    private readonly string _thumbCacheDir;
    private readonly string _heroCacheDir;
    private readonly string _blurCacheDir;
    private readonly SemaphoreSlim _thumbGate = new(4, 4);
    private readonly ConcurrentDictionary<string, CachedHeroEntry> _heroMemoryCache = new(StringComparer.Ordinal);
    private readonly object _heroWriteLock = new();

    public ArtworkVisualService()
    {
        _thumbCacheDir = Path.Combine(FileSystem.CacheDirectory, "thumbs");
        _heroCacheDir = Path.Combine(FileSystem.CacheDirectory, "hero");
        _blurCacheDir = Path.Combine(FileSystem.CacheDirectory, "blur");
        Directory.CreateDirectory(_thumbCacheDir);
        Directory.CreateDirectory(_heroCacheDir);
        Directory.CreateDirectory(_blurCacheDir);
    }

    public void InvalidateThumbnail(TrackItem track)
    {
        if (string.IsNullOrWhiteSpace(track.FilePath))
            return;

        InvalidateByFileInfo(track.FilePath, track.LastModifiedUtc.Ticks, track.FileSizeBytes);
    }

    public void InvalidateByFileInfo(string filePath, long mtimeTicks, long sizeBytes)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return;

        try
        {
            var cacheKey = ComputeCacheKey(filePath, mtimeTicks, sizeBytes);
            _heroMemoryCache.TryRemove(cacheKey, out _);

            DeleteIfExists(Path.Combine(_thumbCacheDir, $"{cacheKey}.jpg"));
            DeleteIfExists(Path.Combine(_heroCacheDir, $"{cacheKey}.jpg"));
            DeleteIfExists(Path.Combine(_heroCacheDir, $"{cacheKey}.png"));
            DeleteIfExists(Path.Combine(_blurCacheDir, $"{cacheKey}.jpg"));
        }
        catch
        {
            // Non-fatal cache invalidation error.
        }
    }

    private static void DeleteIfExists(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // Non-fatal.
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
                    using var bitmap = DecodeDownsampled(rawBytes, targetMaxDim: 160);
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

                    WriteEncodedAtomically(thumbPath, encoded);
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

    /// <summary>
    /// Fast non-blocking lookup for previously generated hero art &amp; blurred backdrop files.
    /// Never decodes images or reads audio files.
    /// </summary>
    public HeroArtworkVisuals? TryGetCachedHeroVisuals(TrackItem track, bool isDarkTheme)
    {
        if (!track.HasEmbeddedArt || string.IsNullOrWhiteSpace(track.FilePath))
            return null;

        var cacheKey = ComputeCacheKey(track.FilePath, track.LastModifiedUtc.Ticks, track.FileSizeBytes);
        if (_heroMemoryCache.TryGetValue(cacheKey, out var entry) && File.Exists(entry.HeroArtPath))
        {
            _heroMemoryCache[cacheKey] = entry with { LastAccessTicks = Environment.TickCount64 };
            var blurPath = entry.BlurBackdropPath != null && File.Exists(entry.BlurBackdropPath)
                ? entry.BlurBackdropPath
                : null;
            return new HeroArtworkVisuals(
                entry.HeroArtPath,
                blurPath,
                isDarkTheme ? entry.DarkPalette : entry.LightPalette);
        }

        var existingHero = FindExistingHeroPath(cacheKey);
        if (existingHero == null)
            return null;

        var diskBlur = Path.Combine(_blurCacheDir, $"{cacheKey}.jpg");
        return new HeroArtworkVisuals(
            existingHero,
            File.Exists(diskBlur) ? diskBlur : null,
            Palette: null);
    }

    /// <summary>
    /// Creates (or reuses) a crisp disk-cached hero art preview (aspect-ratio preserved, &lt;=900px),
    /// a 72x72 blurred backdrop JPEG, and both light/dark tint palettes from a single downsampled decode.
    /// Intended to be invoked on a background thread.
    /// </summary>
    public HeroArtworkVisuals? GetOrCreateHeroVisuals(
        string filePath,
        long mtimeTicks,
        long sizeBytes,
        byte[]? imageBytes,
        bool isDarkTheme)
    {
        if (string.IsNullOrWhiteSpace(filePath) || imageBytes == null || imageBytes.Length == 0)
            return null;

        var cacheKey = ComputeCacheKey(filePath, mtimeTicks, sizeBytes);
        if (_heroMemoryCache.TryGetValue(cacheKey, out var memEntry) && File.Exists(memEntry.HeroArtPath))
        {
            var blurOk = memEntry.BlurBackdropPath == null || File.Exists(memEntry.BlurBackdropPath);
            if (blurOk)
            {
                _heroMemoryCache[cacheKey] = memEntry with { LastAccessTicks = Environment.TickCount64 };
                return new HeroArtworkVisuals(
                    memEntry.HeroArtPath,
                    memEntry.BlurBackdropPath,
                    isDarkTheme ? memEntry.DarkPalette : memEntry.LightPalette);
            }
        }

        try
        {
            string? heroPath;
            string blurPath = Path.Combine(_blurCacheDir, $"{cacheKey}.jpg");
            bool hasBlur;
            ArtworkTintPalette lightPalette;
            ArtworkTintPalette darkPalette;

            lock (_heroWriteLock)
            {
                heroPath = FindExistingHeroPath(cacheKey);
                if (heroPath == null)
                {
                    heroPath = WriteHeroPreviewFile(cacheKey, imageBytes);
                }

                hasBlur = File.Exists(blurPath);
            }

            if (heroPath == null)
                return null;

            using var small = DecodeDownsampled(imageBytes, targetMaxDim: BlurTargetSize);
            if (small != null && small.Width > 0 && small.Height > 0)
            {
                ExtractTintPalettesFromBitmap(small, out lightPalette, out darkPalette);

                if (!hasBlur)
                {
                    var blurBytes = RenderBlurredBackdropBytes(small);
                    if (blurBytes is { Length: > 0 })
                    {
                        lock (_heroWriteLock)
                        {
                            if (!File.Exists(blurPath))
                            {
                                WriteBytesAtomically(blurPath, blurBytes);
                            }
                        }
                        hasBlur = File.Exists(blurPath);
                    }
                }
            }
            else
            {
                lightPalette = GetDefaultPalette(isDarkTheme: false);
                darkPalette = GetDefaultPalette(isDarkTheme: true);
            }

            var finalBlur = hasBlur ? blurPath : null;
            StoreHeroMemoryEntry(cacheKey, new CachedHeroEntry(
                heroPath,
                finalBlur,
                lightPalette,
                darkPalette,
                Environment.TickCount64));

            return new HeroArtworkVisuals(
                heroPath,
                finalBlur,
                isDarkTheme ? darkPalette : lightPalette);
        }
        catch
        {
            return null;
        }
    }

    public (ArtworkTintPalette Palette, byte[]? BlurredBytes) ExtractTintAndBlur(byte[]? imageBytes, bool isDarkTheme)
    {
        if (imageBytes == null || imageBytes.Length == 0)
            return (GetDefaultPalette(isDarkTheme), null);

        try
        {
            using var small = DecodeDownsampled(imageBytes, targetMaxDim: BlurTargetSize);
            if (small == null || small.Width <= 0 || small.Height <= 0)
                return (GetDefaultPalette(isDarkTheme), null);

            ExtractTintPalettesFromBitmap(small, out var lightPalette, out var darkPalette);
            var blurred = RenderBlurredBackdropBytes(small);
            return (isDarkTheme ? darkPalette : lightPalette, blurred);
        }
        catch
        {
            return (GetDefaultPalette(isDarkTheme), null);
        }
    }

    public byte[]? CreateBlurredBackdropBytes(byte[]? imageBytes)
    {
        if (imageBytes == null || imageBytes.Length == 0)
            return null;

        try
        {
            using var small = DecodeDownsampled(imageBytes, targetMaxDim: BlurTargetSize);
            if (small == null || small.Width <= 0 || small.Height <= 0)
                return null;

            return RenderBlurredBackdropBytes(small);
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
        if (imageBytes == null || imageBytes.Length == 0)
            return GetDefaultPalette(isDarkTheme);

        try
        {
            using var bitmap = DecodeDownsampled(imageBytes, targetMaxDim: 64);
            if (bitmap == null || bitmap.Width <= 0 || bitmap.Height <= 0)
                return GetDefaultPalette(isDarkTheme);

            ExtractTintPalettesFromBitmap(bitmap, out var lightPalette, out var darkPalette);
            return isDarkTheme ? darkPalette : lightPalette;
        }
        catch
        {
            return GetDefaultPalette(isDarkTheme);
        }
    }

    private string? FindExistingHeroPath(string cacheKey)
    {
        var jpg = Path.Combine(_heroCacheDir, $"{cacheKey}.jpg");
        if (File.Exists(jpg))
            return jpg;

        var png = Path.Combine(_heroCacheDir, $"{cacheKey}.png");
        if (File.Exists(png))
            return png;

        return null;
    }

    private string? WriteHeroPreviewFile(string cacheKey, byte[] imageBytes)
    {
        var isJpeg = imageBytes.Length >= 3 && imageBytes[0] == 0xFF && imageBytes[1] == 0xD8 && imageBytes[2] == 0xFF;
        var isPng = imageBytes.Length >= 8 &&
                    imageBytes[0] == 0x89 && imageBytes[1] == 0x50 && imageBytes[2] == 0x4E && imageBytes[3] == 0x47;

        var (w, h) = GetImageDimensions(imageBytes);
        if ((isJpeg || isPng) && w > 0 && h > 0 && Math.Max(w, h) <= MaxHeroDimensionPx && imageBytes.Length <= MaxHeroDirectCopyBytes)
        {
            var ext = isPng ? ".png" : ".jpg";
            var path = Path.Combine(_heroCacheDir, $"{cacheKey}{ext}");
            WriteBytesAtomically(path, imageBytes);
            return path;
        }

        using var decoded = DecodeDownsampled(imageBytes, targetMaxDim: MaxHeroDimensionPx);
        if (decoded == null || decoded.Width <= 0 || decoded.Height <= 0)
            return null;

        SKBitmap working = decoded;
        SKBitmap? resized = null;
        try
        {
            int maxSide = Math.Max(decoded.Width, decoded.Height);
            if (maxSide > MaxHeroDimensionPx)
            {
                double scale = (double)MaxHeroDimensionPx / maxSide;
                int targetW = Math.Max(1, (int)Math.Round(decoded.Width * scale));
                int targetH = Math.Max(1, (int)Math.Round(decoded.Height * scale));
                resized = decoded.Resize(new SKImageInfo(targetW, targetH), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
                if (resized != null)
                {
                    working = resized;
                }
            }

            using var img = SKImage.FromBitmap(working);
            using var encoded = img.Encode(SKEncodedImageFormat.Jpeg, 90);
            if (encoded == null)
                return null;

            var jpgPath = Path.Combine(_heroCacheDir, $"{cacheKey}.jpg");
            WriteEncodedAtomically(jpgPath, encoded);
            return jpgPath;
        }
        finally
        {
            resized?.Dispose();
        }
    }

    private void StoreHeroMemoryEntry(string key, CachedHeroEntry entry)
    {
        if (_heroMemoryCache.Count >= MaxHeroMemoryCacheEntries && !_heroMemoryCache.ContainsKey(key))
        {
            string? oldestKey = null;
            long oldestTick = long.MaxValue;
            foreach (var kvp in _heroMemoryCache)
            {
                if (kvp.Value.LastAccessTicks < oldestTick)
                {
                    oldestTick = kvp.Value.LastAccessTicks;
                    oldestKey = kvp.Key;
                }
            }

            if (oldestKey != null)
            {
                _heroMemoryCache.TryRemove(oldestKey, out _);
            }
        }

        _heroMemoryCache[key] = entry;
    }

    private static (int Width, int Height) GetImageDimensions(byte[] imageBytes)
    {
        try
        {
            using var ms = new MemoryStream(imageBytes, writable: false);
            using var codec = SKCodec.Create(ms);
            if (codec != null)
                return (codec.Info.Width, codec.Info.Height);
        }
        catch
        {
            // Fall through.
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

    private static byte[]? RenderBlurredBackdropBytes(SKBitmap small)
    {
        using var surface = SKSurface.Create(new SKImageInfo(BlurTargetSize, BlurTargetSize));
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);

        using var img = SKImage.FromBitmap(small);
        using var paint = new SKPaint
        {
            ImageFilter = SKImageFilter.CreateBlur(6f, 6f),
            IsAntialias = true
        };

        var dstRect = new SKRect(0, 0, BlurTargetSize, BlurTargetSize);
        canvas.DrawImage(img, dstRect, new SKSamplingOptions(SKFilterMode.Linear), paint);

        using var snapshot = surface.Snapshot();
        using var encoded = snapshot.Encode(SKEncodedImageFormat.Jpeg, 72);
        return encoded?.ToArray();
    }

    private static ArtworkTintPalette GetDefaultPalette(bool isDarkTheme)
    {
        var defaultAccent = isDarkTheme ? Color.FromArgb("#818CF8") : Color.FromArgb("#6366F1");
        var defaultCard = isDarkTheme ? Color.FromArgb("#1E293B") : Color.FromArgb("#FFFFFF");
        var defaultBorder = isDarkTheme ? Color.FromArgb("#334155") : Color.FromArgb("#E2E8F0");
        return new ArtworkTintPalette(defaultAccent, defaultCard, defaultBorder);
    }

    private static void ExtractTintPalettesFromBitmap(
        SKBitmap bitmap,
        out ArtworkTintPalette lightPalette,
        out ArtworkTintPalette darkPalette)
    {
        lightPalette = GetDefaultPalette(isDarkTheme: false);
        darkPalette = GetDefaultPalette(isDarkTheme: true);

        using var small = bitmap.Width <= 16 && bitmap.Height <= 16
            ? bitmap.Copy()
            : bitmap.Resize(new SKImageInfo(16, 16), new SKSamplingOptions(SKFilterMode.Linear));
        if (small == null)
            return;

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
            return;

        var r = (byte)Math.Clamp(rSum / weightSum, 0, 255);
        var g = (byte)Math.Clamp(gSum / weightSum, 0, 255);
        var b = (byte)Math.Clamp(bSum / weightSum, 0, 255);

        var skColor = new SKColor(r, g, b);
        skColor.ToHsl(out float hue, out float saturation, out float lightness);
        float adjustedSat = Math.Clamp(saturation, 42f, 78f);

        lightPalette = BuildPaletteForTheme(hue, adjustedSat, lightness, isDarkTheme: false);
        darkPalette = BuildPaletteForTheme(hue, adjustedSat, lightness, isDarkTheme: true);
    }

    private static ArtworkTintPalette BuildPaletteForTheme(float hue, float adjustedSat, float lightness, bool isDarkTheme)
    {
        var defaultCard = isDarkTheme ? Color.FromArgb("#1E293B") : Color.FromArgb("#FFFFFF");
        var defaultBorder = isDarkTheme ? Color.FromArgb("#334155") : Color.FromArgb("#E2E8F0");

        float adjustedLight = isDarkTheme ? Math.Clamp(lightness, 58f, 72f) : Math.Clamp(lightness, 40f, 54f);
        var accentSk = SKColor.FromHsl(hue, adjustedSat, adjustedLight);
        var accent = Color.FromRgb(accentSk.Red, accentSk.Green, accentSk.Blue);

        float blend = isDarkTheme ? 0.16f : 0.08f;
        var tintBg = BlendColors(defaultCard, accent, blend);
        var tintBorder = BlendColors(defaultBorder, accent, isDarkTheme ? 0.42f : 0.35f);

        return new ArtworkTintPalette(accent, tintBg, tintBorder);
    }

    private static SKBitmap? DecodeDownsampled(byte[] imageBytes, int targetMaxDim)
    {
        if (imageBytes.LongLength > InfiniteSky.Core.Services.Tagging.SkiaImageResizeService.MaxInputImageBytes)
            return null;

        try
        {
            using var ms = new MemoryStream(imageBytes, writable: false);
            using var codec = SKCodec.Create(ms);
            if (codec == null)
                return null;

            if (!InfiniteSky.Core.Services.Tagging.SkiaImageResizeService.IsSafeImageDimensions(codec.Info.Width, codec.Info.Height))
                return null;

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
                return null;
            }

            var fullInfo = new SKImageInfo(codec.Info.Width, codec.Info.Height);
            var fullBmp = new SKBitmap(fullInfo);
            if (codec.GetPixels(fullInfo, fullBmp.GetPixels()) == SKCodecResult.Success)
                return fullBmp;
            fullBmp.Dispose();
            return null;
        }
        catch
        {
            return null;
        }
    }

    private static void WriteEncodedAtomically(string targetPath, SKData encoded)
    {
        var tempPath = $"{targetPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var fs = File.Open(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                encoded.SaveTo(fs);
            }
            File.Move(tempPath, targetPath, overwrite: true);
        }
        catch
        {
            DeleteIfExists(tempPath);
            throw;
        }
    }

    private static void WriteBytesAtomically(string targetPath, byte[] bytes)
    {
        var tempPath = $"{targetPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllBytes(tempPath, bytes);
            File.Move(tempPath, targetPath, overwrite: true);
        }
        catch
        {
            DeleteIfExists(tempPath);
            throw;
        }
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
