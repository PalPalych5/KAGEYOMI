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
    private static readonly IBrush BlueGlow = new SolidColorBrush(Color.FromArgb(95, 63, 165, 255));
    private static readonly IBrush RedGlow = new SolidColorBrush(Color.FromArgb(95, 255, 91, 94));
    private static readonly IBrush BlueBody = new SolidColorBrush(Color.FromArgb(215, 83, 194, 255));
    private static readonly IBrush RedBody = new SolidColorBrush(Color.FromArgb(215, 255, 112, 96));
    private static readonly IBrush BlueCore = new SolidColorBrush(Color.FromRgb(224, 248, 255));
    private static readonly IBrush RedCore = new SolidColorBrush(Color.FromRgb(255, 235, 221));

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

    public void Draw(DrawingContext context, in CoordinateTransform camera, in RenderProjectile projectile)
    {
        if (Sample(in camera, in projectile) is not { } v) return;
        bool blue = v.OwnerId == PlayerId.Player1;
        var glow = blue ? BlueGlow : RedGlow;
        var body = blue ? BlueBody : RedBody;
        var core = blue ? BlueCore : RedCore;

        // Мягкая внешняя область, направленное ядро и короткий след внутри текущей области.
        // Весь рисунок принадлежит текущему кадру, без экстраполяции координат.
        context.DrawEllipse(glow, null, v.Center, v.RadiusX, v.RadiusY);
        context.DrawEllipse(body, null, v.Center, .78 * v.RadiusX, .78 * v.RadiusY);
        context.DrawEllipse(body, null, v.Rear, .25 * v.RadiusX, .25 * v.RadiusY);
        context.DrawEllipse(core, null, v.Front, .37 * v.RadiusX, .37 * v.RadiusY);
    }
}
