using Avalonia;
using Xunit;
using Kageyomi.Core;
using Kageyomi.Rendering.Animation;
using Kageyomi.Rendering.Models;

namespace Kageyomi.App.Tests;

public sealed class ReactionAnimationTests
{
    private static readonly DefaultActionCatalog Catalog = new();
    private static FighterSnapshot Source(FighterAnimationState state, bool ground = true) => new()
    {
        Id = PlayerId.Player1, Facing = FacingDirection.Right, Grounded = ground,
        Position = new IntVector2(1200, ground ? 0 : 1600), Health = 75,
        MaxHealth = 100, AnimationState = state
    };
    private static RenderFighter Resolve(FighterSnapshot f, RenderFighter? previous = null) =>
        FighterAnimationResolver.Resolve(f, previous, 48);
    private static SkeletonPose Pose(RenderFighter f) => FighterAnimationResolver.ResolvePose(in f);
    private static FighterSnapshot Action(string id, int frame, int dir = 0)
    {
        var a = Catalog.GetById(id)!;
        return Source(a.AnimationState) with { CurrentActionId = id, MoveFrame = frame,
            StateFrame = frame, Velocity = new IntVector2(dir * 100, 0),
            FrameDisplacement = new IntVector2(dir * 100, 0) };
    }

    [Theory]
    [InlineData(FighterAnimationState.Hitstun)]
    [InlineData(FighterAnimationState.Blockstun)]
    [InlineData(FighterAnimationState.Knockdown)]
    [InlineData(FighterAnimationState.Victory)]
    [InlineData(FighterAnimationState.Defeat)]
    public void ReactionsOverrideStaleAttackAndPreserveRootAndMirror(FighterAnimationState state)
    {
        foreach (bool grounded in new[] { true, false })
        for (int i = 0; i <= 12; i++)
        {
            var f = Source(state, grounded) with { CurrentActionId = "quick_strike", MoveFrame = 5,
                StateFrame = i, FrameDisplacement = new IntVector2(-80, 0) };
            var a = Resolve(f);
            var b = Resolve(f with { Facing = FacingDirection.Left,
                FrameDisplacement = new IntVector2(80, 0) });
            Assert.NotNull(a.ResolvedPose);
            Assert.Equal(FighterPoseKind.Hitstun, a.Pose);
            Assert.Null(a.StepPose);
            Assert.Null(a.MovementContext);
            Assert.Equal(f.Position.X / 1000.0, a.X, 8);
            Assert.Equal(f.Position.Y / 1000.0, a.Y, 8);
            Assert.Equal(1, a.Facing);
            Assert.Equal(-1, b.Facing);
            Assert.Equal(Pose(a), Pose(b));
            CheckLengths(Pose(a));
        }
    }

    [Fact]
    public void HitLeansWithDisplacementAndSettlesWithoutEndingReaction()
    {
        var f = Source(FighterAnimationState.Hitstun);
        var back = Pose(Resolve(f with { FrameDisplacement = new IntVector2(-100, 0) }));
        var forward = Pose(Resolve(f with { FrameDisplacement = new IntVector2(100, 0) }));
        Assert.True(back.Shoulder.X < back.Hip.X);
        Assert.True(forward.Shoulder.X > forward.Hip.X);
        var late = Pose(Resolve(f with { StateFrame = 8 }));
        Assert.True(Math.Abs(late.Shoulder.X - late.Hip.X) < Math.Abs(back.Shoulder.X - back.Hip.X));
    }

    [Fact]
    public void BlockstunPreservesHighAndLowGuardDistinction()
    {
        var f = Source(FighterAnimationState.Blockstun);
        var high = Pose(Resolve(f with { CurrentActionId = "high_block" }));
        var low = Pose(Resolve(f with { CurrentActionId = "low_block" }));
        Assert.True(high.FrontHand.Y > high.Shoulder.Y);
        Assert.True(low.FrontHand.Y < low.Shoulder.Y);
        Assert.True(high.Hip.Y > low.Hip.Y + .15);
    }

    [Fact]
    public void KnockdownProgressesToStableLowPose()
    {
        var f = Source(FighterAnimationState.Knockdown);
        var start = Pose(Resolve(f));
        var end = Pose(Resolve(f with { StateFrame = 12 }));
        Assert.NotEqual(start, end);
        Assert.Equal(end, Pose(Resolve(f with { StateFrame = 50 })));
        Assert.True(Math.Abs(end.Shoulder.Y - end.Hip.Y) < .20);
        Assert.Equal(0, Lowest(end), 8);
    }

    [Fact]
    public void LandingAnimationDoesNotWaitForLongKnockdownTimer()
    {
        var airborne = Source(FighterAnimationState.Knockdown, ground: false) with
        {
            StateFrame = 8,
            KnockdownFrames = 24
        };
        var flying = Resolve(airborne);
        var landing = Source(FighterAnimationState.Knockdown) with
        {
            StateFrame = 9,
            KnockdownFrames = 23
        };
        var firstGround = Resolve(landing, flying);
        Assert.NotEqual(Pose(flying), Pose(firstGround));
        Assert.Equal(1, firstGround.KnockdownGroundedFrames);

        var current = firstGround;
        for (int i = 1; i < 6; i++)
            current = Resolve(landing with { StateFrame = 9 + i, KnockdownFrames = 23 - i }, current);
        Assert.Equal(6, current.KnockdownGroundedFrames);
        Assert.NotEqual(Pose(firstGround), Pose(current));
        Assert.True(Math.Abs(Pose(current).Shoulder.Y - Pose(current).Hip.Y) < .20);

        var held = Resolve(landing with { StateFrame = 15, KnockdownFrames = 17 }, current);
        Assert.Equal(Pose(current), Pose(held));
    }

    [Theory]
    [InlineData("getup", 0)]
    [InlineData("tech_roll", 1)]
    [InlineData("tech_roll", -1)]
    [InlineData("tech_roll", 0)]
    public void RecoveryClipsPreserveSkeletonAndReturnToRest(string id, int dir)
    {
        var a = Catalog.GetById(id)!;
        RenderFighter? previous = null;
        for (int i = 0; i <= a.TotalFrames; i++)
        {
            var f = Action(id, i, dir);
            var r = Resolve(f, previous);
            Assert.NotNull(r.ResolvedPose);
            Assert.Equal(f.Position.X / 1000.0, r.X, 8);
            Assert.Equal(0, r.Y, 8);
            CheckLengths(Pose(r));
            Assert.True(Lowest(Pose(r)) >= -1e-8);
            previous = r;
        }
        var rest = Pose(Resolve(Source(FighterAnimationState.Idle)));
        Assert.Equal(rest, Pose(previous!.Value));
    }

    [Fact]
    public void RollRotatesInOppositeDirectionsAndRetainsLastKnownDirection()
    {
        var a = Catalog.GetById("tech_roll")!;
        int middle = a.StartupFrames + (int)Math.Round(a.ActiveFrames * .35);
        var forward = Resolve(Action("tech_roll", middle, 1));
        var backward = Resolve(Action("tech_roll", middle, -1));
        Assert.NotEqual(Pose(forward), Pose(backward));
        var stopped = Resolve(Action("tech_roll", middle + 1), backward);
        Assert.Equal(-1, stopped.MovementContext!.Value.WorldDirection);
        Assert.Equal(Pose(Resolve(Action("tech_roll", middle + 1, -1))), Pose(stopped));
    }

    [Fact]
    public void TerminalOutcomeOverridesStaleStateWithoutMutatingSnapshot()
    {
        var p1 = Source(FighterAnimationState.Hitstun);
        var p2 = Source(FighterAnimationState.Knockdown) with { Id = PlayerId.Player2, Health = 0 };
        var s = new FrameSnapshot { FrameIndex = 48, MatchStatus = MatchStatus.Finished,
            Outcome = MatchOutcome.Knockout(PlayerId.Player1), Player1 = p1, Player2 = p2 };
        var r = RenderFrameAdapter.FromSnapshot(s);
        Assert.Equal(Pose(Resolve(p1 with { AnimationState = FighterAnimationState.Victory })), Pose(r.Player1));
        Assert.Equal(Pose(Resolve(p2 with { AnimationState = FighterAnimationState.Defeat })), Pose(r.Player2));
        Assert.Equal(FighterAnimationState.Hitstun, s.Player1.AnimationState);
        Assert.Equal(FighterAnimationState.Knockdown, s.Player2.AnimationState);
        var draw = RenderFrameAdapter.FromSnapshot(s with { Outcome = MatchOutcome.Draw() });
        Assert.Equal(Pose(Resolve(p1)), Pose(draw.Player1));
    }

    [Fact]
    public void TimeoutDefeatIsDifferentFromKnockout()
    {
        var f = Source(FighterAnimationState.Defeat);
        var lose = Pose(Resolve(f));
        var ko = Pose(Resolve(f with { Health = 0 }));
        Assert.True(lose.Head.Y > ko.Head.Y + .5);
    }

    [Fact]
    public void TimelineMatchesLiveProjectionOfReactionAndRecovery()
    {
        var frames = new List<FrameSnapshot>();
        void Add(FighterSnapshot f) => frames.Add(new FrameSnapshot { FrameIndex = frames.Count,
            Player1 = f, Player2 = Source(FighterAnimationState.Idle) with { Id = PlayerId.Player2 } });
        for (int i = 0; i < 7; i++) Add(Source(FighterAnimationState.Knockdown) with { StateFrame = i });
        for (int i = 0; i < Catalog.GetById("tech_roll")!.TotalFrames; i++) Add(Action("tech_roll", i, i < 4 ? -1 : 0));
        Add(Source(FighterAnimationState.Idle));
        var timeline = RenderFrameTimeline.Build(frames);
        RenderFrame? previous = null;
        var expected = new List<RenderFrame>();
        foreach (var s in frames) { var r = RenderFrameAdapter.FromSnapshot(s, previous); expected.Add(r); previous = r; }
        for (int i = expected.Count - 1; i >= 0; i--) Assert.Equal(expected[i], timeline.GetFrame(i));
    }

    private static double Lowest(SkeletonPose s) => new[] { s.Head.Y, s.Neck.Y, s.Hip.Y, s.Shoulder.Y,
        s.FrontElbow.Y, s.FrontHand.Y, s.RearElbow.Y, s.RearHand.Y, s.FrontKnee.Y,
        s.FrontFoot.Y, s.RearKnee.Y, s.RearFoot.Y }.Min();
    private static void CheckLengths(SkeletonPose s)
    {
        void Bone(Point a, Point b, double l) => Assert.Equal(l, Math.Sqrt(Math.Pow(a.X-b.X,2)+Math.Pow(a.Y-b.Y,2)), 8);
        Bone(s.Hip,s.Shoulder,FighterSkeleton.SpineLength);
        Bone(s.Shoulder,s.Neck,FighterSkeleton.NeckLength);
        Bone(s.Neck,s.Head,FighterSkeleton.HeadOffset);
        Bone(s.Shoulder,s.FrontElbow,FighterSkeleton.UpperArmLength);
        Bone(s.FrontElbow,s.FrontHand,FighterSkeleton.ForearmLength);
        Bone(s.Shoulder,s.RearElbow,FighterSkeleton.UpperArmLength);
        Bone(s.RearElbow,s.RearHand,FighterSkeleton.ForearmLength);
        Bone(s.Hip,s.FrontKnee,FighterSkeleton.ThighLength);
        Bone(s.FrontKnee,s.FrontFoot,FighterSkeleton.ShinLength);
        Bone(s.Hip,s.RearKnee,FighterSkeleton.ThighLength);
        Bone(s.RearKnee,s.RearFoot,FighterSkeleton.ShinLength);
    }
}
