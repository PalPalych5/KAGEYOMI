using Avalonia;
using Xunit;
using YomiLite.Core;
using YomiLite.Rendering.Geometry;
using YomiLite.Rendering.Models;
using YomiLite.Rendering.Renderers;

namespace YomiLite.App.Tests;

public sealed class CombatEffectVisualTests
{
    private static CoordinateTransform Camera(double zoom = 1, double pan = 0) =>
        CoordinateTransform.ForViewport(new Size(1280, 480), -18, 18, 0, 6, pan, zoom);

    private static RenderCombatEffect Effect(CombatEventType type, int age = 0) =>
        new(type, PlayerId.Player1, PlayerId.Player2, 1.25, .85, age);

    [Theory]
    [InlineData(CombatEventType.Hit, 18)]
    [InlineData(CombatEventType.Trade, 18)]
    [InlineData(CombatEventType.Block, 14)]
    [InlineData(CombatEventType.Parry, 20)]
    [InlineData(CombatEventType.Clash, 16)]
    [InlineData(CombatEventType.Burst, 24)]
    public void EffectExpiresAtItsOwnDuration(CombatEventType type, int duration)
    {
        var effect = Effect(type);
        Assert.Equal(duration, effect.DurationFrames);
        Assert.True(effect.IsVisible);
        Assert.True((effect with { Age = duration - 1 }).IsVisible);
        Assert.False((effect with { Age = duration }).IsVisible);
        Assert.False((effect with { Age = -1 }).IsVisible);

        var frame = RenderFrameAdapter.FromSnapshot(Snapshot(10, new CombatEvent
        {
            Type = type, FrameIndex = 10, ActorId = PlayerId.Player1,
            TargetId = PlayerId.Player2, Position = new(1250, 850)
        }));
        for (int age = 1; age < duration; age++)
        {
            frame = RenderFrameAdapter.FromSnapshot(Snapshot(10 + age), frame);
            Assert.Equal(age, Assert.Single(frame.CombatEffects!).Age);
        }
        Assert.Null(RenderFrameAdapter.FromSnapshot(Snapshot(10 + duration), frame).CombatEffects);
    }

    [Theory]
    [InlineData(CombatEventType.Block, .28)]
    [InlineData(CombatEventType.Parry, .32)]
    [InlineData(CombatEventType.Clash, .25)]
    [InlineData(CombatEventType.Burst, .45)]
    public void VisualExpandsAndFadesWithAge(CombatEventType type, double initialRadius)
    {
        var camera = Camera();
        var effect = Effect(type);
        var first = CombatEffectRenderer.Sample(camera, effect)!.Value;
        Assert.Equal(type, first.Type);
        Assert.Equal(initialRadius * camera.Scale, first.Radius, 8);
        Assert.Equal(0d, first.Progress);
        Assert.Equal(1d, first.Opacity);
        var previous = first;
        for (int age = 1; age < effect.DurationFrames; age++)
        {
            var next = CombatEffectRenderer.Sample(camera, effect with { Age = age })!.Value;
            Assert.Equal(first.Center, next.Center);
            Assert.True(next.Radius > previous.Radius);
            Assert.True(next.Opacity < previous.Opacity);
            Assert.InRange(next.Opacity, 0d, 1d);
            Assert.True(next.Progress > previous.Progress);
            previous = next;
        }
        Assert.Null(CombatEffectRenderer.Sample(camera, effect with { Age = effect.DurationFrames }));
    }

    [Theory]
    [InlineData(CombatEventType.Block)]
    [InlineData(CombatEventType.Parry)]
    [InlineData(CombatEventType.Clash)]
    [InlineData(CombatEventType.Burst)]
    public void VisualStaysAtWorldAnchorAndScalesWithCamera(CombatEventType type)
    {
        var effect = Effect(type, 6);
        var a = Camera();
        var b = Camera(1.5, 3);
        var first = CombatEffectRenderer.Sample(a, effect)!.Value;
        var second = CombatEffectRenderer.Sample(b, effect)!.Value;
        Assert.Equal(a.ToScreen(effect.X, effect.Y), first.Center);
        Assert.Equal(b.ToScreen(effect.X, effect.Y), second.Center);
        Assert.Equal(1.5 * first.Radius, second.Radius, 8);
        Assert.Equal(first.Opacity, second.Opacity);
        Assert.Equal(second, CombatEffectRenderer.Sample(b, effect)!.Value);
    }

    [Fact]
    public void UnsupportedOrInvalidInputDoesNotProduceAVisual()
    {
        var camera = Camera();
        var invalid = default(CoordinateTransform);
        Assert.Null(CombatEffectRenderer.Sample(camera, Effect(CombatEventType.Timeout)));
        Assert.False(Effect(CombatEventType.Timeout).IsVisible);
        Assert.Null(CombatEffectRenderer.Sample(camera, Effect(CombatEventType.Block) with { X = double.NaN }));
        Assert.Null(CombatEffectRenderer.Sample(invalid, Effect(CombatEventType.Block)));
        Assert.Null(CombatEffectRenderer.Sample(camera, Effect(CombatEventType.Hit)));
        Assert.Null(CombatEffectRenderer.Sample(camera, Effect(CombatEventType.Trade)));
    }

    private static FrameSnapshot Snapshot(int index, params CombatEvent[] events) => new()
    {
        FrameIndex = index,
        Arena = ArenaState.Default,
        Player1 = new FighterSnapshot { Id = PlayerId.Player1, Position = new(-1500, 0), Facing = FacingDirection.Right },
        Player2 = new FighterSnapshot { Id = PlayerId.Player2, Position = new(2000, 0), Facing = FacingDirection.Left },
        Events = events
    };
}
