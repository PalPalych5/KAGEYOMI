using Avalonia;
using Avalonia.Media;
using Kageyomi.Rendering.Animation;
using Kageyomi.Rendering.Geometry;

namespace Kageyomi.Rendering.Renderers;

internal readonly record struct AttackTrailVisual(
    Point Tail, Point Tip, double HalfWidth, double Opacity, double Reach, int Facing, Point? Contact);

internal sealed record AttackBrushShape(Point[] Wash, Point[] Body, Point[][] Fibers, Point[][] Flecks, Point[][] DryGaps);

/// <summary>Процедурный мазок туши: пигмент, неровные края и разошедшиеся щетинки сухой кисти.</summary>
internal static class AttackTrailRenderer
{
    private static readonly Color BlueInk = Color.Parse("#182F38");
    private static readonly Color RedInk = Color.Parse("#4B2420");
    private static readonly Color BlueWash = Color.Parse("#507F90");
    private static readonly Color RedWash = Color.Parse("#AD6653");

    internal static AttackTrailVisual? Sample(in CoordinateTransform camera, AttackTrailStroke stroke)
    {
        if (!camera.IsValid || stroke.Age < 0 || stroke.Age >= AttackTrailAnimation.LifetimeFrames)
            return null;

        var tip = camera.ToScreen(stroke.Tip.X, stroke.Tip.Y);
        var tail = camera.ToScreen(stroke.Tail.X, stroke.Tail.Y);
        double dx = tip.X - tail.X, dy = tip.Y - tail.Y;
        double length = Math.Sqrt(dx * dx + dy * dy);
        if (!double.IsFinite(length) || length <= 0) return null;

        // Кисть художественно продолжает траекторию за концом конечности,
        // но не меняет мировую позу и не обозначает область хитбокса.
        double visible = Math.Min(length, 1.45 * camera.Scale);
        tail = new Point(tip.X - dx * (visible / length), tip.Y - dy * (visible / length));
        double remaining = 1 - (double)stroke.Age / AttackTrailAnimation.LifetimeFrames;
        double width = Math.Min(visible * .24, .225 * camera.Scale);
        double reach = Math.Min(visible * .40, .46 * camera.Scale);
        Point? contact = stroke.Contact is { } p ? camera.ToScreen(p.X, p.Y) : null;
        return new(tail, tip, width, .92 * Math.Pow(remaining, .95), reach, stroke.Facing, contact);
    }

    public static void Draw(DrawingContext context, in CoordinateTransform camera,
        AttackTrailState trail, bool isPlayerOne)
    {
        // Ровно одна геометрия-набор на бойца за кадр: никакого
        // наложения отдельных отрезков предыдущих положений конечности.
        DrawStroke(context, in camera, trail.Stroke, isPlayerOne);
    }

    private static void DrawStroke(DrawingContext context, in CoordinateTransform camera,
        AttackTrailStroke? stroke, bool isPlayerOne)
    {
        if (stroke is not { } s || Sample(in camera, s) is not { } v) return;

        var shape = CreateBrush(v);
        Color ink = isPlayerOne ? BlueInk : RedInk;
        Color wash = isPlayerOne ? BlueWash : RedWash;

        // Просвечивающая растушёвка, плотный пигмент и отдельные сухие
        // волокна. Ни белой обводки, ни свечения, ни правильной окружности.
        Fill(context, wash, v.Opacity * .23, [shape.Wash]);
        Fill(context, ink, v.Opacity * .92, [shape.Body], shape.DryGaps);
        Fill(context, ink, v.Opacity * .69, shape.Fibers);
        Fill(context, wash, v.Opacity * .60, shape.Flecks);
    }

    internal static AttackBrushShape CreateBrush(AttackTrailVisual v)
    {
        double dx = v.Tip.X - v.Tail.X, dy = v.Tip.Y - v.Tail.Y;
        double length = Math.Sqrt(dx * dx + dy * dy);
        double ux = dx / length, uy = dy / length;
        double nx = -uy, ny = ux;
        // Прямые удары выгибаем выше конечности, восходящий удар —
        // наружу от лица. При зеркальном развороте изгиб также отражается.
        if (Math.Abs(dx) >= .8 * Math.Abs(dy) ? ny > 0 : nx * v.Facing < 0)
        {
            nx = -nx;
            ny = -ny;
        }

        // Одна гладкая ось по основной траектории. Реальная контактная
        // точка мягко направляет изгиб, а маленький последний отрезок
        // не поворачивает ведущую часть кисти в другую сторону.
        double bend = v.HalfWidth * (Math.Abs(dx) >= .8 * Math.Abs(dy) ? .45 : .76);
        if (v.Contact is { } guide)
        {
            double gx = guide.X - v.Tail.X, gy = guide.Y - v.Tail.Y;
            double u = Math.Clamp((gx * ux + gy * uy) / (length + v.Reach), 0, 1);
            double measured = (gx * nx + gy * ny) / Math.Max(.25, Math.Sin(Math.PI * u));
            double constrained = Math.Clamp(measured, -.85 * v.HalfWidth, .85 * v.HalfWidth);
            bend = .40 * bend + .60 * constrained;
        }

        double WidthAt(double t) =>
            Math.Pow(Math.Max(0, Math.Sin(Math.PI * t)), .72) * (.52 + .85 * t);

        Point At(double t, double w)
        {
            // От сухого тонкого хвоста к нагруженной середине кисти.
            double along = -length + (length + v.Reach) * t;
            double offset = bend * Math.Sin(Math.PI * t) + v.HalfWidth * w * WidthAt(t);
            return new Point(v.Tip.X + ux * along + nx * offset,
                v.Tip.Y + uy * along + ny * offset);
        }

        Point[] Ribbon(double start, double end, double offset, double width, int steps, int seed)
        {
            var points = new Point[2 * (steps + 1)];
            for (int i = 0; i <= steps; i++)
            {
                double u = (double)i / steps;
                double t = start + (end - start) * u;
                double taper = Math.Pow(Math.Max(0, Math.Sin(Math.PI * u)), .40);
                double jitterA = .86 + .24 * Noise(seed, 2 * i);
                double jitterB = .86 + .24 * Noise(seed, 2 * i + 1);
                // Разная длина и плотность ворса по каждой кромке.
                double drift = .045 * Math.Sin(t * 19 + seed);
                points[i] = At(t, offset + drift + width * taper * jitterA);
                points[points.Length - 1 - i] =
                    At(t, offset + drift - width * taper * jitterB);
            }
            return points;
        }

        var wash = Ribbon(.01, 1, .02, 1.02, 30, 11);
        var body = Ribbon(.04, .98, .02, .83, 32, 29);

        // Отдельные нити ворса с неодинаковыми корнями, длиной, утолщением
        // и зазорами: они дают сухой рваный край вместо ровного полигона.
        var fibers = new Point[8][];
        for (int i = 0; i < fibers.Length; i++)
        {
            int seed = 43 + 17 * i;
            double side = i % 2 == 0 ? 1 : -1;
            double offset = side * (.72 + .41 * Noise(seed, 0));
            double start = .02 + .30 * Noise(seed, 1);
            double end = .56 + .43 * Noise(seed, 2);
            double width = .024 + .053 * Noise(seed, 3);
            fibers[i] = Ribbon(start, end, offset, width, 10, seed);
        }

        var flecks = new Point[4][];
        for (int i = 0; i < flecks.Length; i++)
        {
            int seed = 357 + i * 31;
            double start = .15 + .72 * Noise(seed, 0);
            double end = Math.Min(.99, start + .027 + .062 * Noise(seed, 1));
            double side = i % 2 == 0 ? 1 : -1;
            double offset = side * (1.05 + .34 * Noise(seed, 2));
            flecks[i] = Ribbon(start, end, offset, .025 + .055 * Noise(seed, 3), 5, seed);
        }
        // Продольные просветы там, где сухая кисть не отдала пигмент.
        // Вырезаются из плотной туши, а не закрашиваются белыми полосами.
        var gaps = new Point[4][];
        for (int i = 0; i < gaps.Length; i++)
        {
            int seed = 809 + i * 41;
            double start = .24 + .12 * Noise(seed, 0);
            double end = .60 + .13 * Noise(seed, 1);
            double offset = -.20 + .40 * i / (gaps.Length - 1);
            gaps[i] = Ribbon(start, end, offset, .018 + .026 * Noise(seed, 2), 14, seed);
        }
        return new(wash, body, fibers, flecks, gaps);
    }

    // Детерминированная фактура в координатах самого мазка. Не дрожит
    // между кадрами, не зависит от масштаба камеры или случайных часов.
    private static double Noise(int seed, int index)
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

    private static void Fill(DrawingContext context, Color color, double opacity, Point[][] contours,
        Point[][]? gaps = null)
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
                    // Противоположное направление контура вычитает просвет
                    // из основного мазка при NonZero fill rule.
                    path.BeginFigure(points[^1], true);
                    for (int i = points.Length - 2; i >= 0; i--) path.LineTo(points[i]);
                    path.EndFigure(true);
                }
            }
        }
        byte alpha = (byte)Math.Round(255 * Math.Clamp(opacity, 0, 1));
        context.DrawGeometry(new SolidColorBrush(Color.FromArgb(alpha, color.R, color.G, color.B)), null, geometry);
    }
}
