
using Avalonia;
using Kageyomi.Rendering.Models;

namespace Kageyomi.Rendering.Animation;

internal static class FighterPoses
{
    // Исходные угловые позы.

    private static readonly JointAngles IdleAngles =
        JointAngles.Idle;

    private static readonly JointAngles MoveAngles =
        JointAngles.Idle with
        {
            Spine = 75,
            Neck = 5,
            FrontUpperArm = -110,
            FrontForearm = 80,
            RearUpperArm = 150,
            RearForearm = -95,
            FrontThigh = -125,
            FrontShin = -40,
            RearThigh = -165,
            RearShin = -40
        };

    private static readonly JointAngles JumpAngles =
        JointAngles.Idle with
        {
            Spine = 85,
            Neck = 5,
            FrontUpperArm = -65,
            FrontForearm = 65,
            RearUpperArm = 145,
            RearForearm = -100,
            FrontThigh = -100,
            FrontShin = -100,
            RearThigh = 130,
            RearShin = 85
        };

    private static readonly JointAngles AttackAngles =
        JointAngles.Idle with
        {
            Spine = 70,
            Neck = 10,
            FrontUpperArm = -70,
            FrontForearm = 0,
            RearUpperArm = 155,
            RearForearm = 135,
            FrontThigh = -115,
            FrontShin = -45,
            RearThigh = -160,
            RearShin = -45
        };

    private static readonly JointAngles PunchWindupAngles =
        JointAngles.Idle with
        {
            Spine = 105,
            Neck = -10,

            FrontUpperArm = 115,
            FrontForearm = 120,

            RearUpperArm = -120,
            RearForearm = 100,

            FrontThigh = -155,
            FrontShin = -40,

            RearThigh = 165,
            RearShin = -40
        };

    private static readonly PoseClip PunchClip = new(
        new PoseKeyframe(0.0, IdleAngles),

        new PoseKeyframe(
            6.0 / 36.0,
            PunchWindupAngles),

        new PoseKeyframe(
            12.0 / 36.0,
            AttackAngles),

        new PoseKeyframe(
            18.0 / 36.0,
            AttackAngles),

        new PoseKeyframe(1.0, IdleAngles)
    );

    private static readonly JointAngles BlockAngles =
        JointAngles.Idle with
        {
            Spine = 100,
            Neck = -10,
            FrontUpperArm = -110,
            FrontForearm = 100,
            RearUpperArm = -160,
            RearForearm = 145,
            FrontThigh = -135,
            FrontShin = -80,
            RearThigh = 115,
            RearShin = 80
        };

    private static readonly JointAngles HitstunAngles =
        JointAngles.Idle with
        {
            Spine = 115,
            Neck = 0,
            FrontUpperArm = -155,
            FrontForearm = 0,
            RearUpperArm = 85,
            RearForearm = -15,
            FrontThigh = -165,
            FrontShin = -40,
            RearThigh = 155,
            RearShin = -40
        };

    private static readonly PoseClip HitstunClip = new(
        new PoseKeyframe(
            0.0,
            IdleAngles),

        new PoseKeyframe(
            3.0 / 24.0,
            HitstunAngles),

        new PoseKeyframe(
            10.0 / 24.0,
            HitstunAngles),

        new PoseKeyframe(
            1.0,
            IdleAngles)
    );

    // Кэш рассчитанных статических поз.

    private static readonly SkeletonPose Idle =
        Create(IdleAngles);

    private static readonly SkeletonPose Move =
        Create(MoveAngles);

    private static readonly SkeletonPose Jump =
        Create(JumpAngles);

    private static readonly SkeletonPose Attack =
        Create(AttackAngles);

    private static readonly SkeletonPose Block =
        Create(BlockAngles);

    private static readonly SkeletonPose Hitstun =
        Create(HitstunAngles);

    public static SkeletonPose Get(FighterPoseKind kind)
    {
        return kind switch
        {
            FighterPoseKind.Move => Move,
            FighterPoseKind.Jump => Jump,
            FighterPoseKind.Attack => Attack,
            FighterPoseKind.Block => Block,
            FighterPoseKind.Hitstun => Hitstun,
            _ => Idle
        };
    }

    private static JointAngles GetAngles(
        FighterPoseKind kind)
    {
        return kind switch
        {
            FighterPoseKind.Move => MoveAngles,
            FighterPoseKind.Jump => JumpAngles,
            FighterPoseKind.Attack => AttackAngles,
            FighterPoseKind.Block => BlockAngles,
            FighterPoseKind.Hitstun => HitstunAngles,
            _ => IdleAngles
        };
    }

    /// <summary>
    /// Возвращает промежуточную позу.
    /// Степень завершённости перехода: от 0 до 1.
    /// </summary>
    public static SkeletonPose Get(
        FighterPoseKind from,
        FighterPoseKind to,
        double progress,
        int walkFrame = -1,
        double animationProgress = -1.0)
    {
        // Выбор анимационного клипа.
        PoseClip? clip = to switch
        {
            FighterPoseKind.Attack => PunchClip,
            FighterPoseKind.Hitstun => HitstunClip,
            _ => null
        };

        // Покадровая анимация.
        if (clip is not null &&
            double.IsFinite(animationProgress) &&
            animationProgress >= 0.0)
        {
            JointAngles animatedAngles =
                clip.Sample(animationProgress);

            return Create(animatedAngles);
        }

        // Обычные переходы между позами.
        if (from == to ||
            !double.IsFinite(progress) ||
            progress >= 1.0)
        {
            return GetAnimatedPose(to, walkFrame);
        }

        if (progress <= 0.0)
        {
            return GetAnimatedPose(from, walkFrame);
        }

        JointAngles fromAngles =
            GetAnimatedAngles(from, walkFrame);

        JointAngles toAngles =
            GetAnimatedAngles(to, walkFrame);

        JointAngles angles = JointAngles.Interpolate(
            in fromAngles,
            in toAngles,
            progress);

        return Create(angles);
    }

    private static SkeletonPose Create(JointAngles angles)
    {
        SkeletonPose pose = FighterSkeleton.Calculate(
            in angles,
            new Point(0, 0));

        double lowestFoot = Math.Min(
            pose.FrontFoot.Y,
            pose.RearFoot.Y);

        return FighterSkeleton.Calculate(
            in angles,
            new Point(0, -lowestFoot));
    }

    private static JointAngles GetAnimatedAngles(
        FighterPoseKind kind,
        int walkFrame)
    {
        JointAngles angles = GetAngles(kind);

        if (kind == FighterPoseKind.Move &&
            walkFrame >= 0)
        {
            return WalkCycle.Calculate(
                in angles,
                walkFrame);
        }

        return angles;
    }

    private static SkeletonPose GetAnimatedPose(
        FighterPoseKind kind,
        int walkFrame)
    {
        if (kind == FighterPoseKind.Move &&
            walkFrame >= 0)
        {
            JointAngles angles =
                GetAnimatedAngles(kind, walkFrame);

            return Create(angles);
        }

        return Get(kind);
    }

}
