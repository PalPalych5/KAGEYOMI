using Avalonia;
using Xunit;
using Kageyomi.Core;
using Kageyomi.Rendering.Controls;
using Kageyomi.Rendering.Geometry;
using Kageyomi.Rendering.Models;

namespace Kageyomi.App.Tests;

[Collection(AvaloniaUiTestCollection.Name)]
public sealed class SceneIntegrationTests
{
    [Fact]
    public void InitialCoreSnapshotProducesTheRealArenaAndSpawns()
    {
        var simulator = new SimulationEngine();
        var snapshot = simulator.CreateSnapshot(simulator.CreateInitialState());

        var frame = RenderFrameAdapter.FromSnapshot(snapshot);

        Assert.Equal(0, frame.FrameIndex);
        Assert.Equal(-18, frame.WorldLeft);
        Assert.Equal(18, frame.WorldRight);
        Assert.Equal(0, frame.WorldFloorY);
        Assert.Equal(-SimulationConstants.DefaultSpawnOffsetX / 1000.0, frame.Player1.X);
        Assert.Equal(SimulationConstants.DefaultSpawnOffsetX / 1000.0, frame.Player2.X);
        Assert.Equal(0, frame.Player1.Y);
        Assert.Equal(0, frame.Player2.Y);
        Assert.Equal(1, frame.Player1.Facing);
        Assert.Equal(-1, frame.Player2.Facing);
        Assert.Null(frame.Impact);
    }

    [Fact]
    public void DefaultPhysicalArenaIs36WorldUnitsWide()
    {
        // Физическая арена по умолчанию: [-18, +18] игровых единиц, ширина 36.
        Assert.Equal(-18000, ArenaState.Default.LeftBound);
        Assert.Equal(18000, ArenaState.Default.RightBound);
        Assert.Equal(36000, ArenaState.Default.RightBound - ArenaState.Default.LeftBound);
    }

    [Fact]
    public void SnapshotWithAsymmetricWallsPreservesTheFloorAndFootAnchors()
    {
        var snapshot = new FrameSnapshot
        {
            FrameIndex = 42,
            Arena = new ArenaState(FloorY: 1250, LeftBound: -4500, RightBound: 7750),
            Player1 = new FighterSnapshot { Position = new(-3125, 1250), Facing = FacingDirection.Left },
            Player2 = new FighterSnapshot { Position = new(2500, 3875), Facing = FacingDirection.Right }
        };

        var frame = RenderFrameAdapter.FromSnapshot(snapshot);

        Assert.Equal(42, frame.FrameIndex);
        Assert.Equal(-4.5, frame.WorldLeft);
        Assert.Equal(7.75, frame.WorldRight);
        Assert.Equal(1.25, frame.WorldFloorY);
        Assert.Equal(new RenderFighter(-3.125, 1.25, -1), frame.Player1);
        Assert.Equal(new RenderFighter(2.5, 3.875, 1), frame.Player2);
    }

    [Theory]
    [InlineData(1600, 500)]
    [InlineData(340, 800)]
    [InlineData(240, 100)]
    [InlineData(4, 0.5)]
    public void CameraKeepsBothWallsVisibleAndPinsTheFloor(double width, double height)
    {
        var camera = CoordinateTransform.ForViewport(new Size(width, height), -4.5, 7.75, 1.25, 6);
        var leftFoot = camera.ToScreen(-4.5, 1.25);
        var rightFoot = camera.ToScreen(7.75, 1.25);

        Assert.True(camera.IsValid);
        Assert.InRange(leftFoot.X, 0, width);
        Assert.InRange(rightFoot.X, leftFoot.X, width);
        Assert.InRange(height - leftFoot.Y, Math.Min(18, height / 2), 48.000001);
        Assert.Equal(leftFoot.Y, rightFoot.Y);
        Assert.True(camera.ToScreen(2.5, 3.875).Y < leftFoot.Y);
        Assert.Equal(camera.ToScreenLength(1), camera.ToScreen(-3.5, 1.25).X - leftFoot.X, 8);
        Assert.Equal(camera.ToScreenLength(1), leftFoot.Y - camera.ToScreen(-4.5, 2.25).Y, 8);
        var roundTrip = camera.ToWorld(camera.ToScreen(2.5, 3.875));
        Assert.Equal(2.5, roundTrip.X, 8);
        Assert.Equal(3.875, roundTrip.Y, 8);
    }

    [Fact]
    public void FramingUsesTheSameScaleForAllArenaWidths()
    {
        var viewport = new Size(1920, 620);
        var normal = CoordinateTransform.ForViewport(viewport, -6, 6, 0, 6);
        var wider = CoordinateTransform.ForViewport(viewport, -18, 18, 0, 6);
        var panned = CoordinateTransform.ForViewport(viewport, -18, 18, 0, 6, 3);
        var zoom = CoordinateTransform.ForViewport(viewport, -18, 18, 0, 6, 3, 1.4);

        Assert.Equal(normal.Scale, wider.Scale);
        Assert.Equal(normal.ToScreen(-1.5, 0).X, wider.ToScreen(-1.5, 0).X, 8);
        Assert.True(wider.Left < 0);
        Assert.True(wider.Right > viewport.Width);
        Assert.Equal(wider.Scale, panned.Scale);
        Assert.Equal(wider.GroundY, zoom.GroundY, 8);
        Assert.Equal(-3 * wider.Scale, panned.Left - wider.Left, 8);
        Assert.Equal(1.4 * wider.Scale, zoom.Scale, 8);
        var world = zoom.ToWorld(zoom.ToScreen(-1.5, 2.25));
        Assert.Equal(-1.5, world.X, 8);
        Assert.Equal(2.25, world.Y, 8);
    }

    [Fact]
    public void SnapshotAndFrameFollowChangeDrivenAvaloniaSemantics()
    {
        var control = new BattleSceneControl();
        var frameNotifications = 0;
        var snapshotNotifications = 0;
        control.PropertyChanged += (_, e) =>
        {
            if (e.Property == BattleSceneControl.FrameProperty)
                frameNotifications++;
            else if (e.Property == BattleSceneControl.SnapshotProperty)
                snapshotNotifications++;
        };

        var snapshot1 = CreateSnapshot(frameIndex: 1, p1X: -2000, p2X: 2000);
        var snapshot2 = CreateSnapshot(frameIndex: 2, p1X: -1000, p2X: 1000);
        var manualFrame = new RenderFrame(
            FrameIndex: 99,
            WorldLeft: -8,
            WorldRight: 8,
            WorldFloorY: 0,
            ArenaHeight: 6,
            Player1: new RenderFighter(-3, 0, 1),
            Player2: new RenderFighter(3, 0, -1));

        // 1. Первое присваивание Snapshot проецируется в Frame один раз без повторного входа.
        control.Snapshot = snapshot1;
        Assert.Equal(1, control.Frame.FrameIndex);
        Assert.Equal(-2, control.Frame.Player1.X);
        Assert.Equal(1, snapshotNotifications);
        Assert.Equal(1, frameNotifications);

        // 2. Последующее присваивание нового Snapshot обновляет Frame.
        control.Snapshot = snapshot2;
        Assert.Equal(2, control.Frame.FrameIndex);
        Assert.Equal(-1, control.Frame.Player1.X);
        Assert.Equal(2, snapshotNotifications);
        Assert.Equal(2, frameNotifications);

        // 3. Прямое присваивание Frame перекрывает отображаемый кадр.
        control.Frame = manualFrame;
        Assert.Equal(manualFrame, control.Frame);
        Assert.Equal(3, frameNotifications);

        // 4. Повторное присваивание того же Snapshot не вызывает PropertyChanged и не перезаписывает Frame.
        control.Snapshot = snapshot2;
        Assert.Equal(manualFrame, control.Frame);
        Assert.Equal(2, snapshotNotifications);
        Assert.Equal(3, frameNotifications);

        // 5. Повторное присваивание того же значения Frame ничего не делает.
        control.Frame = manualFrame;
        Assert.Equal(3, frameNotifications);

        // 6. Snapshot = null сохраняет последний отрисованный Frame без изменений.
        control.Snapshot = null;
        Assert.Equal(manualFrame, control.Frame);
        Assert.Equal(3, snapshotNotifications);
        Assert.Equal(3, frameNotifications);

        // 7. Восстановление того же Snapshot после null снова проецирует его в Frame.
        control.Snapshot = snapshot2;
        Assert.Equal(2, control.Frame.FrameIndex);
        Assert.Equal(-1, control.Frame.Player1.X);
        Assert.Equal(4, snapshotNotifications);
        Assert.Equal(4, frameNotifications);
    }

    [Fact]
    public void OverlayBackgroundCanGrowWithoutResizingTheGameplayLayers()
    {
        var scene = new BattleSceneControl { Snapshot = CreateSnapshot(1, -2000, 2000) };
        var environment = scene.DetachEnvironment();
        var viewport = new Size(800, 280);
        scene.Measure(viewport);
        scene.Arrange(new Rect(viewport));

        Assert.False(environment.IsHitTestVisible);
        Assert.DoesNotContain(environment, scene.Children);
        foreach (var header in new[] { 100, 140 })
        {
            var size = new Size(viewport.Width, viewport.Height + header);
            environment.Measure(size);
            environment.Arrange(new Rect(size));
            Assert.Equal(size, environment.Bounds.Size);
            Assert.Equal(viewport, scene.Bounds.Size);
            Assert.All(scene.Children, layer => Assert.Equal(viewport, layer.Bounds.Size));
        }
    }

    private static FrameSnapshot CreateSnapshot(int frameIndex, int p1X, int p2X) =>
        new()
        {
            FrameIndex = frameIndex,
            Arena = ArenaState.Default,
            Player1 = new FighterSnapshot { Position = new(p1X, 0), Facing = FacingDirection.Right },
            Player2 = new FighterSnapshot { Position = new(p2X, 0), Facing = FacingDirection.Left }
        };
}
