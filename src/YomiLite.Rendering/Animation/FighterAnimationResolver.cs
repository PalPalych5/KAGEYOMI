using YomiLite.Core;
using YomiLite.Rendering.Models;

namespace YomiLite.Rendering.Animation;

/// <summary>Единая точка выбора визуальной позы; не изменяет состояние Core.</summary>
internal static class FighterAnimationResolver
{
    public static RenderFighter Resolve(FighterSnapshot fighter, RenderFighter? previous)
    {
        var result = new RenderFighter(World(fighter.Position.X), World(fighter.Position.Y),
            fighter.Facing == FacingDirection.Left ? -1 : 1);
        // Состояние бойца имеет приоритет над сохранённым идентификатором приёма.
        // На этом этапе реализованы Idle/Wait и Step; остальные клипы будут
        // добавлены сюда отдельными этапами, без подмены их демонстрационными позами.
        var time = FighterAnimationClock.GetTime(fighter);
        if (time is { } sample && sample.Definition.Id == "step" &&
            sample.CompletedFrames > 0 && StepAnimation.Sample(fighter, previous) is { } step)
        {
            result = result with { Pose = FighterPoseKind.Move, FromPose = FighterPoseKind.Move, StepPose = step };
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
