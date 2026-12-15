
using Avalonia.Controls;
using Avalonia.Media;
using YomiLite.Core;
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
        bool changed = _frame.Impact != frame.Impact ||
            !Equals(_frame.CombatEffects, frame.CombatEffects);
        _frame = frame;

        if (changed)
            InvalidateVisual();
    }

    public void UpdateCamera(in CoordinateTransform camera)
    {
        _camera = camera;
        if (!SkipEmptyInvalidation || _frame.Impact is { IsVisible: true } ||
            _frame.CombatEffects is { Count: > 0 })
            InvalidateVisual();
    }

    public override void Render(
        DrawingContext context)
    {
        base.Render(context);

        if (!_camera.IsValid)
            return;

        // Старый низкоуровневый Impact остаётся для демонстрационного режима.
        if (_frame.Impact is { IsVisible: true } impact)
            _renderer.Draw(context, in _camera, in impact);

        if (_frame.CombatEffects is not { } effects)
            return;

        foreach (var effect in effects)
        {
            // Пока подключаем существующий рисунок попадания. Остальные
            // события уже проецируются; их собственные стили — следующий этап.
            if (effect.Type is CombatEventType.Hit or CombatEventType.Trade)
            {
                var hit = new RenderImpact(effect.X, effect.Y, effect.Age);
                _renderer.Draw(context, in _camera, in hit);
            }
        }
    }
}
