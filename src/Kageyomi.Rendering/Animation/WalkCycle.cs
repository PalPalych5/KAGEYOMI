
using Avalonia;

namespace Kageyomi.Rendering.Animation;

/// <summary>
/// Процедурная циклическая анимация ходьбы.
/// Не изменяет положение бойца в игровом мире.
/// </summary>
internal static class WalkCycle
{
    private const int CycleFrames = 40;
    private const int HalfCycleFrames = CycleFrames / 2;

    private const double UnitsPerFrame = 0.025;

    private const double StepLength =
        UnitsPerFrame * HalfCycleFrames;

    private const double HalfStep = StepLength / 2;

    private const double HipHeight = 0.70;
    private const double FootLift = 0.18;

    private const double RadiansToDegrees =
        180.0 / Math.PI;

    public static JointAngles Calculate(
        in JointAngles basis,
        int frame)
    {
        double phase =
            (frame % CycleFrames) /
            (double)CycleFrames;

        double rearPhase = (phase + 0.5) % 1.0;

        Point frontFoot = GetFoot(phase);
        Point rearFoot = GetFoot(rearPhase);

        var (frontThigh, frontShin) =
            SolveLeg(frontFoot, basis.Spine);

        var (rearThigh, rearShin) =
            SolveLeg(rearFoot, basis.Spine);

        // Движение рук в противофазе с ногами.
        double armSwing =
            30.0 * Math.Cos(phase * 2.0 * Math.PI);

        // Абсолютный угол вертикально опущенной руки.
        const double neutralArmAngle = -90.0;

        // Преобразование в локальный угол
        // относительно позвоночника.
        double localArmAngle =
            neutralArmAngle - basis.Spine;

        return basis with
        {
            FrontThigh = frontThigh,
            FrontShin = frontShin,

            RearThigh = rearThigh,
            RearShin = rearShin,

            FrontUpperArm = localArmAngle - armSwing,
            RearUpperArm = localArmAngle + armSwing,

            FrontForearm = 30.0,
            RearForearm = 30.0
        };
    }

    private static Point GetFoot(double phase)
    {
        if (phase < 0.5)
        {
            // Опорная фаза.
            double t = phase * 2.0;

            return new Point(
                HalfStep - StepLength * t,
                0);
        }

        // Фаза переноса ноги.
        double swing = (phase - 0.5) * 2.0;

        double smooth =
            swing * swing * (3.0 - 2.0 * swing);

        double lift = Math.Sin(Math.PI * swing);

        return new Point(
            -HalfStep
                - StepLength * swing
                + 2.0 * StepLength * smooth,

            FootLift * lift * lift);
    }

    private static (double Thigh, double Shin) SolveLeg(
        Point foot,
        double spineAngle)
    {
        double x = foot.X;
        double y = foot.Y - HipHeight;

        double length = FighterSkeleton.ThighLength;

        double distance = Math.Sqrt(x * x + y * y);

        double beta = Math.Acos(
            Math.Clamp(
                distance / (2.0 * length),
                0.0,
                1.0));

        double thigh =
            Math.Atan2(y, x) + beta;

        double shin = -2.0 * beta;

        return (
            thigh * RadiansToDegrees - spineAngle,
            shin * RadiansToDegrees);
    }
}
