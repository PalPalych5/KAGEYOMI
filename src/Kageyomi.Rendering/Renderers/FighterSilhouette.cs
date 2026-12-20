using Avalonia;
using Avalonia.Media;
using Kageyomi.Rendering.Animation;

namespace Kageyomi.Rendering.Renderers;

/// <summary>
/// Визуальная оболочка скелета в локальных мировых координатах (+X вперёд, +Y вверх).
/// Контуры не являются хитбоксами и не изменяют суставы или положение бойца.
/// </summary>
internal static class FighterSilhouette
{
    private const int CircleSegments = 16;

    public static StreamGeometry CreateGeometry(in SkeletonPose pose)
    {
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            // Все фигуры имеют одинаковое направление обхода. Перекрытия
            // частей тела остаются заполненными, без отверстий в силуэте.
            context.SetFillRule(FillRule.NonZero);
            foreach (var contour in CreateContours(in pose))
            {
                context.BeginFigure(contour[0], true);
                for (int i = 1; i < contour.Length; i++)
                    context.LineTo(contour[i]);
                context.EndFigure(true);
            }
        }
        return geometry;
    }

    // Чистая геометрия, пригодная для тестирования без графического backend.
    internal static Point[][] CreateContours(in SkeletonPose pose)
    {
        var contours = new List<Point[]>(24);

        AddLeg(contours, pose.Hip, pose.RearKnee, pose.RearFoot);
        AddLeg(contours, pose.Hip, pose.FrontKnee, pose.FrontFoot);
        AddArm(contours, pose.Shoulder, pose.RearElbow, pose.RearHand);
        AddArm(contours, pose.Shoulder, pose.FrontElbow, pose.FrontHand);

        // Короткая куртка бойца: широкая грудь, пояс и свободный подол.
        // Все размеры визуальные; ось куртки следует наклону позвоночника.
        Point spine = Unit(pose.Hip, pose.Shoulder, new Point(0, 1));
        Point forward = new(spine.Y, -spine.X);
        Point hip = pose.Hip;
        Point At(double x, double y) => Along(Along(hip, spine, y), forward, x);
        Add(contours,
        [
            At(-0.175, -0.085), At(-0.210, 0.015), At(-0.160, 0.155),
            At(-0.145, 0.265), At(-0.210, 0.470), At(-0.218, 0.565),
            At(-0.145, 0.645), At(-0.070, 0.690), At(0.065, 0.690),
            At(0.155, 0.645), At(0.205, 0.545), At(0.180, 0.445),
            At(0.133, 0.265), At(0.158, 0.145), At(0.195, 0.010),
            At(0.158, -0.085), At(0.060, -0.100), At(-0.040, -0.075)
        ]);
        AddCircle(contours, pose.Hip, 0.157);
        AddSegment(contours, pose.Shoulder, pose.Neck, 0.098, 0.064);
        AddSegment(contours, pose.Neck, pose.Head, 0.064, 0.064);
        AddHead(contours, pose.Neck, pose.Head);
        return contours.ToArray();
    }

    private static void AddArm(List<Point[]> contours, Point shoulder, Point elbow, Point hand)
    {
        // Рукав с объёмом у плеча и манжетой; кисть не выглядит шариком.
        AddProfile(contours, shoulder, elbow,
            [(0.0, 0.118), (0.25, 0.132), (0.62, 0.108), (1.0, 0.084)]);
        AddProfile(contours, elbow, hand,
            [(0.0, 0.092), (0.30, 0.102), (0.68, 0.082), (0.84, 0.060), (1.0, 0.048)]);
        AddCircle(contours, shoulder, 0.116);
        AddCircle(contours, elbow, 0.086);
        Point axis = Unit(elbow, hand, new Point(1, 0));
        Point side = new(axis.Y, -axis.X);
        Point At(double x, double y) => Along(Along(hand, axis, x), side, y);
        Add(contours,
        [
            At(-0.060, -0.049), At(-0.020, -0.070), At(0.047, -0.068),
            At(0.078, -0.037), At(0.079, 0.036), At(0.047, 0.069),
            At(-0.020, 0.066), At(-0.061, 0.044)
        ]);
    }

    private static void AddLeg(List<Point[]> contours, Point hip, Point knee, Point foot)
    {
        // Точка стопы в скелете — контакт с поверхностью, а не центр обуви.
        // Поднимаем геометрию голеностопа, оставляя подошву на этой точке.
        Point ankle = new(foot.X, foot.Y + 0.075);
        // Свободные штаны, собранные у щиколоток; сочленения остаются под тканью.
        AddProfile(contours, hip, knee,
            [(0.0, 0.146), (0.30, 0.178), (0.60, 0.166), (1.0, 0.117)]);
        AddProfile(contours, knee, ankle,
            [(0.0, 0.116), (0.25, 0.137), (0.58, 0.118), (0.84, 0.074), (1.0, 0.057)]);
        AddCircle(contours, knee, 0.117);
        AddCircle(contours, ankle, 0.055);
        double sole = foot.Y;
        Add(contours,
        [
            new(foot.X - 0.077, sole),
            new(foot.X + 0.144, sole),
            new(foot.X + 0.151, foot.Y + 0.045),
            new(foot.X + 0.111, foot.Y + 0.073),
            new(foot.X + 0.032, foot.Y + 0.118),
            new(foot.X - 0.050, foot.Y + 0.115),
            new(foot.X - 0.078, foot.Y + 0.059)
        ]);
    }

    private static void AddHead(List<Point[]> contours, Point neck, Point head)
    {
        // Профиль головы ориентируется по оси шеи, а не по экрану.
        Point up = Unit(neck, head, new Point(0, 1));
        Point forward = new(up.Y, -up.X);
        Point At(double x, double y) => new(head.X + forward.X * x + up.X * y,
            head.Y + forward.Y * x + up.Y * y);
        Add(contours,
        [
            // Гладкий округлый череп без выступов волос. Нижнюю часть лица
            // закрывает жёсткая маска: единая выступающая плоскость от переносицы
            // до подбородка, с короткими угловыми скосами по её краям.
            At(-0.070, -0.143), At(-0.104, -0.121), At(-0.130, -0.088),
            At(-0.150, -0.046), At(-0.159, 0.000), At(-0.159, 0.044),
            At(-0.149, 0.085), At(-0.129, 0.121), At(-0.100, 0.150),
            At(-0.065, 0.172), At(-0.023, 0.183), At(0.020, 0.184),
            At(0.062, 0.174), At(0.097, 0.154), At(0.123, 0.127),
            At(0.139, 0.095), At(0.144, 0.060), At(0.141, 0.033),
            // Плоская жёсткая маска: небольшой скос у переносицы,
            // прямая наклонная лицевая грань и скошенный подбородок.
            At(0.153, 0.012), At(0.143, -0.101),
            At(0.105, -0.148), At(0.060, -0.165),
            At(0.004, -0.163), At(-0.035, -0.151)
        ]);
    }

    /// <summary>Сечение ткани вдоль кости; ширина изменяется по её длине.</summary>
    private static void AddProfile(List<Point[]> contours, Point start, Point end,
        (double T, double Radius)[] profile)
    {
        Point axis = Unit(start, end, new Point(0, 1));
        Point side = new(axis.Y, -axis.X);
        double length = Math.Sqrt(Math.Pow(end.X - start.X, 2) + Math.Pow(end.Y - start.Y, 2));
        var points = new Point[profile.Length * 2];
        for (int i = 0; i < profile.Length; i++)
        {
            var (t, radius) = profile[i];
            Point center = Along(start, axis, t * length);
            points[i] = Along(center, side, -radius);
            points[points.Length - 1 - i] = Along(center, side, radius);
        }
        Add(contours, points);
    }

    private static void AddSegment(List<Point[]> contours, Point start, Point end,
        double startRadius, double endRadius)
    {
        Point axis = Unit(start, end, new Point(0, 1));
        Point side = new(axis.Y, -axis.X);
        Add(contours,
        [
            Along(start, side, -startRadius), Along(start, side, startRadius),
            Along(end, side, endRadius), Along(end, side, -endRadius)
        ]);
    }

    private static void AddCircle(List<Point[]> contours, Point center, double radius)
    {
        var points = new Point[CircleSegments];
        for (int i = 0; i < points.Length; i++)
        {
            var (sin, cos) = Math.SinCos(2 * Math.PI * i / points.Length);
            points[i] = new Point(center.X + radius * cos, center.Y + radius * sin);
        }
        Add(contours, points);
    }

    private static Point Along(Point p, Point direction, double distance) =>
        new(p.X + direction.X * distance, p.Y + direction.Y * distance);

    private static Point Unit(Point start, Point end, Point fallback)
    {
        double x = end.X - start.X;
        double y = end.Y - start.Y;
        double length = Math.Sqrt(x * x + y * y);
        return length > 1e-9 ? new Point(x / length, y / length) : fallback;
    }

    private static void Add(List<Point[]> contours, Point[] points)
    {
        double area = SignedDoubleArea(points);
        if (Math.Abs(area) < 1e-12)
            return;
        if (area < 0)
            Array.Reverse(points);
        contours.Add(points);
    }

    internal static double SignedDoubleArea(Point[] points)
    {
        double area = 0;
        for (int i = 0; i < points.Length; i++)
        {
            Point a = points[i];
            Point b = points[(i + 1) % points.Length];
            area += a.X * b.Y - b.X * a.Y;
        }
        return area;
    }
}
