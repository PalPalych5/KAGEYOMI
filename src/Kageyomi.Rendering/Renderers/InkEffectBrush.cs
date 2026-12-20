using Avalonia;
using Avalonia.Media;

namespace Kageyomi.Rendering.Renderers;

/// <summary>Один мазок с единой осью, плотной тушью и немногочисленными сухими волокнами.</summary>
internal sealed record InkEffectShape(Point[] Spine, Point[] Body, Point[][] Fibers, Point[][] Gaps);

internal static class InkEffectBrush
{
    internal static double Pressure(double t) =>
        Math.Pow(Math.Max(0, Math.Sin(Math.PI * t)), .62) * (.66 + .66 * t);

    public static InkEffectShape Line(Point tail, Point tip, double halfWidth, double bend, int seed,
        bool loadedAtTail = false, int orientation = 1)
    {
        double dx = tip.X - tail.X, dy = tip.Y - tail.Y;
        double length = Math.Sqrt(dx * dx + dy * dy);
        double nx = length > 0 ? -orientation * dy / length : 0;
        double ny = length > 0 ? orientation * dx / length : orientation;
        Point At(double t, double w)
        {
            // Удар выбрасывает тушь из плотного начального пятна в
            // вытянутый тонкий конец. Обычная кисть сужается с обеих сторон.
            double pressure = loadedAtTail
                ? (.64 + .65 * Math.Sin(Math.PI * t)) * Math.Pow(Math.Max(0, 1 - t), .64)
                : Pressure(t);
            double offset = bend * Math.Sin(Math.PI * t) + halfWidth * w * pressure;
            return new(tail.X + dx * t + nx * offset, tail.Y + dy * t + ny * offset);
        }
        return Build(At, 30, seed);
    }

    /// <summary>Открытый каллиграфический изгиб. Direction отражает весь рисунок по X.</summary>
    public static InkEffectShape Arc(Point center, double radius, double verticalStretch, double halfWidth,
        double angle, double sweep, int direction, int seed, double roughness = .035)
    {
        Point At(double t, double w)
        {
            double a = angle + sweep * t;
            // Неправильная окружность без дрожания между соседними кадрами.
            double r = radius * (1 + roughness * (.68 * Math.Sin(3 * a + .7) +
                .32 * Math.Sin(7 * a - .4))) + halfWidth * w * Pressure(t);
            return new(center.X + direction * r * Math.Cos(a),
                center.Y + verticalStretch * r * Math.Sin(a));
        }
        return Build(At, Math.Abs(sweep) > Math.PI ? 64 : 32, seed);
    }

    // Map(t,w) задаёт любую единую ось и поперечное давление кисти.
    // Волокна используют эту же ось, не создавая отдельных перекрывающихся вспышек.
    internal static InkEffectShape Build(Func<double, double, Point> map, int steps, int seed)
    {
        Point[] Ribbon(double start, double end, double offset, double width, int count, int salt, bool main = false)
        {
            var points = new Point[2 * (count + 1)];
            for (int i = 0; i <= count; i++)
            {
                double u = (double)i / count;
                double t = start + (end - start) * u;
                double taper = main ? 1 : Math.Pow(Math.Max(0, Math.Sin(Math.PI * u)), .35);
                double jitterA = .84 + .28 * Noise(salt, i * 2);
                double jitterB = .84 + .28 * Noise(salt, i * 2 + 1);
                double wobble = .035 * Math.Sin(17 * t + salt);
                points[i] = map(t, offset + wobble + width * taper * jitterA);
                points[points.Length - 1 - i] = map(t, offset + wobble - width * taper * jitterB);
            }
            return points;
        }

        var spine = new Point[steps + 1];
        for (int i = 0; i <= steps; i++) spine[i] = map((double)i / steps, 0);
        var body = Ribbon(0, 1, 0, .86, steps, seed, main: true);
        // Не более шести сухих щетинок и трёх тонких просветов в самой туши.
        var fibers = new Point[6][];
        for (int i = 0; i < fibers.Length; i++)
        {
            int salt = seed + 17 + 23 * i;
            double side = i % 2 == 0 ? 1 : -1;
            double offset = side * (.72 + .34 * Noise(salt, 0));
            fibers[i] = Ribbon(.04 + .28 * Noise(salt, 1), .65 + .31 * Noise(salt, 2),
                offset, .025 + .055 * Noise(salt, 3), 14, salt);
        }
        var gaps = new Point[3][];
        for (int i = 0; i < gaps.Length; i++)
        {
            int salt = seed + 157 + 31 * i;
            gaps[i] = Ribbon(.23 + .13 * Noise(salt, 0), .60 + .13 * Noise(salt, 1),
                (i - 1) * .19, .019 + .027 * Noise(salt, 2), 14, salt);
        }
        return new(spine, body, fibers, gaps);
    }

    internal static double Noise(int seed, int index)
    {
        unchecked
        {
            uint x = (uint)(seed * 747796405 + index * 2891336453L);
            x ^= x >> 16;
            x *= 2246822519u;
            x ^= x >> 13;
            x *= 3266489917u;
            x ^= x >> 16;
            return (x & 0xFFFFu) / 65535.0;
        }
    }

    public static void Draw(DrawingContext context, InkEffectShape shape,
        Color ink, Color accent, double opacity)
    {
        Fill(context, ink, opacity * .92, [shape.Body], shape.Gaps);
        Fill(context, accent, opacity * .80, shape.Fibers);
    }

    public static void Draw(DrawingContext context, InkEffectShape shape, IBrush ink, IBrush accent)
    {
        Fill(context, ink, [shape.Body], shape.Gaps);
        Fill(context, accent, shape.Fibers);
    }

    // Небольшие неравномерные частицы сухого пигмента, а не круги/лучи.
    public static void DrawFleck(DrawingContext context, Point tail, Point tip, double halfWidth,
        Color color, double opacity)
    {
        double dx = tip.X - tail.X, dy = tip.Y - tail.Y;
        double length = Math.Sqrt(dx * dx + dy * dy);
        if (!double.IsFinite(length) || length <= 0 || halfWidth <= 0 || opacity <= 0) return;
        double nx = -dy / length * halfWidth, ny = dx / length * halfWidth;
        Point At(double t, double w) => new(tail.X + dx * t + nx * w, tail.Y + dy * t + ny * w);
        Fill(context, color, opacity, [[At(0, 0), At(.27, .38), At(.63, 1), tip,
            At(.71, -.45), At(.35, -.30)]]);
    }

    private static void Fill(DrawingContext context, Color color, double opacity, Point[][] contours,
        Point[][]? gaps = null)
    {
        if (opacity <= 0) return;
        byte alpha = (byte)Math.Round(255 * Math.Clamp(opacity, 0, 1));
        Fill(context, new SolidColorBrush(Color.FromArgb(alpha, color.R, color.G, color.B)),
            contours, gaps);
    }

    private static void Fill(DrawingContext context, IBrush brush, Point[][] contours, Point[][]? gaps = null)
    {
        var geometry = new StreamGeometry();
        using (var path = geometry.Open())
        {
            path.SetFillRule(FillRule.NonZero);
            foreach (var points in contours)
            {
                path.BeginFigure(points[0], true);
                for (int i = 1; i < points.Length; i++) path.LineTo(points[i]);
                path.EndFigure(true);
            }
            if (gaps is not null)
            {
                foreach (var points in gaps)
                {
                    path.BeginFigure(points[^1], true);
                    for (int i = points.Length - 2; i >= 0; i--) path.LineTo(points[i]);
                    path.EndFigure(true);
                }
            }
        }
        context.DrawGeometry(brush, null, geometry);
    }
}
