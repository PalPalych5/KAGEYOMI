using Avalonia;
using YomiLite.Rendering.Models;

namespace YomiLite.Rendering.Geometry;

internal readonly record struct CameraTarget(double Pan, double Zoom);

/// <summary>Кадрирование по мировым координатам; не зависит от боевых правил.</summary>
internal static class AutomaticCamera
{
    // Запас учитывает вынос рук/ног и пространство около персонажа.
    internal const double SideMargin = 2.0;
    internal const double FighterHeight = 2.4;
    private const double TopMarginFraction = 0.06;

    internal static double PanLimit(double arenaWidth, double visibleWidth) =>
        Math.Max(CoordinateTransform.PanLimit(arenaWidth, visibleWidth),
            Math.Max(0, (arenaWidth + 2 * SideMargin - visibleWidth) / 2));

    public static bool TryCalculate(Size viewport, in RenderFrame frame, out CameraTarget target)
    {
        target = default;
        var unit = CoordinateTransform.ForViewport(viewport, frame.WorldLeft, frame.WorldRight,
            frame.WorldFloorY, frame.ArenaHeight);
        if (!unit.IsValid || !double.IsFinite(frame.Player1.X) || !double.IsFinite(frame.Player2.X) ||
            !double.IsFinite(frame.Player1.Y) || !double.IsFinite(frame.Player2.Y))
            return false;

        double left = Math.Min(frame.Player1.X, frame.Player2.X);
        double right = Math.Max(frame.Player1.X, frame.Player2.X);
        double width = right - left + 2 * SideMargin;
        double height = Math.Max(0, Math.Max(frame.Player1.Y, frame.Player2.Y) - frame.WorldFloorY) + FighterHeight;
        double horizontalFit = viewport.Width / (unit.Scale * width);
        double verticalFit = (unit.GroundY - viewport.Height * TopMarginFraction) / (unit.Scale * height);
        double zoom = Math.Min(CoordinateTransform.MaxZoom, Math.Min(horizontalFit, verticalFit));
        if (!double.IsFinite(zoom) || zoom <= 0)
            return false;

        // При высоком прыжке разрешаем отдалиться сильнее прежнего обзорного минимума.
        double visibleWidth = viewport.Width / (unit.Scale * zoom);
        double arenaCenter = (frame.WorldLeft + frame.WorldRight) / 2;
        double center = left + (right - left) / 2;
        double limit = PanLimit(frame.ArenaWidth, visibleWidth);
        double pan = Math.Clamp(center - arenaCenter, -limit, limit);
        target = new CameraTarget(pan, zoom);
        return true;
    }

    // Мягкая рамка из TryCalculate задаёт цель, а эта более строгая
    // граница видимости ограничивает запаздывание камеры при движении.
    internal const double SafetySideMargin = 1.75;
    internal const double SafetyTopFraction = 0.03;
    private const double PanResponse = 0.18;
    private const double ZoomResponse = 0.12;
    private const double PanEpsilon = 0.001;
    private const double ZoomEpsilon = 0.0001;

    private static double Approach(double current, double target, double response, double epsilon)
    {
        var next = current + (target - current) * response;
        return Math.Abs(target - next) <= epsilon ? target : next;
    }

    /// <summary>
    /// Один шаг сглаживания на один последовательный игровой кадр.
    /// При резком движении запас видимости важнее плавности.
    /// Не использует настенные часы и не меняет состояние бойцов.
    /// </summary>
    internal static CameraTarget Advance(Size viewport, in RenderFrame frame,
        CameraTarget current, CameraTarget target)
    {
        var unit = CoordinateTransform.ForViewport(viewport, frame.WorldLeft, frame.WorldRight,
            frame.WorldFloorY, frame.ArenaHeight);
        if (!unit.IsValid || !double.IsFinite(current.Pan) ||
            !double.IsFinite(current.Zoom) || current.Zoom <= 0)
            return target;

        var left = Math.Min(frame.Player1.X, frame.Player2.X) - SafetySideMargin;
        var right = Math.Max(frame.Player1.X, frame.Player2.X) + SafetySideMargin;
        var height = Math.Max(0, Math.Max(frame.Player1.Y, frame.Player2.Y) - frame.WorldFloorY)
            + FighterHeight;
        var horizontalFit = viewport.Width / (unit.Scale * (right - left));
        var verticalFit = (unit.GroundY - viewport.Height * SafetyTopFraction) / (unit.Scale * height);
        var safeZoom = Math.Min(CoordinateTransform.MaxZoom, Math.Min(horizontalFit, verticalFit));
        if (!double.IsFinite(safeZoom) || safeZoom <= 0)
            return target;

        var zoom = Math.Min(Approach(current.Zoom, target.Zoom, ZoomResponse, ZoomEpsilon), safeZoom);
        var half = viewport.Width / (2 * unit.Scale * zoom);
        var arenaCenter = (frame.WorldLeft + frame.WorldRight) / 2;
        var limit = PanLimit(frame.ArenaWidth, 2 * half);
        // Допустимое положение центра: обе крайние точки должны быть в кадре.
        var minPan = Math.Max(-limit, right - half - arenaCenter);
        var maxPan = Math.Min(limit, left + half - arenaCenter);
        if (minPan > maxPan)
            return target;

        var pan = Math.Clamp(Approach(current.Pan, target.Pan, PanResponse, PanEpsilon), minPan, maxPan);
        return new CameraTarget(pan, zoom);
    }
}
