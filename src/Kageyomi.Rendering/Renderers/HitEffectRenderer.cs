
using Avalonia;
using Avalonia.Media;
using Kageyomi.Rendering.Geometry;
using Kageyomi.Rendering.Models;

namespace Kageyomi.Rendering.Renderers;

/// <summary>
/// Процедурная отрисовка эффекта попадания.
/// Не хранит состояние отдельных частиц.
/// </summary>
internal sealed class HitEffectRenderer
{
    private const int ParticleCount = 12;

    private static readonly IBrush FlashBrush =
        new SolidColorBrush(Color.Parse("#FFF0C1"));

    private static readonly IBrush SparkBrush =
        new SolidColorBrush(Color.Parse("#FFC65B"));

    private static readonly IBrush HotSparkBrush =
        new SolidColorBrush(Color.Parse("#FF9952"));

    private double _cachedScale = double.NaN;
    private Pen? _sparkPen;

    public void Draw(
        DrawingContext context,
        in CoordinateTransform transform,
        in RenderImpact impact)
    {
        if (!transform.IsValid || !impact.IsVisible)
            return;

        double t =
            impact.Age /
            (double)RenderImpact.DurationFrames;

        double remaining = 1.0 - t;
        double scale = transform.Scale;

        Point center = transform.ToScreen(
            impact.X,
            impact.Y);

        Pen pen = GetPen(scale);

        // Расширяющееся ударное кольцо.
        double ringRadius =
            (0.06 + 0.42 * t) * scale;

        context.DrawEllipse(
            null,
            pen,
            center,
            ringRadius,
            ringRadius);

        // Процедурные искры.
        for (int i = 0; i < ParticleCount; i++)
        {
            double angle =
                i * 2.0 * Math.PI / ParticleCount
                + 0.13;

            var (sin, cos) = Math.SinCos(angle);

            // Различная скорость частиц.
            // Не требуется генератор случайных чисел.
            double speed =
                0.30 + 0.08 * ((i * 7) % 5);

            double distance = 0.05 + speed * t;

            double x =
                impact.X + cos * distance;

            double y =
                impact.Y + sin * distance
                - 0.12 * t * t;

            Point particle = transform.ToScreen(x, y);

            // След летящей частицы.
            double trailLength = 0.14 * remaining;

            Point trailEnd = transform.ToScreen(
                x - cos * trailLength,
                y - sin * trailLength);

            context.DrawLine(
                pen,
                trailEnd,
                particle);

            // Уменьшение размера частицы.
            double radius =
                0.035 * remaining * scale;

            IBrush brush = i % 2 == 0
                ? FlashBrush
                : HotSparkBrush;

            context.DrawEllipse(
                brush,
                null,
                particle,
                radius,
                radius);
        }

        // Центральная вспышка:
        // существует только первые пять кадров.
        if (impact.Age < 5)
        {
            double flashProgress =
                1.0 - impact.Age / 5.0;

            double radius =
                0.12 * flashProgress * scale;

            context.DrawEllipse(
                FlashBrush,
                null,
                center,
                radius,
                radius);
        }
    }

    private Pen GetPen(double scale)
    {
        if (_cachedScale != scale)
        {
            _cachedScale = scale;
            _sparkPen = null;
        }

        return _sparkPen ??=
            new Pen(SparkBrush, 0.025 * scale);
    }
}
