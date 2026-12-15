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
}
