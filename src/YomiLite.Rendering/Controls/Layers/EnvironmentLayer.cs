using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using YomiLite.Rendering.Geometry;
using YomiLite.Rendering.Models;
using YomiLite.Rendering.Renderers;

namespace YomiLite.Rendering.Controls.Layers;

/// <summary>Фон и игровая область имеют общую нижнюю границу и одну камеру.</summary>
internal sealed class EnvironmentLayer : Control
{
    private CoordinateTransform _camera;
    private double _viewportHeight;
    private double _zoom;

    public IReadOnlyList<ArenaPlane> Planes { get; set; } = [];

    public EnvironmentLayer() => IsHitTestVisible = false;

    public void UpdateCamera(in CoordinateTransform camera, double viewportHeight, double zoom)
    {
        _camera = camera;
        _viewportHeight = viewportHeight;
        _zoom = zoom;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        // Продлеваем фон вверх. Координаты пола и стен остаются в системе камеры.
        var offset = Bounds.Height - _viewportHeight;
        if (Planes.Count > 0 && _camera.IsValid)
        {
            for (var i = 0; i < Planes.Count; i++)
            {
                var plane = Planes[i];
                var imageSize = plane.Image.Size;
                var aspect = plane.SourceAspect ?? (imageSize.Width / imageSize.Height);
                var fullRect = plane.Layout.Calculate(Bounds.Size, _viewportHeight, _camera, _zoom, aspect);
                // Продлеваем сплошную заливку земли за пределы текстуры на крайних соотношениях сторон.
                if (plane.FloorFill is { } fill)
                {
                    var floor = offset + _camera.GroundY;
                    if (floor < Bounds.Height)
                        context.FillRectangle(fill, new Rect(0, floor, Bounds.Width, Bounds.Height - floor));
                }

                var drawRect = plane.ContentBounds is { } cb
                    ? new Rect(
                        fullRect.X + cb.X * fullRect.Width,
                        fullRect.Y + cb.Y * fullRect.Height,
                        cb.Width * fullRect.Width,
                        cb.Height * fullRect.Height)
                    : fullRect;

                if (drawRect.Right <= 0 || drawRect.Left >= Bounds.Width ||
                    drawRect.Bottom <= 0 || drawRect.Top >= Bounds.Height)
                    continue;

                context.DrawImage(plane.Image, drawRect);
            }
            return;
        }

        using (context.PushTransform(Matrix.CreateTranslation(0, offset)))
            ArenaRenderer.DrawEnvironment(context, in _camera, new Rect(0, -offset, Bounds.Width, Bounds.Height));
    }
}
