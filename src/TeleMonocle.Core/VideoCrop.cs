namespace TeleMonocle.Core;

public enum CropAnchor
{
    TopLeft, Top, TopRight,
    Left, Center, Right,
    BottomLeft, Bottom, BottomRight
}

public sealed record VideoCrop(int Width, int Height, CropAnchor Anchor)
{
    public VideoCrop(int width, int height, int x, int y) : this(width, height, CropAnchor.TopLeft)
    {
        Origin = (x, y);
    }

    public (int X, int Y)? Origin { get; }
    public (int Horizontal, int Vertical) AnchorPosition => ((int)Anchor % 3, (int)Anchor / 3);

    public (int X, int Y) GetOrigin(int sourceWidth, int sourceHeight)
    {
        Validate(sourceWidth, sourceHeight);
        if (Origin is { } origin) return origin;
        var (horizontal, vertical) = AnchorPosition;
        return ((int)((sourceWidth - Width) * (long)horizontal / 2),
            (int)((sourceHeight - Height) * (long)vertical / 2));
    }

    public (double X, double Y, double Width, double Height) Project(MediaProbe source, double viewportWidth, double viewportHeight)
    {
        var (x, y) = GetOrigin(source.VideoWidth, source.VideoHeight);
        var pixelAspect = source.VideoSampleAspectRatio;
        var sourceWidth = source.VideoWidth * pixelAspect;
        var scale = Math.Min(viewportWidth / sourceWidth, viewportHeight / source.VideoHeight);
        var left = (viewportWidth - sourceWidth * scale) / 2;
        var top = (viewportHeight - source.VideoHeight * scale) / 2;
        return (left + x * pixelAspect * scale, top + y * scale, Width * pixelAspect * scale, Height * scale);
    }

    public void Validate()
    {
        if (Width <= 0 || Height <= 0)
            throw new ArgumentException("Enter a positive width and height in pixels.");
        if (Origin is { } origin && (origin.X < 0 || origin.Y < 0))
            throw new ArgumentException("The crop must start inside the source video.");
        if (!Enum.IsDefined(Anchor))
            throw new ArgumentException("Choose a crop anchor.");
    }

    public void Validate(int sourceWidth, int sourceHeight)
    {
        Validate();
        if (sourceWidth <= 0 || sourceHeight <= 0)
            throw new InvalidDataException("The source video dimensions could not be read.");
        var (x, y) = Origin ?? (0, 0);
        if (Width > sourceWidth - x || Height > sourceHeight - y)
            throw new ArgumentException($"The crop must fit within the {sourceWidth} × {sourceHeight} source video.");
    }
}
