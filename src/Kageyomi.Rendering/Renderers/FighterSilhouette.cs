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
    private const int CircleSegments = 24;

    public static StreamGeometry CreateGeometry(in SkeletonPose pose, HeadbandMotion motion = default) =>
        BuildGeometry(CreateContours(in pose, motion));

    internal static StreamGeometry CreateHeadbandGeometry(in SkeletonPose pose, HeadbandMotion motion = default) =>
        BuildGeometry(CreateHeadbandContours(in pose, motion));

    private static StreamGeometry BuildGeometry(Point[][] contours)
    {
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            // Все фигуры имеют одинаковое направление обхода. Перекрытия
            // частей тела остаются заполненными, без отверстий в силуэте.
            context.SetFillRule(FillRule.NonZero);
            foreach (var contour in contours)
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
    internal static Point[][] CreateContours(in SkeletonPose pose, HeadbandMotion motion = default)
    {
        var contours = new List<Point[]>(24);

        AddLeg(contours, pose.Hip, pose.RearKnee, pose.RearFoot);
        AddLeg(contours, pose.Hip, pose.FrontKnee, pose.FrontFoot);
        AddArm(contours, pose.Shoulder, pose.RearElbow, pose.RearHand);
        AddArm(contours, pose.Shoulder, pose.FrontElbow, pose.FrontHand);

        // Объём одежды, а не набор круглых деталей: грудная клетка,
        // приталенный пояс, короткий подол с асимметричными кромками.
        Point spine = Unit(pose.Hip, pose.Shoulder, new Point(0, 1));
        Point forward = new(spine.Y, -spine.X);
        Point hip = pose.Hip;
        Point At(double x, double y) => Along(Along(hip, spine, y), forward, x);
        Add(contours,
        [
            At(-0.170, -0.085), At(-0.185, -0.025), At(-0.182, 0.060),
            At(-0.143, 0.155), At(-0.128, 0.250), At(-0.146, 0.365),
            At(-0.189, 0.485), At(-0.200, 0.550), At(-0.181, 0.601),
            At(-0.132, 0.640), At(-0.063, 0.668), At(0.048, 0.669),
            At(0.110, 0.651), At(0.157, 0.622), At(0.185, 0.574),
            At(0.186, 0.514), At(0.165, 0.429), At(0.133, 0.334),
            At(0.119, 0.246), At(0.139, 0.148), At(0.176, 0.046),
            At(0.183, -0.042), At(0.158, -0.092), At(0.082, -0.086),
            At(0.018, -0.112), At(-0.081, -0.093)
        ]);
        AddCircle(contours, pose.Hip, 0.135);
        AddSegment(contours, pose.Shoulder, pose.Neck, 0.080, 0.054);
        AddSegment(contours, pose.Neck, pose.Head, 0.054, 0.050);
        // Повязка входит в общую оболочку фигуры, затем её ткань
        // выделяется отдельной сплошной заливкой в FighterRenderer.
        contours.AddRange(CreateHeadbandContours(in pose, motion));
        AddHead(contours, pose.Neck, pose.Head);
        return contours.ToArray();
    }

    // Те же контуры рукава и кисти, что входят в общий силуэт.
    // Позволяют проверять пересечения анимаций с деталями головы.
    internal static Point[][] CreateArmContours(in SkeletonPose pose, bool rear)
    {
        var contours = new List<Point[]>(5);
        AddArm(contours, pose.Shoulder,
            rear ? pose.RearElbow : pose.FrontElbow,
            rear ? pose.RearHand : pose.FrontHand);
        return contours.ToArray();
    }

    private static void AddArm(List<Point[]> contours, Point shoulder, Point elbow, Point hand)
    {
        // Рукав с мягким переходом от плеча к узкому локтю.
        // Манжета и сомкнутая кисть имеют разный профиль, а не форму шара.
        AddProfile(contours, shoulder, elbow,
            [(0.0, 0.098), (0.18, 0.115), (0.38, 0.110),
             (0.67, 0.088), (0.88, 0.072), (1.0, 0.071)]);
        AddProfile(contours, elbow, hand,
            [(0.0, 0.071), (0.22, 0.083), (0.45, 0.076),
             (0.71, 0.061), (0.82, 0.047), (0.90, 0.052), (1.0, 0.043)]);
        AddCircle(contours, shoulder, 0.098);
        AddCircle(contours, elbow, 0.071);
        Point axis = Unit(elbow, hand, new Point(1, 0));
        Point side = new(axis.Y, -axis.X);
        Point At(double x, double y) => Along(Along(hand, axis, x), side, y);
        Add(contours,
        [
            At(-0.051, -0.041), At(-0.021, -0.053), At(0.016, -0.056),
            At(0.050, -0.046), At(0.068, -0.025), At(0.069, 0.011),
            At(0.059, 0.040), At(0.035, 0.051), At(0.005, 0.056),
            At(-0.026, 0.045), At(-0.051, 0.035)
        ]);
    }

    private static void AddLeg(List<Point[]> contours, Point hip, Point knee, Point foot)
    {
        // Точка стопы в скелете — контакт с поверхностью, а не центр обуви.
        // Поднимаем геометрию голеностопа, оставляя подошву на этой точке.
        Point ankle = new(foot.X, foot.Y + 0.075);
        // Свободные штаны, собранные у щиколоток; сочленения остаются под тканью.
        AddProfile(contours, hip, knee,
            [(0.0, 0.130), (0.19, 0.152), (0.43, 0.147),
             (0.72, 0.119), (0.90, 0.103), (1.0, 0.098)]);
        AddProfile(contours, knee, ankle,
            [(0.0, 0.098), (0.23, 0.119), (0.45, 0.112),
             (0.68, 0.089), (0.85, 0.062), (1.0, 0.049)]);
        AddCircle(contours, knee, 0.098);
        AddCircle(contours, ankle, 0.049);
        double sole = foot.Y;
        Add(contours,
        [
            new(foot.X - 0.077, sole),
            new(foot.X + 0.144, sole),
            new(foot.X + 0.150, foot.Y + 0.027),
            new(foot.X + 0.130, foot.Y + 0.050),
            new(foot.X + 0.075, foot.Y + 0.071),
            new(foot.X + 0.028, foot.Y + 0.104),
            new(foot.X - 0.045, foot.Y + 0.103),
            new(foot.X - 0.069, foot.Y + 0.073),
            new(foot.X - 0.078, foot.Y + 0.036)
        ]);
    }

    // Общая локальная система закрытой головы и повязки.
    private readonly record struct HeadFrame(Point Center, Point Forward, Point Up)
    {
        public Point At(double x, double y) => Along(Along(Center, Forward, x), Up, y);
    }

    private static HeadFrame GetHeadFrame(Point neck, Point head)
    {
        Point up = Unit(neck, head, new Point(0, 1));
        return new HeadFrame(Along(head, up, -0.035), new Point(up.Y, -up.X), up);
    }

    private static void AddHead(List<Point[]> contours, Point neck, Point head)
    {
        var frame = GetHeadFrame(neck, head);
        // Закрытое лицо: мягкая форма черепа и ткани, без носа,
        // выступающей переносицы и отдельной угловатой маски.
        Add(contours,
        [
            frame.At(-0.063, -0.130), frame.At(-0.091, -0.110),
            frame.At(-0.111, -0.081), frame.At(-0.125, -0.045),
            frame.At(-0.132, -0.010), frame.At(-0.132, 0.032),
            frame.At(-0.127, 0.067), frame.At(-0.112, 0.101),
            frame.At(-0.086, 0.126), frame.At(-0.052, 0.143),
            frame.At(-0.014, 0.150), frame.At(0.026, 0.149),
            frame.At(0.062, 0.137), frame.At(0.092, 0.114),
            frame.At(0.113, 0.083), frame.At(0.125, 0.046),
            frame.At(0.127, 0.012), frame.At(0.125, -0.029),
            frame.At(0.111, -0.067), frame.At(0.088, -0.099),
            frame.At(0.057, -0.124), frame.At(0.022, -0.137),
            frame.At(-0.017, -0.141), frame.At(-0.041, -0.137)
        ]);
    }

    internal static Point[][] CreateHeadbandContours(in SkeletonPose pose, HeadbandMotion motion = default)
    {
        var frame = GetHeadFrame(pose.Neck, pose.Head);
        var contours = new List<Point[]>(4);

        Point Long(double x, double y) => BendTail(frame, x, y, motion.Bend + motion.Flutter);
        Point Short(double x, double y) => BendTail(frame, x, y, .82 * motion.Bend - .70 * motion.Flutter);

        // Два неравных свободных конца с плавным изгибом и скошенными кромками.
        // Они начинаются в узле, а не в центре головы.
        Add(contours,
        [
            Long(-0.146, 0.053), Long(-0.205, 0.038),
            Long(-0.264, 0.006), Long(-0.310, -0.042),
            Long(-0.353, -0.098), Long(-0.403, -0.131),
            Long(-0.384, -0.139), Long(-0.389, -0.156),
            Long(-0.342, -0.132), Long(-0.293, -0.079),
            Long(-0.239, -0.026), Long(-0.190, 0.006),
            Long(-0.147, 0.017)
        ]);
        Add(contours,
        [
            Short(-0.150, 0.080), Short(-0.202, 0.110),
            Short(-0.252, 0.110), Short(-0.302, 0.086),
            Short(-0.348, 0.064), Short(-0.366, 0.068),
            Short(-0.361, 0.042), Short(-0.332, 0.042),
            Short(-0.275, 0.062), Short(-0.227, 0.073),
            Short(-0.183, 0.059), Short(-0.150, 0.047)
        ]);

        // Мягкий тканевый узел на затылке.
        Add(contours,
        [
            frame.At(-0.112, 0.100), frame.At(-0.145, 0.103),
            frame.At(-0.171, 0.083), frame.At(-0.176, 0.055),
            frame.At(-0.156, 0.032), frame.At(-0.123, 0.034),
            frame.At(-0.109, 0.067)
        ]);

        // Лента на лбу, без линий лица и металлической окантовки.
        Add(contours,
        [
            frame.At(-0.114, 0.105), frame.At(-0.078, 0.091),
            frame.At(-0.023, 0.085), frame.At(0.043, 0.085),
            frame.At(0.094, 0.092), frame.At(0.109, 0.092),
            frame.At(0.123, 0.069), frame.At(0.127, 0.045),
            frame.At(0.094, 0.037), frame.At(0.045, 0.033),
            frame.At(-0.014, 0.034), frame.At(-0.070, 0.039),
            frame.At(-0.130, 0.051), frame.At(-0.129, 0.076)
        ]);
        return contours.ToArray();
    }

    private static Point BendTail(HeadFrame frame, double x, double y, double bend)
    {
        // Участок внутри узла неподвижен. По мере удаления от затылка
        // изгиб плавно нарастает; вращение сохраняет расстояние вершины
        // до узла и не разрывает контур ткани.
        double t = Math.Clamp((-x - .18) / .22, 0, 1);
        double angle = -Math.Clamp(bend, -.58, .65) * t * t;
        if (angle == 0) return frame.At(x, y);
        const double anchorX = -.16, anchorY = .055;
        double dx = x - anchorX, dy = y - anchorY;
        var (sin, cos) = Math.SinCos(angle);
        return frame.At(anchorX + dx * cos - dy * sin,
            anchorY + dx * sin + dy * cos);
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
