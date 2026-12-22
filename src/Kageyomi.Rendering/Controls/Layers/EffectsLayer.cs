
using Avalonia.Controls;
using Avalonia.Media;
using Kageyomi.Rendering.Geometry;
using Kageyomi.Rendering.Models;
using Kageyomi.Rendering.Renderers;

namespace Kageyomi.Rendering.Controls.Layers;

/// <summary>
/// Независимый слой визуальных эффектов.
/// </summary>
internal sealed class EffectsLayer : Control
{

    internal static bool SkipEmptyInvalidation { get; set; } = true;

    private readonly FrameEffectsRenderer _renderer = new();

    private RenderFrame _frame;
    private CoordinateTransform _camera;

    public EffectsLayer()
    {
        IsHitTestVisible = false;
    }

    public void UpdateFrame(in RenderFrame frame)
    {
        bool changed = _frame.Impact != frame.Impact ||
            !Equals(_frame.CombatEffects, frame.CombatEffects) ||
            !Equals(_frame.Projectiles, frame.Projectiles) ||
            _frame.Player1.AttackTrail != frame.Player1.AttackTrail ||
            _frame.Player2.AttackTrail != frame.Player2.AttackTrail;
        _frame = frame;

        if (changed)
            InvalidateVisual();
    }

    public void UpdateCamera(in CoordinateTransform camera)
    {
        _camera = camera;
        if (!SkipEmptyInvalidation || _frame.Impact is { IsVisible: true } ||
            _frame.CombatEffects is { Count: > 0 } || _frame.Projectiles is { Count: > 0 } ||
            _frame.Player1.AttackTrail.HasStroke || _frame.Player2.AttackTrail.HasStroke)
            InvalidateVisual();
    }

    public override void Render(
        DrawingContext context)
    {
        base.Render(context);

        _renderer.Draw(context, in _camera, in _frame);
    }
}
