using Avalonia.Media;
using Kageyomi.Rendering.Geometry;
using Kageyomi.Rendering.Models;

namespace Kageyomi.Rendering.Renderers;

/// <summary>
/// Общая отрисовка эффектов готового визуального кадра для боя и прогноза.
/// Не создаёт событий, не продвигает симуляцию и не хранит предыдущий кадр.
/// </summary>
internal sealed class FrameEffectsRenderer
{
    private readonly CombatEffectRenderer _combat = new();
    private readonly ProjectileRenderer _projectile = new();

    internal void Draw(DrawingContext context, in CoordinateTransform camera,
        in RenderFrame frame, int? forecastBaseFrameIndex = null)
    {
        if (!camera.IsValid)
            return;

        // Ударные мазки — поверх силуэтов, снаряды — перед вспышками контакта.
        AttackTrailRenderer.Draw(context, in camera, frame.Player1.AttackTrail, true);
        AttackTrailRenderer.Draw(context, in camera, frame.Player2.AttackTrail, false);

        if (frame.Projectiles is { } projectiles)
            foreach (var projectile in projectiles)
                _projectile.Draw(context, in camera, in projectile);

        // Старый Impact используется только в демонстрационном режиме.
        if (forecastBaseFrameIndex is null && frame.Impact is { IsVisible: true } impact)
            _combat.Draw(context, in camera, in impact);

        if (frame.CombatEffects is not { } effects)
            return;

        foreach (var effect in effects)
            if (ShouldDrawCombatEffect(in effect, frame.FrameIndex, forecastBaseFrameIndex))
                _combat.Draw(context, in camera, in effect);
    }

    internal static bool ShouldDrawCombatEffect(in RenderCombatEffect effect,
        int frameIndex, int? forecastBaseFrameIndex) =>
        effect.IsVisible &&
        // Прогноз наследует историю визуального кадра (в том числе возраст
        // эффектов), но не должен повторно рисовать уже произошедший контакт.
        (forecastBaseFrameIndex is not int baseIndex || (long)frameIndex - effect.Age > baseIndex);
}
