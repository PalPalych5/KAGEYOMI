
using Avalonia;
using Avalonia.Media;
using YomiLite.Rendering.Geometry;
using YomiLite.Rendering.Animation;
using YomiLite.Rendering.Models;

namespace YomiLite.Rendering.Renderers;

public sealed class FighterRenderer
{
    private double _cachedScale = double.NaN;
    private Pen? _player1Pen;
    private Pen? _player2Pen;

    private const double HeadRadius = 0.2;
    private const double BoneThickness = 0.09;

    public void Draw(
        DrawingContext context,
        in CoordinateTransform transform,
        double x,
        double y,
        int facing,
        FighterPoseKind poseKind,
        FighterPoseKind fromPose,
        double poseBlend,
        int walkFrame,
        double animationProgress,
        bool isPlayerOne)

    {
        if (!transform.IsValid)
            return;

        facing = facing < 0 ? -1 : 1;

        IBrush brush = isPlayerOne
            ? ArenaPalette.PlayerOne
            : ArenaPalette.PlayerTwo;

        Pen pen = GetPen(transform.Scale, isPlayerOne);

        Point origin = transform.ToScreen(x, y);
        double scale = transform.Scale;

        SkeletonPose pose = FighterPoses.Get(
                                            fromPose,
                                            poseKind,
                                            poseBlend,
                                            walkFrame,
                                            animationProgress);

        // Голова.
        context.DrawEllipse(
            brush,
            null,
            TransformJoint(
                pose.Head, origin, scale, facing),
            HeadRadius * scale,
            HeadRadius * scale);

        // Позвоночник.
        DrawBone(context, pen, pose.Hip, pose.Shoulder,
            origin, scale, facing);

        // Шея.
        DrawBone(context, pen, pose.Shoulder, pose.Neck,
            origin, scale, facing);

        // Передняя нога.
        DrawBone(context, pen, pose.Hip, pose.FrontKnee,
            origin, scale, facing);

        DrawBone(context, pen, pose.FrontKnee, pose.FrontFoot,
            origin, scale, facing);

        // Задняя нога.
        DrawBone(context, pen, pose.Hip, pose.RearKnee,
            origin, scale, facing);

        DrawBone(context, pen, pose.RearKnee, pose.RearFoot,
            origin, scale, facing);

        // Передняя рука.
        DrawBone(context, pen, pose.Shoulder, pose.FrontElbow,
            origin, scale, facing);

        DrawBone(context, pen, pose.FrontElbow, pose.FrontHand,
            origin, scale, facing);

        // Задняя рука.
        DrawBone(context, pen, pose.Shoulder, pose.RearElbow,
            origin, scale, facing);

        DrawBone(context, pen, pose.RearElbow, pose.RearHand,
            origin, scale, facing);
    }


    private static Point TransformJoint(
        Point joint,
        Point origin,
        double scale,
        int facing)
    {
        return new Point(
            origin.X + joint.X * scale * facing,
            origin.Y - joint.Y * scale);
    }

    private static void DrawBone(
        DrawingContext context,
        Pen pen,
        Point start,
        Point end,
        Point origin,
        double scale,
        int facing)
    {
        context.DrawLine(
            pen,
            TransformJoint(start, origin, scale, facing),
            TransformJoint(end, origin, scale, facing));
    }

    private Pen GetPen(double scale, bool isPlayerOne)
    {
        // Сбрасываем кэш только при изменении масштаба.
        if (_cachedScale != scale)
        {
            _cachedScale = scale;

            _player1Pen = null;
            _player2Pen = null;
        }

        double thickness = BoneThickness * scale;

        if (isPlayerOne)
        {
            return _player1Pen ??=
                new Pen(ArenaPalette.PlayerOne, thickness);
        }

        return _player2Pen ??=
            new Pen(ArenaPalette.PlayerTwo, thickness);
    }

}
