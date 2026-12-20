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

internal sealed record ContactFlash(Point[] Pigment, Point[] Paper, double Opacity);
internal sealed record ContactInkDrop(Point Center, Point[] Contour, double Opacity, bool Bright);

/// <summary>
/// Контакт — короткая светлая вспышка и компактные брызги туши.
/// Длинный каллиграфический след принадлежит движению конечности, не попаданию.
/// </summary>
internal static class ContactEffectRenderer
{
    private readonly record struct SparkSpec(double Angle, double Speed, double Length,
        double Width, double Delay, int Side, bool Bright);

    // Hit: большая часть капель продолжает движение атаки, несколько
    // мелких разлетаются обратно. Ни одна частица не является длинным лучом.
    private static readonly SparkSpec[] HitSparks =
    {
        new(-.12, .68, .100, .048, 0, 1, true),
        new(-.54, .79, .085, .039, 0, 1, false),
        new( .40, .61, .095, .044, 0, 1, false),
        new(-1.10,.51, .060, .027, 0, 1, true),
        new( .94, .46, .076, .034, 0, 1, false),
        new( 2.41,.34, .050, .022, 0, 1, false),
        new(-2.51,.36, .053, .025, .04, 1, true),
        new( .15, .84, .047, .020, .07, 1, false)
    };

    // Block: более мелкий и тесный веер в сторону отражённого удара.
    private static readonly SparkSpec[] BlockSparks =
    {
        new(-.96, .48, .074, .034, 0, 1, true),
        new(1.13, .45, .064, .025, 0, 1, false),
        new(-.57, .56, .084, .040, 0, 1, true),
        new( .66, .39, .061, .022, 0, 1, false),
        new(-1.42,.37, .048, .017, .06, 1, true),
        new(1.48, .36, .052, .023, .10, 1, false)
    };

    // Parry: резкий выброс вверх и в обе стороны, зелёно-золотистый пигмент.
    private static readonly SparkSpec[] ParrySparks =
    {
        new(-.64, .79, .090, .042, 0, 1, true),
        new(-.44, .75, .080, .035, 0, -1, false),
        new(-1.18,.87, .095, .038, 0, 1, false),
        new(-1.36,.74, .070, .029, 0, -1, true),
        new(-.15, .51, .060, .026, 0, 1, false),
        new( .13, .47, .070, .031, 0, -1, true),
        new(-.95, .63, .040, .018, .06, 1, true),
        new(-.78, .65, .047, .020, .08, -1, false)
    };

    // Clash: одна вспышка в общей точке контакта, две встречные группы капель.
    private static readonly SparkSpec[] ClashSparks =
    {
        new(-.37, .84, .105, .046, 0, 1, true),
        new( .18, .83, .092, .039, 0, -1, false),
        new( .58, .69, .076, .028, 0, 1, false),
        new(-.72, .79, .098, .032, 0, -1, true),
        new(-1.11,.60, .070, .033, 0, 1, false),
        new(1.26, .65, .068, .031, 0, -1, true),
        new(-.25, .48, .050, .018, .07, 1, true),
        new( .52, .58, .056, .021, .10, -1, false)
    };

    private readonly record struct Palette(Color Ink, Color Pigment, Color Paper);

    private static readonly Palette HitColors = new(Color.Parse("#694330"),
        Color.Parse("#D7A55D"), Color.Parse("#FFF3D7"));
    private static readonly Palette BlockColors = new(Color.Parse("#344F60"),
        Color.Parse("#9FC9D6"), Color.Parse("#E2F3F4"));
    private static readonly Palette ParryColors = new(Color.Parse("#286358"),
        Color.Parse("#A4D9A0"), Color.Parse("#F4F6D0"));
    private static readonly Palette ClashColors = new(Color.Parse("#74422D"),
        Color.Parse("#BD9358"), Color.Parse("#FFF6E5"));

    private static Palette Colors(CombatEventType type) => type switch
    {
        CombatEventType.Block => BlockColors,
        CombatEventType.Parry => ParryColors,
        CombatEventType.Clash => ClashColors,
        _ => HitColors
    };

    internal static bool IsContact(CombatEventType type) =>
        type is CombatEventType.Hit or CombatEventType.Trade or CombatEventType.Block
            or CombatEventType.Parry or CombatEventType.Clash;

    private static SparkSpec[] Specs(CombatEventType type) => type switch
    {
        CombatEventType.Hit or CombatEventType.Trade => HitSparks,
        CombatEventType.Block => BlockSparks,
        CombatEventType.Parry => ParrySparks,
        CombatEventType.Clash => ClashSparks,
        _ => Array.Empty<SparkSpec>()
    };

    internal static int FlashFrames(CombatEventType type) => type switch
    {
        CombatEventType.Block => 3,
        CombatEventType.Parry => RenderCombatEffect.ParryFlashFrames,
        CombatEventType.Clash => 5,
        _ => 4
    };

    internal static ContactVisual? Sample(in CoordinateTransform camera, in RenderCombatEffect effect)
    {
        if (!IsContact(effect.Type) || !camera.IsValid || !effect.IsVisible) return null;
        var center = camera.ToScreen(effect.X, effect.Y);
        if (!double.IsFinite(center.X) || !double.IsFinite(center.Y)) return null;

        double t = (double)effect.Age / effect.DurationFrames;
        int direction = effect.DirectionX < 0 ? -1 : 1;
        if (effect.Type == CombatEventType.Block) direction = -direction;
        if (effect.Type is CombatEventType.Clash or CombatEventType.Parry) direction = 1;
        double flash = Math.Pow(Math.Max(0, 1 - (double)effect.Age / FlashFrames(effect.Type)), 1.35);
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
        double distance = (.065 + spec.Speed * (.14 + .86 * travel)) * v.Scale;
        double gravity = .13 * t * t * v.Scale;
        var tip = new Point(v.Center.X + dx * distance, v.Center.Y + dy * distance + gravity);
        double length = Math.Min(distance, spec.Length * (1 - .55 * t) * v.Scale);
        // Обе границы капли падают одинаково; за частицей не тянется луч.
        var tail = new Point(tip.X - dx * length, tip.Y - dy * length);
        double opacity = Math.Pow(1 - t, 1.7) * v.ParticleOpacity;
        return new(tail, tip, spec.Width * (1 - .62 * t) * v.Scale, opacity, spec.Bright);
    }

    internal static ContactFlash? CreateFlash(in ContactVisual v)
    {
        if (!IsContact(v.Type) || v.FlashOpacity <= 0) return null;

        double grow = Math.Min(1, v.Travel * 2.8);
        var pigment = new Point[28];
        var paper = new Point[pigment.Length];
        for (int i = 0; i < pigment.Length; i++)
        {
            double a = 2 * Math.PI * i / pigment.Length;
            double x, y, innerX, innerY;
            if (v.Type == CombatEventType.Block)
            {
                // Короткий дуговой отпечаток, открытый в сторону
                // отражённых капель. Не сплошной диск.
                bool outer = i < 14;
                double t = (outer ? i : 27 - i) / 13d;
                double angle = -1.12 + 2.24 * t;
                double taper = Math.Sin(Math.PI * t);
                double radius = (.28 + .04 * grow) * (1 + .035 * Math.Sin(13 * t));
                double thickness = .105 * taper;
                double r = radius - (outer ? 0 : thickness);
                x = .22 - r * Math.Cos(angle);
                y = r * Math.Sin(angle);
                double lightR = radius - (outer ? .025 : .075) * taper;
                innerX = .22 - lightR * Math.Cos(angle);
                innerY = lightR * Math.Sin(angle);
            }
            else
            {
                double rough = 1 + .07 * Math.Sin(5 * a + .7) +
                    .045 * (InkEffectBrush.Noise(43 + (int)v.Type * 37, i) - .5);
                double radius = (.21 + .055 * grow) * rough;
                if (v.Type is CombatEventType.Hit or CombatEventType.Trade)
                {
                    // Направленный короткий выплеск: плотный корень
                    // у контакта и несколько заострённых кромок вперёд.
                    double forward = Math.Max(0, Math.Cos(a));
                    double spikes = .68 + .32 * Math.Pow(Math.Abs(Math.Cos(3 * a)), 2);
                    x = radius * Math.Cos(a) * (.79 + .76 * forward) * spikes + .065;
                    y = radius * Math.Sin(a) * (.78 + .23 * forward) * spikes;
                    innerX = x * .73;
                    innerY = y * .64;
                }
                else if (v.Type == CombatEventType.Parry)
                {
                    // Яркая резкая вспышка с длинными верхними
                    // кончиками, между которыми виден фон.
                    double spike = .30 + 1.03 * Math.Pow(Math.Abs(Math.Cos(3 * a + .20)), 5);
                    x = radius * Math.Cos(a) * spike;
                    y = radius * Math.Sin(a) * spike * (Math.Sin(a) < 0 ? 1.38 : .89);
                    innerX = .72 * x;
                    innerY = .72 * y;
                }
                else
                {
                    // Clash остаётся двусторонним.
                    const double phase = 2.3;
                    double r = (.24 + .085 * grow) * (1 + .105 * Math.Sin(3 * a + phase) +
                        .065 * Math.Sin(5 * a - phase) + .038 * Math.Sin(9 * a + .2) +
                        .045 * (InkEffectBrush.Noise(109, i) - .5));
                    x = 1.05 * r * Math.Cos(a);
                    y = 1.02 * r * Math.Sin(a);
                    double core = .82 + .045 * Math.Sin(4 * a + phase);
                    innerX = core * x + .012;
                    innerY = core * y - .010;
                }
            }
            pigment[i] = new Point(v.Center.X + v.Direction * x * v.Scale, v.Center.Y + y * v.Scale);
            paper[i] = new Point(v.Center.X + v.Direction * innerX * v.Scale, v.Center.Y + innerY * v.Scale);
        }
        return new(pigment, paper, v.FlashOpacity);
    }

    internal static ContactInkDrop? CreateDrop(in ContactVisual v, int index)
    {
        if (!IsContact(v.Type) || SampleSpark(v, index) is not { } spark) return null;
        double dx = spark.Tip.X - spark.Tail.X, dy = spark.Tip.Y - spark.Tail.Y;
        double length = Math.Sqrt(dx * dx + dy * dy);
        if (!double.IsFinite(length) || length <= 0) return null;
        double ux = dx / length, uy = dy / length;
        double nx = -uy * v.Direction, ny = ux * v.Direction;
        double aRadius = (v.Type == CombatEventType.Clash ? 1 : 1.18) *
            Math.Max(.82 * spark.HalfWidth, length / 2);
        double bRadius = (v.Type == CombatEventType.Clash ? 1 : 1.12) * spark.HalfWidth;
        var center = new Point((spark.Tail.X + spark.Tip.X) / 2,
            (spark.Tail.Y + spark.Tip.Y) / 2);
        // Одна цельная капля с разной плотностью по краям, а не вытянутый
        // мазок. Фактура фиксирована для индекса частицы между кадрами.
        var contour = new Point[12];
        int seed = 307 + (int)v.Type * 37 + index * 19;
        for (int i = 0; i < contour.Length; i++)
        {
            double a = 2 * Math.PI * i / contour.Length;
            double r = .82 + .28 * InkEffectBrush.Noise(seed, i);
            double along = aRadius * r * Math.Cos(a);
            double across = bRadius * r * Math.Sin(a);
            contour[i] = new Point(center.X + ux * along + nx * across,
                center.Y + uy * along + ny * across);
        }
        return new(center, contour, spark.Opacity, spark.Bright);
    }

    public static void Draw(DrawingContext context, in CoordinateTransform camera, in RenderCombatEffect effect)
    {
        if (Sample(in camera, in effect) is not { } v) return;
        var palette = Colors(v.Type);
        for (int i = 0; i < SparkCount(v.Type); i++)
        {
            if (CreateDrop(in v, i) is not { } drop || drop.Opacity < .015) continue;
            // Встреча атак различима по двум цветам пигмента вокруг
            // единственной общей вспышки.
            bool cold = v.Type == CombatEventType.Clash && drop.Center.X < v.Center.X;
            var color = cold ? BlockColors : palette;
            DrawPatch(context, drop.Contour, drop.Bright ? color.Pigment : color.Ink,
                (v.Type == CombatEventType.Clash ? .94 : 1) * drop.Opacity);
        }

        // Светлая бумага лежит поверх небольшого неровного отпечатка и
        // быстро исчезает. Дальше остаются только разлетающиеся капли.
        if (CreateFlash(in v) is { } flash)
        {
            DrawPatch(context, flash.Pigment, palette.Ink, (v.Type == CombatEventType.Clash ? .72 : .95) * flash.Opacity);
            DrawPatch(context, flash.Paper, palette.Paper, flash.Opacity);
        }
    }

    private static void DrawPatch(DrawingContext context, Point[] contour, Color color, double opacity)
    {
        if (opacity <= 0 || contour.Length < 3) return;
        var geometry = new StreamGeometry();
        using (var path = geometry.Open())
        {
            path.BeginFigure(contour[0], true);
            for (int i = 1; i < contour.Length; i++) path.LineTo(contour[i]);
            path.EndFigure(true);
        }
        byte alpha = (byte)Math.Round(255 * Math.Clamp(opacity, 0, 1));
        context.DrawGeometry(new SolidColorBrush(Color.FromArgb(alpha, color.R, color.G, color.B)),
            null, geometry);
    }
}
