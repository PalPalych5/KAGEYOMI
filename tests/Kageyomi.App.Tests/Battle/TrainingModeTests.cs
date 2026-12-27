using System;
using System.Linq;
using System.Threading.Tasks;
using Kageyomi.App.Multiplayer;
using Kageyomi.App.ViewModels;
using Kageyomi.Core;
using Xunit;

namespace Kageyomi.App.Tests.Battle;

public sealed class TrainingModeTests
{
    [Fact]
    public void TrainingDecisionCollectionAutoAdvancesWithoutHandoff()
    {
        var decisions = new LocalDecisionCollection<int, string>(
            [1, 2], requiresInitialHandoff: true, handoffEnabled: false);

        Assert.False(decisions.IsHandoff);
        Assert.True(decisions.TryGetActivePlayer(out var first));
        Assert.Equal(1, first);
        Assert.True(decisions.TrySubmit(1, "wait"));
        Assert.False(decisions.IsHandoff);
        Assert.True(decisions.TryGetActivePlayer(out var second));
        Assert.Equal(2, second);
        Assert.True(decisions.TrySubmit(2, "step"));
        Assert.True(decisions.IsComplete);
        Assert.False(decisions.IsHandoff);
        Assert.False(decisions.AcceptHandoff());
    }

    [Fact]
    public async Task TrainingSessionResolvesBothChoicesWithoutInterWindowHandoff()
    {
        var session = new LocalMatchSession(trainingMode: true);

        Assert.True(session.IsTraining);
        Assert.False(session.IsHandoff);
        Assert.Equal(PlayerId.Player1, session.ActivePlayer);
        var firstWindow = session.CurrentWindow!;
        Assert.True(session.SubmitChoice(firstWindow.TurnIndex, firstWindow.FrameIndex,
            PlayerId.Player1, DecisionChoice.StartMove("wait")).IsValid);
        Assert.False(session.IsHandoff);
        Assert.Equal(PlayerId.Player2, session.ActivePlayer);
        Assert.True(session.SubmitChoice(firstWindow.TurnIndex, firstWindow.FrameIndex,
            PlayerId.Player2, DecisionChoice.StartMove("wait")).IsValid);
        Assert.True(session.CanResolve);

        await session.ResolveAsync(TestContext.Current.CancellationToken);

        Assert.False(session.IsFinished);
        Assert.False(session.IsHandoff);
        Assert.True(session.CanSubmit);
        Assert.Equal(PlayerId.Player1, session.ActivePlayer);
    }

    [Fact]
    public void HotseatSessionStillRequiresHandoffBetweenPlayers()
    {
        var session = new LocalMatchSession();
        var window = session.CurrentWindow!;

        Assert.False(session.IsTraining);
        Assert.True(session.SubmitChoice(window.TurnIndex, window.FrameIndex,
            PlayerId.Player1, DecisionChoice.StartMove("wait")).IsValid);

        Assert.True(session.IsHandoff);
        Assert.Null(session.ActivePlayer);
        Assert.Equal(PlayerId.Player2, session.NextPlayer);
        Assert.True(session.AcceptHandoff());
        Assert.False(session.IsHandoff);
        Assert.Equal(PlayerId.Player2, session.ActivePlayer);
    }

    [Fact]
    public async Task TrainingBattleViewModelNeverShowsHandoffAndKeepsNames()
    {
        var battle = new BattleViewModel(
            () => new LocalMatchSession(trainingMode: true),
            () => new FramePlaybackController((_, _) => Task.CompletedTask),
            "Ая",
            "Рэн",
            isTraining: true);
        try
        {
            Assert.True(battle.IsTraining);
            Assert.Equal("Ая", battle.PlayerOneName);
            Assert.Equal("Рэн", battle.PlayerTwoName);
            Assert.True(battle.IsBlueActive);
            Assert.False(battle.IsHandoff);

            await SubmitWait(battle);

            Assert.False(battle.IsHandoff);
            Assert.True(battle.IsRedActive);
            Assert.True(battle.CanEdit);
            Assert.Null(battle.HandoffMessage);
            Assert.Equal("Рэн", battle.CurrentPlayer);
            Assert.Equal("Тренировка · Рэн", battle.ActivePlayerLabel);

            await SubmitWait(battle);

            Assert.False(battle.IsHandoff);
            Assert.True(battle.IsBlueActive);
            Assert.Equal("Ая", battle.CurrentPlayer);
            Assert.Equal("Тренировка · Ая", battle.ActivePlayerLabel);
            Assert.Equal(6, battle.Frame);
            Assert.Equal(2, battle.Turn);
            Assert.Equal("Ая", battle.BlueFighter.Name);
            Assert.Equal("Рэн", battle.RedFighter.Name);
        }
        finally
        {
            battle.Stop();
        }
    }

    [Fact]
    public async Task RestartTrainingKeepsModeAndParticipantNames()
    {
        var battle = new BattleViewModel(
            () => new LocalMatchSession(trainingMode: true),
            () => new FramePlaybackController((_, _) => Task.CompletedTask),
            "Ая",
            "Рэн",
            isTraining: true);
        try
        {
            await SubmitWait(battle);
            await SubmitWait(battle);
            Assert.Equal(6, battle.Frame);

            battle.RestartMatch();

            Assert.True(battle.IsTraining);
            Assert.Equal("Ая", battle.PlayerOneName);
            Assert.Equal("Рэн", battle.PlayerTwoName);
            Assert.Equal(0, battle.Frame);
            Assert.True(battle.IsBlueActive);
            Assert.False(battle.IsHandoff);
        }
        finally
        {
            battle.Stop();
        }
    }

    private static async Task SubmitWait(BattleViewModel battle)
    {
        var wait = battle.ActionGroups.SelectMany(group => group.Options).Single(option => option.Key == "wait");
        battle.SelectAction(wait);
        Assert.True(battle.CanLockIn);
        await battle.LockInAsync();
    }
}
