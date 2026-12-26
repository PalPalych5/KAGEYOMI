using System.Threading.Tasks;
using Kageyomi.App.Multiplayer;
using Kageyomi.Core;
using Xunit;

namespace Kageyomi.App.Tests;

public sealed class BattlePredictionTests
{
    private static readonly DecisionChoice Wait = DecisionChoice.StartMove("wait");
    private static readonly DecisionChoice Step =
        DecisionChoice.StartMove("step", MoveDirection.Forward, MoveIntensity.Medium);

    private static void Submit(LocalMatchSession session, PlayerId player, DecisionChoice choice)
    {
        var window = session.CurrentWindow!;
        Assert.True(session.SubmitChoice(window.TurnIndex, window.FrameIndex, player, choice).IsValid);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PredictionMatchesRealTurnWithoutSubmittingChoices(bool training)
    {
        var session = new LocalMatchSession(trainingMode: training);
        var adapter = new LocalBattleSessionAdapter(session);
        var before = session.Snapshot;

        Assert.True(BattlePrediction.TryCalculate(adapter, before, Step, Wait,
            out var forecast, out var error), error);
        Assert.NotNull(forecast);
        Assert.False(forecast.Truncated);
        Assert.Same(before, session.Snapshot);
        Assert.True(session.CanSubmit);
        Assert.False(session.CanResolve);
        Assert.Equal(PlayerId.Player1, session.ActivePlayer);

        Submit(session, PlayerId.Player1, Step);
        if (!training)
            Assert.True(session.AcceptHandoff());
        Submit(session, PlayerId.Player2, Wait);
        var actual = await session.ResolveAsync(TestContext.Current.CancellationToken);

        Assert.Equal(actual.FrameSnapshots.Count, forecast.FrameSnapshots.Count);
        for (int i = 0; i < actual.FrameSnapshots.Count; i++)
        {
            var expected = actual.FrameSnapshots[i];
            var predicted = forecast.FrameSnapshots[i];
            Assert.Equal(expected.FrameIndex, predicted.FrameIndex);
            Assert.Equal(expected.Player1.Position, predicted.Player1.Position);
            Assert.Equal(expected.Player2.Position, predicted.Player2.Position);
            Assert.Equal(expected.Player1.Health, predicted.Player1.Health);
            Assert.Equal(expected.Player2.Health, predicted.Player2.Health);
            Assert.Equal(expected.Player1.CurrentActionId, predicted.Player1.CurrentActionId);
            Assert.Equal(expected.Player2.CurrentActionId, predicted.Player2.CurrentActionId);
        }

        Assert.Equal<CombatEvent>(actual.CombatEvents, forecast.CombatEvents);
        Assert.Equal(actual.NextDecisionWindow!.FrameIndex, forecast.EndpointDecisionWindow!.FrameIndex);
    }

    [Fact]
    public void PlayerTwoForecastDoesNotUsePlayerOnesHiddenChoice()
    {
        var session = new LocalMatchSession();
        var adapter = new LocalBattleSessionAdapter(session);
        var before = session.Snapshot;
        Submit(session, PlayerId.Player1, Step);

        Assert.False(BattlePrediction.TryCalculate(adapter, before, Wait, Wait,
            out var hidden, out _));
        Assert.Null(hidden);
        Assert.True(session.AcceptHandoff());

        Assert.True(BattlePrediction.TryCalculate(adapter, before, Wait, Wait,
            out var forecast, out var error), error);
        Assert.NotNull(forecast);
        Assert.NotNull(forecast.FinalState);
        Assert.Equal(before.Player1.Position, forecast.FinalState.Player1.Position);
        Assert.Equal(before.Player2.Position, forecast.FinalState.Player2.Position);
        Assert.Equal(PlayerId.Player2, session.ActivePlayer);
        Assert.Same(before, session.Snapshot);

        Assert.True(BattlePrediction.TryCalculate(adapter, before, Wait, Step,
            out var alternative, out error), error);
        Assert.NotNull(alternative);
        Assert.NotNull(alternative.FinalState);
        Assert.NotEqual(forecast.FinalState.Player1.Position, alternative.FinalState.Player1.Position);
    }

    [Fact]
    public async Task AsymmetricWindowRequiresOnlyActivePlayerAndRejectsOldSnapshot()
    {
        var session = new LocalMatchSession();
        var adapter = new LocalBattleSessionAdapter(session);
        var oldSnapshot = session.Snapshot;
        Submit(session, PlayerId.Player1, Step);
        Assert.True(session.AcceptHandoff());
        Submit(session, PlayerId.Player2, Wait);
        await session.ResolveAsync(TestContext.Current.CancellationToken);

        Assert.Equal(PlayerId.Player2, session.ActivePlayer);
        Assert.False(session.CurrentWindow!.RequiresPlayer(PlayerId.Player1));
        Assert.False(BattlePrediction.TryCalculate(adapter, oldSnapshot, Wait, null, out _, out _));
        Assert.False(BattlePrediction.TryCalculate(adapter, session.Snapshot, Wait, Wait, out _, out _));

        Assert.True(BattlePrediction.TryCalculate(adapter, session.Snapshot, Wait, null,
            out var forecast, out var error), error);
        Assert.NotNull(forecast);
        Submit(session, PlayerId.Player2, Wait);
        var actual = await session.ResolveAsync(TestContext.Current.CancellationToken);

        Assert.Equal(actual.FinalSnapshot.FrameIndex, forecast.FinalState!.FrameIndex);
        Assert.Equal(actual.FinalSnapshot.Player1.Position, forecast.FinalState.Player1.Position);
        Assert.Equal(actual.FinalSnapshot.Player2.Position, forecast.FinalState.Player2.Position);
    }

    [Fact]
    public void MissingOrInvalidHypothesisDoesNotChangeTheSession()
    {
        var session = new LocalMatchSession();
        var adapter = new LocalBattleSessionAdapter(session);
        var before = session.Snapshot;

        Assert.False(BattlePrediction.TryCalculate(adapter, before, Wait, null,
            out var missing, out var missingError));
        Assert.Null(missing);
        Assert.NotNull(missingError);

        Assert.False(BattlePrediction.TryCalculate(adapter, before, Wait,
            DecisionChoice.StartMove("nonexistent"), out var invalid, out var invalidError));
        Assert.Null(invalid);
        Assert.NotNull(invalidError);
        Assert.Same(before, session.Snapshot);
        Assert.True(session.CanSubmit);
        Assert.Equal(PlayerId.Player1, session.ActivePlayer);
    }
}
