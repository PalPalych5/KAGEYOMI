using Avalonia;
using Avalonia.Media;
using Kageyomi.Rendering.Geometry;

namespace Kageyomi.Rendering.Models;

// Порядок в списке — от дальнего плана к ближнему. Anchor — нормализованная точка в начале координат арены.
// ContentBounds — необязательный нормализованный прямоугольник [0..1] изображения внутри исходного полного холста.
public sealed record ArenaPlane(
    IImage Image,
    PlaneLayout Layout,
    IBrush? FloorFill = null,
    Rect? ContentBounds = null,
    double? SourceAspect = null);

public readonly record struct PlaneLayout(
    Point Anchor, double BaseScale, double PanX, double PanY, double ZoomResponse,
    double? WorldWidth = null, bool CoverAtOverview = false, double? MinimumAnchorY = null)
{
    public Rect Calculate(Size scene, double viewportHeight, CoordinateTransform camera,
        double zoom, double aspect)
    {
        // Поверхность, привязанная к миру, проецирует свой якорь текстуры на пол арены.
        // От системы координат бойцов отличается только смещение хоста.
        if (WorldWidth is double worldWidth)
        {
            var origin = camera.ToScreen((camera.WorldLeft + camera.WorldRight) / 2, camera.WorldFloorY);
            var w = camera.ToScreenLength(worldWidth);
            var h = w / aspect;
            return new Rect(origin.X - Anchor.X * w,
                scene.Height - viewportHeight + origin.Y - Anchor.Y * h, w, h);
        }

        var unit = camera.Scale / zoom;
        if (Anchor.X <= 0 || Anchor.X >= 1 || Anchor.Y <= 0 || Anchor.Y >= 1)
            throw new ArgumentOutOfRangeException(nameof(camera), "Anchor coordinates must lie strictly within (0, 1).");
        if (!double.IsFinite(aspect) || aspect <= 0)
            throw new ArgumentOutOfRangeException(nameof(aspect), "Aspect ratio must be positive and finite.");
        if (!double.IsFinite(unit) || unit <= 0)
            throw new ArgumentOutOfRangeException(nameof(camera), "World unit scale must be positive and finite.");

        var response = Response(zoom);
        var half = scene.Width / 2;
        var dx = (camera.Left + camera.Right) / 2 - half;
        var dy = camera.GroundY - viewportHeight;
        var x = half + dx / zoom * PanX * response;
        var y = scene.Height + dy * PanY;

        // Резервируем только ход данной плоскости. Величины width / response и pan limit
        // выпуклы относительно zoom, поэтому их сумма ограничена крайними значениями диапазона.
        var margin = Math.Min(Anchor.X, 1 - Anchor.X);
        var minimum = CoordinateTransform.OverviewZoom(scene.Width, unit, camera.ArenaWidth);
        var width = Math.Max(RequiredWidth(scene.Width, unit, camera.ArenaWidth, minimum),
            RequiredWidth(scene.Width, unit, camera.ArenaWidth, CoordinateTransform.MaxZoom)) / margin;
        var nominal = scene.Height * aspect * BaseScale;
        if (CoverAtOverview)
        {
            // Резервируем достаточный запас изображения выше и ниже якоря на самом широком обзоре.
            // Независимость размера от текущего zoom предотвращает дрейф текстуры.
            var coverHeight = Math.Max(y / Anchor.Y, (scene.Height - y) / (1 - Anchor.Y));
            nominal = Math.Max(nominal, coverHeight * aspect / Response(minimum));
        }
        width = Math.Max(nominal, width) * response;
        // Автокамера может выходить за старый диапазон обзора (высокий прыжок,
        // запас у стены). Не оставляем пустую область по краям параллаксного слоя.
        width = Math.Max(width, Math.Max(x / Anchor.X, (scene.Width - x) / (1 - Anchor.X)));
        var height = width / aspect;
        // Опускаем пейзаж на невысоких окнах, останавливаясь до исчезновения береговой линии.
        var anchorY = MinimumAnchorY is double minY
            ? Math.Clamp(.78 * scene.Height * response / (height * Response(minimum)), minY, Anchor.Y)
            : Anchor.Y;
        return new Rect(x - Anchor.X * width, y - anchorY * height, width, height);
    }

    private double RequiredWidth(double width, double unit, double arena, double zoom)
    {
        var limit = CoordinateTransform.PanLimit(arena, width / (unit * zoom));
        return width / (2 * Response(zoom)) + limit * unit * Math.Abs(PanX);
    }

    private double Response(double zoom) => 1 + (zoom - 1) * ZoomResponse;
}
