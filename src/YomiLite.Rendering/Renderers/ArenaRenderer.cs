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
        bool showGrid = false)
    {
        DrawEnvironment(context, in transform, new Rect(viewport));
        DrawGeometry(context, in transform, viewport, showGrid);
    }

    internal static void DrawEnvironment(DrawingContext context, in CoordinateTransform transform, Rect viewport)
    {
        context.FillRectangle(ArenaPalette.Background, viewport);

        if (!transform.IsValid)
            return;

        var left = Math.Clamp(transform.Left, 0, viewport.Width);
        var right = Math.Clamp(transform.Right, 0, viewport.Width);
        context.FillRectangle(ArenaPalette.Outside, new Rect(0, viewport.Y, left, viewport.Height));
        context.FillRectangle(ArenaPalette.Outside, new Rect(right, viewport.Y, viewport.Width - right, viewport.Height));
    }

    internal static void DrawGeometry(DrawingContext context, in CoordinateTransform transform, Size viewport, bool showGrid)
    {
        if (!transform.IsValid)
            return;

        if (!showGrid)
            return;

        if (transform.VisibleWorldBounds.Width > 0)
            DrawGrid(context, in transform);

        DrawEdge(context, transform.Left, transform.GroundY, 1);
        DrawEdge(context, transform.Right, transform.GroundY, -1);
    }

    private static void DrawGrid(DrawingContext context, in CoordinateTransform transform)
    {
        var visible = transform.VisibleWorldBounds;
        var floor = transform.WorldFloorY;
        var left = Math.Max(visible.Left, transform.WorldLeft);
        var right = Math.Min(visible.Right, transform.WorldRight);
        if (left >= right) return;

        const int maxLinesPerAxis = 256;
        var step = Math.Max(1, Math.Ceiling(Math.Max(visible.Width, visible.Height) / (maxLinesPerAxis - 1)));
        for (var x = Math.Ceiling(left / step) * step; x <= right; x += step)
        {
            var foot = transform.ToScreen(x, floor);
            DrawGuide(context, foot, transform.ToScreen(x, visible.Bottom));
            var length = x % (5 * step) == 0 ? 9 : 4;
            context.DrawLine(ArenaPalette.Tick, foot, new Point(foot.X, foot.Y + length));
        }

        for (var y = floor + step; y <= visible.Bottom; y += step)
            DrawGuide(context, transform.ToScreen(left, y), transform.ToScreen(right, y));
    }

    private static void DrawGuide(DrawingContext context, Point start, Point end)
    {
        context.DrawLine(ArenaPalette.GridShadow, start, end);
        context.DrawLine(ArenaPalette.Grid, start, end);
    }

    private static void DrawEdge(DrawingContext context, double x, double y, int inward)
    {
        var top = new Point(x, y - 13);
        var foot = new Point(x, y);
        var tip = new Point(x + inward * 15, y);
        context.DrawLine(ArenaPalette.EdgeShadow, top, foot);
        context.DrawLine(ArenaPalette.EdgeShadow, foot, tip);
        context.DrawLine(ArenaPalette.Edge, top, foot);
        context.DrawLine(ArenaPalette.Edge, foot, tip);
    }
}
