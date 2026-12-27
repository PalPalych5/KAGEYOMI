using Kageyomi.Core;
using Kageyomi.Rendering.Models;
using static Kageyomi.Rendering.Animation.MovementAnimation;

namespace Kageyomi.Rendering.Animation;

/// <summary>
/// Визуальные клипы защиты. Не определяют окна защиты, неуязвимость,
/// результат Parry, расход Burst или перемещение корня.
/// </summary>
internal static class DefenseAnimation
{
    private static readonly SkeletonPose Idle = FighterPoses.Get(FighterPoseKind.Idle);

    private static JointAngles Stance(double spine, double head, double frontArm,
        double frontForearm, double rearArm, double rearForearm, double hip) =>
        GroundStance(spine, head, frontArm, frontForearm, rearArm, rearForearm,
            Idle.FrontFoot.X, Idle.RearFoot.X, hip);

    // Вертикальные предплечья перед лицом, подбородок прикрыт.
    private static readonly JointAngles HighGuard = Stance(99, 84,
        -33, 99, -61, 76, .70);

    // Глубокий присед, локти опущены, предплечья закрывают нижний сектор.
    private static readonly JointAngles LowGuard = Stance(77, 89,
        -48, -7, -108, -15, .41);

    // Компактная воздушная защита: руки закрывают голову, ноги поджаты.
    private static readonly JointAngles AirGuard = Absolute(102, 91,
        -36, 104, -73, 72, -3, -145, -53, -154);

    internal static SkeletonPose ParryGuardPose(bool grounded, bool lowGuard) =>
        Create(!grounded ? AirGuard : lowGuard ? LowGuard : HighGuard);

    public static bool TrySample(FighterSnapshot fighter, ActionAnimationTime? time,
        RenderFighter? previous, int frameIndex, out SkeletonPose pose,
        out MovementVisualContext? movement)
    {
        pose = default;
        movement = null;
        var state = fighter.AnimationState;
        if (state == FighterAnimationState.Burst)
        {
            pose = Create(Burst(fighter, time, frameIndex));
            return true;
        }

        // Не продолжаем старый защитный клип после оглушения, смены
        // приёма или прерывания. Идентификатор и состояние должны совпадать.
        string? expected = state switch
        {
            FighterAnimationState.HighBlock => "high_block",
            FighterAnimationState.LowBlock => "low_block",
            FighterAnimationState.AirBlock => "air_block",
            FighterAnimationState.Dodge => "dodge",
            _ => null
        };
        if (expected is null || time is not { } sample ||
            sample.Definition.Id != expected || sample.Definition.Category != ActionCategory.Defense)
            return false;

        var rest = Rest(fighter, frameIndex);
        if (state == FighterAnimationState.Dodge)
        {
            movement = DirectionContext(fighter, sample, previous);
            int direction = movement.Value.WorldDirection * FacingSign(fighter);
            pose = Create(Dodge(fighter, sample, rest, direction));
        }
        else
        {
            // Если Core изменил Grounded во время приёма, выбираем опору
            // по фактическому положению, а не по названию действия.
            var guard = !fighter.Grounded ? AirGuard :
                state == FighterAnimationState.LowBlock ? LowGuard : HighGuard;
            pose = Create(Guard(sample, rest, guard, fighter.Grounded));
        }
        return true;
    }

    private static int FacingSign(FighterSnapshot fighter) =>
        fighter.Facing == FacingDirection.Left ? -1 : 1;

    private static JointAngles Rest(FighterSnapshot fighter, int frameIndex)
    {
        int world = Math.Sign(fighter.FrameDisplacement.X);
        if (world == 0) world = Math.Sign(fighter.Velocity.X);
        return fighter.Grounded ? IdleAngles(frameIndex) : Airborne(fighter, world * FacingSign(fighter));
    }

    private static JointAngles Mix(JointAngles from, JointAngles to, double progress, bool grounded) =>
        grounded ? GroundBlend(from, to, progress) : Blend(from, to, progress);

    private static JointAngles Guard(ActionAnimationTime time, JointAngles rest,
        JointAngles guard, bool grounded) => time.SamplePhase switch
    {
        MovePhase.Startup => Mix(rest, guard, time.PhaseProgress, grounded),
        // Нулевой Startup: защитная поза появляется немедленно, включая кадр 0.
        MovePhase.Active => guard,
        MovePhase.Recovery => Mix(guard, rest, time.PhaseProgress, grounded),
        _ => rest
    };

    private static JointAngles Dodge(FighterSnapshot fighter, ActionAnimationTime time,
        JointAngles rest, int direction)
    {
        // Корень сдвигает только Core. Пока направление неизвестно, показываем
        // нейтральный присед; направление удерживаем между кадрами того же клипа.
        if (!fighter.Grounded) return rest;
        var ready = Stance(90, 90, -49, 49, -132, 22, .62);
        var evade = Stance(90 - 32 * direction, 90 - 5 * direction,
            -83, 50, -151, 12, .43);
        var exit = Stance(90 - 13 * direction, 90,
            -56, 48, -126, 28, .56);
        double p = time.PhaseProgress;
        return time.SamplePhase switch
        {
            MovePhase.Startup => GroundBlend(rest, ready, p),
            MovePhase.Active => p <= .5 ? GroundBlend(ready, evade, p * 2) :
                GroundBlend(evade, exit, (p - .5) * 2),
            MovePhase.Recovery => GroundBlend(exit, rest, p),
            _ => rest
        };
    }

    private static JointAngles Burst(FighterSnapshot fighter, ActionAnimationTime? time, int frameIndex)
    {
        var rest = Rest(fighter, frameIndex);
        var release = fighter.Grounded ? Stance(90, 93, 18, 8, 162, 172, .70) :
            Absolute(90, 93, 18, 8, 162, 172, -44, -105, -132, -91);
        // Для снимков без идентификатора действия начинаем сразу с фазы импульса.
        // В бою MoveFrame отсчитывает выполненные кадры, включая подготовку.
        var definition = DefaultActionCatalog.BurstAction;
        var clock = time is { } sample && sample.Definition.Id == definition.Id
            ? sample
            : FighterAnimationClock.Sample(definition, definition.StartupFrames + 1 +
                Math.Clamp(fighter.StateFrame, 0, definition.TotalFrames));
        if (clock.SamplePhase == MovePhase.Startup)
        {
            var ready = fighter.Grounded ? Stance(79, 85, -50, 105, -90, 62, .52) :
                Absolute(79, 85, -50, 105, -90, 62, -3, -145, -53, -154);
            return Mix(rest, ready, clock.PhaseProgress, fighter.Grounded);
        }
        return clock.SamplePhase == MovePhase.Active
            ? release
            : Mix(release, rest, clock.PhaseProgress, fighter.Grounded);
    }
}
