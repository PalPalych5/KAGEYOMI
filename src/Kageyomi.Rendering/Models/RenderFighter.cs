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
}
