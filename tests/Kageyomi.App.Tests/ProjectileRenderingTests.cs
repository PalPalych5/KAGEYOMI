using Avalonia;
using Xunit;
using Kageyomi.Core;
using Kageyomi.Rendering.Controls.Layers;
using Kageyomi.Rendering.Geometry;
using Kageyomi.Rendering.Models;
using Kageyomi.Rendering.Renderers;

namespace Kageyomi.App.Tests;

[Collection(AvaloniaUiTestCollection.Name)]
public sealed class ProjectileRenderingTests
{
    private static ProjectileSnapshot Wave(int id = 1, PlayerId owner = PlayerId.Player1) =>
        new(id, owner, new(2500, 1000), new(200, 0), new(2100, 750, 1000, 500));

    private static FrameSnapshot Snapshot(int index, params ProjectileSnapshot[] projectiles) => new()
    {
        FrameIndex = index,
        Arena = ArenaState.Default,
        Player1 = new FighterSnapshot { Id = PlayerId.Player1, Position = new(-1500, 0), Facing = FacingDirection.Right },
        Player2 = new FighterSnapshot { Id = PlayerId.Player2, Position = new(1500, 0), Facing = FacingDirection.Left },
        Projectiles = projectiles
    };

    private static CoordinateTransform Camera(double zoom = 1, double pan = 0) =>
        CoordinateTransform.ForViewport(new Size(1280, 480), -18, 18, 0, 6, pan, zoom);

    [Fact]
    public void ProjectionPreservesIdentityOwnerPositionVelocityAndHitbox()
    {
        var wave = Wave(7, PlayerId.Player2) with { Velocity = new(-250, 125) };
        var p = Assert.Single(RenderFrameAdapter.FromSnapshot(Snapshot(4, wave)).Projectiles!);
        Assert.Equal(7, p.Id);
        Assert.Equal(PlayerId.Player2, p.OwnerId);
        Assert.Equal(2.5, p.X, 8);
        Assert.Equal(1, p.Y, 8);
        Assert.Equal(-.25, p.VelocityX, 8);
        Assert.Equal(.125, p.VelocityY, 8);
        Assert.Equal(2.1, p.HitboxLeft, 8);
        Assert.Equal(.75, p.HitboxBottom, 8);
        Assert.Equal(1, p.HitboxWidth, 8);
        Assert.Equal(.5, p.HitboxHeight, 8);
    }

    [Fact]
    public void AppearanceMotionAndRemovalFollowOnlyActualSnapshots()
    {
        var first = RenderFrameAdapter.FromSnapshot(Snapshot(1));
        Assert.Null(first.Projectiles);
        var wave = Wave();
        var spawned = RenderFrameAdapter.FromSnapshot(Snapshot(2, wave), first);
        var moved = RenderFrameAdapter.FromSnapshot(Snapshot(3, wave with
        { Position = new(2700, 1000), WorldHitbox = new(2300, 750, 1000, 500) }), spawned);
        Assert.Equal(2.5, Assert.Single(spawned.Projectiles!).X, 8);
        Assert.Equal(2.7, Assert.Single(moved.Projectiles!).X, 8);
        Assert.Null(RenderFrameAdapter.FromSnapshot(Snapshot(4), moved).Projectiles);
        Assert.Null(RenderFrameAdapter.FromSnapshot(Snapshot(0), moved).Projectiles);
    }

    [Fact]
    public void MultipleProjectilesAndCombatEventsCanCoexist()
    {
        var snapshot = Snapshot(5, Wave(1), Wave(2, PlayerId.Player2)) with
        {
            Events = new[] { new CombatEvent { FrameIndex = 5, Type = CombatEventType.Hit,
                ActorId = PlayerId.Player1, TargetId = PlayerId.Player2, Position = new(1500, 1000) } }
        };
        var frame = RenderFrameAdapter.FromSnapshot(snapshot);
        Assert.Collection(frame.Projectiles!, p => Assert.Equal(1, p.Id), p => Assert.Equal(2, p.Id));
        Assert.Single(frame.CombatEffects!);
    }

    [Fact]
    public void ProjectionHasValueEqualityAndDoesNotDependOnHistory()
    {
        var snapshot = Snapshot(5, Wave());
        var previous = RenderFrameAdapter.FromSnapshot(Snapshot(99, Wave(9)));
        var a = RenderFrameAdapter.FromSnapshot(snapshot, previous);
        var b = RenderFrameAdapter.FromSnapshot(snapshot);
        Assert.Equal(a.Projectiles, b.Projectiles);
        Assert.Equal(a.Projectiles!.GetHashCode(), b.Projectiles!.GetHashCode());
        Assert.Equal(a, b);
        Assert.NotEqual(a.Projectiles, RenderFrameAdapter.FromSnapshot(Snapshot(5, Wave(3))).Projectiles);
    }

    [Fact]
    public void VisualMatchesWorldHitboxAndCameraTransform()
    {
        var p = Assert.Single(RenderFrameAdapter.FromSnapshot(Snapshot(1, Wave())).Projectiles!);
        var a = Camera(); var b = Camera(1.5, 3);
        var first = ProjectileRenderer.Sample(a, p)!.Value;
        var second = ProjectileRenderer.Sample(b, p)!.Value;
        Assert.Equal(a.ToScreen(2.6, 1), first.Center);
        Assert.Equal(b.ToScreen(2.6, 1), second.Center);
        Assert.Equal(.5 * a.Scale, first.RadiusX, 8);
        Assert.Equal(.25 * a.Scale, first.RadiusY, 8);
        Assert.Equal(1.5 * first.RadiusX, second.RadiusX, 8);
        Assert.Equal(1.5 * first.RadiusY, second.RadiusY, 8);
        Assert.Equal(second, ProjectileRenderer.Sample(b, p)!.Value);
    }

    [Theory]
    [InlineData(200, 0)]
    [InlineData(-200, 0)]
    [InlineData(0, 200)]
    [InlineData(0, -200)]
    [InlineData(0, 0)]
    public void WaveCoreFollowsVelocityIncludingStationaryCase(int vx, int vy)
    {
        var p = Assert.Single(RenderFrameAdapter.FromSnapshot(Snapshot(1,
            Wave() with { Velocity = new(vx, vy) })).Projectiles!);
        var v = ProjectileRenderer.Sample(Camera(), p)!.Value;
        Assert.Equal(Math.Sign(vx), Math.Sign(v.Front.X - v.Center.X));
        Assert.Equal(-Math.Sign(vy), Math.Sign(v.Front.Y - v.Center.Y));
        Assert.Equal(-Math.Sign(vx), Math.Sign(v.Rear.X - v.Center.X));
        Assert.Equal(Math.Sign(vy), Math.Sign(v.Rear.Y - v.Center.Y));
    }

    [Theory]
    [InlineData(200, 0)]
    [InlineData(-200, 0)]
    [InlineData(0, 200)]
    [InlineData(0, -200)]
    [InlineData(170, 90)]
    [InlineData(0, 0)]
    public void InkWaveHasSingleCoreAndTapersBehindItsVelocity(int vx, int vy)
    {
        var p = Assert.Single(RenderFrameAdapter.FromSnapshot(Snapshot(1,
            Wave() with { Velocity = new(vx, vy) })).Projectiles!);
        var v = ProjectileRenderer.Sample(Camera(1.5, 3), p)!.Value;
        var shape = ProjectileRenderer.CreateBrush(v);
        bool moving = vx != 0 || vy != 0;
        double norm = Math.Sqrt((double)vx * vx + (double)vy * vy);
        double ax = moving ? vx / norm : 1;
        double ay = moving ? -vy / norm : 0;
        double Along(Point point) => ax * (point.X - v.Center.X) / v.RadiusX +
            ay * (point.Y - v.Center.Y) / v.RadiusY;
        var points = shape.Spine.Concat(shape.Body).Concat(shape.Fibers.SelectMany(c => c))
            .Concat(shape.Gaps.SelectMany(c => c));
        Assert.All(points, point =>
        {
            double x = (point.X - v.Center.X) / v.RadiusX;
            double y = (point.Y - v.Center.Y) / v.RadiusY;
            double along = ax * x + ay * y;
            Assert.InRange(along, (moving ? -ProjectileRenderer.TailExtent : -.97) - 1e-8, .97000001);
            if (along >= -.97000001)
                Assert.InRange(x * x + y * y, 0, 1.00000001);
            else
                Assert.InRange(Math.Abs(-ay * x + ax * y), 0, .42000001);
        });
        Assert.Equal(moving ? -ProjectileRenderer.TailExtent : -.97, Along(shape.Spine[0]), 8);
        Assert.Equal(.97, Along(shape.Spine[^1]), 8);
        if (moving) Assert.Equal(shape.Body[0], shape.Body[^1]); // сухой хвост сходится в точку
        Assert.Equal(6, shape.Fibers.Length);
        Assert.Equal(shape.Body, ProjectileRenderer.CreateBrush(v).Body);
    }

    [Fact]
    public void TailMirrorsAndScalesWithoutRequiringPreviousFrames()
    {
        var p = Assert.Single(RenderFrameAdapter.FromSnapshot(Snapshot(1, Wave())).Projectiles!);
        var a = ProjectileRenderer.Sample(Camera(), p)!.Value;
        var b = ProjectileRenderer.Sample(Camera(1.5, 3),
            p with { OwnerId = PlayerId.Player2, VelocityX = -p.VelocityX })!.Value;
        var first = ProjectileRenderer.CreateBrush(a);
        var second = ProjectileRenderer.CreateBrush(b);
        Assert.Equal(first.Body.Length, second.Body.Length);
        for (int i = 0; i < first.Body.Length; i++)
        {
            Assert.Equal(-1.5 * (first.Body[i].X - a.Center.X), second.Body[i].X - b.Center.X, 8);
            Assert.Equal(1.5 * (first.Body[i].Y - a.Center.Y), second.Body[i].Y - b.Center.Y, 8);
        }
    }

    [Fact]
    public void InvalidHitboxAndInvalidCameraDoNotProduceVisuals()
    {
        var p = Assert.Single(RenderFrameAdapter.FromSnapshot(Snapshot(1, Wave())).Projectiles!);
        Assert.Null(ProjectileRenderer.Sample(default, p));
        Assert.Null(ProjectileRenderer.Sample(Camera(), p with { HitboxWidth = 0 }));
        Assert.Null(ProjectileRenderer.Sample(Camera(), p with { HitboxHeight = -1 }));
        Assert.Null(ProjectileRenderer.Sample(Camera(), p with { HitboxLeft = double.NaN }));
    }

    [Fact]
    public void EffectsLayerAcceptsProjectileOnlyFramesAndRemoval()
    {
        var layer = new EffectsLayer();
        var camera = Camera();
        var frame = RenderFrameAdapter.FromSnapshot(Snapshot(1, Wave()));
        layer.UpdateFrame(frame);
        layer.UpdateCamera(camera);
        layer.UpdateCamera(Camera(1.5, 3));
        layer.UpdateFrame(RenderFrameAdapter.FromSnapshot(Snapshot(2), frame));
    }
}
