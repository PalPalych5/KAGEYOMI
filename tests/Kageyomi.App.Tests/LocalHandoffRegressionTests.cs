using Xunit;
using Kageyomi.App.Multiplayer;
using Kageyomi.App.ViewModels;
using Kageyomi.Core;

namespace Kageyomi.App.Tests;

public sealed class LocalHandoffRegressionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InitialHandoffRequiresConfirmationEvenForOnePlayer(bool twoPlayers)
    {
        var decisions = new LocalDecisionCollection<int, string>(twoPlayers ? [1, 2] : [1],
            requiresInitialHandoff: true);
        Assert.True(decisions.IsHandoff);
        Assert.False(decisions.CanSubmit);
        Assert.False(decisions.IsComplete);
        Assert.False(decisions.TryGetActivePlayer(out _));
        Assert.True(decisions.TryGetNextPlayer(out int next));
        Assert.Equal(1, next);
        Assert.False(decisions.TrySubmit(1, "wait"));
        Assert.False(decisions.TryGetCompletedDecisions(out _));
        Assert.True(decisions.AcceptHandoff());
        Assert.False(decisions.AcceptHandoff());
        Assert.True(decisions.TryGetActivePlayer(out int active));
        Assert.Equal(1, active);
        Assert.True(decisions.TrySubmit(1, "wait"));
        if (twoPlayers)
        {
            Assert.True(decisions.IsHandoff);
            Assert.True(decisions.TryGetNextPlayer(out next));
            Assert.Equal(2, next);
            Assert.False(decisions.TryGetCompletedDecisions(out _));
            Assert.True(decisions.AcceptHandoff());
            Assert.True(decisions.TrySubmit(2, "step"));
        }
        Assert.True(decisions.IsComplete);
        Assert.False(decisions.IsHandoff);
        Assert.True(decisions.TryGetCompletedDecisions(out var completed));
        Assert.Equal(twoPlayers ? 2 : 1, completed.Count);
    }

    [Fact]
    public void EmptyCollectionNeverRequestsInitialHandoff()
    {
        var decisions = new LocalDecisionCollection<int, string>([], requiresInitialHandoff: true);
        Assert.True(decisions.IsComplete);
        Assert.False(decisions.IsHandoff);
        Assert.False(decisions.AcceptHandoff());
        Assert.False(decisions.TryGetNextPlayer(out _));
    }

    private static BattleViewModel CreateBattle(int timeLimit = SimulationConstants.DefaultMatchTimeLimitFrames) =>
        new(() => new LocalMatchSession(timeLimitFrames: timeLimit),
            () => new FramePlaybackController((_, _) => Task.CompletedTask));

    private static async Task Wait(BattleViewModel battle)
    {
        var action = battle.ActionGroups.SelectMany(g => g.Options).Single(a => a.Key == "wait");
        battle.SelectAction(action);
        Assert.True(battle.CanLockIn);
        await battle.LockInAsync();
    }

    [Fact]
    public async Task NewWindowHandoffBlocksInputUntilAcceptedAndRespectsPause()
    {
        var battle = CreateBattle();
        try
        {
            Assert.True(battle.IsBlueActive);
            Assert.False(battle.IsHandoff);
            await Wait(battle);
            Assert.True(battle.HandoffToSecondPlayer);
            battle.AcceptHandoff();
            await Wait(battle);
            Assert.Equal(6, battle.Frame);
            Assert.True(battle.IsHandoff);
            Assert.False(battle.HandoffToSecondPlayer);
            Assert.NotNull(battle.HandoffMessage);
            Assert.False(battle.CanEdit);
            Assert.False(battle.IsBlueActive);
            Assert.False(battle.IsRedActive);
            Assert.False(battle.CanLockIn);
            Assert.Null(battle.SelectedAction);
            var snapshot = battle.Snapshot;
            var wait = battle.ActionGroups.SelectMany(g => g.Options).Single(a => a.Key == "wait");
            battle.SelectAction(wait);
            Assert.Null(battle.SelectedAction);
            await battle.LockInAsync();
            Assert.Same(snapshot, battle.Snapshot);
            battle.SetPlaybackPaused(true);
            Assert.False(battle.CanAcceptHandoff);
            battle.AcceptHandoff();
            Assert.True(battle.IsHandoff);
            battle.SetPlaybackPaused(false);
            Assert.True(battle.CanAcceptHandoff);
            battle.AcceptHandoff();
            Assert.True(battle.IsBlueActive);
            Assert.False(battle.IsHandoff);
            Assert.Null(battle.HandoffMessage);
            Assert.Same(snapshot, battle.Snapshot);
            battle.AcceptHandoff();
            Assert.True(battle.IsBlueActive);
            Assert.Same(snapshot, battle.Snapshot);
        }
        finally { battle.Stop(); }
    }

    [Fact]
    public async Task NoHandoffBeforePlaybackCompletes()
    {
        var entered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var battle = new BattleViewModel(() => new LocalMatchSession(),
            () => new FramePlaybackController(async (_, token) =>
            {
                entered.TrySetResult(true);
                await release.Task.WaitAsync(token);
            }));
        Task? pending = null;
        try
        {
            await Wait(battle);
            battle.AcceptHandoff();
            pending = Wait(battle);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.True(battle.IsTurnRunning);
            Assert.False(battle.IsHandoff);
            Assert.False(battle.CanAcceptHandoff);
            Assert.Null(battle.HandoffMessage);
            Assert.False(battle.CanEdit);
            battle.AcceptHandoff();
            release.TrySetResult(true);
            await pending.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.False(battle.IsTurnRunning);
            Assert.Equal(6, battle.Frame);
            Assert.True(battle.IsHandoff);
            Assert.False(battle.HandoffToSecondPlayer);
            Assert.True(battle.CanAcceptHandoff);
        }
        finally
        {
            release.TrySetResult(true);
            battle.Stop();
            if (pending is not null) await pending;
        }
    }

    [Fact]
    public async Task PlaybackFailureDoesNotExposePreparedHandoff()
    {
        var battle = new BattleViewModel(() => new LocalMatchSession(),
            () => new FramePlaybackController((_, _) => Task.FromException(new InvalidOperationException("Playback test"))));
        try
        {
            await Wait(battle);
            battle.AcceptHandoff();
            await Wait(battle);
            Assert.NotNull(battle.TurnError);
            Assert.True(battle.ShowTerminalStatus);
            Assert.False(battle.IsHandoff);
            Assert.False(battle.CanAcceptHandoff);
            Assert.False(battle.CanEdit);
            Assert.Null(battle.HandoffMessage);
            battle.AcceptHandoff();
            Assert.False(battle.CanEdit);
        }
        finally { battle.Stop(); }
    }

    [Fact]
    public async Task RestartClearsInterWindowHandoff()
    {
        var battle = CreateBattle();
        try
        {
            await Wait(battle);
            battle.AcceptHandoff();
            await Wait(battle);
            Assert.True(battle.IsHandoff);
            battle.RestartMatch();
            Assert.False(battle.IsHandoff);
            Assert.False(battle.CanAcceptHandoff);
            Assert.True(battle.IsBlueActive);
            Assert.Equal(0, battle.Frame);
        }
        finally { battle.Stop(); }
    }

    [Fact]
    public async Task FinishedMatchDoesNotTransferControl()
    {
        var battle = CreateBattle(4);
        try
        {
            await Wait(battle);
            battle.AcceptHandoff();
            await Wait(battle);
            Assert.True(battle.IsMatchFinished);
            Assert.False(battle.IsHandoff);
            Assert.False(battle.CanAcceptHandoff);
            Assert.Null(battle.HandoffMessage);
            Assert.False(battle.CanEdit);
        }
        finally { battle.Stop(); }
    }
}
