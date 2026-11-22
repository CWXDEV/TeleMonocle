namespace TeleMonocle.Core;

public sealed record WindowPlacement(double Width, double Height, int X, int Y, bool IsMaximized = false)
{
    public bool IsValid() => double.IsFinite(Width) && double.IsFinite(Height) &&
        Width > 0 && Height > 0 && Width <= 32_768 && Height <= 32_768;

    public WindowPlacement FitToDisplay(DisplayWorkArea display, double minimumWidth = 900, double minimumHeight = 600,
        double frameWidth = 0, double frameHeight = 0)
    {
        if (display.Width <= 0 || display.Height <= 0 || !double.IsFinite(display.Scaling) || display.Scaling <= 0)
            throw new ArgumentOutOfRangeException(nameof(display));
        var maximumWidth = Math.Max(1, display.Width / display.Scaling - frameWidth);
        var maximumHeight = Math.Max(1, display.Height / display.Scaling - frameHeight);
        var width = Math.Clamp(Width, Math.Min(minimumWidth, maximumWidth), maximumWidth);
        var height = Math.Clamp(Height, Math.Min(minimumHeight, maximumHeight), maximumHeight);
        var rightmost = display.X + Math.Max(0, display.Width - Math.Ceiling((width + frameWidth) * display.Scaling));
        var bottommost = display.Y + Math.Max(0, display.Height - Math.Ceiling((height + frameHeight) * display.Scaling));
        return this with
        {
            Width = width,
            Height = height,
            X = (int)Math.Clamp(X, display.X, rightmost),
            Y = (int)Math.Clamp(Y, display.Y, bottommost)
        };
    }
}

public readonly record struct DisplayWorkArea(int X, int Y, int Width, int Height, double Scaling);
