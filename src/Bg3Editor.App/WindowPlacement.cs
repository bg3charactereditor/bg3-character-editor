namespace Bg3Editor.App;

/// <summary>
/// Screen work area in device-independent pixels. Callers divide the platform
/// WorkingArea by the screen scaling before clamping.
/// </summary>
public readonly record struct ScreenWorkArea(double X, double Y, double Width, double Height);

/// <summary>
/// Window size and position in device-independent pixels.
/// </summary>
public sealed class WindowBounds
{
    public double Width { get; set; } = WindowPlacement.DefaultWidth;
    public double Height { get; set; } = WindowPlacement.DefaultHeight;
    public double MinWidth { get; set; } = WindowPlacement.DefaultMinWidth;
    public double MinHeight { get; set; } = WindowPlacement.DefaultMinHeight;
    public double X { get; set; }
    public double Y { get; set; }
    public bool HasPosition { get; set; }
    public bool IsMaximized { get; set; }
}

/// <summary>
/// Keeps the editor window and its bottom save bar inside the current screen work area.
/// </summary>
public static class WindowPlacement
{
    public const double DefaultWidth = 1080;
    public const double DefaultHeight = 680;
    public const double DefaultMinWidth = 900;
    public const double DefaultMinHeight = 560;
    public const double Margin = 16;

    public static ScreenWorkArea FromPixels(double x, double y, double width, double height, double scaling)
    {
        double scale = scaling <= 0 ? 1 : scaling;
        return new ScreenWorkArea(x / scale, y / scale, width / scale, height / scale);
    }

    public static WindowBounds Clamp(WindowBounds desired, ScreenWorkArea screen)
    {
        double availableWidth = Math.Max(320, screen.Width - Margin * 2);
        double availableHeight = Math.Max(240, screen.Height - Margin * 2);
        double minWidth = Math.Min(DefaultMinWidth, availableWidth);
        double minHeight = Math.Min(DefaultMinHeight, availableHeight);
        double width = ClampValue(desired.Width > 0 ? desired.Width : DefaultWidth, minWidth, availableWidth);
        double height = ClampValue(desired.Height > 0 ? desired.Height : DefaultHeight, minHeight, availableHeight);

        double x;
        double y;
        if (desired.HasPosition)
        {
            x = desired.X;
            y = desired.Y;
        }
        else
        {
            x = screen.X + (screen.Width - width) / 2;
            y = screen.Y + (screen.Height - height) / 2;
        }

        double minX = screen.X + Margin;
        double minY = screen.Y + Margin;
        double maxX = screen.X + screen.Width - width - Margin;
        double maxY = screen.Y + screen.Height - height - Margin;
        if (maxX < minX) maxX = minX;
        if (maxY < minY) maxY = minY;

        return new WindowBounds
        {
            Width = width,
            Height = height,
            MinWidth = minWidth,
            MinHeight = minHeight,
            X = ClampValue(x, minX, maxX),
            Y = ClampValue(y, minY, maxY),
            HasPosition = true,
            IsMaximized = desired.IsMaximized
        };
    }

    public static bool Intersects(WindowBounds bounds, ScreenWorkArea screen)
    {
        if (!bounds.HasPosition) return false;
        double right = bounds.X + Math.Max(1, bounds.Width);
        double bottom = bounds.Y + Math.Max(1, bounds.Height);
        return bounds.X < screen.X + screen.Width
            && right > screen.X
            && bounds.Y < screen.Y + screen.Height
            && bottom > screen.Y;
    }

    private static double ClampValue(double value, double min, double max)
    {
        if (value < min) return min;
        if (value > max) return max;
        return value;
    }
}
