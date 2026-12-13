using Avalonia;
using Avalonia.Media;
using YomiLite.Rendering.Geometry;

namespace YomiLite.Rendering.Renderers;

public static class ArenaRenderer
{
    public static void Draw(
        DrawingContext context,
        in CoordinateTransform transform,
        Size viewport,
        bool showGrid = true,
        ArenaPalette? palette = null)
    {
        palette ??= ArenaPalette.Default;
        DrawEnvironment(context, in transform, new Rect(viewport), palette);

        if (!transform.IsValid)
            return;

        if (showGrid && transform.VisibleWorldBounds.Width > 0)
            DrawGrid(context, in transform, palette.Grid);

        var groundY = transform.GroundY;
        context.DrawLine(palette.Ground, new Point(0, groundY), new Point(viewport.Width, groundY));

        // Выделяем игровую часть пола и отмечаем обе боковые стены.
        context.DrawLine(palette.Boundary, new Point(transform.Left, groundY), new Point(transform.Right, groundY));
        DrawWall(context, palette, transform.Left, groundY);
        DrawWall(context, palette, transform.Right, groundY);
    }

    internal static void DrawEnvironment(DrawingContext context, in CoordinateTransform transform, Rect viewport, ArenaPalette? palette = null)
    {
        palette ??= ArenaPalette.Default;
        context.FillRectangle(palette.Background, viewport);

        if (!transform.IsValid)
            return;

        var left = Math.Clamp(transform.Left, 0, viewport.Width);
        var right = Math.Clamp(transform.Right, 0, viewport.Width);
        context.FillRectangle(palette.Outside, new Rect(0, viewport.Y, left, viewport.Height));
        context.FillRectangle(palette.Outside, new Rect(right, viewport.Y, viewport.Width - right, viewport.Height));
    }

    private static void DrawGrid(DrawingContext context, in CoordinateTransform transform, Pen grid)
    {
        var visible = transform.VisibleWorldBounds;
        var floor = transform.WorldFloorY;

        const int maxLinesPerAxis = 256;
        var step = Math.Max(1, Math.Ceiling(Math.Max(visible.Width, visible.Height) / (maxLinesPerAxis - 1)));
        for (var x = Math.Ceiling(visible.Left / step) * step; x <= visible.Right; x += step)
        {
            context.DrawLine(grid,
                transform.ToScreen(x, floor),
                transform.ToScreen(x, visible.Bottom));
        }

        for (var y = (Math.Floor(floor / step) + 1) * step; y <= visible.Bottom; y += step)
        {
            context.DrawLine(grid,
                transform.ToScreen(visible.Left, y),
                transform.ToScreen(visible.Right, y));
        }
    }

    private static void DrawWall(DrawingContext context, ArenaPalette palette, double x, double groundY)
    {
        context.DrawLine(palette.Wall, new Point(x, 0), new Point(x, groundY));
        context.DrawLine(palette.Boundary, new Point(x, Math.Max(0, groundY - 9)), new Point(x, groundY));
    }
}
