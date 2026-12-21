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

        var effects = CombatEffectProjection.Project(snapshot, previous?.CombatEffects);
        return new RenderFrame(
            FrameIndex: snapshot.FrameIndex,
            WorldLeft: ToWorldUnits(snapshot.Arena.LeftBound),
            WorldRight: ToWorldUnits(snapshot.Arena.RightBound),
            WorldFloorY: ToWorldUnits(snapshot.Arena.FloorY),
            ArenaHeight: DefaultPresentationHeight,
            Player1: ResolveFighter(snapshot, snapshot.Player1, previous?.Player1, effects),
            Player2: ResolveFighter(snapshot, snapshot.Player2, previous?.Player2, effects))
        {
            CombatEffects = effects,
            Projectiles = RenderProjectiles.FromSnapshot(snapshot)
        };
    }

    private static RenderFighter ResolveFighter(FrameSnapshot snapshot, FighterSnapshot fighter, RenderFighter? previous,
        RenderCombatEffects? effects)
    {
        // Приоритет результата только в завершённом матче. Core уже определил
        // победителя; копия снимка нужна исключительно для выбора итоговой позы.
        if (snapshot.MatchStatus == MatchStatus.Finished && snapshot.Outcome.Winner is { } winner)
            fighter = fighter with { AnimationState = winner == fighter.Id
                ? FighterAnimationState.Victory : FighterAnimationState.Defeat };
        var render = FighterAnimationResolver.Resolve(fighter, previous, snapshot.FrameIndex);
        // ActorId в Parry — защитник. Поддерживаем только короткую
        // визуальную стойку без изменения позиции, таймера и действий Core.
        // Новая атака, движение, оглушение или завершение матча отменяют её.
        bool canHold = fighter.AnimationState is FighterAnimationState.Idle or
            FighterAnimationState.HighBlock or FighterAnimationState.LowBlock or FighterAnimationState.AirBlock ||
            fighter.AnimationState == FighterAnimationState.Jump && !fighter.Grounded &&
            (fighter.CurrentActionId is null or "wait");
        if (canHold && snapshot.MatchStatus != MatchStatus.Finished && effects is not null &&
            effects.Any(e => e.Type == CombatEventType.Parry && e.ActorId == fighter.Id &&
                e.Age < RenderCombatEffect.ParryFlashFrames &&
                (e.Age == 0 || previous?.ParryGuard == true)))
        {
            bool low = fighter.Grounded && (render.LowGuard || previous?.LowGuard == true);
            render = render with
            {
                Pose = FighterPoseKind.Block, FromPose = FighterPoseKind.Block,
                ResolvedPose = DefenseAnimation.ParryGuardPose(fighter.Grounded, low),
                LowGuard = low, ParryGuard = true
            };
        }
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
