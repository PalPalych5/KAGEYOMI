
using Avalonia;

namespace Kageyomi.Rendering.Animation;

/// <summary>
/// Вычисленные координаты суставов скелета
/// относительно точки привязки персонажа.
/// </summary>
internal readonly record struct SkeletonPose(
    Point Head,
    Point Neck,
    Point Shoulder,
    Point Hip,

    Point FrontElbow,
    Point FrontHand,

    Point RearElbow,
    Point RearHand,

    Point FrontKnee,
    Point FrontFoot,

    Point RearKnee,
    Point RearFoot
);

/// <summary>
/// Математическая модель двумерного скелета.
///
/// Использует прямую кинематику.
/// Не содержит физической и боевой логики.
/// </summary>
internal static class FighterSkeleton
{
    // Постоянные анатомические пропорции.

    public const double SpineLength = 0.65;
    public const double NeckLength = 0.15;
    public const double HeadOffset = 0.20;

    public const double UpperArmLength = 0.43;
    public const double ForearmLength = 0.35;

    public const double ThighLength = 0.43;
    public const double ShinLength = 0.43;

    private const double DegreesToRadians =
        Math.PI / 180.0;

    // Высота таза для базовой позы Idle.
    // Обе стопы при этом находятся на уровне Y = 0.
    public static readonly double StandingHipHeight =
        ThighLength +
        ShinLength * Math.Cos(40 * DegreesToRadians);

    public static SkeletonPose Calculate(
        in JointAngles angles,
        Point hip)
    {
        // Позвоночник.
        double spineAngle = angles.Spine;

        Point shoulder = EndPoint(
            hip,
            SpineLength,
            spineAngle);

        // Шея и голова.
        double neckAngle =
            spineAngle + angles.Neck;

        Point neck = EndPoint(
            shoulder,
            NeckLength,
            neckAngle);

        Point head = EndPoint(
            neck,
            HeadOffset,
            neckAngle);

        // Передняя рука.
        double frontUpperArmAngle =
            spineAngle + angles.FrontUpperArm;

        Point frontElbow = EndPoint(
            shoulder,
            UpperArmLength,
            frontUpperArmAngle);

        double frontForearmAngle =
            frontUpperArmAngle + angles.FrontForearm;

        Point frontHand = EndPoint(
            frontElbow,
            ForearmLength,
            frontForearmAngle);

        // Задняя рука.
        double rearUpperArmAngle =
            spineAngle + angles.RearUpperArm;

        Point rearElbow = EndPoint(
            shoulder,
            UpperArmLength,
            rearUpperArmAngle);

        double rearForearmAngle =
            rearUpperArmAngle + angles.RearForearm;

        Point rearHand = EndPoint(
            rearElbow,
            ForearmLength,
            rearForearmAngle);

        // Передняя нога.
        double frontThighAngle =
            spineAngle + angles.FrontThigh;

        Point frontKnee = EndPoint(
            hip,
            ThighLength,
            frontThighAngle);

        double frontShinAngle =
            frontThighAngle + angles.FrontShin;

        Point frontFoot = EndPoint(
            frontKnee,
            ShinLength,
            frontShinAngle);

        // Задняя нога.
        double rearThighAngle =
            spineAngle + angles.RearThigh;

        Point rearKnee = EndPoint(
            hip,
            ThighLength,
            rearThighAngle);

        double rearShinAngle =
            rearThighAngle + angles.RearShin;

        Point rearFoot = EndPoint(
            rearKnee,
            ShinLength,
            rearShinAngle);

        return new SkeletonPose(
            Head: head,
            Neck: neck,
            Shoulder: shoulder,
            Hip: hip,

            FrontElbow: frontElbow,
            FrontHand: frontHand,

            RearElbow: rearElbow,
            RearHand: rearHand,

            FrontKnee: frontKnee,
            FrontFoot: frontFoot,

            RearKnee: rearKnee,
            RearFoot: rearFoot
        );
    }

    /// <summary>
    /// Вычисляет конечную точку кости
    /// по её началу, длине и абсолютному углу.
    /// </summary>
    private static Point EndPoint(
        Point origin,
        double length,
        double angleDegrees)
    {
        double radians =
            angleDegrees * DegreesToRadians;

        var (sin, cos) = Math.SinCos(radians);

        return new Point(
            origin.X + length * cos,
            origin.Y + length * sin);
    }
}
