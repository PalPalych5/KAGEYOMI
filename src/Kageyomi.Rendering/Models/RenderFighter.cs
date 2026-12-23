using Kageyomi.Rendering.Animation;

namespace Kageyomi.Rendering.Models;

/// <summary>
/// Визуальное представление состояния бойца.
/// Не содержит физической и боевой логики.
/// </summary>
public readonly record struct RenderFighter(
    double X,
    double Y,
    int Facing,
    FighterPoseKind Pose = FighterPoseKind.Idle,
    FighterPoseKind FromPose = FighterPoseKind.Idle,
    double PoseBlend = 1.0,
    int WalkFrame = -1,
    double AnimationProgress = -1.0)
{
    /// <summary>Поза реального Step; null сохраняет прежний механизм анимации.</summary>
    public StepPose? StepPose { get; init; }

    /// <summary>Готовая поза нового клипа, в локальных координатах скелета.</summary>
    internal SkeletonPose? ResolvedPose { get; init; }

    /// <summary>Последнее известное направление текущего клипа перемещения.</summary>
    internal MovementVisualContext? MovementContext { get; init; }

    /// <summary>Инерция ткани, вычисленная для данного визуального кадра.</summary>
    internal HeadbandMotion Headband { get; init; }

    /// <summary>Короткий след ударной конечности в мировых координатах.</summary>
    internal AttackTrailState AttackTrail { get; init; }

    /// <summary>Возраст анимации падения после касания земли; 0 в полёте, null вне нокдауна.</summary>
    internal int? KnockdownGroundedFrames { get; init; }

    // Core сбрасывает CurrentActionId в момент успешного блока.
    internal bool LowGuard { get; init; }

    // Визуальное удержание стойки на ключевых кадрах Parry.
    internal bool ParryGuard { get; init; }
}
