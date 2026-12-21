using Avalonia;
using Avalonia.Media;
using Kageyomi.Core;
using Kageyomi.Rendering.Geometry;
using Kageyomi.Rendering.Models;

namespace Kageyomi.Rendering.Renderers;

/// <summary>Параметры процедурного рисунка в экранных координатах.</summary>
internal readonly record struct CombatEffectVisual(
    CombatEventType Type, Point Center, double Radius, double Progress, double Opacity);

/// <summary>
/// Независимые от времени отрисовки эффекты. Координата и возраст приходят
/// из RenderFrame; при перемотке тот же кадр даёт тот же рисунок.
/// </summary>
internal sealed class CombatEffectRenderer
{
    private readonly HitEffectRenderer _hit = new();

    public void Draw(DrawingContext context, in CoordinateTransform camera, in RenderImpact impact) =>
        _hit.Draw(context, in camera, in impact);

    public void Draw(DrawingContext context, in CoordinateTransform camera, in RenderCombatEffect effect)
    {
        if (!camera.IsValid || !effect.IsVisible) return;

        if (ContactEffectRenderer.IsContact(effect.Type))
        {
            ContactEffectRenderer.Draw(context, in camera, in effect);
            return;
        }

        if (Sample(in camera, in effect) is not { } visual) return;
        DrawBurst(context, in visual, camera.Scale);
    }

    internal static CombatEffectVisual? Sample(in CoordinateTransform camera, in RenderCombatEffect effect)
    {
        if (!camera.IsValid || !effect.IsVisible) return null;
        double t = (double)effect.Age / effect.DurationFrames;
        double radius = effect.Type switch
        {
            CombatEventType.Burst => .45 + 2.45 * (1 - (1 - t) * (1 - t)),
            _ => 0
        };
        if (radius == 0) return null;
        var center = camera.ToScreen(effect.X, effect.Y);
        var screenRadius = radius * camera.Scale;
        if (!double.IsFinite(center.X) || !double.IsFinite(center.Y) || !double.IsFinite(screenRadius)) return null;
        return new(effect.Type, center, screenRadius, t, (1 - t) * (1 - t));
    }

    private static readonly Color BurstInk = Color.Parse("#554368");
    private static readonly Color BurstPigment = Color.Parse("#A99ABC");

    internal static InkEffectShape CreateBurst(in CombatEffectVisual v, double scale)
    {
        // Энсо: один незамкнутый круг кисти с естественным изменением
        // давления. Не два правильных концентрических кольца.
        return InkEffectBrush.Arc(v.Center, v.Radius, 1,
            Math.Min(v.Radius * .32, (.17 + .045 * v.Progress) * scale),
            -.84, 2 * Math.PI - .44, 1, 317, roughness: .043);
    }

    private static void DrawBurst(DrawingContext context, in CombatEffectVisual v, double scale)
    {
        InkEffectBrush.Draw(context, CreateBurst(in v, scale), BurstInk, BurstPigment, v.Opacity);
        // Мелкие пятна туши на внешнем крае волны, не равномерные лучи.
        for (int i = 0; i < 6; i++)
        {
            double a = -.70 + i * .91 + .21 * InkEffectBrush.Noise(331, i);
            double distance = v.Radius + (.035 + .10 * v.Progress +
                .11 * InkEffectBrush.Noise(347, i)) * scale;
            var tip = new Point(v.Center.X + Math.Cos(a) * distance,
                v.Center.Y + Math.Sin(a) * distance);
            var tail = new Point(tip.X - Math.Cos(a) * .09 * scale - Math.Sin(a) * .035 * scale,
                tip.Y - Math.Sin(a) * .09 * scale + Math.Cos(a) * .035 * scale);
            InkEffectBrush.DrawFleck(context, tail, tip, (.013 + .019 * InkEffectBrush.Noise(349, i)) * scale,
                i % 2 == 0 ? BurstInk : BurstPigment, .72 * v.Opacity);
        }
    }
}
