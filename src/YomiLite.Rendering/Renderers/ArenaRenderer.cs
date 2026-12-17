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

    private const int MajorTickPeriod = 5;
    private const int MaxTicks = 256;
    private const double MinMinorSpacingPx = 16;
    private const double MinorTickLength = 5;
    private const double MajorTickLength = 11;

    internal static void DrawGeometry(DrawingContext context, in CoordinateTransform transform, Size viewport, bool showGrid)
    {
        if (!transform.IsValid)
            return;

        if (!showGrid)
            return;

        if (transform.VisibleWorldBounds.Width > 0)
            DrawGroundMarkers(context, in transform);

        if (transform.Left >= -24 && transform.Left <= viewport.Width + 24)
            DrawEdge(context, transform.Left, transform.GroundY, 1);
        if (transform.Right >= -24 && transform.Right <= viewport.Width + 24)
            DrawEdge(context, transform.Right, transform.GroundY, -1);
    }

    internal static (double Step, bool ShowMinor) CalculateMarkerStep(in CoordinateTransform transform)
    {
        var visibleWidth = transform.VisibleWorldBounds.Width;
        var showMinor = transform.Scale >= MinMinorSpacingPx;
        var baseStep = showMinor ? 1d : MajorTickPeriod;
        var minWorldStep = Math.Max(baseStep, Math.Ceiling(visibleWidth / (MaxTicks - 1)));
        var step = showMinor && minWorldStep <= 1
            ? 1d
            : Math.Ceiling(minWorldStep / MajorTickPeriod) * MajorTickPeriod;
        return (step, step == 1d);
    }

    private static void DrawGroundMarkers(DrawingContext context, in CoordinateTransform transform)
    {
        var visible = transform.VisibleWorldBounds;
        var floor = transform.WorldFloorY;
        var left = Math.Max(visible.Left, transform.WorldLeft);
        var right = Math.Min(visible.Right, transform.WorldRight);
        if (left >= right) return;

        var (step, _) = CalculateMarkerStep(in transform);
        for (var x = Math.Ceiling(left / step) * step; x <= right; x += step)
        {
            if (Math.Abs(x - transform.WorldLeft) < 1e-6 || Math.Abs(x - transform.WorldRight) < 1e-6)
                continue;

            var isMajor = Math.Abs((long)Math.Round(x)) % MajorTickPeriod == 0;
            var foot = transform.ToScreen(x, floor);
            var length = isMajor ? MajorTickLength : MinorTickLength;
            context.DrawLine(isMajor ? ArenaPalette.MajorTick : ArenaPalette.MinorTick, foot, new Point(foot.X, foot.Y + length));
        }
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
