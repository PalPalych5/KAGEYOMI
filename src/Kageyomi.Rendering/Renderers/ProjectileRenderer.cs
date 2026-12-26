using System.Linq;
using Avalonia;
using Avalonia.Media;
using Kageyomi.Core;
using Kageyomi.Rendering.Geometry;
using Kageyomi.Rendering.Models;

namespace Kageyomi.Rendering.Renderers;

internal readonly record struct ProjectileVisual(
    PlayerId OwnerId, Point Center, double RadiusX, double RadiusY, Point Front, Point Rear);

/// <summary>
/// Процедурный рисунок Energy Wave. Текущий контракт Core не различает типы снарядов,
/// поэтому один стиль применяется ко всем снарядам. Размер определяется WorldHitbox.
/// </summary>
internal sealed class ProjectileRenderer
{
    // Одинаковая приглушённая чернильно-фиолетовая гамма для обоих бойцов.
    private static readonly Color Ink = Color.Parse("#594763");
    private static readonly Color Pigment = Color.Parse("#9D8AA8");
    internal const double TailExtent = 3.05; // в радиусах эллипса, от центра назад

    internal static ProjectileVisual? Sample(in CoordinateTransform camera, in RenderProjectile p)
    {
        if (!camera.IsValid || !p.IsVisible) return null;
        var center = camera.ToScreen(p.HitboxLeft + p.HitboxWidth / 2,
            p.HitboxBottom + p.HitboxHeight / 2);
        double rx = camera.ToScreenLength(p.HitboxWidth / 2);
        double ry = camera.ToScreenLength(p.HitboxHeight / 2);
        if (!double.IsFinite(center.X) || !double.IsFinite(center.Y) ||
            !double.IsFinite(rx) || !double.IsFinite(ry) || rx <= 0 || ry <= 0) return null;

        // Нормализуем вектор без переполнения. Инверсия Y соответствует экранной системе.
        double divisor = Math.Max(Math.Abs(p.VelocityX), Math.Abs(p.VelocityY));
        double dx = 0, dy = 0;
        if (divisor > 0)
        {
            dx = p.VelocityX / divisor;
            dy = -p.VelocityY / divisor;
            var norm = Math.Sqrt(dx * dx + dy * dy);
            dx /= norm;
            dy /= norm;
        }
        return new ProjectileVisual(p.OwnerId, center, rx, ry,
            new Point(center.X + .42 * rx * dx, center.Y + .42 * ry * dy),
            new Point(center.X - .52 * rx * dx, center.Y - .52 * ry * dy));
    }

    internal static InkEffectShape CreateBrush(in ProjectileVisual visual)
    {
        // Ось движения в нормализованном эллипсе hitbox. Это сохраняет
        // размеры мировой проекции даже у вертикально летящего снаряда.
        var v = visual;
        double ax = (v.Front.X - v.Center.X) / v.RadiusX;
        double ay = (v.Front.Y - v.Center.Y) / v.RadiusY;
        double norm = Math.Sqrt(ax * ax + ay * ay);
        if (norm > 0)
        {
            ax /= norm;
            ay /= norm;
        }
        else
        {
            ax = v.OwnerId == PlayerId.Player1 ? 1 : -1;
            ay = 0;
        }

        bool moving = v.Front != v.Center;
        double rear = moving ? -TailExtent : -.97;

        // Единый непрерывный контур: сухой шлейф становится плотным
        // телом снаряда, которое по-прежнему ограничено WorldHitbox.
        double side = ax == 0 ? (v.OwnerId == PlayerId.Player1 ? 1 : -1) : Math.Sign(ax);
        Point At(double t, double w)
        {
            double along = rear + (.97 - rear) * t;
            double across;
            if (along < -.97)
            {
                double u = (along - rear) / (-.97 - rear);
                // Тонкий конец, свободная изогнутая кромка.
                // Ширина и смещение непрерывны на стыке с телом.
                double pressure = .13 * Math.Pow(u, .7) + .16 * Math.Sin(Math.PI * u);
                across = Math.Clamp(.72 * w * pressure + .10 * Math.Sin(Math.PI * u), -.42, .42);
            }
            else
            {
                double u = (along + .97) / 1.94;
                double envelope = Math.Sqrt(Math.Max(0, 1 - along * along));
                double head = Math.Min(1, u * 1.24);
                double pressure = .13 + .99 * head * head * (3 - 2 * head);
                across = Math.Clamp(.075 * Math.Sin(Math.PI * u) +
                    .72 * w * pressure, -envelope, envelope);
            }
            return new(v.Center.X + v.RadiusX * (ax * along - side * ay * across),
                v.Center.Y + v.RadiusY * (ay * along + side * ax * across));
        }

        return InkEffectBrush.Build(At, moving ? 64 : 36, 419);
    }

    private static LinearGradientBrush FlightPigment(InkEffectShape shape, Point[] contour,
        Color color, double opacity)
    {
        double left = double.PositiveInfinity, top = double.PositiveInfinity;
        double right = double.NegativeInfinity, bottom = double.NegativeInfinity;
        foreach (var p in contour)
        {
            if (p.X < left) left = p.X;
            if (p.X > right) right = p.X;
            if (p.Y < top) top = p.Y;
            if (p.Y > bottom) bottom = p.Y;
        }
        return BuildFlightPigment(shape, left, top, right, bottom, color, opacity);
    }

    private static LinearGradientBrush FlightPigment(InkEffectShape shape, Point[][] contours,
        Color color, double opacity)
    {
        double left = double.PositiveInfinity, top = double.PositiveInfinity;
        double right = double.NegativeInfinity, bottom = double.NegativeInfinity;
        foreach (var contour in contours)
        {
            foreach (var p in contour)
            {
                if (p.X < left) left = p.X;
                if (p.X > right) right = p.X;
                if (p.Y < top) top = p.Y;
                if (p.Y > bottom) bottom = p.Y;
            }
        }
        return BuildFlightPigment(shape, left, top, right, bottom, color, opacity);
    }

    private static LinearGradientBrush BuildFlightPigment(InkEffectShape shape,
        double left, double top, double right, double bottom, Color color, double opacity)
    {
        // Градиент задаётся относительно границ рисуемой геометрии, а не
        // окна. У волокон свои границы, но та же мировая ось затухания.
        double width = Math.Max(1e-8, right - left);
        double height = Math.Max(1e-8, bottom - top);
        RelativePoint Relative(Point p) => new((p.X - left) / width,
            (p.Y - top) / height, RelativeUnit.Relative);
        Color Alpha(double amount) => Color.FromArgb(
            (byte)Math.Round(255 * opacity * amount), color.R, color.G, color.B);
        return new LinearGradientBrush
        {
            StartPoint = Relative(shape.Spine[0]),
            EndPoint = Relative(shape.Spine[^1]),
            GradientStops = new GradientStops
            {
                new GradientStop(Alpha(0), 0),
                new GradientStop(Alpha(.18), .22),
                new GradientStop(Alpha(.55), .48),
                new GradientStop(Alpha(1), .72),
                new GradientStop(Alpha(1), 1)
            }
        };
    }

    public void Draw(DrawingContext context, in CoordinateTransform camera, in RenderProjectile projectile)
    {
        if (Sample(in camera, in projectile) is not { } v) return;
        var shape = CreateBrush(in v);
        if (v.Front == v.Center)
        {
            InkEffectBrush.Draw(context, shape, Ink, Pigment, 1);
            return;
        }

        // Прозрачность меняется по единой оси, без полупрозрачных
        // перекрывающихся мазков. При исчезновении Core-снаряда шлейф исчезает с ним.
        InkEffectBrush.Draw(context, shape, FlightPigment(shape, shape.Body, Ink, .95),
            FlightPigment(shape, shape.Fibers, Pigment, .82));
    }
}
