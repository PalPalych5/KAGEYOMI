using Kageyomi.App.Models;
using Kageyomi.App.Models.Replay;
using Kageyomi.App.Multiplayer;
using Kageyomi.App.ViewModels;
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
            Assert.Equal(expected[position], frame.RenderFrame);
            Assert.Equal(frame.Snapshot.FrameIndex, frame.Hud.Frame);
            Assert.Equal(frame.Snapshot.TurnIndex, frame.Hud.Turn);
        }
    }

    [Theory]
    [InlineData("wait", CombatEventType.Hit)]
    [InlineData("high_block", CombatEventType.Block)]
    [InlineData("quick_strike", CombatEventType.Clash)]
    public async Task RecordedContactAndItsLifetimeSurviveArbitrarySeek(
        string defenderAction, CombatEventType type)
    {
        var session = new LocalMatchSession(timeLimitFrames: 120);
        var step = DecisionChoice.StartMove("step", MoveDirection.Forward, MoveIntensity.High);
        await PlayWindow(session, step, step);
        await PlayWindow(session, DecisionChoice.StartMove("quick_strike"),
            DecisionChoice.StartMove(defenderAction));

        while (!session.IsFinished)
        {
            var window = session.CurrentWindow!;
            DecisionChoice first = window.GetPrompt(PlayerId.Player1)?.Reasons.Contains(DecisionReason.Ready) == true
                ? DecisionChoice.StartMove("wait") : DecisionChoice.Continue();
            DecisionChoice second = window.GetPrompt(PlayerId.Player2)?.Reasons.Contains(DecisionReason.Ready) == true
                ? DecisionChoice.StartMove("wait") : DecisionChoice.Continue();
            await PlayWindow(session, first, second);
        }

        var record = Assert.IsType<MatchRecord>(session.CompletedRecord);
        var contact = record.FrameSnapshots.First(f => f.Events.Any(e => e.Type == type));
        var timeline = RenderFrameTimeline.Build(record.FrameSnapshots);
        var source = Assert.Single(timeline.GetFrame(contact.FrameIndex).CombatEffects!,
            e => e.Type == type);
        int start = contact.FrameIndex;
        int end = start + source.DurationFrames;
        Assert.InRange(end, start + 1, record.FrameSnapshots.Count - 1);

        var replay = new ReplayPresentation(record);
        var vm = new ReplayViewModel(record);
        foreach (int i in new[] { end, start + 1, start - 1, start, end - 1, 0, start })
        {
            var frame = replay.Seek(i);
            vm.SeekPosition = i;
            Assert.Equal(timeline.GetFrame(i), frame.RenderFrame);
            Assert.Equal(frame.RenderFrame, vm.VisualFrame);
            Assert.Equal(frame.Hud.BlueFighter, vm.BlueFighter);
            Assert.Equal(frame.Hud.RedFighter, vm.RedFighter);
            Assert.Equal(frame.Hud.Timer, vm.Timer);

            if (i >= start && i < end)
            {
                var effect = Assert.Single(frame.RenderFrame.CombatEffects!, e => e.Type == type);
                Assert.Equal(source with { Age = i - start }, effect);
            }
            else
            {
                Assert.True(frame.RenderFrame.CombatEffects is null ||
                    frame.RenderFrame.CombatEffects.All(e => e.Type != type));
            }
        }

        replay.Seek(0);
        replay.SetSpeed(2);
        replay.Play();
        var advanced = replay.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal(record.FrameSnapshots.Skip(1).SelectMany(f => f.Events).ToArray(),
            advanced.SelectMany(f => f.Events).ToArray());
        Assert.True(replay.IsAtEnd);
        Assert.Same(record.FrameSnapshots[^1], session.Snapshot);
    }

    private static async Task PlayWindow(LocalMatchSession session,
        DecisionChoice first, DecisionChoice second)
    {
        var window = session.CurrentWindow!;
        while (!session.CanResolve)
        {
            if (session.IsHandoff)
            {
                Assert.True(session.AcceptHandoff());
                continue;
            }

            var player = session.ActivePlayer!.Value;
            Assert.True(session.SubmitChoice(window.TurnIndex, window.FrameIndex, player,
                player == PlayerId.Player1 ? first : second).IsValid);
        }
        await session.ResolveAsync();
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
