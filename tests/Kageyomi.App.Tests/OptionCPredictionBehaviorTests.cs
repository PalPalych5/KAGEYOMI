using System.Linq;
using System.Threading.Tasks;
using Kageyomi.App.Models;
using Kageyomi.App.Multiplayer;
using Kageyomi.App.ViewModels;
using Kageyomi.App.Views;
using Kageyomi.Core;
using ReactiveUI.Primitives;
using Xunit;

namespace Kageyomi.App.Tests;

public sealed class OptionCPredictionBehaviorTests
{
    private static BattleViewModel CreateBattle() => new(
        () => new LocalMatchSession(),
        () => new FramePlaybackController((_, _) => Task.CompletedTask),
        "Синий", "Красный");

    private static ActionOption FindAction(BattleViewModel battle, string key) =>
        battle.ActionGroups.SelectMany(g => g.Options).Single(o => o.Key == key);

    [Fact]
    public void SwitchingModes_PreservesIndependentOwnAndOpponentSelections()
    {
        var battle = CreateBattle();
        try
        {
            battle.SelectAction(FindAction(battle, "dash"));
            var ownPos = battle.MovementPositions.Last(p => !p.IsNeutral && !p.PointsLeft && p.Intensity is not null);
            battle.SelectedPosition = ownPos;
            Assert.True(battle.CanLockIn);
            Assert.True(battle.PredictionPanel.HasForecast);

            battle.IsEditingOpponentHypothesis = true;
            Assert.False(battle.CanLockIn);
            Assert.True(battle.IsDeckOpponentColor);

            battle.SelectAction(FindAction(battle, "step"));
            var oppPos = battle.MovementPositions.First(p => !p.IsNeutral && p.PointsLeft && p.Intensity is not null);
            battle.SelectedPosition = oppPos;
            Assert.Equal("step", battle.SelectedAction?.Key);
            Assert.Contains("Шаг", battle.PredictionPanel.SelectedOpponent?.Name ?? string.Empty);

            battle.IsEditingOpponentHypothesis = false;
            Assert.True(battle.CanLockIn);
            Assert.False(battle.IsDeckOpponentColor);
            Assert.Equal("dash", battle.SelectedAction?.Key);
            Assert.Equal(ownPos, battle.SelectedPosition);
            Assert.Contains("Шаг", battle.PredictionPanel.SelectedOpponent?.Name ?? string.Empty);
        }
        finally
        {
            battle.Stop();
        }
    }

    [Fact]
    public async Task LockInWhileEditingOpponent_NeverSubmitsHypothesis()
    {
        var battle = CreateBattle();
        try
        {
            battle.SelectAction(FindAction(battle, "wait"));
            battle.IsEditingOpponentHypothesis = true;
            battle.SelectAction(FindAction(battle, "dash"));
            battle.SelectedPosition = battle.MovementPositions.Last(p => !p.IsNeutral && p.PointsLeft && p.Intensity is not null);

            Assert.False(battle.CanLockIn);
            await battle.LockInAsync();
            // Still P1's turn, nothing was submitted!
            Assert.True(battle.IsBlueActive);
            Assert.False(battle.IsHandoff);
            Assert.True(battle.IsEditingOpponentHypothesis);
        }
        finally
        {
            battle.Stop();
        }
    }

    [Fact]
    public void EscapeInOpponentMode_ReturnsToOwnModeAndPreservesBothSelections()
    {
        var battle = CreateBattle();
        try
        {
            battle.SelectAction(FindAction(battle, "wait"));
            battle.IsEditingOpponentHypothesis = true;
            battle.SelectAction(FindAction(battle, "high-block"));
            var hyp = battle.PredictionPanel.SelectedOpponent;

            Assert.True(battle.CancelCurrentSelection());
            Assert.False(battle.IsEditingOpponentHypothesis);
            Assert.Equal("wait", battle.SelectedAction?.Key);
            Assert.Equal(hyp, battle.PredictionPanel.SelectedOpponent);
        }
        finally
        {
            battle.Stop();
        }
    }

    [Fact]
    public void IncompleteOwnAction_PreservedAcrossModeSwitchWithoutCrash()
    {
        var battle = CreateBattle();
        try
        {
            battle.SelectAction(FindAction(battle, "dash"));
            Assert.Null(battle.SelectedPosition);
            Assert.False(battle.CanLockIn);
            Assert.False(battle.PredictionPanel.HasForecast);

            battle.IsEditingOpponentHypothesis = true;
            battle.SelectAction(FindAction(battle, "wait"));
            Assert.False(battle.PredictionPanel.HasForecast);

            battle.IsEditingOpponentHypothesis = false;
            Assert.Equal("dash", battle.SelectedAction?.Key);
            Assert.Null(battle.SelectedPosition);
            Assert.False(battle.CanLockIn);
        }
        finally
        {
            battle.Stop();
        }
    }

    [Fact]
    public void LocalHandoff_ResetsOpponentEditModeAndStaleSelections()
    {
        var battle = CreateBattle();
        try
        {
            battle.SelectAction(FindAction(battle, "wait"));
            battle.IsEditingOpponentHypothesis = true;
            battle.SelectAction(FindAction(battle, "low-block"));
            battle.IsEditingOpponentHypothesis = false;

            Assert.True(battle.CanLockIn);
            battle.LockInCommand.Execute().SubscribeSafe(_ => { });
            if (battle.IsHandoff)
                battle.AcceptHandoff();

            Assert.True(battle.IsRedActive);
            Assert.False(battle.IsEditingOpponentHypothesis);
            Assert.Null(battle.SelectedAction);
            Assert.True(battle.CanEditOpponentHypothesis);
            Assert.True(battle.IsDeckOpponentColor);
        }
        finally
        {
            battle.Stop();
        }
    }

    [Fact]
    public void OpponentContinues_DisablesOpponentTabWithoutHidingState()
    {
        var battle = CreateBattle();
        try
        {
            battle.PredictionPanel.SetOpponentOptions(System.Array.Empty<PredictionHypothesis>());
            battle.PredictionPanel.OpponentRequiresChoice = false;
            Assert.False(battle.CanEditOpponentHypothesis);
            Assert.Contains("продолжает", battle.OpponentTabTooltip);
            battle.IsEditingOpponentHypothesis = true;
            Assert.False(battle.IsEditingOpponentHypothesis);
        }
        finally
        {
            battle.Stop();
        }
    }

    [Fact]
    public void ForecastPulse_SmoothCurveStaysBoundedAndAlternates()
    {
        Assert.Equal(0.0, ForecastPulse.ComputeSmoothPhase(0.0));
        Assert.Equal(0.0, ForecastPulse.ComputeSmoothPhase(0.30));
        var midUp = ForecastPulse.ComputeSmoothPhase(0.45);
        Assert.InRange(midUp, 0.01, 0.99);
        Assert.Equal(1.0, ForecastPulse.ComputeSmoothPhase(0.70));
        var midDown = ForecastPulse.ComputeSmoothPhase(0.93);
        Assert.InRange(midDown, 0.01, 0.99);
        Assert.Equal(0.0, ForecastPulse.ComputeSmoothPhase(1.0));
    }
}
