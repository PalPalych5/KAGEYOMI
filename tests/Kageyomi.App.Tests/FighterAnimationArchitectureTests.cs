using Xunit;
using Kageyomi.Core;
using Kageyomi.Rendering.Animation;
using Kageyomi.Rendering.Models;

namespace Kageyomi.App.Tests;

public sealed class FighterAnimationArchitectureTests
{
    [Theory]
    [InlineData("quick_strike", 0, MovePhase.Startup, 0, 4)]
    [InlineData("quick_strike", 4, MovePhase.Startup, 4, 4)]
    [InlineData("quick_strike", 5, MovePhase.Active, 1, 2)]
    [InlineData("quick_strike", 6, MovePhase.Active, 2, 2)]
    [InlineData("quick_strike", 7, MovePhase.Recovery, 1, 8)]
    [InlineData("quick_strike", 14, MovePhase.Recovery, 8, 8)]
    [InlineData("step", 0, MovePhase.Active, 0, 8)]
    [InlineData("step", 8, MovePhase.Active, 8, 8)]
    [InlineData("step", 9, MovePhase.Recovery, 1, 2)]
    [InlineData("wait", 6, MovePhase.Active, 6, 6)]
    public void ClockSamplesCompletedFrameAtPhaseBoundaries(string actionId, int completed,
        MovePhase phase, int elapsed, int duration)
    {
        // Фиксированные длительности тестового клипа, чтобы тест арифметики
        // не зависел от будущих изменений баланса в каталоге.
        var definition = new ActionDefinition
        {
            Id = actionId, DisplayName = actionId,
            StartupFrames = actionId == "quick_strike" ? 4 : 0,
            ActiveFrames = actionId == "quick_strike" ? 2 : actionId == "step" ? 8 : 6,
            RecoveryFrames = actionId == "quick_strike" ? 8 : actionId == "step" ? 2 : 0
        };
        var sample = FighterAnimationClock.Sample(definition, completed);
        Assert.Equal(actionId, sample.Definition.Id);
        Assert.Equal(completed, sample.CompletedFrames);
        Assert.Equal(phase, sample.SamplePhase);
        Assert.Equal(elapsed, sample.PhaseElapsedFrames);
        Assert.Equal(duration, sample.PhaseDurationFrames);
        Assert.Equal((double)elapsed / duration, sample.PhaseProgress, 8);
        Assert.InRange(sample.Progress, 0.0, 1.0);
    }

    [Fact]
    public void ClockHandlesEveryCatalogActionAndZeroLengthPhases()
    {
        foreach (var action in new DefaultActionCatalog().GetAll())
        {
            for (int i = 0; i <= action.TotalFrames; i++)
            {
                var fighter = new FighterSnapshot
                {
                    CurrentActionId = action.Id, MoveFrame = i,
                    MovePhase = MovePhase.None // фаза следующего шага не задаёт время клипа
                };
                var sample = FighterAnimationClock.GetTime(fighter)!.Value;
                Assert.Equal(action.Id, sample.Definition.Id);
                Assert.Equal(action.TotalFrames, sample.Definition.TotalFrames);
                Assert.Equal(FighterAnimationClock.Sample(action, i).SamplePhase, sample.SamplePhase);
                Assert.Equal(i, sample.CompletedFrames);
                Assert.InRange(sample.PhaseProgress, 0.0, 1.0);
                Assert.InRange(sample.Progress, 0.0, 1.0);
                Assert.True(sample.PhaseDurationFrames > 0);
            }
        }
        Assert.Null(FighterAnimationClock.GetTime(new FighterSnapshot()));
        Assert.Null(FighterAnimationClock.GetTime(new FighterSnapshot { CurrentActionId = "unknown" }));
    }

    [Fact]
    public void LegacyPoseAndExplicitPoseUseTheSameResolver()
    {
        var legacy = new RenderFighter(0, 0, 1, FighterPoseKind.Attack, FighterPoseKind.Idle,
            0.6, -1, 0.5);
        Assert.Equal(FighterPoses.Get(legacy.FromPose, legacy.Pose, legacy.PoseBlend,
            legacy.WalkFrame, legacy.AnimationProgress), FighterAnimationResolver.ResolvePose(in legacy));
        var expected = FighterPoses.Get(FighterPoseKind.Block);
        var explicitPose = legacy with { ResolvedPose = expected };
        Assert.Equal(expected, FighterAnimationResolver.ResolvePose(in explicitPose));
    }

    [Fact]
    public void ReactionStateDoesNotContinueOldStep()
    {
        var source = new FighterSnapshot
        {
            Grounded = true, Facing = FacingDirection.Right, CurrentActionId = "step",
            AnimationState = FighterAnimationState.Hitstun, MoveFrame = 3,
            FrameDisplacement = new IntVector2(100, 0), Position = new IntVector2(300, 0)
        };
        var render = FighterAnimationResolver.Resolve(source, null);
        Assert.Null(render.StepPose);
        Assert.Equal(0.3, render.X, 8);
    }

    [Theory]
    [InlineData(MoveDirection.Forward, false)]
    [InlineData(MoveDirection.Backward, false)]
    [InlineData(MoveDirection.Backward, true)]
    public void TimelineMatchesLiveProjectionAcrossDecisionWindowsAndRandomSeek(MoveDirection direction, bool wall)
    {
        var snapshots = SimulateStep(direction, wall);
        var live = new List<RenderFrame>();
        RenderFrame? previous = null;
        foreach (var snapshot in snapshots)
        {
            var frame = RenderFrameAdapter.FromSnapshot(snapshot, previous);
            live.Add(frame);
            previous = frame;
        }
        var timeline = RenderFrameTimeline.Build(snapshots);
        Assert.Equal(11, timeline.Count);
        Assert.Equal(0, timeline.FirstFrameIndex);
        Assert.Equal(10, timeline.LastFrameIndex);
        foreach (int i in new[] { 10, 4, 6, 7, 0, 2, 9, 8, 3, 5, 1, 7 })
        {
            var frame = timeline.GetFrame(i);
            Assert.Equal(live[i], frame);
            var expected = live[i].Player1;
            var actual = frame.Player1;
            Assert.Equal(FighterAnimationResolver.ResolvePose(in expected),
                FighterAnimationResolver.ResolvePose(in actual));
        }
        Assert.Contains(live, f => f.Player1.StepPose.HasValue);
        // Прогноз или отдельный участок с точным предыдущим визуальным кадром.
        var segment = RenderFrameTimeline.Build(snapshots.Skip(7), timeline.GetFrame(6));
        Assert.Equal(7, segment.FirstFrameIndex);
        Assert.Equal(4, segment.Count);
        for (int i = 7; i <= 10; i++) Assert.Equal(live[i], segment.GetFrame(i));
    }

    [Fact]
    public void TimelineRejectsMissingHistoryDuplicateGapAndArenaChange()
    {
        var snapshots = SimulateStep(MoveDirection.Forward, false);
        Assert.Throws<ArgumentException>(() => RenderFrameTimeline.Build(Array.Empty<FrameSnapshot>()));
        Assert.Throws<ArgumentException>(() => RenderFrameTimeline.Build(snapshots.Skip(1)));
        Assert.Throws<ArgumentException>(() => RenderFrameTimeline.Build(new[] { snapshots[0], snapshots[2] }));
        Assert.Throws<ArgumentException>(() => RenderFrameTimeline.Build(new[] { snapshots[0], snapshots[0] }));
        var changed = snapshots[1] with { Arena = snapshots[1].Arena with { FloorY = 100 } };
        Assert.Throws<ArgumentException>(() => RenderFrameTimeline.Build(new[] { snapshots[0], changed }));
        var timeline = RenderFrameTimeline.Build(snapshots);
        Assert.Throws<ArgumentOutOfRangeException>(() => timeline.GetFrame(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => timeline.GetFrame(11));
    }

    private static List<FrameSnapshot> SimulateStep(MoveDirection direction, bool wall)
    {
        var engine = new SimulationEngine();
        var state = engine.CreateInitialState();
        if (wall)
            state.Player1.Position = new IntVector2(state.Arena.LeftBound +
                SimulationConstants.FighterPushboxHalfWidth + 500, state.Arena.FloorY);
        var snapshots = new List<FrameSnapshot> { engine.CreateSnapshot(state) };
        var result = engine.ApplyChoicesAndSimulate(state,
        [
            new(PlayerId.Player1, DecisionChoice.StartMove("step", direction, MoveIntensity.High)),
            new(PlayerId.Player2, DecisionChoice.StartMove("wait"))
        ]);
        Assert.Equal(6, result.State.FrameIndex);
        snapshots.AddRange(result.FrameSnapshots);
        var next = engine.ApplyChoicesAndSimulate(result.State,
            [new(PlayerId.Player2, DecisionChoice.StartMove("wait"))]);
        Assert.Equal(10, next.State.FrameIndex);
        snapshots.AddRange(next.FrameSnapshots);
        return snapshots;
    }
}
