using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SkiaSharp;

namespace TeleMonocle.Desktop.Images;

public sealed record LoadedImage(WriteableBitmap Bitmap, int OriginalWidth, int OriginalHeight, bool IsPreview, bool IsAnimated);

public static class ImageLoader
{
    private static readonly SemaphoreSlim DecodeLock = new(1, 1);

    public static async Task<LoadedImage> LoadAsync(string path, CancellationToken cancellationToken, int maximumDimension = 1600)
    {
        await DecodeLock.WaitAsync(cancellationToken);
        try { return await Task.Run(() => Decode(path, maximumDimension, cancellationToken), cancellationToken); }
        finally { DecodeLock.Release(); }
    }

    private static LoadedImage Decode(string path, int maximumDimension, CancellationToken cancellationToken)
    {
        using var stream = File.OpenRead(path);
        using var codec = SKCodec.Create(stream) ?? throw new InvalidDataException("This image format could not be decoded.");
        var source = codec.Info;
        // Some codecs allocate full-size intermediate buffers even when asked for a scaled image.
        if ((long)source.Width * source.Height > 48_000_000 || source.Width > 32_768 || source.Height > 32_768)
            throw new NotSupportedException("This prototype limits images to 48 megapixels and 32,768 pixels per side to bound decode memory.");
        var scale = Math.Min(1f, (float)maximumDimension / Math.Max(source.Width, source.Height));
        var dimensions = codec.GetScaledDimensions(scale);
        var origin = codec.EncodedOrigin;
        var transpose = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var width = transpose ? dimensions.Height : dimensions.Width;
        var height = transpose ? dimensions.Width : dimensions.Height;
        var bitmap = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        try
        {
            using var framebuffer = bitmap.Lock();
            var decodeInfo = new SKImageInfo(dimensions.Width, dimensions.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
            cancellationToken.ThrowIfCancellationRequested();
            if (origin == SKEncodedOrigin.TopLeft)
            {
                var directResult = codec.GetPixels(decodeInfo, framebuffer.Address, framebuffer.RowBytes, SKCodecOptions.Default);
                if (directResult != SKCodecResult.Success) throw new InvalidDataException($"Image decoding failed ({directResult}).");
                cancellationToken.ThrowIfCancellationRequested();
                return new(bitmap, source.Width, source.Height, dimensions.Width != source.Width, codec.FrameCount > 1);
            }
            using var decoded = new SKBitmap(decodeInfo);
            var result = codec.GetPixels(decoded.Info, decoded.GetPixels());
            if (result != SKCodecResult.Success) throw new InvalidDataException($"Image decoding failed ({result}).");
            cancellationToken.ThrowIfCancellationRequested();
            using var surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul), framebuffer.Address, framebuffer.RowBytes)
                ?? throw new InvalidOperationException("Could not allocate the image surface.");
            var w = decoded.Width;
            var h = decoded.Height;
            var transform = origin switch
            {
                SKEncodedOrigin.TopRight => new SKMatrix(-1, 0, w, 0, 1, 0, 0, 0, 1),
                SKEncodedOrigin.BottomRight => new SKMatrix(-1, 0, w, 0, -1, h, 0, 0, 1),
                SKEncodedOrigin.BottomLeft => new SKMatrix(1, 0, 0, 0, -1, h, 0, 0, 1),
                SKEncodedOrigin.LeftTop => new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1),
                SKEncodedOrigin.RightTop => new SKMatrix(0, -1, h, 1, 0, 0, 0, 0, 1),
                SKEncodedOrigin.RightBottom => new SKMatrix(0, -1, h, -1, 0, w, 0, 0, 1),
                SKEncodedOrigin.LeftBottom => new SKMatrix(0, 1, 0, -1, 0, w, 0, 0, 1),
                _ => SKMatrix.Identity
            };
            surface.Canvas.SetMatrix(transform);
            surface.Canvas.DrawBitmap(decoded, 0, 0);
            surface.Canvas.Flush();
            cancellationToken.ThrowIfCancellationRequested();
            return new(bitmap, source.Width, source.Height, dimensions.Width != source.Width, codec.FrameCount > 1);
        }
        catch { bitmap.Dispose(); throw; }
    }
}
