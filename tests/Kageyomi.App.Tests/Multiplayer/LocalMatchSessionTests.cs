
using Kageyomi.App.Multiplayer;
using Kageyomi.Core;
using Xunit;

namespace Kageyomi.App.Tests.Multiplayer;

public sealed class LocalMatchSessionTests
{
    private static ValidationResult Submit(
        LocalMatchSession session,
        PlayerId player,
        DecisionChoice choice)
    {
        var window = session.CurrentWindow!;

        return session.SubmitChoice(
            window.TurnIndex,
            window.FrameIndex,
            player,
            choice);
    }

    [Fact]
    public void SessionStartsWithRealCoreState()
    {
        var session = new LocalMatchSession();

        Assert.Equal(0, session.Snapshot.FrameIndex);
        Assert.Equal(1, session.Snapshot.TurnIndex);

        Assert.NotNull(session.CurrentWindow);
        Assert.Equal(PlayerId.Player1, session.ActivePlayer);

        Assert.True(session.CanSubmit);
        Assert.False(session.CanResolve);
        Assert.False(session.IsFinished);
    }

    [Fact]
    public async Task ResolvesAsymmetricDecisionWindows()
    {
        var session = new LocalMatchSession();

        Assert.True(Submit(
            session,
            PlayerId.Player1,
            DecisionChoice.StartMove(
                "step",
                MoveDirection.Forward,
                MoveIntensity.Medium)).IsValid);

        Assert.True(session.IsHandoff);
        Assert.False(session.CanSubmit);
        Assert.False(session.CanResolve);
        Assert.Null(session.ActivePlayer);

        Assert.Equal(PlayerId.Player2, session.NextPlayer);
        Assert.Equal(0, session.Snapshot.FrameIndex);

        Assert.True(session.AcceptHandoff());

        Assert.True(Submit(
            session,
            PlayerId.Player2,
            DecisionChoice.StartMove("wait")).IsValid);

        Assert.True(session.CanResolve);

        var firstTurn = await session.ResolveAsync(TestContext.Current.CancellationToken);

        Assert.Equal(6, firstTurn.FrameSnapshots.Count);
        Assert.Equal(6, session.Snapshot.FrameIndex);
        Assert.Equal(2, session.Snapshot.TurnIndex);

        Assert.Equal(PlayerId.Player2, session.ActivePlayer);

        Assert.False(
            session.CurrentWindow!.RequiresPlayer(
                PlayerId.Player1));

        Assert.True(
            session.CurrentWindow.RequiresPlayer(
                PlayerId.Player2));

        Assert.True(Submit(
            session,
            PlayerId.Player2,
            DecisionChoice.StartMove("wait")).IsValid);

        Assert.False(session.IsHandoff);
        Assert.True(session.CanResolve);

        var secondTurn = await session.ResolveAsync(TestContext.Current.CancellationToken);

        Assert.Equal(4, secondTurn.FrameSnapshots.Count);
        Assert.Equal(10, session.Snapshot.FrameIndex);
        Assert.True(session.IsHandoff);
        Assert.Equal(PlayerId.Player1, session.NextPlayer);
        Assert.Null(session.ActivePlayer);
        Assert.False(session.CanSubmit);
        Assert.False(session.CanResolve);
        Assert.False(Submit(session, PlayerId.Player1, DecisionChoice.StartMove("wait")).IsValid);
        Assert.True(session.AcceptHandoff());
        Assert.Equal(PlayerId.Player1, session.ActivePlayer);
    }

    [Fact]
    public async Task RejectsInvalidAndOutdatedChoices()
    {
        var session = new LocalMatchSession();

        var initialWindow = session.CurrentWindow!;

        Assert.False(Submit(
            session,
            PlayerId.Player2,
            DecisionChoice.StartMove("wait")).IsValid);

        Assert.False(Submit(
            session,
            PlayerId.Player1,
            DecisionChoice.StartMove("jump")).IsValid);

        Assert.True(Submit(
            session,
            PlayerId.Player1,
            DecisionChoice.StartMove("wait")).IsValid);

        Assert.False(Submit(
            session,
            PlayerId.Player1,
            DecisionChoice.StartMove("wait")).IsValid);

        Assert.True(session.AcceptHandoff());

        Assert.True(Submit(
            session,
            PlayerId.Player2,
            DecisionChoice.StartMove("wait")).IsValid);

        await session.ResolveAsync(TestContext.Current.CancellationToken);
        Assert.True(session.IsHandoff);
        Assert.True(session.AcceptHandoff());

        var outdated = session.SubmitChoice(
            initialWindow.TurnIndex,
            initialWindow.FrameIndex,
            PlayerId.Player1,
            DecisionChoice.StartMove("wait"));

        Assert.False(outdated.IsValid);

        Assert.Equal(
            UnavailableReason.NotInDecisionWindow,
            outdated.Reason);

        Assert.True(session.CanSubmit);
    }

    [Fact]
    public async Task SupportsTenConsecutiveTurns()
    {
        var session = new LocalMatchSession();

        for (int turn = 0; turn < 10; turn++)
        {
            while (!session.CanResolve)
            {
                if (session.IsHandoff)
                {
                    Assert.True(session.AcceptHandoff());
                    continue;
                }

                Assert.NotNull(session.ActivePlayer);

                Assert.True(Submit(
                    session,
                    session.ActivePlayer!.Value,
                    DecisionChoice.StartMove("wait")).IsValid);
            }

            var result = await session.ResolveAsync(TestContext.Current.CancellationToken);

            Assert.Equal(6, result.FrameSnapshots.Count);

            Assert.Equal(
                (turn + 1) * 6,
                session.Snapshot.FrameIndex);
        }

        Assert.Equal(11, session.Snapshot.TurnIndex);
        Assert.Equal(60, session.Snapshot.FrameIndex);
    }

    [Fact]
    public async Task FinishedMatchRejectsFurtherDecisions()
    {
        var session = new LocalMatchSession(
            timeLimitFrames: 4);

        Assert.True(Submit(
            session,
            PlayerId.Player1,
            DecisionChoice.StartMove("wait")).IsValid);

        Assert.True(session.AcceptHandoff());

        Assert.True(Submit(
            session,
            PlayerId.Player2,
            DecisionChoice.StartMove("wait")).IsValid);

        var result = await session.ResolveAsync(TestContext.Current.CancellationToken);

        Assert.Equal(
            SimulationStopReason.MatchFinished,
            result.StopReason);

        Assert.True(session.IsFinished);
        Assert.Null(session.CurrentWindow);
        Assert.Null(session.ActivePlayer);
        Assert.False(session.CanSubmit);
        Assert.False(session.CanResolve);

        var rejected = session.SubmitChoice(
            session.Snapshot.TurnIndex,
            session.Snapshot.FrameIndex,
            PlayerId.Player1,
            DecisionChoice.StartMove("wait"));

        Assert.False(rejected.IsValid);
    }

    [Fact]
    public async Task CancelledResolutionDoesNotAdvanceMatch()
    {
        var session = new LocalMatchSession();

        Assert.True(Submit(
            session,
            PlayerId.Player1,
            DecisionChoice.StartMove("wait")).IsValid);

        Assert.True(session.AcceptHandoff());

        Assert.True(Submit(
            session,
            PlayerId.Player2,
            DecisionChoice.StartMove("wait")).IsValid);

        using var cancellation = new CancellationTokenSource();

        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => session.ResolveAsync(cancellation.Token));

        Assert.Equal(0, session.Snapshot.FrameIndex);
        Assert.False(session.IsResolving);
        Assert.True(session.CanResolve);

        // После отмены расчёт можно повторить.
        await session.ResolveAsync(TestContext.Current.CancellationToken);

        Assert.Equal(6, session.Snapshot.FrameIndex);
    }

    [Fact]
    public async Task PredictMatchesActualResolutionWithoutMutatingSession()
    {
        var session = new LocalMatchSession();
        var initialSnapshot = session.Snapshot;
        var choices = new[]
        {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("step", MoveDirection.Forward, MoveIntensity.High)),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
        };

        var predicted = session.Predict(choices);

        Assert.Equal(0, session.Snapshot.FrameIndex);
        Assert.Equal(1, session.Snapshot.TurnIndex);
        Assert.Equal(initialSnapshot.Player1.Position, session.Snapshot.Player1.Position);
        Assert.Equal(initialSnapshot.Player2.Position, session.Snapshot.Player2.Position);
        Assert.True(session.CanSubmit);

        Assert.True(Submit(session, PlayerId.Player1, choices[0].Choice).IsValid);
        Assert.True(session.AcceptHandoff());
        Assert.True(Submit(session, PlayerId.Player2, choices[1].Choice).IsValid);
        var actual = await session.ResolveAsync(TestContext.Current.CancellationToken);

        Assert.Equal(actual.FrameSnapshots.Count, predicted.FrameSnapshots.Count);
        for (int i = 0; i < actual.FrameSnapshots.Count; i++)
        {
            Assert.Equal(actual.FrameSnapshots[i].FrameIndex, predicted.FrameSnapshots[i].FrameIndex);
            Assert.Equal(actual.FrameSnapshots[i].Player1.Position, predicted.FrameSnapshots[i].Player1.Position);
            Assert.Equal(actual.FrameSnapshots[i].Player2.Position, predicted.FrameSnapshots[i].Player2.Position);
            Assert.Equal(actual.FrameSnapshots[i].Player1.Health, predicted.FrameSnapshots[i].Player1.Health);
            Assert.Equal(actual.FrameSnapshots[i].Player1.CurrentActionId, predicted.FrameSnapshots[i].Player1.CurrentActionId);
        }

        Assert.NotNull(predicted.FinalState);
        Assert.Equal(actual.FinalSnapshot.FrameIndex, predicted.FinalState!.FrameIndex);
        Assert.NotNull(predicted.EndpointDecisionWindow);
        Assert.Equal(actual.NextDecisionWindow!.TurnIndex, predicted.EndpointDecisionWindow!.TurnIndex);
        Assert.Equal(actual.NextDecisionWindow.FrameIndex, predicted.EndpointDecisionWindow.FrameIndex);
    }

    [Fact]
    public void PredictUsesHypothesesWithoutLeakingHiddenSubmittedChoice()
    {
        var session = new LocalMatchSession();
        Assert.True(Submit(
            session,
            PlayerId.Player1,
            DecisionChoice.StartMove("step", MoveDirection.Forward, MoveIntensity.High)).IsValid);
        Assert.True(session.IsHandoff);

        var hypothetical = session.Predict(
        [
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("wait")),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
        ]);

        Assert.NotNull(hypothetical.FinalState);
        Assert.Equal(session.Snapshot.Player1.Position, hypothetical.FinalState!.Player1.Position);
        Assert.Equal(session.Snapshot.Player2.Position, hypothetical.FinalState.Player2.Position);
        Assert.True(session.IsHandoff);
    }

    [Fact]
    public async Task NewHitReactionWindowTransfersControlBetweenPlayersAndKeepsDi()
    {
        var engine = new SimulationEngine();
        var state = engine.CreateInitialState();
        foreach (var fighter in new[] { state.Player1, state.Player2 })
        {
            fighter.HitstunFrames = 20;
            fighter.HasPendingHitReaction = true;
        }

        var reasons = new[] { DecisionReason.HitReaction, DecisionReason.BurstOpportunity };
        state.PendingDecisionWindow = new DecisionWindow(
            state.TurnIndex,
            state.FrameIndex,
            [
                new PlayerDecisionPrompt(
                    PlayerId.Player1,
                    reasons,
                    engine.GetAvailableChoices(state, PlayerId.Player1)),
                new PlayerDecisionPrompt(
                    PlayerId.Player2,
                    reasons,
                    engine.GetAvailableChoices(state, PlayerId.Player2))
            ]);
        var session = new LocalMatchSession(engine, state);

        Assert.Equal(PlayerId.Player1, session.ActivePlayer);
        Assert.True(Submit(
            session,
            PlayerId.Player1,
            DecisionChoice.ReactWithDI(DIDirection.UpLeft)).IsValid);
        Assert.True(session.IsHandoff);
        Assert.Equal(PlayerId.Player2, session.NextPlayer);
        Assert.False(session.CanSubmit);

        Assert.True(session.AcceptHandoff());
        Assert.Equal(PlayerId.Player2, session.ActivePlayer);
        Assert.True(Submit(
            session,
            PlayerId.Player2,
            DecisionChoice.ReactWithDI(DIDirection.DownRight)).IsValid);
        Assert.True(session.CanResolve);

        var result = await session.ResolveAsync(TestContext.Current.CancellationToken);

        Assert.Equal(DIDirection.UpLeft, result.FinalSnapshot.Player1.DISelection);
        Assert.Equal(DIDirection.DownRight, result.FinalSnapshot.Player2.DISelection);
    }

    [Fact]
    public async Task PredictRejectsMissingChoicesAndFinishedMatchWithoutMutation()
    {
        var session = new LocalMatchSession();
        Assert.ThrowsAny<ArgumentException>(() => session.Predict(
        [
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("wait"))
        ]));
        Assert.Equal(0, session.Snapshot.FrameIndex);
        Assert.True(session.CanSubmit);

        var finished = new LocalMatchSession(timeLimitFrames: 4);
        Assert.True(Submit(finished, PlayerId.Player1, DecisionChoice.StartMove("wait")).IsValid);
        Assert.True(finished.AcceptHandoff());
        Assert.True(Submit(finished, PlayerId.Player2, DecisionChoice.StartMove("wait")).IsValid);
        await finished.ResolveAsync(TestContext.Current.CancellationToken);
        Assert.True(finished.IsFinished);
        Assert.Throws<InvalidOperationException>(() => finished.Predict(
        [
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("wait"))
        ]));
    }
}
