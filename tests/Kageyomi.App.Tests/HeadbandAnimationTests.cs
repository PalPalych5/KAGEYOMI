using Avalonia;
using Kageyomi.Core;
using Kageyomi.Rendering.Animation;
using Kageyomi.Rendering.Models;
using Kageyomi.Rendering.Renderers;
using Xunit;

namespace Kageyomi.App.Tests;

public sealed class HeadbandAnimationTests
{
    [Theory]
    [InlineData(-.43, -.12)]
    [InlineData(.52, .12)]
    [InlineData(0, .055)]
    public void FabricBendsWithoutMovingTheBandOrKnot(double bend, double flutter)
    {
        SkeletonPose pose = FighterPoses.Get(FighterPoseKind.Idle);
        var original = FighterSilhouette.CreateHeadbandContours(in pose);
        var motion = new HeadbandMotion(bend, 0, flutter);
        var moved = FighterSilhouette.CreateHeadbandContours(in pose, motion);

        Assert.Equal(original[2], moved[2]); // knot
        Assert.Equal(original[3], moved[3]); // band
        for (int i = 0; i < 2; i++)
        {
            var tail = moved[i];
            Assert.Contains(tail, p => !original[i].Contains(p));
            var roots = original[i].Where(p => p.X > pose.Head.X - .175).ToArray();
            Assert.NotEmpty(roots);
            Assert.All(roots, p => Assert.Contains(p, tail));
            Assert.True(FighterSilhouette.SignedDoubleArea(tail) > 0);
            Assert.All(tail, p =>
            {
                Assert.True(double.IsFinite(p.X));
                Assert.True(double.IsFinite(p.Y));
                Assert.True(p.X < pose.Head.X);
            });
        }
    }

    [Theory]
    [InlineData("dash", MoveDirection.Backward)]
    [InlineData("jump", MoveDirection.Neutral)]
    [InlineData("step", MoveDirection.Forward)]
    public void RealMovementDrivesClothAndReplayPreservesItsInertia(string actionId, MoveDirection direction)
    {
        var choice = DecisionChoice.StartMove(actionId, direction, MoveIntensity.High);
        var frames = SimulateThenWait(choice);
        var timeline = RenderFrameTimeline.Build(frames);
        var projected = frames.Select(f => timeline.GetFrame(f.FrameIndex)).ToArray();
        Assert.Contains(projected, f => Math.Abs(f.Player1.Headband.Bend) > .03);
        Assert.Contains(projected, f => Math.Abs(f.Player2.Headband.Bend) > .03);
        Assert.Contains(frames, f => f.Player1.FrameDisplacement.X != 0 ||
            f.Player1.FrameDisplacement.Y != 0);
        // Последующие Wait дают пружине время затухнуть.
        Assert.InRange(Math.Abs(projected[^1].Player1.Headband.Bend), 0, .07);
        Assert.InRange(Math.Abs(projected[^1].Player2.Headband.Bend), 0, .07);

        RenderFrame? previous = null;
        foreach (var snapshot in frames)
        {
            var live = RenderFrameAdapter.FromSnapshot(snapshot, previous);
            var expected = timeline.GetFrame(snapshot.FrameIndex);
            Assert.Equal(expected, live);
            Assert.Equal(live, RenderFrameAdapter.FromSnapshot(snapshot, previous));
            Assert.All(new[] { live.Player1, live.Player2 }, fighter =>
            {
                Assert.InRange(fighter.Headband.Bend, -.43, .52);
                Assert.InRange(fighter.Headband.AngularVelocity, -.13, .13);
                Assert.InRange(fighter.Headband.Flutter, -.12, .12);
            });
            previous = live;
        }

        // Точный seek или продолжение из опорного кадра воспроизводит
        // не только скелет, но и фазу движения ткани.
        int middle = frames.Count / 2;
        var suffix = RenderFrameTimeline.Build(frames.Skip(middle),
            timeline.GetFrame(frames[middle - 1].FrameIndex));
        foreach (var snapshot in frames.Skip(middle))
            Assert.Equal(timeline.GetFrame(snapshot.FrameIndex), suffix.GetFrame(snapshot.FrameIndex));

        // После разрыва последовательности нельзя переносить старый импульс.
        var last = frames[^1];
        Assert.Equal(RenderFrameAdapter.FromSnapshot(last),
            RenderFrameAdapter.FromSnapshot(last, timeline.GetFrame(frames[0].FrameIndex)));
    }

    private static List<FrameSnapshot> SimulateThenWait(DecisionChoice first)
    {
        var engine = new SimulationEngine();
        var state = engine.CreateInitialState();
        var frames = new List<FrameSnapshot> { engine.CreateSnapshot(state) };
        for (int turn = 0; turn < 12; turn++)
        {
            if (state.PendingDecisionWindow is not { } window) break;
            var choices = window.Prompts.Select(p => new PlayerChoice(p.PlayerId,
                turn == 0 ? first :
                p.Reasons.Contains(DecisionReason.Ready) ? DecisionChoice.StartMove("wait") :
                DecisionChoice.Continue())).ToArray();
            var result = engine.ApplyChoicesAndSimulate(state, choices);
            frames.AddRange(result.FrameSnapshots);
            state = result.State;
        }
        return frames;
    }
}
