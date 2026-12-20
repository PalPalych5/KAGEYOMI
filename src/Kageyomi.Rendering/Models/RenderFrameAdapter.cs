using Kageyomi.Core;
using Kageyomi.Rendering.Animation;

namespace Kageyomi.Rendering.Models;

/// <summary>Проецирует снимок Core в систему координат сцены.</summary>
public static class RenderFrameAdapter
{
    private const double DefaultPresentationHeight = 6;

    public static RenderFrame FromSnapshot(FrameSnapshot snapshot) => FromSnapshot(snapshot, null);

    /// <summary>
    /// Для точной последовательной проекции передаётся предыдущий визуальный кадр.
    /// При разрыве последовательности история сбрасывается. Для точного seek
    /// используйте RenderFrameTimeline, построенный с начального кадра или с точной опоры.
    /// </summary>
    public static RenderFrame FromSnapshot(FrameSnapshot snapshot, RenderFrame? previous)
    {
        if (previous is { } p && !IsSuccessor(snapshot, p)) previous = null;

        return new RenderFrame(
            FrameIndex: snapshot.FrameIndex,
            WorldLeft: ToWorldUnits(snapshot.Arena.LeftBound),
            WorldRight: ToWorldUnits(snapshot.Arena.RightBound),
            WorldFloorY: ToWorldUnits(snapshot.Arena.FloorY),
            ArenaHeight: DefaultPresentationHeight,
            Player1: ResolveFighter(snapshot, snapshot.Player1, previous?.Player1),
            Player2: ResolveFighter(snapshot, snapshot.Player2, previous?.Player2))
        {
            CombatEffects = CombatEffectProjection.Project(snapshot, previous?.CombatEffects),
            Projectiles = RenderProjectiles.FromSnapshot(snapshot)
        };
    }

    private static RenderFighter ResolveFighter(FrameSnapshot snapshot, FighterSnapshot fighter, RenderFighter? previous)
    {
        // Приоритет результата только в завершённом матче. Core уже определил
        // победителя; копия снимка нужна исключительно для выбора итоговой позы.
        if (snapshot.MatchStatus == MatchStatus.Finished && snapshot.Outcome.Winner is { } winner)
            fighter = fighter with { AnimationState = winner == fighter.Id
                ? FighterAnimationState.Victory : FighterAnimationState.Defeat };
        var render = FighterAnimationResolver.Resolve(fighter, previous, snapshot.FrameIndex);
        return render with
        {
            Headband = HeadbandAnimation.Advance(fighter, in render, previous, snapshot.FrameIndex),
            AttackTrail = AttackTrailAnimation.Advance(fighter, in render, previous)
        };
    }

    internal static bool IsSuccessor(FrameSnapshot snapshot, RenderFrame previous) =>
        (long)previous.FrameIndex + 1 == snapshot.FrameIndex &&
        previous.WorldLeft == ToWorldUnits(snapshot.Arena.LeftBound) &&
        previous.WorldRight == ToWorldUnits(snapshot.Arena.RightBound) &&
        previous.WorldFloorY == ToWorldUnits(snapshot.Arena.FloorY);

    private static double ToWorldUnits(int coordinate) =>
        coordinate / (double)SimulationConstants.UnitsPerWorldUnit;
}
