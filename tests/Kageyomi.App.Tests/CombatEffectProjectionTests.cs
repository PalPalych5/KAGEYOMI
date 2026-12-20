using Xunit;
using Kageyomi.Core;
using Kageyomi.Rendering.Models;

namespace Kageyomi.App.Tests;

public sealed class CombatEffectProjectionTests
{
    private static FrameSnapshot Snapshot(int index, params CombatEvent[] events) => new()
    {
        FrameIndex = index,
        Arena = ArenaState.Default,
        Player1 = new FighterSnapshot { Id = PlayerId.Player1, Position = new(-1500, 0), Facing = FacingDirection.Right },
        Player2 = new FighterSnapshot { Id = PlayerId.Player2, Position = new(2000, 1500), Facing = FacingDirection.Left },
        Events = events
    };

    private static CombatEvent Event(int index, CombatEventType type) => new()
    {
        FrameIndex = index, Type = type, ActorId = PlayerId.Player1,
        TargetId = PlayerId.Player2, Position = new(1250, 850)
    };

    [Theory]
    [InlineData(CombatEventType.Hit)]
    [InlineData(CombatEventType.Block)]
    [InlineData(CombatEventType.Parry)]
    [InlineData(CombatEventType.Clash)]
    [InlineData(CombatEventType.Trade)]
    public void EventUsesItsExactWorldPositionAndStartsAtZero(CombatEventType type)
    {
        var snapshot = Snapshot(1, Event(1, type));
        var frame = RenderFrameAdapter.FromSnapshot(snapshot);
        var effect = Assert.Single(frame.CombatEffects!);
        Assert.Equal(type, effect.Type);
        Assert.Equal(1.25, effect.X, 8);
        Assert.Equal(.85, effect.Y, 8);
        Assert.Equal(PlayerId.Player1, effect.ActorId);
        Assert.Equal(PlayerId.Player2, effect.TargetId);
        Assert.Equal(0, effect.Age);
        Assert.True(effect.IsVisible);
    }

    [Fact]
    public void SeveralEventsOnSameFrameRemainDistinctAndOrdered()
    {
        var second = Event(10, CombatEventType.Block) with { Position = new(-550, 1700) };
        var frame = RenderFrameAdapter.FromSnapshot(Snapshot(10, Event(10, CombatEventType.Hit), second));
        Assert.Equal(2, frame.CombatEffects!.Count);
        Assert.Equal(CombatEventType.Hit, frame.CombatEffects[0].Type);
        Assert.Equal(CombatEventType.Block, frame.CombatEffects[1].Type);
        Assert.Equal(-.55, frame.CombatEffects[1].X, 8);
        Assert.Equal(1.7, frame.CombatEffects[1].Y, 8);
    }

    [Fact]
    public void EffectsAgeAndExpireWithoutFollowingFighterOrChangingOlderFrame()
    {
        var first = RenderFrameAdapter.FromSnapshot(Snapshot(10, Event(10, CombatEventType.Hit)));
        var frame = first;
        for (int age = 1; age < RenderImpact.DurationFrames; age++)
        {
            var snapshot = Snapshot(10 + age);
            frame = RenderFrameAdapter.FromSnapshot(snapshot with
            {
                Player2 = snapshot.Player2 with { Position = new(9000, 0) }
            }, frame);
            var effect = Assert.Single(frame.CombatEffects!);
            Assert.Equal(age, effect.Age);
            Assert.Equal(1.25, effect.X, 8);
            Assert.Equal(.85, effect.Y, 8);
        }
        Assert.Null(RenderFrameAdapter.FromSnapshot(Snapshot(10 + RenderImpact.DurationFrames), frame).CombatEffects);
        Assert.Equal(0, Assert.Single(first.CombatEffects!).Age);
    }

    [Fact]
    public void ExistingEffectsAndNewEventsCoexistAcrossDecisionWindows()
    {
        var first = RenderFrameAdapter.FromSnapshot(Snapshot(10, Event(10, CombatEventType.Hit)) with { TurnIndex = 1 });
        var second = RenderFrameAdapter.FromSnapshot(Snapshot(11, Event(11, CombatEventType.Parry)) with { TurnIndex = 2 }, first);
        Assert.Collection(second.CombatEffects!,
            effect => { Assert.Equal(CombatEventType.Hit, effect.Type); Assert.Equal(1, effect.Age); },
            effect => { Assert.Equal(CombatEventType.Parry, effect.Type); Assert.Equal(0, effect.Age); });
    }

    [Fact]
    public void DiscontinuityAndArenaChangeDiscardOldEffectsButKeepNewEvents()
    {
        var first = RenderFrameAdapter.FromSnapshot(Snapshot(10, Event(10, CombatEventType.Hit)));
        Assert.Null(RenderFrameAdapter.FromSnapshot(Snapshot(0), first).CombatEffects);
        Assert.Null(RenderFrameAdapter.FromSnapshot(Snapshot(20), first).CombatEffects);
        var changed = Snapshot(11, Event(11, CombatEventType.Block)) with
        { Arena = new ArenaState(FloorY: 1000, LeftBound: -18000, RightBound: 18000) };
        Assert.Equal(CombatEventType.Block, Assert.Single(RenderFrameAdapter.FromSnapshot(changed, first).CombatEffects!).Type);
    }

    [Fact]
    public void StaleFutureUnrelatedAndMissingPositionEventsAreNotFabricated()
    {
        var first = RenderFrameAdapter.FromSnapshot(Snapshot(10, Event(10, CombatEventType.Hit)));
        var next = Snapshot(11, Event(10, CombatEventType.Hit), Event(12, CombatEventType.Block),
            Event(11, CombatEventType.Timeout), Event(11, CombatEventType.Parry) with { Position = null });
        var effect = Assert.Single(RenderFrameAdapter.FromSnapshot(next, first).CombatEffects!);
        Assert.Equal(CombatEventType.Hit, effect.Type);
        Assert.Equal(1, effect.Age);
        Assert.Null(RenderFrameAdapter.FromSnapshot(next).CombatEffects);
    }

    [Fact]
    public void ParryGuardEndsWhenInterruptedAndDoesNotRestartFromOldEffect()
    {
        var snapshot = Snapshot(10, Event(10, CombatEventType.Parry));
        snapshot = snapshot with { Player1 = snapshot.Player1 with
        { Grounded = true, AnimationState = FighterAnimationState.Idle } };
        var first = RenderFrameAdapter.FromSnapshot(snapshot);
        Assert.True(first.Player1.ParryGuard);
        Assert.False(first.Player2.ParryGuard);
        var interrupted = RenderFrameAdapter.FromSnapshot(snapshot with
        {
            FrameIndex = 11, Events = Array.Empty<CombatEvent>(),
            Player1 = snapshot.Player1 with { AnimationState = FighterAnimationState.Hitstun }
        }, first);
        Assert.False(interrupted.Player1.ParryGuard);
        var next = RenderFrameAdapter.FromSnapshot(snapshot with
        { FrameIndex = 12, Events = Array.Empty<CombatEvent>() }, interrupted);
        Assert.False(next.Player1.ParryGuard);
        Assert.NotNull(next.CombatEffects);
        Assert.False(RenderFrameAdapter.FromSnapshot(snapshot with
        { FrameIndex = 20, Events = Array.Empty<CombatEvent>() }, first).Player1.ParryGuard);
    }

    [Fact]
    public void BurstAtCoreRootIsCenteredOnTorso()
    {
        var snapshot = Snapshot(1, Event(1, CombatEventType.Burst) with
        { Position = new(-1500, 0), TargetId = null });
        var effect = Assert.Single(RenderFrameAdapter.FromSnapshot(snapshot).CombatEffects!);
        Assert.Equal(-1.5, effect.X, 8);
        Assert.Equal(1.0, effect.Y, 8);
    }

    [Fact]
    public void BurstWithoutPositionUsesActorVisualAnchor()
    {
        var snapshot = Snapshot(1, Event(1, CombatEventType.Burst) with
        { ActorId = PlayerId.Player2, Position = null });
        var effect = Assert.Single(RenderFrameAdapter.FromSnapshot(snapshot).CombatEffects!);
        Assert.Equal(2.0, effect.X, 8);
        Assert.Equal(2.5, effect.Y, 8);
    }

    [Fact]
    public void IdenticalProjectionsHaveValueEqualityAndEmptyFramesNeedNoCollection()
    {
        var source = Snapshot(10, Event(10, CombatEventType.Hit), Event(10, CombatEventType.Parry));
        var a = RenderFrameAdapter.FromSnapshot(source);
        var b = RenderFrameAdapter.FromSnapshot(source);
        Assert.NotSame(a.CombatEffects, b.CombatEffects);
        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.Equal(RenderFrameAdapter.FromSnapshot(Snapshot(11), a), RenderFrameAdapter.FromSnapshot(Snapshot(11), b));
        Assert.Null(RenderFrameAdapter.FromSnapshot(Snapshot(0)).CombatEffects);
    }
}
