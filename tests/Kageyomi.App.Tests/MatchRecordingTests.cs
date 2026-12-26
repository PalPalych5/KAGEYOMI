using Kageyomi.App.Models.Replay;
using Kageyomi.App.Multiplayer;
using Kageyomi.Core;
using Xunit;

namespace Kageyomi.App.Tests;

public sealed class MatchRecordingTests
{
    private static ValidationResult Submit(LocalMatchSession session, PlayerId player, DecisionChoice choice)
    {
        var window = session.CurrentWindow!;
        return session.SubmitChoice(window.TurnIndex, window.FrameIndex, player, choice);
    }

    private static void CompleteWindow(LocalMatchSession session)
    {
        while (!session.CanResolve)
        {
            if (session.IsHandoff)
            {
                Assert.True(session.AcceptHandoff());
                continue;
            }

            Assert.NotNull(session.ActivePlayer);
            Assert.True(Submit(session, session.ActivePlayer!.Value,
                DecisionChoice.StartMove("wait")).IsValid);
        }
    }

    [Fact]
    public async Task RecordsActualFramesChoicesAndEventsThroughAsymmetricWindows()
    {
        var session = new LocalMatchSession(timeLimitFrames: 10);
        var initial = session.Snapshot;
        Assert.Null(session.CompletedRecord);

        Assert.True(Submit(session, PlayerId.Player1, DecisionChoice.StartMove(
            "step", MoveDirection.Forward, MoveIntensity.Medium)).IsValid);
        Assert.True(session.AcceptHandoff());
        Assert.True(Submit(session, PlayerId.Player2, DecisionChoice.StartMove("wait")).IsValid);

        var first = await session.ResolveAsync(TestContext.Current.CancellationToken);
        Assert.Null(session.CompletedRecord);
        Assert.False(session.IsFinished);
        Assert.Equal(PlayerId.Player2, session.ActivePlayer);

        CompleteWindow(session);
        var second = await session.ResolveAsync(TestContext.Current.CancellationToken);

        Assert.True(session.IsFinished);
        var record = Assert.IsType<MatchRecord>(session.CompletedRecord);
        Assert.Equal(0, record.InitialState.FrameIndex);
        Assert.Equal(10, record.InitialState.RemainingMatchFrames);
        Assert.Equal(initial.Player1.Position, record.InitialState.Player1.Position);
        Assert.Equal(initial.Player2.Position, record.InitialState.Player2.Position);
        Assert.Equal(Enumerable.Range(0, 11), record.FrameSnapshots.Select(f => f.FrameIndex));

        var expectedFrames = new[] { initial }.Concat(first.FrameSnapshots)
            .Concat(second.FrameSnapshots).ToArray();
        for (int i = 0; i < expectedFrames.Length; i++)
            Assert.Same(expectedFrames[i], record.FrameSnapshots[i]);

        var expectedDecisions = new[] { first, second }.SelectMany(turn =>
            turn.AppliedChoices.Select(choice => new DecisionLogEntry(
                turn.ResolvedWindow.TurnIndex, turn.ResolvedWindow.FrameIndex,
                choice.PlayerId, choice.Choice))).ToArray();
        Assert.Equal(3, record.DecisionLog.Count);
        Assert.Equal(expectedDecisions, record.DecisionLog.ToArray());
        Assert.NotEmpty(record.CombatEvents);
        Assert.Equal(first.CombatEvents.Concat(second.CombatEvents).ToArray(),
            record.CombatEvents.ToArray());
        Assert.Equal(session.Snapshot.Outcome, record.Outcome);
        Assert.Same(record, session.CompletedRecord);

        var replay = new ReplayController(record, 60);
        replay.Play();
        Assert.Equal(10, replay.Advance(TimeSpan.FromSeconds(1)).Count);
        Assert.Same(session.Snapshot, replay.CurrentFrame);
        Assert.True(replay.IsAtEnd);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BattleSessionAdapterReturnsIsolatedCompletedRecordForBothLocalModes(bool training)
    {
        var session = new LocalMatchSession(timeLimitFrames: 4, trainingMode: training);
        await using var adapter = new LocalBattleSessionAdapter(session);
        Assert.Null(adapter.GetMatchRecordCopy());

        CompleteWindow(session);
        await session.ResolveAsync(TestContext.Current.CancellationToken);

        var a = Assert.IsType<MatchRecord>(adapter.GetMatchRecordCopy());
        Assert.Equal(Enumerable.Range(0, 5), a.FrameSnapshots.Select(f => f.FrameIndex));
        Assert.Same(session.Snapshot, a.FrameSnapshots[^1]);
        // MatchRecord защищает коллекции, но начальный GameState — изменяемый.
        a.InitialState.FrameIndex = 99;
        var b = Assert.IsType<MatchRecord>(adapter.GetMatchRecordCopy());
        Assert.Equal(0, b.InitialState.FrameIndex);
        Assert.NotSame(a.InitialState, b.InitialState);
        Assert.Equal(2, b.DecisionLog.Count);
    }

    [Fact]
    public async Task RejectedAndCancelledChoicesDoNotPolluteRecord()
    {
        var session = new LocalMatchSession(timeLimitFrames: 4);

        Assert.False(Submit(session, PlayerId.Player2, DecisionChoice.StartMove("wait")).IsValid);
        Assert.False(Submit(session, PlayerId.Player1, DecisionChoice.StartMove("jump")).IsValid);
        CompleteWindow(session);

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => session.ResolveAsync(cancellation.Token));

        Assert.Null(session.CompletedRecord);
        Assert.Equal(0, session.Snapshot.FrameIndex);
        Assert.True(session.CanResolve);

        var resolved = await session.ResolveAsync(TestContext.Current.CancellationToken);
        var record = Assert.IsType<MatchRecord>(session.CompletedRecord);
        Assert.Equal(2, record.DecisionLog.Count);
        Assert.Equal(Enumerable.Range(0, 5), record.FrameSnapshots.Select(f => f.FrameIndex));
        Assert.Equal(resolved.CombatEvents.ToArray(), record.CombatEvents.ToArray());

        var newSession = new LocalMatchSession();
        Assert.Null(newSession.CompletedRecord);
        Assert.Same(record, session.CompletedRecord);
    }
}
