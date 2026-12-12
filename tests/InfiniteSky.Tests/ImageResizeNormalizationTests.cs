using InfiniteSky.Core.Services.Tagging;
using SkiaSharp;
using Xunit;

namespace InfiniteSky.Tests;

public class ImageResizeNormalizationTests
{
    private static byte[] CreateSampleImage(SKEncodedImageFormat format, int width = 32, int height = 32, SKColor? color = null)
    {
        using var bitmap = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(color ?? new SKColor(0x4F, 0x46, 0xE5, 0xFF));
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(format, 90);
        return data.ToArray();
    }

    [Fact]
    public void NormalizeToEmbeddableImage_PreservesJpegAndPng()
    {
        var svc = new SkiaImageResizeService();

        var jpg = CreateSampleImage(SKEncodedImageFormat.Jpeg, 40, 30);
        var jpgResult = svc.NormalizeToEmbeddableImage(jpg);
        Assert.NotNull(jpgResult);
        Assert.Equal("image/jpeg", jpgResult.Value.MimeType);
        Assert.Equal("JPG", jpgResult.Value.FormatLabel);
        Assert.Equal(40, jpgResult.Value.Width);
        Assert.Equal(30, jpgResult.Value.Height);
        Assert.Same(jpg, jpgResult.Value.Bytes);

        var png = CreateSampleImage(SKEncodedImageFormat.Png, 24, 24);
        var pngResult = svc.NormalizeToEmbeddableImage(png);
        Assert.NotNull(pngResult);
        Assert.Equal("image/png", pngResult.Value.MimeType);
        Assert.Equal("PNG", pngResult.Value.FormatLabel);
        Assert.Equal(24, pngResult.Value.Width);
        Assert.Equal(24, pngResult.Value.Height);
        Assert.Same(png, pngResult.Value.Bytes);
    }

    [Fact]
    public void NormalizeToEmbeddableImage_ConvertsWebpOpaqueToJpeg_AndTransparentToPng()
    {
        var svc = new SkiaImageResizeService();

        var opaqueWebp = CreateSampleImage(SKEncodedImageFormat.Webp, 36, 36, new SKColor(0x22, 0x88, 0xCC, 0xFF));
        var opaqueResult = svc.NormalizeToEmbeddableImage(opaqueWebp);
        Assert.NotNull(opaqueResult);
        Assert.Equal("image/jpeg", opaqueResult.Value.MimeType);
        Assert.Equal("JPG", opaqueResult.Value.FormatLabel);
        Assert.Equal(36, opaqueResult.Value.Width);
        Assert.Equal(36, opaqueResult.Value.Height);

        var transparentWebp = CreateSampleImage(SKEncodedImageFormat.Webp, 36, 36, new SKColor(0x22, 0x88, 0xCC, 0x80));
        var transparentResult = svc.NormalizeToEmbeddableImage(transparentWebp);
        Assert.NotNull(transparentResult);
        Assert.Equal("image/png", transparentResult.Value.MimeType);
        Assert.Equal("PNG", transparentResult.Value.FormatLabel);
        Assert.Equal(36, transparentResult.Value.Width);
        Assert.Equal(36, transparentResult.Value.Height);
    }

    [Fact]
    public void NormalizeToEmbeddableImage_ReturnsNullForInvalidBytes()
    {
        var svc = new SkiaImageResizeService();
        Assert.Null(svc.NormalizeToEmbeddableImage(Array.Empty<byte>()));
        Assert.Null(svc.NormalizeToEmbeddableImage("not an image"u8.ToArray()));
    }
}
