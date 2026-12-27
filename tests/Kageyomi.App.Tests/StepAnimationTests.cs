using Avalonia;
using Xunit;
using Kageyomi.Core;
using Kageyomi.Rendering.Animation;
using Kageyomi.Rendering.Controls;
using Kageyomi.Rendering.Models;

namespace Kageyomi.App.Tests;

[Collection(AvaloniaUiTestCollection.Name)]
public sealed class StepAnimationTests
{
    private static readonly SkeletonPose Idle = FighterPoses.Get(FighterPoseKind.Idle);

    private static List<FrameSnapshot> SimulateStep(MoveDirection direction, MoveIntensity intensity,
        bool wall = false, int wallDistance = 0, bool secondPlayer = false)
    {
        var engine = new SimulationEngine();
        var state = engine.CreateInitialState();
        if (wall)
            state.Player1.Position = new IntVector2(state.Arena.LeftBound +
                SimulationConstants.FighterPushboxHalfWidth + wallDistance, state.Arena.FloorY);

        var result = new List<FrameSnapshot> { engine.CreateSnapshot(state) };
        PlayerId moving = secondPlayer ? PlayerId.Player2 : PlayerId.Player1;
        var turn = engine.ApplyChoicesAndSimulate(state,
        [
            new(PlayerId.Player1, moving == PlayerId.Player1
                ? DecisionChoice.StartMove("step", direction, intensity) : DecisionChoice.StartMove("wait")),
            new(PlayerId.Player2, moving == PlayerId.Player2
                ? DecisionChoice.StartMove("step", direction, intensity) : DecisionChoice.StartMove("wait"))
        ]);
        result.AddRange(turn.FrameSnapshots);
        Assert.Equal(6, turn.State.FrameIndex);
        Assert.Single(turn.State.PendingDecisionWindow!.Prompts);
        var waiting = secondPlayer ? PlayerId.Player1 : PlayerId.Player2;
        Assert.True(turn.State.PendingDecisionWindow.RequiresPlayer(waiting));
        var next = engine.ApplyChoicesAndSimulate(turn.State,
            [new(waiting, DecisionChoice.StartMove("wait"))]);
        result.AddRange(next.FrameSnapshots);
        Assert.Equal(10, next.State.FrameIndex);
        return result;
    }

    private static List<RenderFrame> Project(IEnumerable<FrameSnapshot> snapshots)
    {
        var result = new List<RenderFrame>();
        RenderFrame? previous = null;
        foreach (var snapshot in snapshots)
        {
            var frame = RenderFrameAdapter.FromSnapshot(snapshot, previous);
            result.Add(frame);
            previous = frame;
        }
        return result;
    }

    private static Point Foot(RenderFighter fighter, bool front)
    {
        var local = fighter.StepPose is { } step
            ? (front ? step.FrontFoot : step.RearFoot)
            : (front ? Idle.FrontFoot : Idle.RearFoot);
        return new Point(fighter.X + fighter.Facing * local.X, fighter.Y + local.Y);
    }

    [Theory]
    [InlineData(MoveDirection.Forward, MoveIntensity.Low, false)]
    [InlineData(MoveDirection.Forward, MoveIntensity.Medium, false)]
    [InlineData(MoveDirection.Forward, MoveIntensity.High, false)]
    [InlineData(MoveDirection.Backward, MoveIntensity.Low, false)]
    [InlineData(MoveDirection.Backward, MoveIntensity.High, false)]
    [InlineData(MoveDirection.Forward, MoveIntensity.High, true)]
    [InlineData(MoveDirection.Backward, MoveIntensity.High, true)]
    public void FreeStepPlantsSupportFootAndReturnsToIdle(MoveDirection direction,
        MoveIntensity intensity, bool secondPlayer)
    {
        var snapshots = SimulateStep(direction, intensity, secondPlayer: secondPlayer);
        var frames = Project(snapshots);
        RenderFighter Get(int index) => secondPlayer ? frames[index].Player2 : frames[index].Player1;
        bool firstSupportFront = direction == MoveDirection.Forward;
        Assert.Null(Get(0).StepPose);
        for (int i = 1; i <= 8; i++)
        {
            var fighter = Get(i);
            var previous = Get(i - 1);
            Assert.Equal(FighterPoseKind.Move, fighter.Pose);
            Assert.NotNull(fighter.StepPose);
            var step = fighter.StepPose!.Value;
            bool supportFront = i <= 4 ? firstSupportFront : !firstSupportFront;
            Assert.Equal(Foot(previous, supportFront).X, Foot(fighter, supportFront).X, 7);
            Assert.Equal(fighter.Y, Foot(fighter, supportFront).Y, 7);
            var skeleton = StepAnimation.ToSkeleton(in step);
            Assert.Equal(step.FrontFoot.X, skeleton.FrontFoot.X, 7);
            Assert.Equal(step.FrontFoot.Y, skeleton.FrontFoot.Y, 7);
            Assert.Equal(step.RearFoot.X, skeleton.RearFoot.X, 7);
            Assert.Equal(step.RearFoot.Y, skeleton.RearFoot.Y, 7);
            var source = secondPlayer ? snapshots[i].Player2 : snapshots[i].Player1;
            Assert.Equal(source.Position.X / 1000.0, fighter.X, 8);
            if (i is 2 or 6)
                Assert.True(Foot(fighter, !supportFront).Y > fighter.Y + 0.1);
        }
        Assert.Null(Get(9).StepPose);
        Assert.Null(Get(10).StepPose);
        Assert.Equal(FighterPoseKind.Idle, Get(10).Pose);
        Assert.Equal(Foot(Get(8), true).X, Foot(Get(10), true).X, 7);
        Assert.Equal(Foot(Get(8), false).X, Foot(Get(10), false).X, 7);
    }

    [Fact]
    public void StepAgainstWallDoesNotWalkInPlace()
    {
        var snapshots = SimulateStep(MoveDirection.Backward, MoveIntensity.High, wall: true);
        var frames = Project(snapshots);
        Assert.All(frames, f =>
        {
            Assert.Equal(frames[0].Player1.X, f.Player1.X);
            Assert.Null(f.Player1.StepPose);
            Assert.Equal(FighterPoseKind.Idle, f.Player1.Pose);
            Assert.Null(f.Player2.StepPose);
        });
    }

    [Fact]
    public void PartialWallClampUsesActualPositionAndSettles()
    {
        var snapshots = SimulateStep(MoveDirection.Backward, MoveIntensity.High, wall: true, wallDistance: 500);
        var frames = Project(snapshots);
        Assert.NotNull(frames[1].Player1.StepPose);
        Assert.Equal(frames[0].Player1.X - .5, frames[^1].Player1.X, 7);
        Assert.Equal(frames[4].Player1.X, frames[^1].Player1.X, 7);
        Assert.Null(frames[^1].Player1.StepPose);
        Assert.All(frames, frame =>
        {
            Assert.True(Foot(frame.Player1, true).Y >= frame.Player1.Y - 1e-8);
            Assert.True(Foot(frame.Player1, false).Y >= frame.Player1.Y - 1e-8);
        });
    }

    [Fact]
    public void SameSequenceProducesExactlySamePosesAndSurvivesDecisionBoundary()
    {
        var snapshots = SimulateStep(MoveDirection.Forward, MoveIntensity.Medium);
        var first = Project(snapshots);
        var second = Project(snapshots);
        Assert.Equal(first.ToArray(), second.ToArray());
        Assert.NotNull(first[6].Player1.StepPose);
        Assert.NotNull(first[7].Player1.StepPose);
        // Вторая половина шага пересекает границу окна решений: та же опора.
        Assert.Equal(Foot(first[6].Player1, false).X, Foot(first[7].Player1, false).X, 7);
        Assert.All(first, frame => Assert.Null(frame.Player2.StepPose));
    }

    [Fact]
    public void SceneUsesConsecutiveProjectionAndResetDoesNotKeepOldPose()
    {
        var snapshots = SimulateStep(MoveDirection.Forward, MoveIntensity.Medium);
        var expected = Project(snapshots);
        var scene = new BattleSceneControl();
        for (int i = 0; i <= 6; i++)
        {
            scene.Snapshot = snapshots[i];
            Assert.Equal(expected[i], scene.Frame);
        }
        var paused = scene.Frame;
        scene.Measure(new Size(900, 400));
        scene.Arrange(new Rect(0, 0, 900, 400));
        scene.ResetCamera();
        Assert.Equal(paused, scene.Frame);
        scene.Snapshot = snapshots[7];
        Assert.Equal(expected[7], scene.Frame);
        scene.Snapshot = snapshots[0];
        Assert.Null(scene.Frame.Player1.StepPose);
        scene.Snapshot = snapshots[1];
        Assert.Equal(expected[1], scene.Frame);
    }

    [Fact]
    public void WaitWithPassiveDisplacementIsNotClassifiedAsWalking()
    {
        var engine = new SimulationEngine();
        var snapshot = engine.CreateSnapshot(engine.CreateInitialState());
        var next = snapshot with
        {
            FrameIndex = 1,
            Player1 = snapshot.Player1 with
            {
                Position = snapshot.Player1.Position + new IntVector2(-30, 0),
                FrameDisplacement = new IntVector2(-30, 0),
                CurrentActionId = "wait",
                MoveFrame = 1,
                AnimationState = FighterAnimationState.Idle
            }
        };
        var frame = RenderFrameAdapter.FromSnapshot(next, RenderFrameAdapter.FromSnapshot(snapshot));
        Assert.Null(frame.Player1.StepPose);
        Assert.Equal(FighterPoseKind.Idle, frame.Player1.Pose);
        Assert.Equal(next.Player1.Position.X / 1000.0, frame.Player1.X);
    }
}
