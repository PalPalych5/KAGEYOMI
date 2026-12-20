
namespace Kageyomi.Rendering.Animation;

/// <summary>
/// Углы костей скелета в градусах.
///
/// Spine — абсолютный угол относительно оси X.
/// Остальные углы — относительно родительских костей.
///
/// Положительное направление вращения —
/// против часовой стрелки.
/// </summary>
internal readonly record struct JointAngles(
    double Spine,
    double Neck,

    double FrontUpperArm,
    double FrontForearm,

    double RearUpperArm,
    double RearForearm,

    double FrontThigh,
    double FrontShin,

    double RearThigh,
    double RearShin
)
{
    public static readonly JointAngles Idle = new(
        Spine: 90,
        Neck: 0,

        FrontUpperArm: -120,
        FrontForearm: 75,

        RearUpperArm: 135,
        RearForearm: 145,

        FrontThigh: -140,
        FrontShin: -40,

        RearThigh: 180,
        RearShin: -40
    );

    public static JointAngles Interpolate(
        in JointAngles from,
        in JointAngles to,
        double t)
    {
        t = Math.Clamp(t, 0.0, 1.0);

        // Функция сглаживания (smoothstep).
        t = t * t * (3.0 - 2.0 * t);

        return new JointAngles(
            Spine: LerpAngle(
                from.Spine, to.Spine, t),

            Neck: LerpAngle(
                from.Neck, to.Neck, t),

            FrontUpperArm: LerpAngle(
                from.FrontUpperArm, to.FrontUpperArm, t),

            FrontForearm: LerpAngle(
                from.FrontForearm, to.FrontForearm, t),

            RearUpperArm: LerpAngle(
                from.RearUpperArm, to.RearUpperArm, t),

            RearForearm: LerpAngle(
                from.RearForearm, to.RearForearm, t),

            FrontThigh: LerpAngle(
                from.FrontThigh, to.FrontThigh, t),

            FrontShin: LerpAngle(
                from.FrontShin, to.FrontShin, t),

            RearThigh: LerpAngle(
                from.RearThigh, to.RearThigh, t),

            RearShin: LerpAngle(
                from.RearShin, to.RearShin, t)
        );
    }

    private static double LerpAngle(
        double from,
        double to,
        double t)
    {
        // Выбираем кратчайшее направление поворота.
        double delta = Math.IEEERemainder(
            to - from, 360.0);

        return from + delta * t;
    }

}
