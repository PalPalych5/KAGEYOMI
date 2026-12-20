
namespace Kageyomi.Rendering.Models;

/// <summary>
/// Данные, необходимые для отображения одного кадра.
/// Все координаты выражены в игровых единицах.
/// Не является игровым состоянием Core.
/// <paramref name="ArenaHeight"/> — опорная высота представления в Rendering, не физический потолок Core.
/// </summary>
public readonly record struct RenderFrame(
    int FrameIndex,
    double WorldLeft,
    double WorldRight,
    double WorldFloorY,
    double ArenaHeight,
    RenderFighter Player1,
    RenderFighter Player2,
    RenderImpact? Impact = null
)
{
    public double ArenaWidth =>
        WorldRight - WorldLeft;
}