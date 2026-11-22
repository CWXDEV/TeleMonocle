using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using TeleMonocle.Desktop.Images;
using SkiaSharp;
using Xunit;

[assembly: AvaloniaTestApplication(typeof(TeleMonocle.Desktop.Tests.TestApplication))]

namespace TeleMonocle.Desktop.Tests;

public static class TestApplication
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<Application>()
        .UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

public sealed class ImageTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "TeleMonocle.ImageTests", Guid.NewGuid().ToString("N"));

    public ImageTests() => Directory.CreateDirectory(_directory);

    [AvaloniaFact]
    public async Task JpegUsesScaledDecodeAndFullPixelsOnRequest()
    {
        var path = SaveJpeg(4000, 3000);
        var preview = await ImageLoader.LoadAsync(path, CancellationToken.None);
        using (preview.Bitmap)
        {
            Assert.Equal(4000, preview.OriginalWidth);
            Assert.True(preview.IsPreview);
            Assert.InRange(preview.Bitmap.PixelSize.Width, 1, 2000);
        }
        var full = await ImageLoader.LoadAsync(path, CancellationToken.None, 32_768);
        using (full.Bitmap)
        {
            Assert.False(full.IsPreview);
            Assert.Equal(new PixelSize(4000, 3000), full.Bitmap.PixelSize);
        }
    }

    [AvaloniaFact]
    public async Task ExifRotationChangesDimensionsAndPixelPlacement()
    {
        var path = SaveJpeg(60, 40);
        var jpeg = await File.ReadAllBytesAsync(path);
        // APP1 EXIF: little-endian TIFF with orientation=6 (90 degrees clockwise).
        byte[] exif = [0xFF, 0xE1, 0, 34, 0x45, 0x78, 0x69, 0x66, 0, 0,
            0x49, 0x49, 0x2A, 0, 8, 0, 0, 0, 1, 0, 0x12, 1, 3, 0, 1, 0, 0, 0, 6, 0, 0, 0, 0, 0, 0, 0];
        await File.WriteAllBytesAsync(path, jpeg[..2].Concat(exif).Concat(jpeg[2..]).ToArray());
        var image = await ImageLoader.LoadAsync(path, CancellationToken.None);
        using (image.Bitmap)
        {
            Assert.Equal(new PixelSize(40, 60), image.Bitmap.PixelSize);
            using var pixels = image.Bitmap.Lock();
            var topLeft = new byte[4];
            Marshal.Copy(pixels.Address + 5 * pixels.RowBytes + 5 * 4, topLeft, 0, 4);
            Assert.True(topLeft[0] > 180 && topLeft[2] < 80, "The original blue bottom-left corner should rotate to the top-left.");
        }
    }

    [AvaloniaFact]
    public async Task CorruptImageReleasesFileHandle()
    {
        var path = Path.Combine(_directory, "corrupt.jpg");
        await File.WriteAllTextAsync(path, "not a JPEG");
        await Assert.ThrowsAsync<InvalidDataException>(() => ImageLoader.LoadAsync(path, CancellationToken.None));
        using var exclusive = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    [AvaloniaFact]
    public async Task CancelledDecodeDoesNotBlockNextLoad()
    {
        var path = SaveJpeg(60, 40);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ImageLoader.LoadAsync(path, cancellation.Token));
        var image = await ImageLoader.LoadAsync(path, CancellationToken.None);
        image.Bitmap.Dispose();
    }

    private string SaveJpeg(int width, int height)
    {
        using var bitmap = new SKBitmap(width, height);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Red);
        using var blue = new SKPaint { Color = SKColors.Blue };
        canvas.DrawRect(new SKRect(0, height / 2, width / 2, height), blue);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 95);
        var path = Path.Combine(_directory, Guid.NewGuid() + ".jpg");
        using var stream = File.Create(path);
        data.SaveTo(stream);
        return path;
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);
}
