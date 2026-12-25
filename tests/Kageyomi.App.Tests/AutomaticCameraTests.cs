using Avalonia;
using Kageyomi.Rendering.Animation;
using Kageyomi.Rendering.Renderers;
using Xunit;
using Kageyomi.Rendering.Controls;
using Kageyomi.Rendering.Geometry;
using Kageyomi.Rendering.Models;

namespace Kageyomi.App.Tests;

[Collection(AvaloniaUiTestCollection.Name)]
public sealed class AutomaticCameraTests
{
    private static RenderFrame Frame(double x1, double x2, double y1 = 0, double y2 = 0,
        double floor = 0, double left = -18, double right = 18) =>
        new(1, left, right, floor, 6, new RenderFighter(x1, y1, 1), new RenderFighter(x2, y2, -1));

    private static CoordinateTransform Calculate(Size viewport, RenderFrame frame)
    {
        Assert.True(AutomaticCamera.TryCalculate(viewport, in frame, out var target));
        return CoordinateTransform.ForViewport(viewport, frame.WorldLeft, frame.WorldRight,
            frame.WorldFloorY, frame.ArenaHeight, target.Pan, target.Zoom);
    }

    [Theory]
    [InlineData(1280, 620, -.5, .5, 0, 0)]
    [InlineData(1280, 620, -17.65, 17.65, 0, 0)]
    [InlineData(1280, 620, -17.65, -15, 0, 0)]
    [InlineData(1280, 620, 15, 17.65, 0, 0)]
    [InlineData(1280, 620, 17.65, 15, 0, 0)]
    [InlineData(1280, 620, -1.5, 1.5, 0, 8)]
    [InlineData(340, 800, -17.65, 17.65, 0, 0)]
    [InlineData(2560, 260, 16, 17.65, 8, 0)]
    public void BothFightersAndTheirMarginsFit(double w, double h, double x1, double x2,
        double y1, double y2)
    {
        var viewport = new Size(w, h);
        var frame = Frame(x1, x2, y1, y2);
        var camera = Calculate(viewport, frame);
        foreach (var fighter in new[] { frame.Player1, frame.Player2 })
        {
            Assert.InRange(camera.ToScreen(fighter.X - AutomaticCamera.SideMargin, fighter.Y).X, -1e-7, w + 1e-7);
            Assert.InRange(camera.ToScreen(fighter.X + AutomaticCamera.SideMargin, fighter.Y).X, -1e-7, w + 1e-7);
            Assert.InRange(camera.ToScreen(fighter.X, fighter.Y + AutomaticCamera.FighterHeight).Y, h * .06 - 1e-7, h);
            Assert.InRange(camera.ToScreen(fighter.X, fighter.Y).Y, 0, h);
        }
        Assert.Equal(CoordinateTransform.ForViewport(viewport, -18, 18, 0, 6).GroundY, camera.GroundY, 8);
    }

    [Fact]
    public void CloseFightersAreLargerThanDistantFighters()
    {
        var size = new Size(1280, 620);
        Assert.True(Calculate(size, Frame(-1.5, 1.5)).Scale > Calculate(size, Frame(-17, 17)).Scale);
    }

    [Fact]
    public void CloseFightersUseLargerMaximumZoom()
    {
        var size = new Size(1280, 620);
        var frame = Frame(-.5, .5);
        var unit = CoordinateTransform.ForViewport(size, -18, 18, 0, 6);
        Assert.True(AutomaticCamera.TryCalculate(size, in frame, out var target));
        Assert.Equal(2.4, target.Zoom, 8);
        Assert.Equal(unit.Scale * 2.4, Calculate(size, frame).Scale, 8);
    }

    [Fact]
    public void AsymmetricArenaAndElevatedFloorAreSupported()
    {
        var size = new Size(800, 500);
        var frame = Frame(4, 6, 2, 4, floor: 2, left: -4, right: 12);
        var camera = Calculate(size, frame);
        Assert.Equal(size.Width / 2, camera.ToScreen(5, 2).X, 8);
        Assert.Equal(camera.GroundY, camera.ToScreen(5, 2).Y, 8);
        Assert.True(camera.ToScreen(6, 4 + AutomaticCamera.FighterHeight).Y >= 0);
    }

    [Theory]
    [InlineData(-.5, .5, 0)]
    [InlineData(16.8, 17.65, 0)]
    [InlineData(-17.65, -15, 0)]
    [InlineData(15, 17.65, 12)]
    public void EnvironmentCoversViewportAndKeepsWorldFloor(double x1, double x2, double y2)
    {
        var viewport = new Size(1280, 620);
        var scene = new Size(viewport.Width, viewport.Height + 130);
        var frame = Frame(x1, x2, 0, y2);
        Assert.True(AutomaticCamera.TryCalculate(viewport, in frame, out var target));
        var camera = Calculate(viewport, frame);
        var shore = new PlaneLayout(new Point(.5, .93), .62, .105, 1, .18, MinimumAnchorY: .82);
        var rect = shore.Calculate(scene, viewport.Height, camera, target.Zoom, 3);
        Assert.True(rect.Left <= 1e-7 && rect.Right >= scene.Width - 1e-7);
        var foreground = new PlaneLayout(new Point(.5, .7875), 1, 1, 1, 1, WorldWidth: 45);
        var ground = foreground.Calculate(scene, viewport.Height, camera, target.Zoom, 3);
        Assert.Equal(camera.GroundY + 130, ground.Top + ground.Height * .7875, 7);
        Assert.Equal(camera.ToScreen(0, 0).X, ground.Center.X, 7);
    }

    [Fact]
    public void HighJumpUsesActualSilhouetteInsteadOfFixedHeight()
    {
        var viewport = new Size(1280, 620);
        var frame = Frame(-.5, .5, 0, 8);
        var pose = FighterPoses.Get(FighterPoseKind.Jump);
        var resolved = frame with { Player2 = frame.Player2 with { ResolvedPose = pose } };
        var camera = Calculate(viewport, resolved);
        Assert.True(camera.Scale > Calculate(viewport, frame).Scale);
        var contours = FighterSilhouette.CreateContours(pose);
        Assert.All(contours.SelectMany(c => c), p =>
        {
            var screen = camera.ToScreen(resolved.Player2.X + resolved.Player2.Facing * p.X,
                resolved.Player2.Y + p.Y);
            Assert.InRange(screen.Y, viewport.Height * .06 - 1e-7, viewport.Height);
        });
    }

    [Fact]
    public void InvalidViewportDoesNotProduceATarget()
    {
        var frame = Frame(-1, 1);
        Assert.False(AutomaticCamera.TryCalculate(new Size(0, 0), in frame, out _));
    }

    [Fact]
    public void SceneFollowsPositionsThenKeepsManualCameraUntilReset()
    {
        var size = new Size(900, 400);
        var scene = new BattleSceneControl { Frame = Frame(-1.5, 1.5) };
        scene.Measure(size);
        scene.Arrange(new Rect(size));
        Assert.True(scene.IsAutomaticCamera);
        // Несмежный кадр: перемотка должна сразу установить камеру.
        scene.Frame = Frame(7, 9) with { FrameIndex = 10 };
        Assert.Equal(size.Width / 2, scene.Camera.ToScreen(8, 0).X, 7);
        scene.PanBy(20);
        Assert.False(scene.IsAutomaticCamera);
        var manual = scene.Camera;
        scene.Frame = Frame(-8, -6) with { FrameIndex = 11 };
        Assert.Equal(manual.Left, scene.Camera.Left, 8);
        Assert.Equal(manual.Scale, scene.Camera.Scale, 8);
        scene.ResetCamera();
        Assert.True(scene.IsAutomaticCamera);
        Assert.Equal(size.Width / 2, scene.Camera.ToScreen(-7, 0).X, 7);
    }

    [Theory]
    [InlineData(-.5, .5, 1, -17.65, 17.65)]
    [InlineData(-17.65, 17.65, -1, -.5, .5)]
    public void WheelAtZoomLimitKeepsAutomaticTracking(double x1, double x2,
        double wheelDelta, double nextX1, double nextX2)
    {
        var size = new Size(900, 400);
        var scene = new BattleSceneControl { Frame = Frame(x1, x2) };
        scene.Measure(size);
        scene.Arrange(new Rect(size));
        Assert.True(scene.IsAutomaticCamera);
        var before = scene.Camera;

        scene.ZoomAt(wheelDelta, size.Width * .7);
        Assert.True(scene.IsAutomaticCamera);
        Assert.Equal(before.Scale, scene.Camera.Scale, 8);
        Assert.Equal(before.Left, scene.Camera.Left, 8);

        // Перемотка на новую дистанцию должна по-прежнему менять масштаб.
        var next = Frame(nextX1, nextX2) with { FrameIndex = 10 };
        scene.Frame = next;
        Assert.Equal(Calculate(size, next).Scale, scene.Camera.Scale, 8);
        Assert.True(wheelDelta > 0 ? scene.Camera.Scale < before.Scale : scene.Camera.Scale > before.Scale);
    }

    [Fact]
    public void ManualZoomDoesNotResumeAutomaticTracking()
    {
        var size = new Size(900, 400);
        var scene = new BattleSceneControl { Frame = Frame(-1.5, 1.5) };
        scene.Measure(size);
        scene.Arrange(new Rect(size));
        scene.ZoomAt(-1, size.Width / 2);
        Assert.False(scene.IsAutomaticCamera);
        double scale = scene.Camera.Scale;
        scene.Frame = Frame(-17, 17) with { FrameIndex = 2 };
        Assert.Equal(scale, scene.Camera.Scale, 8);
        scene.ResetCamera();
        Assert.True(scene.IsAutomaticCamera);
        Assert.True(scene.Camera.Scale < scale);
    }
}
