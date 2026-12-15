using YomiLite.Core;
using YomiLite.Rendering.Animation;

namespace YomiLite.Rendering.Models;

/// <summary>Проецирует снимок Core в систему координат сцены.</summary>
public static class RenderFrameAdapter
{
    // Core.ArenaState не задаёт потолок; это опорная высота представления для RenderFrame.ArenaHeight.
    private const double DefaultPresentationHeight = 6;

    public static RenderFrame FromSnapshot(FrameSnapshot snapshot) => FromSnapshot(snapshot, null);

    /// <summary>
    /// Проекция с учётом предшествующего визуального кадра. Для воспроизведения
    /// и повтора необходимо передавать снимки в порядке FrameIndex; результат
    /// не зависит от реального времени, скорости воспроизведения или перерисовок.
    /// При пропуске кадров поза инициализируется заново; для точной перемотки
    /// потребуется предварительно рассчитанная визуальная последовательность.
    /// </summary>
    public static RenderFrame FromSnapshot(FrameSnapshot snapshot, RenderFrame? previous)
    {
        if (previous is { } p && (p.FrameIndex + 1 != snapshot.FrameIndex ||
            p.WorldLeft != ToWorldUnits(snapshot.Arena.LeftBound) ||
            p.WorldRight != ToWorldUnits(snapshot.Arena.RightBound) ||
            p.WorldFloorY != ToWorldUnits(snapshot.Arena.FloorY)))
            previous = null;

        return new RenderFrame(
            FrameIndex: snapshot.FrameIndex,
            WorldLeft: ToWorldUnits(snapshot.Arena.LeftBound),
            WorldRight: ToWorldUnits(snapshot.Arena.RightBound),
            WorldFloorY: ToWorldUnits(snapshot.Arena.FloorY),
            ArenaHeight: DefaultPresentationHeight,
            Player1: ToRenderFighter(snapshot.Player1, previous?.Player1),
            Player2: ToRenderFighter(snapshot.Player2, previous?.Player2))
        {
            CombatEffects = CombatEffectProjection.Project(snapshot, previous?.CombatEffects),
            Projectiles = RenderProjectiles.FromSnapshot(snapshot)
        };
    }

    private static RenderFighter ToRenderFighter(FighterSnapshot fighter, RenderFighter? previous)
    {
        var result = new RenderFighter(ToWorldUnits(fighter.Position.X),
            ToWorldUnits(fighter.Position.Y), fighter.Facing == FacingDirection.Left ? -1 : 1);

        if (StepAnimation.Sample(fighter, previous) is { } step)
            result = result with { Pose = FighterPoseKind.Move, FromPose = FighterPoseKind.Move, StepPose = step };

        return result;
    }

    private static double ToWorldUnits(int coordinate) =>
        coordinate / (double)SimulationConstants.UnitsPerWorldUnit;
}
