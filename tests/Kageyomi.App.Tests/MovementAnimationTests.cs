using Avalonia;
using Xunit;
using Kageyomi.Core;
using Kageyomi.Rendering.Animation;
using Kageyomi.Rendering.Models;

namespace Kageyomi.App.Tests;

public sealed class MovementAnimationTests
{
    private static readonly DefaultActionCatalog Catalog = new();
    private static readonly SkeletonPose Idle = FighterPoses.Get(FighterPoseKind.Idle);

    private static RenderFighter Resolve(FighterSnapshot fighter, int frame = 0, RenderFighter? previous = null) =>
        FighterAnimationResolver.Resolve(fighter, previous, frame);

    private static SkeletonPose Pose(RenderFighter fighter) => FighterAnimationResolver.ResolvePose(in fighter);

    private static FighterSnapshot Source(string? action, FighterAnimationState state, int completed,
        bool grounded, int direction = 0, int vertical = 0, FacingDirection facing = FacingDirection.Right) => new()
    {
        Id = PlayerId.Player1, Grounded = grounded, Facing = facing,
        AnimationState = state, CurrentActionId = action, MoveFrame = completed, StateFrame = completed,
        Position = new IntVector2(1234, grounded ? 0 : 1500),
        FrameDisplacement = new IntVector2(direction * 150, vertical),
        Velocity = new IntVector2(direction * 150, vertical)
    };

    [Fact]
    public void IdleBreathesWithoutMovingFeetOrRestartingAtWaitBoundary()
    {
        var start = Source(null, FighterAnimationState.Idle, 0, true);
        var atStart = Pose(Resolve(start));
        Assert.Equal(Idle, atStart);
        var waiting = start with { CurrentActionId = "wait", MoveFrame = 2, StateFrame = 2 };
        var pose = Pose(Resolve(waiting, 48));
        Assert.True(pose.Hip.Y < Idle.Hip.Y - .015);
        Assert.NotEqual(Idle, pose);
        AssertPoint(Idle.FrontFoot, pose.FrontFoot);
        AssertPoint(Idle.RearFoot, pose.RearFoot);
        // Один и тот же общий кадр, независимо от перезапуска Wait.
        Assert.Equal(pose, Pose(Resolve(waiting with { MoveFrame = 0, StateFrame = 0 }, 48)));
        Assert.Equal(pose, Pose(Resolve(start, 48)));
        Assert.Equal(Idle, Pose(Resolve(start, 96)));
    }

    [Fact]
    public void RealWaitWindowsPreserveIdleCycleAndDoNotChangePosition()
    {
        var engine = new SimulationEngine();
        var state = engine.CreateInitialState();
        var frames = new List<FrameSnapshot> { engine.CreateSnapshot(state) };
        for (int i = 0; i < 10; i++)
        {
            var turn = engine.ApplyChoicesAndSimulate(state,
            [new(PlayerId.Player1, DecisionChoice.StartMove("wait")),
             new(PlayerId.Player2, DecisionChoice.StartMove("wait"))]);
            frames.AddRange(turn.FrameSnapshots);
            state = turn.State;
        }
        var timeline = RenderFrameTimeline.Build(frames);
        Assert.Equal(61, timeline.Count);
        var first = timeline.GetFrame(0).Player1;
        for (int i = 1; i <= 60; i++)
        {
            var f = timeline.GetFrame(i).Player1;
            Assert.Equal(first.X, f.X);
            Assert.Equal(first.Y, f.Y);
            Assert.Equal(FighterPoseKind.Idle, f.Pose);
            AssertPoint(Idle.FrontFoot, Pose(f).FrontFoot);
            AssertPoint(Idle.RearFoot, Pose(f).RearFoot);
        }
        Assert.NotEqual(Pose(first), Pose(timeline.GetFrame(48).Player1));
    }

    [Theory]
    [InlineData("dash", FighterAnimationState.Dash, true)]
    [InlineData("jump", FighterAnimationState.Jump, false)]
    [InlineData("air_dash", FighterAnimationState.AirDash, false)]
    public void EveryMovementFrameKeepsCoreAnchorAndAnatomicalLengths(string id,
        FighterAnimationState animation, bool grounded)
    {
        var action = Catalog.GetById(id)!;
        foreach (var facing in new[] { FacingDirection.Right, FacingDirection.Left })
        foreach (int dir in new[] { -1, 0, 1 })
        for (int i = 0; i <= action.TotalFrames; i++)
        {
            var snapshot = Source(id, animation, i, grounded, dir, grounded ? 0 : 140, facing);
            var render = Resolve(snapshot, i);
            Assert.Equal(snapshot.Position.X / 1000.0, render.X, 8);
            Assert.Equal(snapshot.Position.Y / 1000.0, render.Y, 8);
            Assert.Equal((int)facing, render.Facing);
            Assert.Null(render.StepPose);
            Assert.NotNull(render.ResolvedPose);
            var pose = Pose(render);
            Assert.Equal(0, Math.Min(pose.FrontFoot.Y, pose.RearFoot.Y), 8);
            AssertLengths(pose);
            Assert.Equal(render, Resolve(snapshot, i));
        }
    }

    [Fact]
    public void DashDirectionsLeanOppositelyAndMirrorAcrossPlayers()
    {
        var a = Catalog.GetById("dash")!;
        int driveFrame = a.StartupFrames + Math.Max(1, (int)Math.Round(a.ActiveFrames * .42));
        var forward = Source("dash", FighterAnimationState.Dash, driveFrame, true, 1);
        var backward = forward with { Velocity = new IntVector2(-150, 0), FrameDisplacement = new IntVector2(-150, 0) };
        var p = Pose(Resolve(forward));
        var q = Pose(Resolve(backward));
        Assert.True(p.Shoulder.X > p.Hip.X + .1);
        Assert.True(q.Shoulder.X < q.Hip.X - .1);
        Assert.True(Math.Max(p.FrontFoot.Y, p.RearFoot.Y) > .05);
        Assert.True(Math.Max(q.FrontFoot.Y, q.RearFoot.Y) > .05);
        Assert.Equal(p, Pose(Resolve(backward with { Facing = FacingDirection.Left })));
    }

    [Fact]
    public void DashDirectionPersistsDuringStationaryRecoveryButNotIntoNewAction()
    {
        var a = Catalog.GetById("dash")!;
        int boundary = a.StartupFrames + a.ActiveFrames;
        var source = Source("dash", FighterAnimationState.Dash, boundary, true, -1);
        var previous = Resolve(source);
        var stopped = source with { MoveFrame = boundary + 1, FrameDisplacement = IntVector2.Zero, Velocity = IntVector2.Zero };
        var render = Resolve(stopped, previous: previous);
        Assert.Equal(-1, render.MovementContext!.Value.WorldDirection);
        var newAction = Resolve(stopped with { MoveFrame = 1 }, previous: previous);
        Assert.Equal(0, newAction.MovementContext!.Value.WorldDirection);
        Assert.Null(Resolve(stopped with { AnimationState = FighterAnimationState.Hitstun }, previous: previous).MovementContext);
    }

    [Fact]
    public void JumpPreparationKeepsFeetPlantedAndLandingRespectsGrounded()
    {
        var a = Catalog.GetById("jump")!;
        for (int i = 0; i <= a.StartupFrames; i++)
        {
            var pose = Pose(Resolve(Source("jump", FighterAnimationState.Jump, i, true)));
            AssertPoint(Idle.FrontFoot, pose.FrontFoot);
            AssertPoint(Idle.RearFoot, pose.RearFoot);
        }
        var ready = Pose(Resolve(Source("jump", FighterAnimationState.Jump, a.StartupFrames, true)));
        Assert.True(ready.Hip.Y < Idle.Hip.Y - .1);
        var up = Source("jump", FighterAnimationState.Jump, a.StartupFrames + 1, false, 1, 300);
        var down = up with { Velocity = new IntVector2(150, -300) };
        Assert.NotEqual(Pose(Resolve(up)), Pose(Resolve(down)));
        var late = up with { MoveFrame = a.TotalFrames - 1 };
        Assert.Equal(Pose(Resolve(up)), Pose(Resolve(late)));
        var landed = Source("jump", FighterAnimationState.Jump, a.TotalFrames, true);
        Assert.Equal(Idle, Pose(Resolve(landed)));
    }

    [Theory]
    [InlineData(MoveIntensity.Low)]
    [InlineData(MoveIntensity.High)]
    public void RealJumpStaysAirborneAfterClipAndReturnsToIdleOnLanding(MoveIntensity height)
    {
        var engine = new SimulationEngine();
        var state = engine.CreateInitialState();
        var frames = new List<FrameSnapshot> { engine.CreateSnapshot(state) };
        var jump = DecisionChoice.StartMove("jump", MoveDirection.Neutral, height);
        var wait = DecisionChoice.StartMove("wait");
        var choice = jump;
        do
        {
            var turn = engine.ApplyChoicesAndSimulate(state,
                [new(PlayerId.Player1, choice), new(PlayerId.Player2, choice)]);
            frames.AddRange(turn.FrameSnapshots);
            state = turn.State;
            choice = wait;
            Assert.True(state.FrameIndex < 2 * SimulationConstants.FramesPerSecond);
        } while (!state.Player1.Grounded);

        int end = Catalog.GetById("jump")!.TotalFrames;
        Assert.False(frames[end].Player1.Grounded);
        var timeline = RenderFrameTimeline.Build(frames);
        var landing = frames.First(f => f.FrameIndex > end && f.Player1.Grounded);
        for (int i = end; i < landing.FrameIndex; i++)
        {
            var airborne = timeline.GetFrame(i).Player1;
            Assert.Equal(FighterPoseKind.Jump, airborne.Pose);
            Assert.True(airborne.Y > timeline.GetFrame(i).WorldFloorY);
        }
        var landed = timeline.GetFrame(landing.FrameIndex).Player1;
        Assert.Equal(FighterPoseKind.Idle, landed.Pose);
        AssertPoint(Idle.FrontFoot, Pose(landed).FrontFoot);
        AssertPoint(Idle.RearFoot, Pose(landed).RearFoot);
    }

    [Fact]
    public void AirDashReturnsToAirbornePoseAndWaitInAirDoesNotStandOnGround()
    {
        var a = Catalog.GetById("air_dash")!;
        var rush = Source("air_dash", FighterAnimationState.AirDash, a.StartupFrames + a.ActiveFrames, false, 1);
        var air = rush with { CurrentActionId = null, MoveFrame = 0, AnimationState = FighterAnimationState.Jump };
        var airPose = Pose(Resolve(air));
        var rushPose = Pose(Resolve(rush));
        Assert.True(rushPose.Shoulder.X - rushPose.Hip.X > airPose.Shoulder.X - airPose.Hip.X + .25);
        Assert.Equal(airPose, Pose(Resolve(rush with { MoveFrame = a.TotalFrames })));
        var wait = air with { CurrentActionId = "wait", AnimationState = FighterAnimationState.Idle };
        Assert.Equal(FighterPoseKind.Jump, Resolve(wait).Pose);
        Assert.Equal(airPose, Pose(Resolve(wait)));
    }

    [Theory]
    [InlineData(FighterAnimationState.Hitstun)]
    [InlineData(FighterAnimationState.Knockdown)]
    [InlineData(FighterAnimationState.AttackActive)]
    [InlineData(FighterAnimationState.HighBlock)]
    public void ReactionOrAttackNeverUsesOldMovementClip(FighterAnimationState state)
    {
        var source = Source("dash", state, 4, true, 1);
        var render = Resolve(source, 12);
        if (state is FighterAnimationState.Hitstun or FighterAnimationState.Knockdown)
        {
            Assert.NotNull(render.ResolvedPose);
            Assert.Equal(FighterPoseKind.Hitstun, render.Pose);
        }
        else Assert.Null(render.ResolvedPose);
        Assert.Null(render.MovementContext);
        Assert.Null(render.StepPose);
    }

    [Fact]
    public void MovementTimelineMatchesSequentialProjectionDuringRandomSeek()
    {
        var action = Catalog.GetById("dash")!;
        var snapshots = new List<FrameSnapshot>();
        for (int i = 0; i <= action.TotalFrames; i++)
        {
            var player = Source("dash", FighterAnimationState.Dash, i, true,
                i > action.StartupFrames && i <= action.StartupFrames + action.ActiveFrames ? -1 : 0);
            snapshots.Add(new FrameSnapshot { FrameIndex = i, TurnIndex = i / 6 + 1,
                Player1 = player, Player2 = Source("wait", FighterAnimationState.Idle, i % 6, true) });
        }
        var timeline = RenderFrameTimeline.Build(snapshots);
        RenderFrame? previous = null;
        var live = snapshots.Select(s => { var f = RenderFrameAdapter.FromSnapshot(s, previous); previous = f; return f; }).ToArray();
        for (int i = live.Length - 1; i >= 0; i--) Assert.Equal(live[i], timeline.GetFrame(i));
        int split = action.StartupFrames + action.ActiveFrames;
        var segment = RenderFrameTimeline.Build(snapshots.Skip(split), timeline.GetFrame(split - 1));
        for (int i = split; i < live.Length; i++) Assert.Equal(live[i], segment.GetFrame(i));
    }

    private static void AssertPoint(Point expected, Point actual)
    {
        Assert.Equal(expected.X, actual.X, 7);
        Assert.Equal(expected.Y, actual.Y, 7);
    }

    private static void AssertLengths(SkeletonPose p)
    {
        static double Length(Point a, Point b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));
        Assert.Equal(FighterSkeleton.SpineLength, Length(p.Hip, p.Shoulder), 8);
        Assert.Equal(FighterSkeleton.NeckLength, Length(p.Shoulder, p.Neck), 8);
        Assert.Equal(FighterSkeleton.HeadOffset, Length(p.Neck, p.Head), 8);
        Assert.Equal(FighterSkeleton.UpperArmLength, Length(p.Shoulder, p.FrontElbow), 8);
        Assert.Equal(FighterSkeleton.UpperArmLength, Length(p.Shoulder, p.RearElbow), 8);
        Assert.Equal(FighterSkeleton.ForearmLength, Length(p.FrontElbow, p.FrontHand), 8);
        Assert.Equal(FighterSkeleton.ForearmLength, Length(p.RearElbow, p.RearHand), 8);
        Assert.Equal(FighterSkeleton.ThighLength, Length(p.Hip, p.FrontKnee), 8);
        Assert.Equal(FighterSkeleton.ThighLength, Length(p.Hip, p.RearKnee), 8);
        Assert.Equal(FighterSkeleton.ShinLength, Length(p.FrontKnee, p.FrontFoot), 8);
        Assert.Equal(FighterSkeleton.ShinLength, Length(p.RearKnee, p.RearFoot), 8);
    }
}
