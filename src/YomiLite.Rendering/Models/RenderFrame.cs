
namespace YomiLite.Rendering.Models;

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
    /// <summary>Неизменяемый набор активных эффектов из событий Core; null при отсутствии.</summary>
    public RenderCombatEffects? CombatEffects { get; init; }

    /// <summary>Снаряды, существующие в текущем снимке Core; null при отсутствии.</summary>
    public RenderProjectiles? Projectiles { get; init; }

    public double ArenaWidth =>
        WorldRight - WorldLeft;
}