using Avalonia;
using Xunit;
using Kageyomi.Rendering.Controls;
using Kageyomi.Rendering.Geometry;
using Kageyomi.Rendering.Models;

namespace Kageyomi.App.Tests;

[Collection(AvaloniaUiTestCollection.Name)]
public sealed class CameraSmoothingTests
{
    private static readonly Size Viewport = new(900, 400);

    private static RenderFrame Frame(double x1, double x2, double y2 = 0, int index = 1) =>
        new(index, -18, 18, 0, 6, new RenderFighter(x1, 0, 1), new RenderFighter(x2, y2, -1));

    private static CameraTarget Target(Size viewport, RenderFrame frame)
    {
        Assert.True(AutomaticCamera.TryCalculate(viewport, in frame, out var target));
        return target;
    }

    private static void AssertVisible(Size size, RenderFrame frame, CameraTarget target)
    {
        var camera = CoordinateTransform.ForViewport(size, frame.WorldLeft, frame.WorldRight,
            frame.WorldFloorY, frame.ArenaHeight, target.Pan, target.Zoom);
        foreach (var fighter in new[] { frame.Player1, frame.Player2 })
        {
            Assert.InRange(camera.ToScreen(fighter.X - AutomaticCamera.SafetySideMargin, fighter.Y).X,
                -1e-7, size.Width + 1e-7);
            Assert.InRange(camera.ToScreen(fighter.X + AutomaticCamera.SafetySideMargin, fighter.Y).X,
                -1e-7, size.Width + 1e-7);
            Assert.InRange(camera.ToScreen(fighter.X, fighter.Y + AutomaticCamera.FighterHeight).Y,
                size.Height * AutomaticCamera.SafetyTopFraction - 1e-7, size.Height);
        }
    }

    [Fact]
    public void PanApproachesTheTargetWithoutOvershoot()
    {
        var initial = Target(Viewport, Frame(-1.5, 1.5));
        var frame = Frame(-.5, 2.5);
        var target = Target(Viewport, frame);
        var current = AutomaticCamera.Advance(Viewport, in frame, initial, target);
        Assert.True(current.Pan > initial.Pan && current.Pan < target.Pan);
        for (int i = 0; i < 180; i++)
        {
            var next = AutomaticCamera.Advance(Viewport, in frame, current, target);
            Assert.InRange(next.Pan, current.Pan, target.Pan);
            current = next;
            AssertVisible(Viewport, frame, current);
        }
        Assert.Equal(target, current);
    }

    [Fact]
    public void ZoomInApproachesTheTargetWithoutOvershoot()
    {
        var initial = Target(Viewport, Frame(-17, 17));
        var frame = Frame(-1.5, 1.5);
        var target = Target(Viewport, frame);
        var current = AutomaticCamera.Advance(Viewport, in frame, initial, target);
        Assert.True(current.Zoom > initial.Zoom && current.Zoom < target.Zoom);
        for (int i = 0; i < 180; i++)
        {
            var next = AutomaticCamera.Advance(Viewport, in frame, current, target);
            Assert.InRange(next.Zoom, current.Zoom, target.Zoom);
            current = next;
            AssertVisible(Viewport, frame, current);
        }
        Assert.Equal(target, current);
    }

    [Fact]
    public void ModerateZoomOutIsAlsoSmoothed()
    {
        var initial = Target(Viewport, Frame(-10, 10));
        var frame = Frame(-10.2, 10.2);
        var target = Target(Viewport, frame);
        var next = AutomaticCamera.Advance(Viewport, in frame, initial, target);
        Assert.True(next.Zoom < initial.Zoom && next.Zoom > target.Zoom);
        AssertVisible(Viewport, frame, next);
    }

    [Theory]
    [InlineData(900, 400, -17.65, 17.65, 0)]
    [InlineData(900, 400, 15, 17.65, 0)]
    [InlineData(340, 800, -17.65, -15, 0)]
    [InlineData(1280, 620, -1.5, 1.5, 12)]
    [InlineData(2560, 260, 15, 17.65, 8)]
    public void SuddenMovementCannotLeaveTheSafetyFrame(double w, double h,
        double x1, double x2, double y2)
    {
        var size = new Size(w, h);
        var initial = Target(size, Frame(-1.5, 1.5));
        var frame = Frame(x1, x2, y2);
        var target = Target(size, frame);
        var next = AutomaticCamera.Advance(size, in frame, initial, target);
        AssertVisible(size, frame, next);
    }

    [Fact]
    public void SceneConvergesOnNewFramesAndGridToggleDoesNotAdvanceCamera()
    {
        var scene = new BattleSceneControl { Frame = Frame(-1.5, 1.5) };
        scene.Measure(Viewport);
        scene.Arrange(new Rect(Viewport));
        var frame = Frame(-.5, 2.5, index: 2);
        scene.Frame = frame;
        var first = scene.Camera;
        Assert.True(first.ToScreen(1, 0).X > Viewport.Width / 2);
        scene.ShowGrid = !scene.ShowGrid;
        Assert.Equal(first.Left, scene.Camera.Left, 8);
        Assert.Equal(first.Scale, scene.Camera.Scale, 8);
        for (int i = 3; i <= 180; i++)
            scene.Frame = frame with { FrameIndex = i };
        Assert.Equal(Viewport.Width / 2, scene.Camera.ToScreen(1, 0).X, 7);
        scene.PanBy(20);
        var manual = scene.Camera;
        scene.Frame = Frame(-8, -6, index: 181);
        Assert.Equal(manual.Left, scene.Camera.Left, 8);
        scene.ResetCamera();
        Assert.Equal(Viewport.Width / 2, scene.Camera.ToScreen(-7, 0).X, 7);
    }

    [Fact]
    public void SeekAndResizeReframeImmediately()
    {
        var scene = new BattleSceneControl { Frame = Frame(-1.5, 1.5) };
        scene.Measure(Viewport);
        scene.Arrange(new Rect(Viewport));
        var frame = Frame(-.5, 2.5, index: 2);
        scene.Frame = frame;
        scene.Frame = frame with { FrameIndex = 42 };
        Assert.Equal(Viewport.Width / 2, scene.Camera.ToScreen(1, 0).X, 7);
        scene.Frame = Frame(.5, 3.5, index: 43);
        var resized = new Size(800, 360);
        scene.Measure(resized);
        scene.Arrange(new Rect(resized));
        Assert.Equal(resized.Width / 2, scene.Camera.ToScreen(2, 0).X, 7);
    }
}
