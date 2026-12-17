using Kageyomi.App.Models;
using Kageyomi.App.Models.Replay;
using Kageyomi.Core;
using Kageyomi.Rendering.Controls;
using Kageyomi.Rendering.Models;
using Xunit;

namespace Kageyomi.App.Tests;

public sealed class ReplayPresentationTests
{
    private static MatchRecord RecordStep()
    {
        var engine = new SimulationEngine();
        var initial = engine.CreateInitialState(timeLimitFrames: 10);
        var first = engine.ApplyChoicesAndSimulate(initial,
        [
            new(PlayerId.Player1, DecisionChoice.StartMove(
                "step", MoveDirection.Forward, MoveIntensity.Medium)),
            new(PlayerId.Player2, DecisionChoice.StartMove("wait"))
        ]);
        var second = engine.ApplyChoicesAndSimulate(first.State,
        [
            new(PlayerId.Player2, DecisionChoice.StartMove("wait"))
        ]);
        return new MatchRecord
        {
            InitialState = initial,
            FrameSnapshots = new[] { engine.CreateSnapshot(initial) }
                .Concat(first.FrameSnapshots).Concat(second.FrameSnapshots).ToArray(),
            CombatEvents = first.CombatEvents.Concat(second.CombatEvents).ToArray(),
            Outcome = second.Outcome
        };
    }

    [Fact]
    public void ArbitrarySeekRestoresSequentialStepProjectionAcrossDecisionBoundary()
    {
        var record = RecordStep();
        var expected = new List<RenderFrame>();
        RenderFrame? previous = null;
        foreach (var snapshot in record.FrameSnapshots)
        {
            var frame = RenderFrameAdapter.FromSnapshot(snapshot, previous);
            expected.Add(frame);
            previous = frame;
        }

        var replay = new ReplayPresentation(record);
        // Первый доступ — произвольный переход вперёд, через окно решений.
        Assert.NotNull(expected[7].Player1.StepPose);

        foreach (int position in new[] { 7, 2, 10, 6, 0, 7 })
        {
            var frame = replay.Seek(position);
            Assert.Equal(position, replay.Position);
            Assert.False(replay.IsPlaying);
            Assert.Same(record.FrameSnapshots[position], frame.Snapshot);
            Assert.Equal(expected[position].FrameIndex, frame.RenderFrame.FrameIndex);
            Assert.Equal(expected[position].Player1, frame.RenderFrame.Player1);
            Assert.Equal(expected[position].Player2, frame.RenderFrame.Player2);
            Assert.Equal(frame.Snapshot.FrameIndex, frame.Hud.Frame);
            Assert.Equal(frame.Snapshot.TurnIndex, frame.Hud.Turn);
        }
    }

    [Fact]
    public void ReplayFrameCanBePublishedDirectlyToSceneDuringSeek()
    {
        var replay = new ReplayPresentation(RecordStep());
        var scene = new BattleSceneControl();
        var first = replay.Seek(7);
        scene.Frame = first.RenderFrame;
        Assert.Equal(first.RenderFrame, scene.Frame);
        Assert.NotNull(scene.Frame.Player1.StepPose);

        scene.Frame = replay.Restart().RenderFrame;
        Assert.Null(scene.Frame.Player1.StepPose);
        Assert.Equal(0, scene.Frame.FrameIndex);
        Assert.False(replay.IsPlaying);

        scene.Frame = replay.Seek(7).RenderFrame;
        Assert.Equal(first.RenderFrame, scene.Frame);
    }

    [Fact]
    public void PlaybackPublishesSynchronizedHudAndEventsWithoutDroppingFrames()
    {
        var record = RecordStep();
        var replay = new ReplayPresentation(record, "Blue", "Red");
        Assert.Empty(replay.Advance(TimeSpan.FromSeconds(1)));

        replay.SetSpeed(2);
        replay.Play();
        var advanced = replay.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal(record.FrameSnapshots.Count - 1, advanced.Count);
        Assert.Equal(record.FrameSnapshots.Skip(1).Select(f => f.FrameIndex),
            advanced.Select(f => f.RenderFrame.FrameIndex));

        foreach (var frame in advanced)
        {
            Assert.Equal(BattleHudState.FromSnapshot(frame.Snapshot, "Blue", "Red"),
                frame.Hud);
            Assert.Equal(frame.Snapshot.Events.ToArray(), frame.Events.ToArray());
        }

        Assert.NotEmpty(record.CombatEvents);
        Assert.Equal(record.CombatEvents.ToArray(),
            advanced.SelectMany(f => f.Events).ToArray());
        Assert.True(replay.IsAtEnd);
        Assert.False(replay.IsPlaying);
        Assert.Equal(record.FrameSnapshots[^1].Outcome, replay.Current.Snapshot.Outcome);
        Assert.Equal("00:00", replay.Current.Hud.Timer);
        Assert.Empty(replay.Advance(TimeSpan.FromSeconds(1)));

        var initial = replay.Restart();
        Assert.Same(record.FrameSnapshots[0], initial.Snapshot);
        Assert.Equal("00:01", initial.Hud.Timer);
        Assert.False(replay.IsAtEnd);
        Assert.False(replay.IsPlaying);
    }
}
