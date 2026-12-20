using Avalonia;
using Avalonia.Media;
using Kageyomi.Core;
using Kageyomi.Rendering.Geometry;
using Kageyomi.Rendering.Models;

namespace Kageyomi.Rendering.Renderers;

internal readonly record struct ContactVisual(
    CombatEventType Type, Point Center, double Scale, int Direction,
    double Progress, double Travel, double FlashOpacity, double ParticleOpacity);

internal readonly record struct ContactSpark(
    Point Tail, Point Tip, double HalfWidth, double Opacity, bool Bright);

/// <summary>
/// Короткие вспышки контакта, направленные осколки и упругий след блока.
/// Все параметры определяются кадром: нет генератора случайных чисел и часов рендера.
/// </summary>
internal static class ContactEffectRenderer
{
    private readonly record struct SparkSpec(double Angle, double Speed, double Length,
        double Width, double Delay, int Side, bool Bright);

    // Углы, длины и толщины намеренно различаются: не равномерные лучи по кругу.
    private static readonly SparkSpec[] HitSparks =
    {
        new(-.10, .96, .40, .044, 0, 1, true),
        new(-.36, 1.12, .32, .022, 0, 1, true),
        new( .30, .89, .30, .039, 0, 1, false),
        new(-.82, .77, .23, .025, 0, 1, true),
        new( .72, .68, .25, .026, 0, 1, true),
        new(-1.21,.86, .16, .017, .05, 1, false),
        new( .07, 1.28, .12, .018, .11, 1, true),
        new( .99, .53, .12, .019, .06, 1, false),
        new(-.53, .59, .11, .018, .13, 1, false),
        new(-2.39,.45, .16, .026, 0, 1, false),
        new(2.72, .39, .13, .019, .04, 1, true),
        new(-1.64,.57, .09, .016, .12, 1, true),
        new( .47, 1.02, .10, .014, .19, 1, false)
    };

    private static readonly SparkSpec[] BlockSparks =
    {
        new(-.95, .84, .27, .034, 0, 1, true),
        new(1.13, .78, .23, .030, 0, 1, true),
        new(-.57, .62, .18, .017, 0, 1, false),
        new( .66, .64, .21, .021, 0, 1, false),
        new(-1.42,.82, .13, .014, .07, 1, true),
        new(1.48, .68, .13, .018, .05, 1, false),
        new(-.12, .46, .14, .020, .07, 1, true),
        new(-.76, .95, .09, .015, .16, 1, false),
        new( .98, .87, .09, .016, .17, 1, true)
    };

    private static readonly SparkSpec[] ClashSparks =
    {
        new(-.37, 1.05, .34, .040, 0, 1, true),
        new( .18, .99, .30, .032, 0, -1, true),
        new( .58, .86, .29, .029, 0, 1, false),
        new(-.72, 1.03, .32, .026, 0, -1, false),
        new(-1.11,.84, .26, .029, 0, 1, true),
        new(1.26, .87, .25, .026, 0, -1, true),
        new(-.04, 1.16, .16, .017, .03, -1, true),
        new( .11, 1.25, .13, .019, .08, 1, true),
        new( .92, .68, .15, .023, .06, 1, false),
        new(-.92, .76, .12, .019, .10, -1, true),
        new(-1.42,.73, .12, .017, .12, 1, false),
        new(1.46, .65, .12, .018, .11, -1, false),
        new( .38, .77, .10, .014, .17, -1, false),
        new(-.56, .95, .09, .015, .18, 1, true)
    };

    private static SparkSpec[] Specs(CombatEventType type) => type switch
    {
        CombatEventType.Block => BlockSparks,
        CombatEventType.Clash => ClashSparks,
        _ => HitSparks
    };

    internal static ContactVisual? Sample(in CoordinateTransform camera, in RenderCombatEffect effect)
    {
        if (effect.Type is not (CombatEventType.Hit or CombatEventType.Trade or CombatEventType.Block or CombatEventType.Clash)
            || !camera.IsValid || !effect.IsVisible) return null;
        var center = camera.ToScreen(effect.X, effect.Y);
        if (!double.IsFinite(center.X) || !double.IsFinite(center.Y)) return null;

        double t = (double)effect.Age / effect.DurationFrames;
        int direction = effect.DirectionX < 0 ? -1 : 1;
        if (effect.Type == CombatEventType.Block) direction = -direction;
        if (effect.Type == CombatEventType.Clash) direction = 1;
        double flash = Math.Pow(Math.Max(0, 1 - effect.Age / 5.0), 2);
        return new(effect.Type, center, camera.Scale, direction, t,
            1 - (1 - t) * (1 - t), flash, Math.Pow(1 - t, 1.8));
    }

    internal static int SparkCount(CombatEventType type) => Specs(type).Length;

    internal static ContactSpark? SampleSpark(in ContactVisual v, int index)
    {
        var spec = Specs(v.Type)[index];
        if (v.Progress < spec.Delay) return null;
        double t = (v.Progress - spec.Delay) / (1 - spec.Delay);
        double travel = 1 - (1 - t) * (1 - t);
        double sign = v.Direction * spec.Side;
        double dx = Math.Cos(spec.Angle) * sign;
        double dy = Math.Sin(spec.Angle);
        double distance = (.10 + spec.Speed * (.20 + .80 * travel)) * v.Scale;
        double gravity = .17 * t * t * v.Scale;
        var tip = new Point(v.Center.X + dx * distance, v.Center.Y + dy * distance + gravity);
        double length = Math.Min(distance, spec.Length * (1 - .70 * t) * v.Scale);
        var tail = new Point(tip.X - dx * length, tip.Y - dy * length - .08 * t * t * v.Scale);
        double opacity = Math.Pow(1 - t, 1.7) * v.ParticleOpacity;
        return new(tail, tip, spec.Width * (1 - .75 * t) * v.Scale, opacity, spec.Bright);
    }

    public static void Draw(DrawingContext context, in CoordinateTransform camera, in RenderCombatEffect effect)
    {
        if (Sample(in camera, in effect) is not { } v) return;
        bool block = v.Type == CombatEventType.Block;
        bool clash = v.Type == CombatEventType.Clash;
        // Тёмная охра / стальная сине-серая на светлом фоне арены,
        // светлые грани остаются читаемыми на чёрном силуэте.
        var shadow = Color.Parse(block ? "#405869" : "#80512A");
        var edge = Color.Parse(block ? "#80B8D1" : "#E89C4C");
        var light = Color.Parse(block ? "#E9F9FF" : "#FFF4D8");

        if (v.FlashOpacity > 0)
        {
            // Мягкое свечение без контура и плоского белого диска.
            double width = (clash ? .44 : block ? .34 : .47) * v.Scale;
            double height = (clash ? .56 : block ? .47 : .30) * v.Scale;
            context.DrawEllipse(Glow(edge, light, v.FlashOpacity), null, v.Center, width, height);
        }

        if (block)
        {
            // Одна открытая дуга показывает поглощение удара, а не магический щит.
            double alpha = Math.Pow(1 - v.Progress, 3.2);
            double radius = (.17 + .25 * v.Travel) * v.Scale;
            DrawCrescent(context, in v, radius, .105 * v.Scale, shadow, .72 * alpha);
            DrawCrescent(context, in v, radius, .058 * v.Scale, edge, alpha);
            DrawCrescent(context, in v, radius + .014 * v.Scale, .026 * v.Scale, light, alpha);
        }

        for (int i = 0; i < SparkCount(v.Type); i++)
        {
            if (SampleSpark(in v, i) is not { } spark || spark.Opacity < .015) continue;

            // Вместо отрезков с круглыми концами — сужающиеся штрихи.
            Shard(context, spark.Tail, spark.Tip, spark.HalfWidth, shadow, .70 * spark.Opacity);
            if (spark.Bright)
                Shard(context, spark.Tail, spark.Tip, spark.HalfWidth * .52, light, spark.Opacity);
            else
                Shard(context, spark.Tail, spark.Tip, spark.HalfWidth * .58, edge, .92 * spark.Opacity);
        }

        if (v.FlashOpacity <= 0) return;
        double s = v.Scale;
        if (clash)
        {
            // Короткое светлое ядро встречи, без условного креста.
            Shard(context, Offset(v.Center, -.065 * s, .32 * s),
                Offset(v.Center, .035 * s, -.38 * s), .075 * s, edge, v.FlashOpacity);
            Shard(context, Offset(v.Center, -.032 * s, .25 * s),
                Offset(v.Center, .02 * s, -.31 * s), .047 * s, light, v.FlashOpacity);
        }
        else if (!block)
        {
            // Несимметричная вспышка вытянута по направлению удара.
            double d = v.Direction * s;
            Shard(context, Offset(v.Center, -.21 * d, .055 * s),
                Offset(v.Center, .36 * d, -.11 * s), .104 * s, edge, v.FlashOpacity);
            Shard(context, Offset(v.Center, -.13 * d, .035 * s),
                Offset(v.Center, .29 * d, -.09 * s), .062 * s, light, v.FlashOpacity);
        }
    }

    private static void DrawCrescent(DrawingContext context, in ContactVisual v,
        double radius, double thickness, Color color, double opacity)
    {
        const int steps = 18;
        var points = new Point[2 * (steps + 1)];
        for (int i = 0; i <= steps; i++)
        {
            double u = (double)i / steps;
            double angle = -1.32 + 2.46 * u;
            double taper = Math.Pow(Math.Sin(Math.PI * u), .8);
            double half = thickness * taper / 2;
            var dx = v.Direction * Math.Cos(angle);
            var dy = Math.Sin(angle);
            points[i] = Offset(v.Center, dx * (radius + half), dy * (radius + half) * 1.60);
            points[points.Length - 1 - i] =
                Offset(v.Center, dx * (radius - half), dy * (radius - half) * 1.60);
        }
        Fill(context, points, color, opacity);
    }

    private static void Shard(DrawingContext context, Point tail, Point tip,
        double halfWidth, Color color, double opacity)
    {
        double dx = tip.X - tail.X, dy = tip.Y - tail.Y;
        double length = Math.Sqrt(dx * dx + dy * dy);
        if (length <= 0 || halfWidth <= 0 || opacity <= 0) return;
        double nx = -dy / length * halfWidth, ny = dx / length * halfWidth;
        var waist = Offset(tail, .64 * dx, .64 * dy);
        Fill(context, new[]
        {
            tail, Offset(waist, nx, ny), tip,
            Offset(waist, -.74 * nx, -.74 * ny)
        }, color, opacity);
    }

    private static Point Offset(Point p, double dx, double dy) => new(p.X + dx, p.Y + dy);

    private static void Fill(DrawingContext context, Point[] points, Color color, double opacity)
    {
        var geometry = new StreamGeometry();
        using (var path = geometry.Open())
        {
            path.BeginFigure(points[0], true);
            for (int i = 1; i < points.Length; i++) path.LineTo(points[i]);
            path.EndFigure(true);
        }
        context.DrawGeometry(new SolidColorBrush(Alpha(color, opacity)), null, geometry);
    }

    private static Color Alpha(Color color, double opacity) =>
        Color.FromArgb((byte)Math.Round(255 * Math.Clamp(opacity, 0, 1)), color.R, color.G, color.B);

    private static RadialGradientBrush Glow(Color edge, Color light, double opacity) => new()
    {
        Center = new RelativePoint(.5, .5, RelativeUnit.Relative),
        GradientOrigin = new RelativePoint(.5, .5, RelativeUnit.Relative),
        RadiusX = new RelativeScalar(.5, RelativeUnit.Relative),
        RadiusY = new RelativeScalar(.5, RelativeUnit.Relative),
        GradientStops = new GradientStops
        {
            new(Alpha(light, .86 * opacity), 0),
            new(Alpha(light, .52 * opacity), .24),
            new(Alpha(edge, .30 * opacity), .46),
            new(Alpha(edge, .12 * opacity), .70),
            new(Alpha(edge, 0), 1)
        }
    };
}
