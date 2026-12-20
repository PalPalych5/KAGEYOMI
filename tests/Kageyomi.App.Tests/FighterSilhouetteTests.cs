using Avalonia;
using Avalonia.Media;
using Xunit;
using Kageyomi.Rendering.Animation;
using Kageyomi.Rendering.Geometry;
using Kageyomi.Rendering.Models;
using Kageyomi.Rendering.Renderers;

namespace Kageyomi.App.Tests;

public sealed class FighterSilhouetteTests
{
    [Theory]
    [InlineData(FighterPoseKind.Idle)]
    [InlineData(FighterPoseKind.Move)]
    [InlineData(FighterPoseKind.Jump)]
    [InlineData(FighterPoseKind.Attack)]
    [InlineData(FighterPoseKind.Block)]
    [InlineData(FighterPoseKind.Hitstun)]
    public void ContoursAreFiniteAndHaveConsistentWinding(FighterPoseKind kind)
    {
        SkeletonPose pose = FighterPoses.Get(kind);
        AssertValidContours(FighterSilhouette.CreateContours(in pose));
    }

    [Fact]
    public void IdleSolesUseExistingFootContactPoints()
    {
        SkeletonPose pose = FighterPoses.Get(FighterPoseKind.Idle);
        AssertSole(FighterSilhouette.CreateContours(in pose), pose.FrontFoot);
        AssertSole(FighterSilhouette.CreateContours(in pose), pose.RearFoot);
    }

    [Fact]
    public void IdleClothingDoesNotExtendBelowFootContact()
    {
        SkeletonPose pose = FighterPoses.Get(FighterPoseKind.Idle);
        Point[][] contours = FighterSilhouette.CreateContours(in pose);
        double ground = Math.Min(pose.FrontFoot.Y, pose.RearFoot.Y);
        Assert.All(contours.SelectMany(c => c), p => Assert.True(p.Y >= ground - 1e-8));
    }

    [Theory]
    [InlineData(0.18, 0.0)]
    [InlineData(0.0, 0.18)]
    public void StepSilhouettePreservesContactAndLift(double frontHeight, double rearHeight)
    {
        var step = new StepPose(new Point(0.28, frontHeight), new Point(-0.28, rearHeight),
            0.72, 8, 10);
        SkeletonPose pose = StepAnimation.ToSkeleton(in step);
        Point[][] contours = FighterSilhouette.CreateContours(in pose);
        AssertValidContours(contours);
        Assert.Equal(frontHeight, pose.FrontFoot.Y, 7);
        Assert.Equal(rearHeight, pose.RearFoot.Y, 7);
        AssertSole(contours, pose.FrontFoot);
        AssertSole(contours, pose.RearFoot);
    }

    [Fact]
    public void IdleHeadIsCompactAndCoveredFaceHasNoNose()
    {
        SkeletonPose pose = FighterPoses.Get(FighterPoseKind.Idle);
        var head = FighterSilhouette.CreateContours(in pose)[^1];
        double height = head.Max(p => p.Y) - head.Min(p => p.Y);
        double width = head.Max(p => p.X) - head.Min(p => p.X);
        Assert.InRange(height, 0.27, 0.31);
        Assert.InRange(width, 0.24, 0.28);
        Assert.True(head.Max(p => p.X) > pose.Head.X + 0.10);
        Assert.True(head.Min(p => p.Y) < pose.Head.Y);
        double upperFace = head.Where(p => p.Y >= pose.Head.Y && p.Y <= pose.Head.Y + 0.08)
            .Max(p => p.X);
        Assert.InRange(head.Max(p => p.X) - upperFace, 0, 0.012);
    }

    [Fact]
    public void HeadbandHasTwoUnequalTailsBehindHeadAndAConnectedKnot()
    {
        SkeletonPose pose = FighterPoses.Get(FighterPoseKind.Idle);
        var contours = FighterSilhouette.CreateHeadbandContours(in pose);
        Assert.Equal(4, contours.Length);
        AssertValidContours(contours);
        var longTail = contours[0];
        var shortTail = contours[1];
        var knot = contours[2];
        var band = contours[3];
        Assert.All(longTail.Concat(shortTail), p => Assert.True(p.X < pose.Head.X));
        Assert.True(longTail.Min(p => p.X) < shortTail.Min(p => p.X));
        Assert.True(longTail.Min(p => p.Y) < shortTail.Min(p => p.Y));
        Assert.True(longTail.Max(p => p.X) > knot.Min(p => p.X));
        Assert.True(shortTail.Max(p => p.X) > knot.Min(p => p.X));
        Assert.True(knot.Max(p => p.X) > band.Min(p => p.X));
        Assert.True(band.Min(p => p.X) < pose.Head.X);
        Assert.True(band.Max(p => p.X) > pose.Head.X);
    }

    [Fact]
    public void HeadbandFollowsHeadRotationWithoutChangingItsShape()
    {
        SkeletonPose pose = FighterPoses.Get(FighterPoseKind.Idle);
        Point Rotate(Point p) => new(pose.Head.X - (p.Y - pose.Head.Y),
            pose.Head.Y + (p.X - pose.Head.X));
        var rotated = pose with { Neck = Rotate(pose.Neck) };
        var before = FighterSilhouette.CreateHeadbandContours(in pose);
        var after = FighterSilhouette.CreateHeadbandContours(in rotated);
        Assert.Equal(before.Length, after.Length);
        for (int i = 0; i < before.Length; i++)
        {
            Assert.Equal(before[i].Length, after[i].Length);
            for (int j = 0; j < before[i].Length; j++)
            {
                var expected = Rotate(before[i][j]);
                Assert.Equal(expected.X, after[i][j].X, 8);
                Assert.Equal(expected.Y, after[i][j].Y, 8);
            }
        }
        AssertValidContours(after);
    }

    [Fact]
    public void HeadbandClothIsOpaqueAndDistinguishableFromBothSilhouettes()
    {
        var one = FighterRenderer.HeadbandColor(true);
        var two = FighterRenderer.HeadbandColor(false);
        Assert.NotEqual(one, two);
        foreach (bool playerOne in new[] { true, false })
        {
            var ink = FighterRenderer.InkColor(playerOne);
            var cloth = FighterRenderer.HeadbandColor(playerOne);
            Assert.Equal((byte)255, cloth.A);
            Assert.True(cloth.R + cloth.G + cloth.B > ink.R + ink.G + ink.B + 100);
        }
    }

    [Fact]
    public void BothFightersUseDistinctOpaqueDarkInk()
    {
        var one = FighterRenderer.InkColor(true);
        var two = FighterRenderer.InkColor(false);
        Assert.NotEqual(one, two);
        Assert.All(new[] { one, two }, color =>
        {
            Assert.Equal((byte)255, color.A);
            Assert.InRange((int)color.R, 0, 65);
            Assert.InRange((int)color.G, 0, 65);
            Assert.InRange((int)color.B, 0, 65);
        });
    }

    [Fact]
    public void GroundMarkerFollowsHorizontalPositionButStaysBelowArenaFloor()
    {
        var camera = new CoordinateTransform(new Size(1000, 600), -18, 18, 2, 6);
        var grounded = FighterRenderer.GetGroundMarkerLayout(in camera, 1.5, 2);
        var airborne = FighterRenderer.GetGroundMarkerLayout(in camera, -3, 5);

        double markerY = camera.WorldFloorY - FighterRenderer.MarkerFloorOffset;
        Assert.Equal(camera.ToScreen(1.5, markerY), grounded.Center);
        Assert.Equal(camera.ToScreen(-3, markerY), airborne.Center);
        Assert.Equal(grounded.Center.Y, airborne.Center.Y, 7);
        Assert.True(airborne.HalfWidth > grounded.HalfWidth);
        Assert.Equal(grounded.HalfHeight, airborne.HalfHeight, 7);
        Assert.True(grounded.Center.Y - grounded.HalfHeight > camera.GroundY);
        Assert.True(grounded.HalfHeight < grounded.HalfWidth);
        Assert.Equal(camera.Scale * FighterRenderer.MarkerHalfHeight, grounded.HalfHeight, 7);
    }

    [Fact]
    public void GroundMarkerScalesWithCamera()
    {
        var camera = CoordinateTransform.ForViewport(new Size(1000, 600), -18, 18, 0, 6, zoom: 0.8);
        var zoomed = CoordinateTransform.ForViewport(new Size(1000, 600), -18, 18, 0, 6, zoom: 1.6);
        var first = FighterRenderer.GetGroundMarkerLayout(in camera, 1, 0);
        var second = FighterRenderer.GetGroundMarkerLayout(in zoomed, 1, 0);
        Assert.Equal(first.HalfWidth * 2, second.HalfWidth, 7);
        Assert.Equal(first.HalfHeight * 2, second.HalfHeight, 7);
        Assert.Equal((first.Center.Y - camera.GroundY) * 2,
            second.Center.Y - zoomed.GroundY, 7);
    }

    [Fact]
    public void GroundMarkerIsFlatAndEntirelyBelowFloor()
    {
        var camera = new CoordinateTransform(new Size(1000, 600), -18, 18, 2, 6);
        var layout = FighterRenderer.GetGroundMarkerLayout(in camera, 1.5, 2);
        Assert.True(layout.Center.Y - layout.HalfHeight > camera.GroundY);
        Assert.True(layout.HalfWidth / layout.HalfHeight > 10);
        Assert.Equal(FighterRenderer.MarkerHalfWidth * camera.Scale, layout.HalfWidth, 7);
        Assert.Equal(FighterRenderer.MarkerHalfHeight * camera.Scale, layout.HalfHeight, 7);
    }

    [Theory]
    [InlineData("#69B7FF")]
    [InlineData("#FF7070")]
    public void GroundMarkerGradientFadesFromCenterToTransparentEdge(string hex)
    {
        var color = Color.Parse(hex);
        var brush = FighterRenderer.CreateMarkerBrush(color);
        var stops = brush.GradientStops;
        Assert.Equal(0.0, stops[0].Offset);
        Assert.Equal(1.0, stops[^1].Offset);
        Assert.Equal((byte)0, stops[^1].Color.A);
        Assert.True(stops[0].Color.A > 150);
        for (int i = 0; i < stops.Count; i++)
        {
            Assert.Equal(color.R, stops[i].Color.R);
            Assert.Equal(color.G, stops[i].Color.G);
            Assert.Equal(color.B, stops[i].Color.B);
            if (i == 0) continue;
            Assert.True(stops[i].Offset > stops[i - 1].Offset);
            Assert.True(stops[i].Color.A < stops[i - 1].Color.A);
        }
    }

    private static void AssertValidContours(Point[][] contours)
    {
        Assert.NotEmpty(contours);
        foreach (Point[] contour in contours)
        {
            Assert.True(contour.Length >= 3);
            Assert.True(FighterSilhouette.SignedDoubleArea(contour) > 0);
            Assert.All(contour, point =>
            {
                Assert.True(double.IsFinite(point.X));
                Assert.True(double.IsFinite(point.Y));
            });
        }
    }

    private static void AssertSole(Point[][] contours, Point foot)
    {
        double y = foot.Y;
        Assert.Contains(contours, contour =>
            contour.Any(p => Math.Abs(p.X - (foot.X - 0.077)) < 1e-8 && Math.Abs(p.Y - y) < 1e-8) &&
            contour.Any(p => Math.Abs(p.X - (foot.X + 0.144)) < 1e-8 && Math.Abs(p.Y - y) < 1e-8));
    }
}
