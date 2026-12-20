using Avalonia;
using Xunit;
using Kageyomi.Core;
using Kageyomi.Rendering.Geometry;
using Kageyomi.Rendering.Models;
using Kageyomi.Rendering.Renderers;

namespace Kageyomi.App.Tests;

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
    [InlineData(CombatEventType.Hit)]
    [InlineData(CombatEventType.Trade)]
    [InlineData(CombatEventType.Block)]
    [InlineData(CombatEventType.Clash)]
    public void ContactFlashDiesBeforeTheParticlesAndEffectExpires(CombatEventType type)
    {
        var camera = Camera();
        var effect = Effect(type);
        var first = ContactEffectRenderer.Sample(camera, effect)!.Value;
        Assert.Equal(1d, first.FlashOpacity);
        Assert.Equal(1d, first.ParticleOpacity);
        var originalSpark = ContactEffectRenderer.SampleSpark(first, 0)!.Value;
        var previous = first;
        for (int age = 1; age < effect.DurationFrames; age++)
        {
            var next = ContactEffectRenderer.Sample(camera, effect with { Age = age })!.Value;
            Assert.Equal(first.Center, next.Center);
            Assert.True(next.Travel > previous.Travel);
            Assert.True(next.ParticleOpacity < previous.ParticleOpacity);
            Assert.True(next.FlashOpacity <= previous.FlashOpacity);
            Assert.InRange(next.FlashOpacity, 0d, 1d);
            Assert.Equal(next, ContactEffectRenderer.Sample(camera, effect with { Age = age })!.Value);
            previous = next;
        }
        var afterFlash = ContactEffectRenderer.Sample(camera, effect with { Age = 5 })!.Value;
        Assert.Equal(0d, afterFlash.FlashOpacity);
        var laterSpark = ContactEffectRenderer.SampleSpark(afterFlash, 0)!.Value;
        Assert.True(laterSpark.Opacity < originalSpark.Opacity);
        Assert.True(laterSpark.HalfWidth < originalSpark.HalfWidth);
        Assert.True(Math.Abs(laterSpark.Tip.X - first.Center.X) > Math.Abs(originalSpark.Tip.X - first.Center.X));
        Assert.Null(ContactEffectRenderer.Sample(camera, effect with { Age = effect.DurationFrames }));
    }

    [Theory]
    [InlineData(CombatEventType.Hit, 1)]
    [InlineData(CombatEventType.Trade, 1)]
    [InlineData(CombatEventType.Block, -1)]
    public void DirectedContactMirrorsAndScalesWithoutMovingItsWorldAnchor(CombatEventType type, int direction)
    {
        var effect = Effect(type, 4) with { DirectionX = 1 };
        var camera = Camera();
        var zoom = Camera(1.5, 3);
        var right = ContactEffectRenderer.Sample(camera, effect)!.Value;
        var left = ContactEffectRenderer.Sample(camera, effect with { DirectionX = -1 })!.Value;
        var larger = ContactEffectRenderer.Sample(zoom, effect)!.Value;
        Assert.Equal(direction, right.Direction);
        Assert.Equal(-direction, left.Direction);
        Assert.Equal(camera.ToScreen(effect.X, effect.Y), right.Center);
        Assert.Equal(zoom.ToScreen(effect.X, effect.Y), larger.Center);
        Assert.Equal(right.Center, left.Center);
        Assert.Equal(right.ParticleOpacity, larger.ParticleOpacity);

        for (int i = 0; i < ContactEffectRenderer.SparkCount(type); i++)
        {
            var a = ContactEffectRenderer.SampleSpark(right, i)!.Value;
            var b = ContactEffectRenderer.SampleSpark(left, i)!.Value;
            var c = ContactEffectRenderer.SampleSpark(larger, i)!.Value;
            Assert.Equal(a, ContactEffectRenderer.SampleSpark(right, i)!.Value);
            Assert.Equal(right.Center.X - a.Tip.X, b.Tip.X - left.Center.X, 8);
            Assert.Equal(a.Tip.Y, b.Tip.Y, 8);
            Assert.Equal(right.Center.X - a.Tail.X, b.Tail.X - left.Center.X, 8);
            Assert.Equal(a.Tail.Y, b.Tail.Y, 8);
            Assert.Equal((a.Tip.X - right.Center.X) * 1.5, c.Tip.X - larger.Center.X, 8);
            Assert.Equal((a.Tip.Y - right.Center.Y) * 1.5, c.Tip.Y - larger.Center.Y, 8);
            Assert.Equal(a.HalfWidth * 1.5, c.HalfWidth, 8);
            Assert.Equal(a.Opacity, c.Opacity);
        }
    }

    [Theory]
    [InlineData(CombatEventType.Hit)]
    [InlineData(CombatEventType.Trade)]
    [InlineData(CombatEventType.Block)]
    [InlineData(CombatEventType.Clash)]
    public void ContactFragmentsAreUnevenAndFollowTheirOwnPattern(CombatEventType type)
    {
        var v = ContactEffectRenderer.Sample(Camera(), Effect(type, 4) with { DirectionX = 1 })!.Value;
        var sparks = Enumerable.Range(0, ContactEffectRenderer.SparkCount(type))
            .Select(i => ContactEffectRenderer.SampleSpark(v, i)!.Value).ToArray();
        int right = sparks.Count(p => p.Tip.X > v.Center.X);
        int left = sparks.Count(p => p.Tip.X < v.Center.X);
        Assert.True(sparks.Select(p => p.HalfWidth).Distinct().Count() > 3);
        Assert.Contains(sparks, p => p.Bright);
        Assert.Contains(sparks, p => !p.Bright);
        if (type == CombatEventType.Clash)
        {
            Assert.True(right >= 4 && left >= 4);
        }
        else if (type == CombatEventType.Block)
        {
            Assert.Equal(sparks.Length, left);
        }
        else
        {
            Assert.True(right > left);
        }
    }

    [Theory]
    [InlineData(CombatEventType.Parry, .32)]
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
    [InlineData(CombatEventType.Parry)]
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
        Assert.Null(CombatEffectRenderer.Sample(camera, Effect(CombatEventType.Parry) with { X = double.NaN }));
        Assert.Null(CombatEffectRenderer.Sample(invalid, Effect(CombatEventType.Parry)));
        Assert.Null(CombatEffectRenderer.Sample(camera, Effect(CombatEventType.Hit)));
        Assert.Null(CombatEffectRenderer.Sample(camera, Effect(CombatEventType.Trade)));
        Assert.Null(CombatEffectRenderer.Sample(camera, Effect(CombatEventType.Block)));
        Assert.Null(CombatEffectRenderer.Sample(camera, Effect(CombatEventType.Clash)));
        Assert.Null(ContactEffectRenderer.Sample(camera, Effect(CombatEventType.Parry)));
        Assert.Null(ContactEffectRenderer.Sample(camera, Effect(CombatEventType.Burst)));
        Assert.Null(ContactEffectRenderer.Sample(camera, Effect(CombatEventType.Timeout)));
        Assert.Null(ContactEffectRenderer.Sample(camera, Effect(CombatEventType.Hit) with { Y = double.NaN }));
        Assert.Null(ContactEffectRenderer.Sample(invalid, Effect(CombatEventType.Block)));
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
