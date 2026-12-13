
using Avalonia.Controls;
using Avalonia.Media;
using YomiLite.Rendering.Geometry;
using YomiLite.Rendering.Models;
using YomiLite.Rendering.Renderers;

namespace YomiLite.Rendering.Controls.Layers;

/// <summary>
/// Независимый слой визуальных эффектов.
/// </summary>
internal sealed class EffectsLayer : Control
{

    internal static bool SkipEmptyInvalidation { get; set; } = true;

    private readonly HitEffectRenderer _renderer =
        new();

    private RenderFrame _frame;
    private CoordinateTransform _camera;

    public EffectsLayer()
    {
        IsHitTestVisible = false;
    }

    public void UpdateFrame(in RenderFrame frame)
    {
        bool changed = _frame.Impact != frame.Impact;
        _frame = frame;

        if (changed)
            InvalidateVisual();
    }

    public void UpdateCamera(in CoordinateTransform camera)
    {
        _camera = camera;
        if (!SkipEmptyInvalidation || _frame.Impact is { IsVisible: true })
            InvalidateVisual();
    }

    public override void Render(
        DrawingContext context)
    {
        base.Render(context);

        if (_frame.Impact is not RenderImpact impact ||
            !impact.IsVisible)
        {
            return;
        }

        if (!_camera.IsValid)
            return;

        _renderer.Draw(
            context,
            in _camera,
            in impact);
    }
}
