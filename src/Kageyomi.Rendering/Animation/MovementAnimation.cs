using Avalonia;
using Kageyomi.Core;
using Kageyomi.Rendering.Models;

namespace Kageyomi.Rendering.Animation;

/// <summary>Только визуальные данные для продолжения направления рывка/прыжка.</summary>
internal readonly record struct MovementVisualContext(string ActionId, int MoveFrame, int WorldDirection);

/// <summary>
/// Кинематические клипы перемещения. Корень персонажа всегда приходит из Core;
/// ни клипы, ни параметры поз не вычисляют физическую траекторию или хитбоксы.
/// </summary>
internal static class MovementAnimation
{
    private static readonly SkeletonPose Idle = FighterPoses.Get(FighterPoseKind.Idle);
    private const double Degrees = 180.0 / Math.PI;
    private const double IdlePeriodFrames = 1.6 * SimulationConstants.FramesPerSecond;

    public static bool TrySample(FighterSnapshot fighter, ActionAnimationTime? time,
        RenderFighter? previous, int frameIndex, out SkeletonPose pose,
        out FighterPoseKind kind, out MovementVisualContext? movement)
    {
        movement = null;
        kind = FighterPoseKind.Idle;
        var idle = IdleAngles(frameIndex);
        switch (fighter.AnimationState)
        {
            case FighterAnimationState.Idle:
                if (fighter.Grounded)
                {
                    pose = Create(idle);
                    return true;
                }
                // По контракту Core свободный полёт без действия — Jump.
                // Для неполных диагностических снимков сохраняем старый fallback.
                if (fighter.CurrentActionId != "wait")
                {
                    pose = default;
                    return false;
                }
                // Wait в воздухе не возвращает бойца к наземной стойке.
                kind = FighterPoseKind.Jump;
                pose = Create(Airborne(fighter, LocalDirection(fighter, null, null)));
                return true;

            case FighterAnimationState.Dash when time is { } dash && dash.Definition.Id == "dash":
                movement = DirectionContext(fighter, dash, previous);
                int dashDirection = movement.Value.WorldDirection * FacingSign(fighter);
                kind = FighterPoseKind.Move;
                pose = Create(fighter.Grounded
                    ? Dash(dash, dashDirection, idle)
                    : Airborne(fighter, dashDirection));
                return true;

            case FighterAnimationState.Jump:
                kind = FighterPoseKind.Jump;
                if (time is { } jump && jump.Definition.Id == "jump")
                {
                    movement = DirectionContext(fighter, jump, previous);
                    pose = Create(Jump(fighter, jump,
                        movement.Value.WorldDirection * FacingSign(fighter), idle));
                }
                else
                {
                    // Свободный полёт после завершения jump или иного действия.
                    pose = Create(fighter.Grounded ? idle : Airborne(fighter,
                        LocalDirection(fighter, null, null)));
                }
                return true;

            case FighterAnimationState.AirDash when time is { } airDash && airDash.Definition.Id == "air_dash":
                movement = DirectionContext(fighter, airDash, previous);
                kind = FighterPoseKind.Jump;
                pose = Create(AirDash(fighter, airDash,
                    movement.Value.WorldDirection * FacingSign(fighter), idle));
                return true;

            default:
                // Реакции, атаки и защита не должны получать позу старого перемещения.
                pose = default;
                return false;
        }
    }

    private static int FacingSign(FighterSnapshot fighter) =>
        fighter.Facing == FacingDirection.Left ? -1 : 1;

    internal static MovementVisualContext DirectionContext(FighterSnapshot fighter,
        ActionAnimationTime time, RenderFighter? previous)
    {
        int local = LocalDirection(fighter, time, previous);
        return new(time.Definition.Id, time.CompletedFrames, local * FacingSign(fighter));
    }

    private static int LocalDirection(FighterSnapshot fighter, ActionAnimationTime? time,
        RenderFighter? previous)
    {
        // В снимке пока нет CurrentMoveDirection. Фактическое смещение имеет
        // приоритет. При остановке сохраняем последнее известное направление
        // того же клипа. Velocity — только запасная подсказка для наклона.
        int world = Math.Sign(fighter.FrameDisplacement.X);
        if (world == 0 && time is { } sample && previous?.MovementContext is { } old &&
            old.ActionId == sample.Definition.Id && old.MoveFrame + 1 == sample.CompletedFrames)
            world = old.WorldDirection;
        if (world == 0) world = Math.Sign(fighter.Velocity.X);
        return world * FacingSign(fighter);
    }

    internal static JointAngles IdleAngles(int frameIndex)
    {
        // Непрерывный цикл по общему игровому кадру, а не MoveFrame/StateFrame:
        // повторные Wait и границы окон выбора не перезапускают дыхание.
        double pulse = (1 - Math.Cos(2 * Math.PI * (frameIndex % IdlePeriodFrames) / IdlePeriodFrames)) * .5;
        if (pulse == 0) return JointAngles.Idle;
        return GroundStance(90, 90 + pulse * 1.5,
            -30 - pulse * 3, 45 + pulse * 2,
            225 + pulse * 2, 370 - pulse * 3,
            Idle.FrontFoot.X, Idle.RearFoot.X, Idle.Hip.Y - .023 * pulse);
    }

    private static JointAngles Crouch() => GroundStance(76, 86,
        -43, 53, -121, 33, Idle.FrontFoot.X, Idle.RearFoot.X, .56);

    private static JointAngles Dash(ActionAnimationTime time, int direction, JointAngles idle)
    {
        var ready = Crouch();
        // Нейтральная подготовка, даже если направление ещё неизвестно.
        // В активной фазе — толчок и вытягивание корпуса по направлению рывка.
        // Во время толчка одна нога выносится, вторая отрывается от пола.
        // Никакой дополнительной физической высоты или дистанции не задаём.
        var drive = direction switch
        {
            > 0 => Absolute(59, 80, -82, 24, -152, -102, -45, -90, -130, -145),
            < 0 => Absolute(121, 100, -20, 48, -150, 1, -37, -43, -115, -90),
            _ => GroundStance(90, 90, -45, 36, -116, 15, .35, -.35, .56)
        };
        var brake = GroundStance(90 - 11 * direction, 90,
            -35, 57, -121, 25,
            .38, -.38, .60);
        double p = time.PhaseProgress;
        return time.SamplePhase switch
        {
            MovePhase.Startup => GroundBlend(idle, ready, p),
            MovePhase.Active => p <= .42
                ? Blend(ready, drive, p / .42)
                : Blend(drive, brake, (p - .42) / .58),
            MovePhase.Recovery => GroundBlend(brake, idle, p),
            _ => idle
        };
    }

    private static JointAngles Jump(FighterSnapshot fighter, ActionAnimationTime time,
        int direction, JointAngles idle)
    {
        if (!fighter.Grounded)
            return Airborne(fighter, direction);

        // При нулевом Recovery последний кадр клипа ещё относится к Active.
        // После завершения клипа на земле возвращаемся в обычную стойку.
        if (time.CompletedFrames >= time.Definition.TotalFrames)
            return idle;

        var ready = Crouch();
        return time.SamplePhase switch
        {
            MovePhase.Startup => GroundBlend(idle, ready, time.PhaseProgress),
            MovePhase.Active => ready,
            MovePhase.Recovery => GroundBlend(ready, idle, time.PhaseProgress),
            _ => idle
        };
    }

    internal static JointAngles Airborne(FighterSnapshot fighter, int direction)
    {
        // Это визуальный коэффициент раскрытия ног, а не расчёт ускорения.
        // Непрерывное изменение около вершины траектории, без порога по знаку Vy.
        double fall = .5 - .5 * Math.Clamp(fighter.Velocity.Y / 300.0, -1, 1);
        var tucked = Absolute(84 - 10 * direction, 88,
            -48, 65, -125, 22, -18, -135, -72, -155);
        var extended = Absolute(89 - 7 * direction, 90,
            -57, 48, -132, 8, -54, -103, -103, -131);
        return Blend(tucked, extended, fall);
    }

    private static JointAngles AirDash(FighterSnapshot fighter, ActionAnimationTime time,
        int direction, JointAngles idle)
    {
        if (fighter.Grounded)
        {
            // Если Core завершил воздушное движение приземлением раньше клипа.
            return time.SamplePhase == MovePhase.Recovery
                ? GroundBlend(Crouch(), idle, time.PhaseProgress) : Crouch();
        }
        var air = Airborne(fighter, direction);
        var charge = Absolute(90, 90,
            -40, 76, -115, 36, -22, -142, -88, -157);
        var rush = Absolute(90 - 55 * direction, 90 - 14 * direction,
            -50 - 45 * direction, 30 - 22 * direction,
            -130 + 35 * direction, 12 + 40 * direction,
            -45 - 38 * direction, -125 - 24 * direction,
            -110 - 38 * direction, -153 - 17 * direction);
        double p = time.PhaseProgress;
        return time.SamplePhase switch
        {
            MovePhase.Startup => Blend(air, charge, p),
            MovePhase.Active => p <= .35
                ? Blend(charge, rush, p / .35) : rush,
            MovePhase.Recovery => Blend(rush, air, p),
            _ => air
        };
    }

    // Прямые абсолютные углы удобны для задания художественных ключевых поз.
    // В JointAngles все углы кроме Spine заданы относительно родителя.
    internal static JointAngles Absolute(double spine, double head,
        double frontArm, double frontForearm, double rearArm, double rearForearm,
        double frontThigh, double frontShin, double rearThigh, double rearShin) => new(
        spine, head - spine,
        frontArm - spine, frontForearm - frontArm,
        rearArm - spine, rearForearm - rearArm,
        frontThigh - spine, frontShin - frontThigh,
        rearThigh - spine, rearShin - rearThigh);

    // Ноги в наземной ключевой позе решаются по целевым стопам, без изменения
    // длины костей. Idle и подготовка к прыжку сохраняют исходную опору.
    internal static JointAngles GroundStance(double spine, double head,
        double frontArm, double frontForearm, double rearArm, double rearForearm,
        double frontFootX, double rearFootX, double hip)
    {
        var front = Leg(frontFootX, hip);
        var rear = Leg(rearFootX, hip);
        return Absolute(spine, head, frontArm, frontForearm, rearArm, rearForearm,
            front.Thigh, front.Shin, rear.Thigh, rear.Shin);
    }

    internal static JointAngles Blend(JointAngles from, JointAngles to, double progress) =>
        progress <= 0 ? from : progress >= 1 ? to : JointAngles.Interpolate(from, to, progress);

    internal static JointAngles GroundBlend(JointAngles from, JointAngles to, double progress)
    {
        if (progress <= 0) return from;
        if (progress >= 1) return to;
        var angles = JointAngles.Interpolate(from, to, progress);
        var a = Create(from);
        var b = Create(to);
        double t = progress * progress * (3 - 2 * progress);
        double hip = a.Hip.Y + (b.Hip.Y - a.Hip.Y) * t;
        var front = Leg(a.FrontFoot.X + (b.FrontFoot.X - a.FrontFoot.X) * t, hip);
        var rear = Leg(a.RearFoot.X + (b.RearFoot.X - a.RearFoot.X) * t, hip);
        return angles with
        {
            FrontThigh = front.Thigh - angles.Spine,
            FrontShin = front.Shin - front.Thigh,
            RearThigh = rear.Thigh - angles.Spine,
            RearShin = rear.Shin - rear.Thigh
        };
    }

    private static (double Thigh, double Shin) Leg(double x, double hip)
    {
        double distance = Math.Sqrt(x * x + hip * hip);
        double beta = Math.Acos(Math.Clamp(distance / (2 * FighterSkeleton.ThighLength), 0, 1));
        double axis = Math.Atan2(-hip, x);
        return ((axis + beta) * Degrees, (axis - beta) * Degrees);
    }

    internal static SkeletonPose Create(JointAngles angles)
    {
        // Нижняя точка стоп совпадает с локальным корнем. В воздухе корень
        // уже поднят Core, никакого дополнительного подъёма тела не вводим.
        var skeleton = FighterSkeleton.Calculate(in angles, new Point(0, 0));
        return FighterSkeleton.Calculate(in angles,
            new Point(0, -Math.Min(skeleton.FrontFoot.Y, skeleton.RearFoot.Y)));
    }
}
