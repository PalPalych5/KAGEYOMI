using Avalonia;
using Xunit;
using Kageyomi.Core;
using Kageyomi.Rendering.Animation;
using Kageyomi.Rendering.Models;

namespace Kageyomi.App.Tests;

public sealed class DefenseAnimationTests
{
    private static readonly DefaultActionCatalog Catalog = new();
    private static readonly SkeletonPose Idle = FighterPoses.Get(FighterPoseKind.Idle);

    private static FighterSnapshot Source(string id, int frame, int direction = 0)
    {
        var action = Catalog.GetById(id)!;
        bool ground = id != "air_block";
        return new FighterSnapshot
        {
            Id = PlayerId.Player1, Grounded = ground, Facing = FacingDirection.Right,
            Position = new IntVector2(1234, ground ? 0 : 1800),
            Velocity = new IntVector2(direction * 100, 0),
            FrameDisplacement = new IntVector2(direction * 100, 0),
            CurrentActionId = id, MoveFrame = frame, StateFrame = frame,
            MovePhase = frame < action.StartupFrames ? MovePhase.Startup :
                frame < action.StartupFrames + action.ActiveFrames ? MovePhase.Active :
                frame < action.TotalFrames ? MovePhase.Recovery : MovePhase.None,
            AnimationState = action.AnimationState
        };
    }

    private static RenderFighter Resolve(FighterSnapshot source, RenderFighter? previous = null,
        int frame = 48) => FighterAnimationResolver.Resolve(source, previous, frame);

    private static SkeletonPose Pose(RenderFighter render) => FighterAnimationResolver.ResolvePose(in render);

    [Theory]
    [InlineData("high_block")]
    [InlineData("low_block")]
    [InlineData("air_block")]
    [InlineData("dodge")]
    public void EveryDefenseFramePreservesRootAndBoneLengthsAndMirrors(string id)
    {
        var action = Catalog.GetById(id)!;
        RenderFighter? previous = null;
        for (int i = 0; i <= action.TotalFrames; i++)
        {
            var source = Source(id, i, id == "dodge" ? 1 : 0);
            var left = source with { Facing = FacingDirection.Left,
                Velocity = new IntVector2(-source.Velocity.X, source.Velocity.Y),
                FrameDisplacement = new IntVector2(-source.FrameDisplacement.X, source.FrameDisplacement.Y) };
            var a = Resolve(source, previous);
            var b = Resolve(left);
            Assert.Equal(FighterPoseKind.Block, a.Pose);
            Assert.NotNull(a.ResolvedPose);
            Assert.Null(a.StepPose);
            Assert.Equal(source.Position.X / 1000.0, a.X, 8);
            Assert.Equal(source.Position.Y / 1000.0, a.Y, 8);
            Assert.Equal(1, a.Facing);
            Assert.Equal(-1, b.Facing);
            var pose = Pose(a);
            Assert.Equal(pose, Pose(b));
            CheckLengths(pose);
            Assert.Equal(0, Math.Min(pose.FrontFoot.Y, pose.RearFoot.Y), 8);
            if (source.Grounded)
            {
                CheckPoint(Idle.FrontFoot, pose.FrontFoot);
                CheckPoint(Idle.RearFoot, pose.RearFoot);
            }
            previous = a;
        }
        var end = Source(id, action.TotalFrames, id == "dodge" ? 1 : 0);
        var rest = end with { CurrentActionId = null, MoveFrame = 0, MovePhase = MovePhase.None,
            AnimationState = end.Grounded ? FighterAnimationState.Idle : FighterAnimationState.Jump };
        Assert.Equal(Pose(Resolve(rest)), Pose(Resolve(end)));
    }

    [Theory]
    [InlineData("high_block")]
    [InlineData("low_block")]
    [InlineData("air_block")]
    public void ZeroStartupGuardIsImmediateAndHoldsThroughLastActiveFrame(string id)
    {
        var a = Catalog.GetById(id)!;
        Assert.Equal(0, a.StartupFrames);
        var initial = Pose(Resolve(Source(id, 0)));
        Assert.Equal(initial, Pose(Resolve(Source(id, 1))));
        Assert.Equal(initial, Pose(Resolve(Source(id, a.ActiveFrames))));
        Assert.NotEqual(initial, Pose(Resolve(Source(id, a.ActiveFrames + 1))));
    }

    [Fact]
    public void ThreeGuardsHaveDistinctAndReadablePoses()
    {
        var high = Pose(Resolve(Source("high_block", 1)));
        var low = Pose(Resolve(Source("low_block", 1)));
        var air = Pose(Resolve(Source("air_block", 1)));
        Assert.NotEqual(high, low);
        Assert.NotEqual(high, air);
        Assert.NotEqual(low, air);
        Assert.True(high.FrontHand.Y > high.Shoulder.Y);
        Assert.True(low.FrontHand.Y < low.Shoulder.Y);
        Assert.True(high.Hip.Y - low.Hip.Y > .2);
    }

    [Fact]
    public void DodgeLeansWithDirectionAndKeepsDirectionWhenDisplacementStops()
    {
        int peak = Catalog.GetById("dodge")!.StartupFrames + 3;
        var forward = Resolve(Source("dodge", peak, 1));
        var backward = Resolve(Source("dodge", peak, -1));
        var neutral = Resolve(Source("dodge", peak));
        Assert.True(Pose(forward).Shoulder.X > Pose(forward).Hip.X + .2);
        Assert.True(Pose(backward).Shoulder.X < Pose(backward).Hip.X - .2);
        Assert.Equal(Pose(neutral).Hip.X, Pose(neutral).Shoulder.X, 8);
        var stopped = Resolve(Source("dodge", peak + 1), backward);
        Assert.Equal(-1, stopped.MovementContext!.Value.WorldDirection);
        Assert.Equal(Pose(Resolve(Source("dodge", peak + 1, -1))), Pose(stopped));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BurstStartsImmediatelyWithoutActionIdAndDoesNotChangeRoot(bool grounded)
    {
        var source = new FighterSnapshot { Grounded = grounded, Facing = FacingDirection.Right,
            Position = new IntVector2(700, grounded ? 0 : 1200),
            AnimationState = FighterAnimationState.Burst, StateFrame = 0 };
        var render = Resolve(source);
        var pose = Pose(render);
        Assert.NotNull(render.ResolvedPose);
        Assert.Null(render.StepPose);
        Assert.Null(render.MovementContext);
        Assert.True(pose.FrontHand.X > pose.Shoulder.X + .6);
        Assert.True(pose.RearHand.X < pose.Shoulder.X - .6);
        Assert.Equal(source.Position.X / 1000.0, render.X, 8);
        Assert.Equal(source.Position.Y / 1000.0, render.Y, 8);
        CheckLengths(pose);
        Assert.Equal(pose, Pose(Resolve(source with { CurrentActionId = "quick_strike", MoveFrame = 5 })));
        Assert.Equal(pose, Pose(Resolve(source with { Facing = FacingDirection.Left })));
        var late = Resolve(source with { StateFrame = 20 });
        var rest = Resolve(source with { AnimationState = grounded ? FighterAnimationState.Idle : FighterAnimationState.Jump });
        Assert.NotEqual(pose, Pose(late));
        Assert.Equal(Pose(rest), Pose(late));
    }

    [Theory]
    [InlineData(FighterAnimationState.Hitstun)]
    [InlineData(FighterAnimationState.Blockstun)]
    [InlineData(FighterAnimationState.Knockdown)]
    [InlineData(FighterAnimationState.Defeat)]
    public void ReactionInterruptsDefense(FighterAnimationState state)
    {
        var source = Source("high_block", 3) with { AnimationState = state };
        Assert.False(DefenseAnimation.TrySample(source, FighterAnimationClock.GetTime(source),
            null, 48, out _, out _));
    }

    [Fact]
    public void StaleActionIdCannotStartDifferentGuard()
    {
        var source = Source("dodge", 3) with { AnimationState = FighterAnimationState.HighBlock };
        Assert.False(DefenseAnimation.TrySample(source, FighterAnimationClock.GetTime(source),
            null, 48, out _, out _));
    }

    [Fact]
    public void GuardAndDodgeSequenceCanBeSoughtWithoutChangingVisualPose()
    {
        var snapshots = new List<FrameSnapshot>();
        var initial = Source("high_block", 0);
        for (int i = 0; i < 10; i++)
            snapshots.Add(new FrameSnapshot { FrameIndex = i, Player1 = Source("high_block", i), Player2 = initial });
        int length = Catalog.GetById("dodge")!.TotalFrames;
        for (int i = 0; i < length; i++)
            snapshots.Add(new FrameSnapshot { FrameIndex = snapshots.Count,
                Player1 = Source("dodge", i, i < 4 ? -1 : 0), Player2 = initial });
        snapshots.Add(new FrameSnapshot { FrameIndex = snapshots.Count,
            Player1 = initial with { AnimationState = FighterAnimationState.Burst, CurrentActionId = null }, Player2 = initial });
        var timeline = RenderFrameTimeline.Build(snapshots);
        RenderFrame? previous = null;
        var expected = new List<RenderFrame>();
        foreach (var snapshot in snapshots)
        {
            var frame = RenderFrameAdapter.FromSnapshot(snapshot, previous);
            expected.Add(frame);
            previous = frame;
        }
        for (int i = expected.Count - 1; i >= 0; i--)
            Assert.Equal(expected[i], timeline.GetFrame(i));
    }

    private static void CheckPoint(Point expected, Point actual)
    {
        Assert.Equal(expected.X, actual.X, 8);
        Assert.Equal(expected.Y, actual.Y, 8);
    }

    private static void CheckLengths(SkeletonPose p)
    {
        void Bone(Point a, Point b, double length)
        {
            double dx = a.X - b.X, dy = a.Y - b.Y;
            Assert.Equal(length, Math.Sqrt(dx * dx + dy * dy), 8);
        }
        Bone(p.Hip, p.Shoulder, FighterSkeleton.SpineLength);
        Bone(p.Shoulder, p.Neck, FighterSkeleton.NeckLength);
        Bone(p.Neck, p.Head, FighterSkeleton.HeadOffset);
        Bone(p.Shoulder, p.FrontElbow, FighterSkeleton.UpperArmLength);
        Bone(p.FrontElbow, p.FrontHand, FighterSkeleton.ForearmLength);
        Bone(p.Shoulder, p.RearElbow, FighterSkeleton.UpperArmLength);
        Bone(p.RearElbow, p.RearHand, FighterSkeleton.ForearmLength);
        Bone(p.Hip, p.FrontKnee, FighterSkeleton.ThighLength);
        Bone(p.FrontKnee, p.FrontFoot, FighterSkeleton.ShinLength);
        Bone(p.Hip, p.RearKnee, FighterSkeleton.ThighLength);
        Bone(p.RearKnee, p.RearFoot, FighterSkeleton.ShinLength);
    }
}
