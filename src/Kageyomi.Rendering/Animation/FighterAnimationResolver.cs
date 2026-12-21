using Kageyomi.Core;
using Kageyomi.Rendering.Models;

namespace Kageyomi.Rendering.Animation;

/// <summary>Единая точка выбора визуальной позы; не изменяет состояние Core.</summary>
internal static class FighterAnimationResolver
{
    public static RenderFighter Resolve(FighterSnapshot fighter, RenderFighter? previous, int frameIndex = 0)
    {
        var result = new RenderFighter(World(fighter.Position.X), World(fighter.Position.Y),
            fighter.Facing == FacingDirection.Left ? -1 : 1)
        {
            KnockdownGroundedFrames = ReactionAnimation.GetKnockdownGroundedFrames(fighter, previous),
            LowGuard = fighter.Grounded && (fighter.AnimationState == FighterAnimationState.LowBlock ||
                fighter.AnimationState == FighterAnimationState.Blockstun &&
                (fighter.CurrentActionId == "low_block" ||
                 fighter.CurrentActionId is null && previous?.LowGuard == true))
        };
        // Состояние бойца имеет приоритет над сохранённым идентификатором приёма.
        // Step сохраняет существующую фиксацию опорной ноги. Остальные
        // перемещения получают готовый скелет из фазового клипа.
        var time = FighterAnimationClock.GetTime(fighter);
        if (ReactionAnimation.TrySample(fighter, time, previous, frameIndex, result.LowGuard,
            out var reactionPose, out var reactionMovement))
        {
            return result with { Pose = FighterPoseKind.Hitstun, FromPose = FighterPoseKind.Hitstun,
                ResolvedPose = reactionPose, MovementContext = reactionMovement };
        }
        if (time is { } sample && sample.Definition.Id == "step" &&
            sample.CompletedFrames > 0 && StepAnimation.Sample(fighter, previous) is { } step)
        {
            return result with { Pose = FighterPoseKind.Move, FromPose = FighterPoseKind.Move, StepPose = step };
        }
        // Если Step заблокирован или уже закончил восстановление, оставляем
        // прежнюю статическую стойку, не запуская демонстрационную ходьбу.
        if (StepAnimation.IsStep(fighter)) return result;

        if (AttackAnimation.TrySample(fighter, time, frameIndex, out var attackPose))
        {
            return result with { Pose = FighterPoseKind.Attack, FromPose = FighterPoseKind.Attack,
                ResolvedPose = attackPose };
        }

        if (DefenseAnimation.TrySample(fighter, time, previous, frameIndex,
            out var defensePose, out var defenseMovement))
        {
            return result with { Pose = FighterPoseKind.Block, FromPose = FighterPoseKind.Block,
                ResolvedPose = defensePose, MovementContext = defenseMovement };
        }

        if (MovementAnimation.TrySample(fighter, time, previous, frameIndex,
            out var pose, out var kind, out var movement))
        {
            // Нейтральная стойка при нулевом кадре совпадает с прежним
            // RenderFighter; это сохраняет контракт начального кадра сцены.
            if (kind == FighterPoseKind.Idle && frameIndex == 0) return result;
            return result with { Pose = kind, FromPose = kind, ResolvedPose = pose,
                MovementContext = movement };
        }
        return result;
    }

    // Низкоуровневые кадры демонстраций сохраняют прежний контракт.
    // Новые клипы смогут передавать уже рассчитанный скелет в RenderFighter.
    public static SkeletonPose ResolvePose(in RenderFighter fighter)
    {
        if (fighter.ResolvedPose is { } resolved) return resolved;
        if (fighter.StepPose is { } step) return StepAnimation.ToSkeleton(in step);
        return FighterPoses.Get(fighter.FromPose, fighter.Pose, fighter.PoseBlend,
            fighter.WalkFrame, fighter.AnimationProgress);
    }

    private static double World(int value) => value / (double)SimulationConstants.UnitsPerWorldUnit;
}
