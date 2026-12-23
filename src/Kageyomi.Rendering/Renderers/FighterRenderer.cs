using Avalonia;
using Avalonia.Media;
using Kageyomi.Rendering.Geometry;
using Kageyomi.Rendering.Animation;
using Kageyomi.Rendering.Models;

namespace Kageyomi.Rendering.Renderers;

public sealed class FighterRenderer
{
    // Два близких нейтральных оттенка почти чёрной туши. При перекрытии контуры не
    // превращаются в одну заливку; дополнительных обводок нет.
    private static readonly IBrush PlayerOneInk = new SolidColorBrush(InkColor(true));
    private static readonly IBrush PlayerTwoInk = new SolidColorBrush(InkColor(false));
    private static readonly IBrush PlayerOneHeadband = new SolidColorBrush(HeadbandColor(true));
    private static readonly IBrush PlayerTwoHeadband = new SolidColorBrush(HeadbandColor(false));
    private static readonly IBrush PlayerOneGhost = new SolidColorBrush(Color.FromArgb(124, 157, 211, 235));
    private static readonly IBrush PlayerTwoGhost = new SolidColorBrush(Color.FromArgb(124, 232, 161, 151));
    private static readonly IBrush PlayerOneGhostBand = new SolidColorBrush(Color.FromArgb(148, 185, 225, 247));
    private static readonly IBrush PlayerTwoGhostBand = new SolidColorBrush(Color.FromArgb(148, 245, 193, 184));


    internal static Color InkColor(bool isPlayerOne) =>
        Color.Parse(isPlayerOne ? "#111111" : "#191919");

    // Цветная ткань соответствует маркерам игроков и читается на силуэтах.
    internal static Color HeadbandColor(bool isPlayerOne) =>
        Color.Parse(isPlayerOne ? "#64B2E5" : "#E56A5F");
    // Один мягкий градиент на игрока: узкий горизонтальный световой след,
    // без контура, горба, кольца и многослойной геометрии.
    private static readonly IBrush PlayerOneMarker = CreateMarkerBrush(Color.Parse("#69B7FF"));
    private static readonly IBrush PlayerTwoMarker = CreateMarkerBrush(Color.Parse("#FF7070"));

    internal const double MarkerFloorOffset = 0.045;
    internal const double MarkerHalfWidth = 0.68;
    internal const double MarkerHalfHeight = 0.034;

    internal static RadialGradientBrush CreateMarkerBrush(Color color) => new()
    {
        Center = new RelativePoint(0.5, 0.5, RelativeUnit.Relative),
        GradientOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative),
        RadiusX = new RelativeScalar(0.5, RelativeUnit.Relative),
        RadiusY = new RelativeScalar(0.5, RelativeUnit.Relative),
        GradientStops = new GradientStops
        {
            new(Color.FromArgb(186, color.R, color.G, color.B), 0),
            new(Color.FromArgb(144, color.R, color.G, color.B), 0.22),
            new(Color.FromArgb(72, color.R, color.G, color.B), 0.48),
            new(Color.FromArgb(22, color.R, color.G, color.B), 0.72),
            new(Color.FromArgb(4, color.R, color.G, color.B), 0.90),
            new(Color.FromArgb(0, color.R, color.G, color.B), 1)
        }
    };

    internal readonly record struct GroundMarkerLayout(Point Center, double HalfWidth, double HalfHeight);

    internal static GroundMarkerLayout GetGroundMarkerLayout(in CoordinateTransform transform,
        double x, double y)
    {
        double scale = transform.Scale;
        // В воздухе след остаётся на полу и немного расширяется по горизонтали.
        double height = Math.Max(0, y - transform.WorldFloorY);
        double spread = 1 + 0.25 * Math.Clamp(height / 3.0, 0, 1);
        Point center = transform.ToScreen(x, transform.WorldFloorY - MarkerFloorOffset);
        return new GroundMarkerLayout(center, MarkerHalfWidth * scale * spread, MarkerHalfHeight * scale);
    }

    public void DrawGroundMarker(DrawingContext context, in CoordinateTransform transform,
        double x, double y, bool isPlayerOne)
    {
        if (!transform.IsValid)
            return;

        var marker = GetGroundMarkerLayout(in transform, x, y);
        IBrush brush = isPlayerOne ? PlayerOneMarker : PlayerTwoMarker;
        // Градиент на единичном круге, сплюснутом матрицей: все кромки
        // прозрачны, а высота и ширина следа независимы от масштаба камеры.
        using (context.PushTransform(new Matrix(marker.HalfWidth, 0, 0, marker.HalfHeight,
                   marker.Center.X, marker.Center.Y)))
        {
            context.DrawEllipse(brush, null, new Point(0, 0), 1, 1);
        }
    }

    // Не накапливаем историю: не более одной геометрии последней позы на игрока.
    private readonly PoseCache _playerOne = new();
    private readonly PoseCache _playerTwo = new();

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
        bool isPlayerOne,
        StepPose? stepPose = null)
    {
        var fighter = new RenderFighter(x, y, facing, poseKind, fromPose, poseBlend,
            walkFrame, animationProgress) { StepPose = stepPose };
        Draw(context, in transform, in fighter, isPlayerOne);
    }

    internal void Draw(DrawingContext context, in CoordinateTransform transform,
        in RenderFighter fighter, bool isPlayerOne)
    {
        DrawSilhouette(context, in transform, in fighter, isPlayerOne,
            isPlayerOne ? PlayerOneInk : PlayerTwoInk,
            isPlayerOne ? PlayerOneHeadband : PlayerTwoHeadband);
    }

    /// <summary>Тот же скелет и ткань, но полупрозрачная тушь без боевых эффектов.</summary>
    internal void DrawGhost(DrawingContext context, in CoordinateTransform transform,
        in RenderFighter fighter, bool isPlayerOne)
    {
        DrawSilhouette(context, in transform, in fighter, isPlayerOne,
            isPlayerOne ? PlayerOneGhost : PlayerTwoGhost,
            isPlayerOne ? PlayerOneGhostBand : PlayerTwoGhostBand);
    }

    private void DrawSilhouette(DrawingContext context, in CoordinateTransform transform,
        in RenderFighter fighter, bool isPlayerOne, IBrush body, IBrush headband)
    {
        if (!transform.IsValid)
            return;

        SkeletonPose pose = FighterAnimationResolver.ResolvePose(in fighter);
        var geometry = (isPlayerOne ? _playerOne : _playerTwo).Get(in pose, fighter.Headband);
        Point origin = transform.ToScreen(fighter.X, fighter.Y);
        double scale = transform.Scale;
        int facing = fighter.Facing < 0 ? -1 : 1;

        // Локальная геометрия одинакова для обеих ориентаций и масштабов.
        using (context.PushTransform(new Matrix(scale * facing, 0, 0, -scale, origin.X, origin.Y)))
        {
            // Цельный силуэт без обводки; единственный локальный цвет —
            // тканевая повязка, не контур лица или суставов.
            context.DrawGeometry(body, null, geometry.Body);
            context.DrawGeometry(headband, null, geometry.Headband);
        }
    }

    private sealed class PoseCache
    {
        private SkeletonPose _pose;
        private HeadbandMotion _motion;
        private (StreamGeometry Body, StreamGeometry Headband)? _geometry;

        public (StreamGeometry Body, StreamGeometry Headband) Get(in SkeletonPose pose, HeadbandMotion motion)
        {
            if (_geometry is null || _pose != pose || _motion != motion)
            {
                _geometry = (FighterSilhouette.CreateGeometry(in pose, motion),
                    FighterSilhouette.CreateHeadbandGeometry(in pose, motion));
                _pose = pose;
                _motion = motion;
            }
            return _geometry.Value;
        }
    }
}
