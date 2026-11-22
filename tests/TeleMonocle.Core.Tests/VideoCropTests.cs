using TeleMonocle.Core;
using Xunit;

namespace TeleMonocle.Core.Tests;

public sealed class VideoCropTests
{
    [Theory]
    [InlineData(CropAnchor.TopLeft, 0, 0)]
    [InlineData(CropAnchor.Top, 119, 0)]
    [InlineData(CropAnchor.TopRight, 239, 0)]
    [InlineData(CropAnchor.Left, 0, 69)]
    [InlineData(CropAnchor.Center, 119, 69)]
    [InlineData(CropAnchor.Right, 239, 69)]
    [InlineData(CropAnchor.BottomLeft, 0, 139)]
    [InlineData(CropAnchor.Bottom, 119, 139)]
    [InlineData(CropAnchor.BottomRight, 239, 139)]
    public void AnchorResolvesToExactWholePixelOffsets(CropAnchor anchor, int x, int y)
    {
        Assert.Equal((x, y), new VideoCrop(81, 41, anchor).GetOrigin(320, 180));
    }

    [Fact]
    public void CenterCropFollowsTheLetterboxedVideoWhenResized()
    {
        var source = new MediaProbe(TimeSpan.FromSeconds(1), true, false, false, 1, 0, 0)
        {
            VideoWidth = 5120,
            VideoHeight = 1440
        };
        var crop = new VideoCrop(2560, 1440, CropAnchor.Center);
        Assert.Equal((256d, 176d, 512d, 288d), crop.Project(source, 1024, 640));
        Assert.Equal((368d, 0d, 64d, 36d), crop.Project(source, 800, 36));
    }

    [Fact]
    public void NonSquarePixelsAreMappedUsingTheDisplayedAspectRatio()
    {
        var source = new MediaProbe(TimeSpan.FromSeconds(1), true, false, false, 1, 0, 0)
        {
            VideoWidth = 640,
            VideoHeight = 480,
            VideoSampleAspectRatio = 2
        };
        var crop = new VideoCrop(160, 120, CropAnchor.BottomRight);
        Assert.Equal((480d, 300d, 160d, 60d), crop.Project(source, 640, 480));
    }
}
