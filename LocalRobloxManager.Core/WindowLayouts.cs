namespace LocalRobloxManager.Core;

public readonly record struct PixelRect(int X, int Y, int Width, int Height);
public enum WindowLayout { Grid, SideBySide, Stacked }

public static class WindowLayouts
{
    public static IReadOnlyList<PixelRect> Tile(PixelRect area, int count, WindowLayout layout = WindowLayout.Grid)
    {
        Validate(area, count);
        if (count == 0) return [];
        int columns = layout switch
        {
            WindowLayout.SideBySide => count,
            WindowLayout.Stacked => 1,
            _ => Math.Clamp((int)Math.Ceiling(Math.Sqrt(count * ((double)area.Width / area.Height) / (16d / 9))), 1, count)
        };
        int rows = (count + columns - 1) / columns;
        int gap = Math.Min(8, Math.Min(area.Width / (columns * 4), area.Height / (rows * 4)));
        int width = area.Width - gap * (columns + 1), height = area.Height - gap * (rows + 1);
        if (width < columns || height < rows) throw new UserMessageException("Too many windows for this monitor. Select fewer windows or a different layout.");
        var result = new List<PixelRect>();
        for (int i = 0; i < count; i++)
        {
            int col = i % columns, row = i / columns;
            int left = width * col / columns, top = height * row / rows;
            result.Add(new(area.X + gap * (col + 1) + left, area.Y + gap * (row + 1) + top,
                width * (col + 1) / columns - left, height * (row + 1) / rows - top));
        }
        return result;
    }

    public static IReadOnlyList<PixelRect> Cascade(PixelRect area, int count)
    {
        Validate(area, count);
        int width = Math.Max(1, area.Width * 3 / 4), height = Math.Max(1, area.Height * 3 / 4);
        int slots = Math.Max(1, Math.Min((area.Width - width) / 28 + 1, (area.Height - height) / 28 + 1));
        return Enumerable.Range(0, count).Select(i => new PixelRect(area.X + i % slots * 28, area.Y + i % slots * 28, width, height)).ToArray();
    }

    // Letterbox instead of distorting a preview; dimensions here may be physical pixels or DIPs.
    public static (double X, double Y, double Width, double Height) Fit(double width, double height, double sourceWidth, double sourceHeight)
    {
        if (!double.IsFinite(width + height + sourceWidth + sourceHeight) || width <= 0 || height <= 0 || sourceWidth <= 0 || sourceHeight <= 0) return (0, 0, 0, 0);
        double scale = Math.Min(width / sourceWidth, height / sourceHeight);
        return ((width - sourceWidth * scale) / 2, (height - sourceHeight * scale) / 2, sourceWidth * scale, sourceHeight * scale);
    }
    private static void Validate(PixelRect area, int count)
    {
        if (area.Width is < 1 or > 100000 || area.Height is < 1 or > 100000 || count is < 0 or > 256 ||
            (long)area.X + area.Width > int.MaxValue || (long)area.Y + area.Height > int.MaxValue)
            throw new UserMessageException("The monitor area or window count is invalid. Refresh the monitor list and try again.");
    }
}
