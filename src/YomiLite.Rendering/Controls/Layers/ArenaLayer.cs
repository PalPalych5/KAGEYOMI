using Avalonia.Controls;
using Avalonia.Media;
using YomiLite.Rendering.Geometry;
using YomiLite.Rendering.Renderers;

namespace YomiLite.Rendering.Controls.Layers;

internal sealed class ArenaLayer : Control
{
    internal static bool SkipEmptyInvalidation { get; set; } = true;

    private CoordinateTransform _camera;
    private bool _showGrid;

    public ArenaLayer()
    {
        IsHitTestVisible = false;
    }

    public void UpdateCamera(in CoordinateTransform camera, bool showGrid)
    {
        var shouldRedraw = !SkipEmptyInvalidation || showGrid || _showGrid;
        _camera = camera;
        _showGrid = showGrid;
        if (shouldRedraw)
            InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        ArenaRenderer.DrawGeometry(context, in _camera, Bounds.Size, _showGrid);
    }
}
