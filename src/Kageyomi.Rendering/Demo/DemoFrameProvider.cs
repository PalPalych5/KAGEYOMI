
using Kageyomi.Rendering.Models;

namespace Kageyomi.Rendering.Demo;

/// <summary>
/// Генератор демонстрационных кадров для проверки
/// графической подсистемы независимо от Core.
/// Не реализует физику или правила боя.
/// </summary>
public static class DemoFrameProvider
{
    public const int FramesPerSecond = 60;
    public const int FrameCount = 360;

    /// <summary>
    /// Автономная демо-утилита Rendering для сравнения ширины арены с одной и той же камерой.
    /// Поддерживаются значения 24, 30 и 36 игровых единиц; размеры арены Core при этом не меняются.
    /// </summary>
    public static RenderFrame CreateArenaPreview(int width)
    {
        if (width is not (24 or 30 or 36))
            throw new ArgumentOutOfRangeException(nameof(width));

        return new RenderFrame(
            FrameIndex: 0,
            WorldLeft: -width / 2.0,
            WorldRight: width / 2.0,
            WorldFloorY: 0,
            ArenaHeight: 6,
            Player1: new RenderFighter(-1.5, 0, 1),
            Player2: new RenderFighter(1.5, 0, -1));
    }

    // Широкая арена для автономной демонстрации. В реальном матче авторитетные границы задаёт Core.
    private const double DemoWorldLeft = -9;
    private const double DemoWorldRight = 11;
    private const double WorldFloorY = 2;
    private const double ArenaHeight = 6;

    private const int TransitionFrames = 12;


    public static RenderFrame GetFrame(int frameIndex)
    {
        if (frameIndex < 0 || frameIndex >= FrameCount)
        {
            throw new ArgumentOutOfRangeException(
                nameof(frameIndex));
        }

        double x1 = -0.65;
        double y1 = 0;

        double x2 = 0.65;
        double y2 = 0;

        int facing1 = 1;
        int facing2 = -1;

        FighterPoseKind pose1 = FighterPoseKind.Idle;
        FighterPoseKind pose2 = FighterPoseKind.Idle;

        FighterPoseKind from1 = FighterPoseKind.Idle;
        FighterPoseKind from2 = FighterPoseKind.Idle;

        double animationProgress1 = -1.0;
        double animationProgress2 = -1.0;

        const int impactFrame = 192 + 12;

        if (frameIndex < 60)
        {
            // Первоначальное сближение.
            double t = frameIndex / 60.0;

            x1 = -3.65 + 1.5 * t;
            x2 = 3.65 - 1.5 * t;

            pose1 = FighterPoseKind.Move;
            pose2 = FighterPoseKind.Move;
        }
        else if (frameIndex < 120)
        {
            // Демонстрация прыжка.
            double t = (frameIndex - 60) / 60.0;

            x1 = -2.15;
            x2 = 2.15;

            y1 = 2 * Math.Sin(Math.PI * t);

            from1 = FighterPoseKind.Move;
            from2 = FighterPoseKind.Move;

            pose1 = FighterPoseKind.Jump;
            pose2 = FighterPoseKind.Idle;
        }
        else if (frameIndex < 180)
        {
            // Сближение на дистанцию удара.
            double t = (frameIndex - 120) / 60.0;

            x1 = -2.15 + 1.5 * t;
            x2 = 2.15 - 1.5 * t;

            from1 = FighterPoseKind.Jump;
            from2 = FighterPoseKind.Idle;

            pose1 = FighterPoseKind.Move;
            pose2 = FighterPoseKind.Move;
        }
        else if (frameIndex < 240)
        {
            // Остановка после ходьбы.
            from1 = FighterPoseKind.Move;
            from2 = FighterPoseKind.Move;

            // Анимация удара.
            if (frameIndex >= 192 &&
                frameIndex <= 228)
            {
                pose1 = FighterPoseKind.Attack;

                animationProgress1 =
                    (frameIndex - 192) / 36.0;
            }

            // Реакция второго бойца.
            if (frameIndex >= impactFrame &&
                frameIndex <= impactFrame + 24)
            {
                pose2 = FighterPoseKind.Hitstun;

                animationProgress2 =
                    (frameIndex - impactFrame) / 24.0;
            }
        }
        else if (frameIndex < 300)
        {
            // Отдельная демонстрация блока.
            pose2 = FighterPoseKind.Block;
        }
        else
        {
            // Возвращение в боевую стойку.
            from2 = FighterPoseKind.Block;
        }

        double blend = Math.Min(
            1.0,
            (frameIndex % 60) / (double)TransitionFrames);

        if (blend >= 1.0)
        {
            from1 = pose1;
            from2 = pose2;
        }

        int walkFrame1 =
            pose1 == FighterPoseKind.Move
                ? frameIndex % 60
                : from1 == FighterPoseKind.Move
                    ? 59
                    : -1;

        int walkFrame2 =
            pose2 == FighterPoseKind.Move
                ? frameIndex % 60
                : from2 == FighterPoseKind.Move
                    ? 59
                    : -1;

        int impactAge = frameIndex - impactFrame;

        RenderImpact? impact =
            impactAge >= 0 &&
            impactAge < RenderImpact.DurationFrames

                ? new RenderImpact(
                    X: 0.33,
                    Y: WorldFloorY + 1.35,
                    Age: impactAge)

                : null;

        return new RenderFrame(
            FrameIndex: frameIndex,
            WorldLeft: DemoWorldLeft,
            WorldRight: DemoWorldRight,
            WorldFloorY: WorldFloorY,
            ArenaHeight: ArenaHeight,

            Player1: new RenderFighter(
                x1,
                y1 + WorldFloorY,
                facing1,
                Pose: pose1,
                FromPose: from1,
                PoseBlend: from1 == pose1 ? 1.0 : blend,
                WalkFrame: walkFrame1,
                AnimationProgress: animationProgress1),

            Player2: new RenderFighter(
                x2,
                y2 + WorldFloorY,
                facing2,
                Pose: pose2,
                FromPose: from2,
                PoseBlend: from2 == pose2 ? 1.0 : blend,
                WalkFrame: walkFrame2,
                AnimationProgress: animationProgress2),

            Impact: impact);
    }
}
