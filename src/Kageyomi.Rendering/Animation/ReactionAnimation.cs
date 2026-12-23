using Avalonia;
using Kageyomi.Core;
using Kageyomi.Rendering.Models;
using static Kageyomi.Rendering.Animation.MovementAnimation;

namespace Kageyomi.Rendering.Animation;

/// <summary>Реакции и итоговые позы. Только графика, корень и результат определяет Core.</summary>
internal static class ReactionAnimation
{
    private static readonly SkeletonPose Idle = FighterPoses.Get(FighterPoseKind.Idle);
    // Визуальный темп отдачи и падения, не длительность stun/knockdown в Core.
    private const int RecoilFrames = 5;
    private const int FallFrames = 6;

    private static JointAngles Stance(double spine, double head, double frontArm,
        double frontForearm, double rearArm, double rearForearm, double hip) =>
        GroundStance(spine, head, frontArm, frontForearm, rearArm, rearForearm,
            Idle.FrontFoot.X, Idle.RearFoot.X, hip);

    private static readonly JointAngles Crouch = Stance(65, 75, -65, 5, -135, -25, .40);
    private static readonly JointAngles Fallen = Absolute(165, 165,
        -75, -15, 145, 180, -10, 5, -18, 12);
    private static readonly JointAngles AirFall = Absolute(145, 135,
        25, 55, 170, 140, -20, -100, -65, -120);
    private static readonly JointAngles RollTuck = Absolute(90, 75,
        -40, 85, -80, 65, -15, 155, -40, 145);
    private static readonly JointAngles Win = Stance(88, 98, 56, 100, -115, 15, .73);
    private static readonly JointAngles Lose = Stance(67, 25, -81, -90, -110, -90, .64);

    internal static int? GetKnockdownGroundedFrames(FighterSnapshot fighter, RenderFighter? previous)
    {
        if (fighter.AnimationState != FighterAnimationState.Knockdown)
            return null;
        if (!fighter.Grounded)
            return 0;

        // Точный возраст берём из предыдущего кадра, а не из длительности
        // оглушения в Core. Подсечка и захват могут иметь разные таймеры.
        if (fighter.StateFrame == 0)
            return 1;
        if (previous is { } preceding)
            return Math.Min((preceding.KnockdownGroundedFrames ?? 0) + 1, FallFrames);

        // При одиночной проекции без истории точный момент приземления
        // неизвестен. Показываем ограниченный возраст реакции; полный
        // таймлайн всегда восстанавливает точное состояние.
        return Math.Min(Math.Max(fighter.StateFrame, 0), FallFrames - 1) + 1;
    }

    public static bool TrySample(FighterSnapshot fighter, ActionAnimationTime? time,
        RenderFighter? previous, int frameIndex, bool lowGuard, out SkeletonPose pose,
        out MovementVisualContext? movement)
    {
        movement = null;
        pose = default;
        var rest = IdleAngles(frameIndex);
        var state = fighter.AnimationState;
        int direction = Math.Sign(fighter.FrameDisplacement.X);
        if (direction == 0) direction = Math.Sign(fighter.Velocity.X);
        direction *= fighter.Facing == FacingDirection.Left ? -1 : 1;
        switch (state)
        {
            case FighterAnimationState.Hitstun:
                pose = Create(Hit(fighter, direction));
                return true;
            case FighterAnimationState.Blockstun:
                pose = Create(Block(fighter, lowGuard));
                return true;
            case FighterAnimationState.Knockdown:
                int elapsed = GetKnockdownGroundedFrames(fighter, previous) ?? 0;
                pose = fighter.Grounded
                    ? FloorPose(Blend(AirFall, Fallen, elapsed / (double)FallFrames))
                    : FloorPose(AirFall);
                return true;
            case FighterAnimationState.Getup when time is { } getup && getup.Definition.Id == "getup":
                pose = fighter.Grounded ? Rise(getup, rest) : Create(Airborne(fighter, direction));
                return true;
            case FighterAnimationState.TechRoll when time is { } roll && roll.Definition.Id == "tech_roll":
                movement = DirectionContext(fighter, roll, previous);
                int rollDirection = movement.Value.WorldDirection * (fighter.Facing == FacingDirection.Left ? -1 : 1);
                pose = fighter.Grounded ? Roll(roll, rest, rollDirection) : Create(Airborne(fighter, direction));
                return true;
            case FighterAnimationState.Victory:
                pose = fighter.Grounded ? Create(Win) : FloorPose(Win);
                return true;
            case FighterAnimationState.Defeat:
                pose = fighter.Health <= 0 || fighter.IsKnockedDown
                    ? FloorPose(fighter.Grounded ? Fallen : AirFall)
                    : fighter.Grounded ? Create(Lose) : FloorPose(Lose);
                return true;
            default:
                return false;
        }
    }

    private static JointAngles Hit(FighterSnapshot f, int direction)
    {
        // Наклон по фактическому отбрасыванию, при ударе без сдвига — назад от противника.
        int lean = direction == 0 ? -1 : direction;
        double p = 1 - Math.Clamp(f.StateFrame / (double)RecoilFrames, 0, 1);
        double amount = .55 + .45 * p;
        if (!f.Grounded)
            return Absolute(90 - 43 * lean * amount, 90 - 15 * lean * amount,
                -35, -5, -150, -165, -12, -110, -82, -145);
        return Stance(90 - 31 * lean * amount, 90 - 10 * lean * amount,
            -66, -18, -143, -120, .61 + .08 * (1 - p));
    }

    private static JointAngles Block(FighterSnapshot f, bool low)
    {
        double p = 1 - Math.Clamp(f.StateFrame / (double)RecoilFrames, 0, 1);
        if (!f.Grounded)
            return Absolute(103 + 10 * p, 90, -36, 104, -73, 72, -3, -145, -53, -154);
        return low ? Stance(86 + 8 * p, 89, -48, -7, -108, -15, .40 - .025 * p)
            : Stance(103 + 10 * p, 84, -33, 99, -61, 76, .68 - .04 * p);
    }

    private static SkeletonPose Rise(ActionAnimationTime t, JointAngles rest)
    {
        double p = t.PhaseProgress;
        return t.SamplePhase switch
        {
            MovePhase.Startup => FloorPose(Fallen),
            MovePhase.Active => p <= .65 ? FloorPose(Blend(Fallen, Crouch, p / .65))
                : Create(GroundBlend(Crouch, rest, (p - .65) / .35)),
            MovePhase.Recovery => Create(rest),
            _ => Create(rest)
        };
    }

    private static SkeletonPose Roll(ActionAnimationTime t, JointAngles rest, int direction)
    {
        // Направление 0 — пока не известно: не выдумываем смещение, показываем подъём.
        if (direction == 0) return Rise(t, rest);
        double p = t.PhaseProgress;
        if (t.SamplePhase == MovePhase.Active)
        {
            if (p <= .2) return FloorPose(Blend(Fallen, RollTuck, p / .2));
            if (p <= .8)
            {
                // Полный оборот задаём явно, а не интерполяцией кратчайшей дуги.
                double turn = (p - .2) / .6;
                return FloorPose(RollTuck with { Spine = RollTuck.Spine - direction * 360 * turn });
            }
            return FloorPose(Blend(RollTuck, Crouch, (p - .8) / .2));
        }
        return t.SamplePhase == MovePhase.Recovery ? Create(GroundBlend(Crouch, rest, p))
            : t.SamplePhase == MovePhase.Startup ? FloorPose(Fallen) : Create(rest);
    }

    // Для лежачих/вращающихся поз опора не обязательно стопа. Нормализуем
    // по нижнему суставу целого скелета, не изменяя мировые координаты бойца.
    private static SkeletonPose FloorPose(JointAngles angles)
    {
        var s = FighterSkeleton.Calculate(in angles, new Point(0, 0));
        double low = Math.Min(Math.Min(s.Head.Y, s.Neck.Y), Math.Min(s.Shoulder.Y, s.Hip.Y));
        low = Math.Min(low, Math.Min(Math.Min(s.FrontElbow.Y, s.FrontHand.Y), Math.Min(s.RearElbow.Y, s.RearHand.Y)));
        low = Math.Min(low, Math.Min(Math.Min(s.FrontKnee.Y, s.FrontFoot.Y), Math.Min(s.RearKnee.Y, s.RearFoot.Y)));
        return FighterSkeleton.Calculate(in angles, new Point(0, -low));
    }
}
