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

        if (effect.Type is CombatEventType.Hit or CombatEventType.Trade or CombatEventType.Block or CombatEventType.Clash)
        {
            ContactEffectRenderer.Draw(context, in camera, in effect);
            return;
        }

        if (Sample(in camera, in effect) is not { } visual) return;
        switch (visual.Type)
        {
            case CombatEventType.Parry: DrawParry(context, in visual, camera.Scale); break;
            case CombatEventType.Burst: DrawBurst(context, in visual, camera.Scale); break;
        }
    }

    internal static CombatEffectVisual? Sample(in CoordinateTransform camera, in RenderCombatEffect effect)
    {
        if (!camera.IsValid || !effect.IsVisible) return null;
        double t = (double)effect.Age / effect.DurationFrames;
        double radius = effect.Type switch
        {
            CombatEventType.Parry => .32 + .85 * t,
            CombatEventType.Burst => .45 + 2.45 * (1 - (1 - t) * (1 - t)),
            _ => 0
        };
        if (radius == 0) return null;
        var center = camera.ToScreen(effect.X, effect.Y);
        var screenRadius = radius * camera.Scale;
        if (!double.IsFinite(center.X) || !double.IsFinite(center.Y) || !double.IsFinite(screenRadius)) return null;
        return new(effect.Type, center, screenRadius, t, (1 - t) * (1 - t));
    }

    private static void DrawParry(DrawingContext context, in CombatEffectVisual v, double scale)
    {
        // Тонкая бирюзовая звезда с яркой вертикальной и горизонтальной осями.
        var edge = MakePen(0x45, 0xFF, 0xCD, v.Opacity, .034 * scale);
        var core = MakePen(0xF2, 0xFF, 0xFA, v.Opacity, .022 * scale);
        for (int i = 0; i < 8; i++)
        {
            double a = i * Math.PI / 4;
            double b = (i + 1) * Math.PI / 4;
            var start = Polar(v.Center, v.Radius * (i % 2 == 0 ? 1 : .22), a);
            var end = Polar(v.Center, v.Radius * (i % 2 == 0 ? .22 : 1), b);
            context.DrawLine(edge, start, end);
        }
        for (int i = 0; i < 4; i++)
            context.DrawLine(core, v.Center, Polar(v.Center, v.Radius * .72, i * Math.PI / 2));
    }

    private static void DrawBurst(DrawingContext context, in CombatEffectVisual v, double scale)
    {
        // Большая фиолетовая ударная волна, светлое внутреннее кольцо и лучи.
        var outer = MakePen(0xBA, 0x7B, 0xFF, v.Opacity, .09 * scale);
        var inner = MakePen(0xF0, 0xE2, 0xFF, .85 * v.Opacity, .035 * scale);
        context.DrawEllipse(null, outer, v.Center, v.Radius, v.Radius);
        double innerRadius = v.Radius * .73;
        context.DrawEllipse(null, inner, v.Center, innerRadius, innerRadius);
        for (int i = 0; i < 12; i++)
        {
            double a = i * Math.PI / 6 + .11;
            context.DrawLine(inner, Polar(v.Center, v.Radius * .86, a), Polar(v.Center, v.Radius * 1.12, a));
        }
    }

    private static Pen MakePen(byte r, byte g, byte b, double opacity, double width)
    {
        var alpha = (byte)Math.Round(255 * Math.Clamp(opacity, 0, 1));
        return new Pen(new SolidColorBrush(Color.FromArgb(alpha, r, g, b)), Math.Max(.5, width));
    }

    private static Point Polar(Point center, double radius, double angle) =>
        new(center.X + radius * Math.Cos(angle), center.Y + radius * Math.Sin(angle));

}
