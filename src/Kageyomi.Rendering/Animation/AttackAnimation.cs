using Avalonia;
using Kageyomi.Core;
using Kageyomi.Rendering.Models;
using static Kageyomi.Rendering.Animation.MovementAnimation;

namespace Kageyomi.Rendering.Animation;

/// <summary>
/// Индивидуальные кинематические клипы атак. Выбор клипа определяется
/// состоянием и идентификатором действия из Core; время — AnimationClock.
/// Геометрия бойца не определяет попадание, урон или физическую траекторию.
/// </summary>
internal static class AttackAnimation
{
    private readonly record struct AttackClip(JointAngles Windup, JointAngles Contact,
        JointAngles FollowThrough, bool LiftLeg = false);

    private static readonly SkeletonPose Idle = FighterPoses.Get(FighterPoseKind.Idle);

    // Абсолютные углы рук удобны для художественного задания поз. Стопы
    // наземных ударов привязаны к исходной стойке; меняются наклон и высота таза.
    private static JointAngles Stance(double spine, double head, double frontArm,
        double frontForearm, double rearArm, double rearForearm, double hip) =>
        GroundStance(spine, head, frontArm, frontForearm, rearArm, rearForearm,
            Idle.FrontFoot.X, Idle.RearFoot.X, hip);

    private static readonly AttackClip QuickStrike = new(
        Stance(94, 90, -64, 74, -120, 25, .71),
        Stance(76, 86, 2, 0, -117, 34, .72),
        Stance(73, 84, -8, 2, -117, 30, .71));

    // Сильный удар отличается глубоким замахом задней рукой и переносом веса.
    private static readonly AttackClip HeavyStrike = new(
        Stance(111, 95, -44, 58, 145, 90, .61),
        Stance(65, 84, -112, 23, 3, 0, .66),
        Stance(59, 83, -124, 11, -18, 8, .63));

    private static JointAngles SweepKick(double spine, double head, double frontThigh,
        double frontShin, double hip, double frontArm, double frontForearm,
        double rearArm, double rearForearm) =>
        Stance(spine, head, frontArm, frontForearm, rearArm, rearForearm, hip) with
        {
            FrontThigh = frontThigh - spine,
            FrontShin = frontShin - frontThigh
        };

    // Опорная задняя нога остаётся внизу; передняя выполняет низкий мах.
    // Передняя рука поднята в защиту, задняя отведена за корпус для баланса.
    // Поддерживаем отдельные силуэты рук и кистей в обеих ударных позах.
    private static readonly AttackClip Sweep = new(
        Stance(117, 94, -53, 65, -126, 12, .40),
        SweepKick(143, 98, -12, -20, .39, 5, 125, -155, -110),
        SweepKick(132, 95, -23, -35, .43, 0, 118, -150, -105),
        LiftLeg: true);

    private static readonly AttackClip Uppercut = new(
        Stance(76, 84, -114, 20, -145, -45, .43),
        // Поднимаем плечевую кость, а кулак держим почти над локтем.
        // Голова слегка отведена назад, чтобы сохранить зазор перед лицом
        // без чрезмерного горизонтального выноса плеча.
        Stance(83, 100, -55, 60, 44, 94, .78),
        Stance(91, 106, -63, 52, 50, 99, .76));

    // Воздушный удар ногой; положение корня по Y по-прежнему задаёт Core.
    private static readonly AttackClip AirStrike = new(
        Absolute(100, 91, -51, 65, -136, 8, 8, -144, -91, -158),
        Absolute(125, 92, -123, 15, -147, -64, 6, -2, -92, -152),
        Absolute(119, 90, -117, 27, -139, -45, -15, 2, -86, -143),
        LiftLeg: true);

    private static readonly AttackClip Grab = new(
        Stance(84, 89, -64, 36, -120, 0, .65),
        Stance(76, 82, 34, -13, -38, 27, .66),
        Stance(76, 82, 34, -13, -38, 27, .66));

    // Только жест запуска снаряда; сам снаряд и эффект будут подключены в #39.
    private static readonly AttackClip EnergyWave = new(
        Stance(103, 91, -141, -25, -146, -11, .59),
        Stance(62, 87, 0, 2, -12, 6, .64),
        Stance(62, 87, 0, 2, -12, 6, .64));

    public static bool TrySample(FighterSnapshot fighter, ActionAnimationTime? time,
        int frameIndex, out SkeletonPose pose)
    {
        pose = default;
        // Приоритет реакций и других состояний над оставшимся CurrentActionId.
        if (fighter.AnimationState is not (FighterAnimationState.AttackStartup or
            FighterAnimationState.AttackActive or FighterAnimationState.AttackRecovery) ||
            time is not { } sample ||
            sample.Definition.Category is not (ActionCategory.Attack or ActionCategory.Super))
            return false;

        AttackClip? selected = sample.Definition.Id switch
        {
            "quick_strike" => QuickStrike,
            "heavy_strike" => HeavyStrike,
            "sweep" => Sweep,
            "uppercut" => Uppercut,
            "air_strike" => AirStrike,
            "grab" => Grab,
            "energy_wave" => EnergyWave,
            _ => null
        };
        if (selected is not { } clip) return false;

        int worldDirection = Math.Sign(fighter.FrameDisplacement.X);
        if (worldDirection == 0) worldDirection = Math.Sign(fighter.Velocity.X);
        int facing = fighter.Facing == FacingDirection.Left ? -1 : 1;
        var rest = fighter.Grounded ? IdleAngles(frameIndex) : Airborne(fighter, worldDirection * facing);
        bool planted = fighter.Grounded && !clip.LiftLeg;
        var angles = Sample(clip, sample, rest, planted,
            fighter.Grounded && sample.Definition.Id == "sweep");
        pose = Create(angles);
        return true;
    }

    private static JointAngles Sample(AttackClip clip, ActionAnimationTime time,
        JointAngles rest, bool planted, bool sweep)
    {
        JointAngles Mix(JointAngles a, JointAngles b, double t) =>
            sweep ? SweepBlend(a, b, t) : planted ? GroundBlend(a, b, t) : Blend(a, b, t);

        // На первом ВЫПОЛНЕННОМ активном кадре уже показываем контактную
        // позу. Это существенно для grab и energy_wave (один активный кадр).
        // В конце активной фазы оставляем ту же позу, с которой начнётся recovery.
        var endActive = time.Definition.ActiveFrames <= 1 ? clip.Contact : clip.FollowThrough;
        return time.SamplePhase switch
        {
            MovePhase.Startup => Mix(rest, clip.Windup, time.PhaseProgress),
            MovePhase.Active when time.PhaseElapsedFrames == 0 => clip.Windup,
            MovePhase.Active when time.PhaseDurationFrames <= 1 => clip.Contact,
            MovePhase.Active => Mix(clip.Contact, clip.FollowThrough,
                (time.PhaseElapsedFrames - 1.0) / (time.PhaseDurationFrames - 1)),
            MovePhase.Recovery when time.Definition.Id == "uppercut" => ReturnUppercut(time.PhaseProgress),
            MovePhase.Recovery => Mix(endActive, rest, time.PhaseProgress),
            _ => rest
        };

        JointAngles ReturnUppercut(double p)
        {
            if (p <= .25)
                return Mix(endActive, clip.Contact, p * 4);
            if (p >= .75)
                return Mix(clip.Windup, rest, (p - .75) * 4);

            // Возвращаем плечо по явно заданной нисходящей дуге
            // от контакта к замаху. Не используем кратчайший поворот:
            // при художественной правке углов он может пройти через голову.
            // Остальные суставы и опорные стопы интерполируем как обычно.
            double t = (p - .25) * 2;
            var angles = Mix(clip.Contact, clip.Windup, t);
            double eased = t * t * (3 - 2 * t);
            return angles with
            {
                RearUpperArm = clip.Contact.RearUpperArm +
                    (clip.Windup.RearUpperArm - clip.Contact.RearUpperArm) * eased
            };
        }
    }
    // Интерполируем целевые стопы и высоту таза, а не углы ног:
    // задняя опора не скользит во время переноса передней ноги.
    private static JointAngles SweepBlend(JointAngles from, JointAngles to, double progress)
    {
        if (progress <= 0) return from;
        if (progress >= 1) return to;
        var a = Create(from);
        var b = Create(to);
        var angles = Blend(from, to, progress);
        double t = progress * progress * (3 - 2 * progress);
        double Lerp(double x, double y) => x + (y - x) * t;
        Point Foot(Point x, Point y) => new(Lerp(x.X, y.X), Lerp(x.Y, y.Y));
        double hip = Lerp(a.Hip.Y, b.Hip.Y);
        var front = SolveLeg(Foot(a.FrontFoot, b.FrontFoot), hip);
        var rear = SolveLeg(Foot(a.RearFoot, b.RearFoot), hip);
        return angles with
        {
            FrontThigh = front.Thigh - angles.Spine,
            FrontShin = front.Shin - front.Thigh,
            RearThigh = rear.Thigh - angles.Spine,
            RearShin = rear.Shin - rear.Thigh
        };
    }

    private static (double Thigh, double Shin) SolveLeg(Point foot, double hip)
    {
        double x = foot.X, y = foot.Y - hip;
        double distance = Math.Sqrt(x * x + y * y);
        double beta = Math.Acos(Math.Clamp(distance / (2 * FighterSkeleton.ThighLength), 0, 1));
        double axis = Math.Atan2(y, x);
        const double degrees = 180.0 / Math.PI;
        return ((axis + beta) * degrees, (axis - beta) * degrees);
    }
}
