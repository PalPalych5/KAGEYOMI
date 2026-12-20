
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

    private readonly CombatEffectRenderer _renderer =
        new();

    private readonly ProjectileRenderer _projectileRenderer = new();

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

        if (!_camera.IsValid)
            return;

        // Ударный мазок рисуем поверх силуэтов, перед более яркими
        // эффектами контакта. Иначе вытянутая ударная рука скрывает его.
        AttackTrailRenderer.Draw(context, in _camera, _frame.Player1.AttackTrail, true);
        AttackTrailRenderer.Draw(context, in _camera, _frame.Player2.AttackTrail, false);

        // Снаряды рисуются до вспышек столкновений. Исчезают вместе с записью в снимке.
        if (_frame.Projectiles is { } projectiles)
            foreach (var projectile in projectiles)
                _projectileRenderer.Draw(context, in _camera, in projectile);

        // Старый низкоуровневый Impact остаётся для демонстрационного режима.
        if (_frame.Impact is { IsVisible: true } impact)
            _renderer.Draw(context, in _camera, in impact);

        if (_frame.CombatEffects is not { } effects)
            return;

        foreach (var effect in effects)
            _renderer.Draw(context, in _camera, in effect);
    }
}
