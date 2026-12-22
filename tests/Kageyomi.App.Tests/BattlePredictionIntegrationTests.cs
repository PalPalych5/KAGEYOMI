using System.Linq;
using System.Threading.Tasks;
using Kageyomi.App.Models;
using Kageyomi.App.Multiplayer;
using Kageyomi.App.ViewModels;
using Kageyomi.Core;
using Kageyomi.Rendering.Models;
using Xunit;

namespace Kageyomi.App.Tests;

public sealed class BattlePredictionIntegrationTests
{
    private static BattleViewModel CreateBattle() => new(
        () => new LocalMatchSession(),
        () => new FramePlaybackController((_, _) => Task.CompletedTask),
        "Синий", "Красный");

    private static ActionOption Action(BattleViewModel battle, string key) =>
        battle.ActionGroups.SelectMany(group => group.Options).Single(option => option.Key == key);

    private static void SelectWaitHypothesis(BattleViewModel battle) =>
        battle.PredictionPanel.SelectedOpponent = battle.PredictionPanel.OpponentOptions.First(option =>
            option.DecisionChoice == DecisionChoice.StartMove("wait"));

    [Fact]
    public void PublicHypothesesAreValidCoreChoices()
    {
        var engine = new SimulationEngine();
        var state = engine.CreateInitialState();
        var snapshot = engine.CreateSnapshot(state);
        var prompt = state.PendingDecisionWindow!.GetPrompt(PlayerId.Player2)!;
        var options = PredictionHypotheses.Create(prompt, snapshot.Player2);

        Assert.NotEmpty(options);
        Assert.All(options, option =>
        {
            Assert.NotNull(option.DecisionChoice);
            Assert.True(engine.ValidateChoice(state, PlayerId.Player2, option.DecisionChoice).IsValid);
        });
        Assert.Contains(options, option =>
            option.DecisionChoice == DecisionChoice.StartMove("step", MoveDirection.Forward, MoveIntensity.Medium));
        Assert.DoesNotContain(options, option =>
            option.DecisionChoice is DecisionChoice.BurstChoice);
    }

    [Fact]
    public void ForecastUpdatesWithOwnActionAndOpponentHypothesis()
    {
        var battle = CreateBattle();
        try
        {
            var initial = battle.Snapshot;
            Assert.False(battle.IsPredictionOpen);
            Assert.True(battle.PredictionPanel.HasOpponentOptions);
            Assert.Equal(DecisionChoice.StartMove("wait"), battle.PredictionPanel.SelectedOpponent?.DecisionChoice);
            Assert.False(battle.PredictionPanel.HasForecast);

            battle.SelectAction(Action(battle, "wait"));
            var forecast = battle.PredictionPanel.Forecast;
            Assert.True(forecast.HasForecast);
            Assert.NotEmpty(battle.PredictionPanel.ForecastFrames);
            var endpoint = battle.PredictionPanel.ForecastFrames[^1];
            Assert.Equal(endpoint.Player1.Health, battle.PredictionPanel.BlueForecastHud!.Health);
            Assert.Equal(endpoint.Player2.Health, battle.PredictionPanel.RedForecastHud!.Health);
            Assert.Equal(PlayerId.Player1, forecast.ActivePlayerId);
            Assert.Equal("Синий", forecast.PlayerName);
            Assert.Equal("Красный", forecast.OpponentName);

            battle.PredictionPanel.SelectedOpponent = battle.PredictionPanel.OpponentOptions.First(option =>
                option.DecisionChoice == DecisionChoice.StartMove("step", MoveDirection.Forward, MoveIntensity.Medium));
            Assert.True(battle.PredictionPanel.HasForecast);
            Assert.NotSame(forecast, battle.PredictionPanel.Forecast);
            Assert.NotEqual(forecast.OpponentActionName, battle.PredictionPanel.Forecast.OpponentActionName);

            battle.SelectAction(Action(battle, "step"));
            Assert.False(battle.PredictionPanel.HasForecast);
            Assert.Empty(battle.PredictionPanel.ForecastFrames);
            Assert.Null(battle.PredictionPanel.BlueForecastHud);
            Assert.Null(battle.PredictionPanel.RedForecastHud);
            battle.SelectedPosition = battle.MovementPositions.First(position =>
                !position.IsNeutral && position.Intensity is not null);
            Assert.True(battle.PredictionPanel.HasForecast);
            Assert.Same(initial, battle.Snapshot);

            var frames = battle.PredictionPanel.ForecastFrames;
            var timeline = RenderFrameTimeline.Build(frames, RenderFrameAdapter.FromSnapshot(initial));
            var final = timeline.GetFrame(timeline.LastFrameIndex);
            Assert.Equal(frames[^1].Player1.Position.X / (double)SimulationConstants.UnitsPerWorldUnit, final.Player1.X);
            Assert.Equal(frames[^1].Player2.Position.X / (double)SimulationConstants.UnitsPerWorldUnit, final.Player2.X);

            battle.IsPredictionOpen = true;
            battle.IsPredictionOpen = false;
            Assert.True(battle.PredictionPanel.HasForecast);
            Assert.Same(frames, battle.PredictionPanel.ForecastFrames);
            Assert.True(battle.CancelCurrentSelection());
            Assert.Empty(battle.PredictionPanel.ForecastFrames);
        }
        finally
        {
            battle.Stop();
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PauseAndResumeKeepOpponentHypothesisInTheSameDecisionWindow(bool keepOwnAction)
    {
        var battle = CreateBattle();
        try
        {
            var initial = battle.Snapshot;
            var own = Action(battle, "wait");
            battle.SelectAction(own);
            var hypothesis = battle.PredictionPanel.OpponentOptions.Single(option =>
                option.DecisionChoice == DecisionChoice.StartMove("step", MoveDirection.Forward, MoveIntensity.Medium));
            battle.PredictionPanel.SelectedOpponent = hypothesis;
            Assert.True(battle.PredictionPanel.HasForecast);

            // Esc может сначала отменить собственное действие, а потом открыть паузу.
            if (!keepOwnAction)
                Assert.True(battle.CancelCurrentSelection());

            battle.SetPlaybackPaused(true);
            Assert.False(battle.CanEdit);
            Assert.Same(hypothesis, battle.PredictionPanel.SelectedOpponent);
            Assert.Contains(hypothesis, battle.PredictionPanel.OpponentOptions);
            Assert.False(battle.PredictionPanel.HasForecast);
            Assert.Empty(battle.PredictionPanel.ForecastFrames);
            Assert.Same(initial, battle.Snapshot);

            battle.SetPlaybackPaused(false);
            Assert.True(battle.CanEdit);
            Assert.Same(hypothesis, battle.PredictionPanel.SelectedOpponent);
            Assert.Equal(keepOwnAction, battle.PredictionPanel.HasForecast);
            if (!keepOwnAction)
                battle.SelectAction(own);

            Assert.True(battle.PredictionPanel.HasForecast);
            Assert.Equal(hypothesis.Name, battle.PredictionPanel.Forecast.OpponentActionName);
            Assert.NotEqual(initial.Player2.Position, battle.PredictionPanel.ForecastFrames[^1].Player2.Position);
            Assert.Same(initial, battle.Snapshot);
        }
        finally
        {
            battle.Stop();
        }
    }

    [Fact]
    public void RestartWhilePausedDiscardsHypothesisFromPreviousMatch()
    {
        var battle = CreateBattle();
        try
        {
            battle.PredictionPanel.SelectedOpponent = battle.PredictionPanel.OpponentOptions.Single(option =>
                option.DecisionChoice == DecisionChoice.StartMove("step", MoveDirection.Forward, MoveIntensity.Medium));
            battle.SetPlaybackPaused(true);
            battle.RestartMatch();
            Assert.Null(battle.PredictionPanel.SelectedOpponent);
            Assert.Empty(battle.PredictionPanel.OpponentOptions);
            Assert.Empty(battle.PredictionPanel.ForecastFrames);

            battle.SetPlaybackPaused(false);
            Assert.Equal(DecisionChoice.StartMove("wait"), battle.PredictionPanel.SelectedOpponent?.DecisionChoice);
            Assert.False(battle.PredictionPanel.HasForecast);
        }
        finally
        {
            battle.Stop();
        }
    }

    [Fact]
    public async Task HandoffClearsPreviousForecastAndUsesSecondPlayerPerspective()
    {
        var battle = CreateBattle();
        try
        {
            battle.IsPredictionOpen = true;
            battle.SelectAction(Action(battle, "step"));
            battle.SelectedPosition = battle.MovementPositions.First(position =>
                !position.IsNeutral && !position.PointsLeft && position.Intensity?.Level == 2);
            SelectWaitHypothesis(battle);
            Assert.True(battle.PredictionPanel.HasForecast);

            await battle.LockInAsync();
            Assert.True(battle.IsHandoff);
            Assert.False(battle.IsPredictionOpen);
            Assert.False(battle.PredictionPanel.HasForecast);
            Assert.Empty(battle.PredictionPanel.ForecastFrames);
            Assert.Null(battle.PredictionPanel.SelectedOpponent);
            Assert.Empty(battle.PredictionPanel.OpponentOptions);

            battle.AcceptHandoff();
            Assert.False(battle.IsPredictionOpen);
            battle.SelectAction(Action(battle, "wait"));
            Assert.Equal(DecisionChoice.StartMove("wait"), battle.PredictionPanel.SelectedOpponent?.DecisionChoice);
            var forecast = battle.PredictionPanel.Forecast;
            Assert.True(forecast.HasForecast);
            Assert.Equal(PlayerId.Player2, forecast.ActivePlayerId);
            Assert.Equal("Красный", forecast.PlayerName);
            Assert.Equal("Синий", forecast.OpponentName);
            Assert.False(forecast.IsPlayerOnePerspective);
            Assert.Equal(0, battle.Snapshot.FrameIndex);
            Assert.Equal(battle.Snapshot.Player1.Position, battle.PredictionPanel.ForecastFrames[^1].Player1.Position);
        }
        finally
        {
            battle.Stop();
        }
    }

    [Fact]
    public async Task AsymmetricWindowCalculatesWithoutAnOpponentHypothesis()
    {
        var battle = CreateBattle();
        try
        {
            battle.SelectAction(Action(battle, "step"));
            battle.SelectedPosition = battle.MovementPositions.First(position =>
                !position.IsNeutral && !position.PointsLeft && position.Intensity?.Level == 2);
            await battle.LockInAsync();
            battle.AcceptHandoff();
            battle.SelectAction(Action(battle, "wait"));
            await battle.LockInAsync();

            Assert.True(battle.CanEdit);
            battle.IsPredictionOpen = true;
            Assert.False(battle.PredictionPanel.OpponentRequiresChoice);
            Assert.Empty(battle.PredictionPanel.OpponentOptions);

            battle.SelectAction(Action(battle, "wait"));
            Assert.True(battle.PredictionPanel.HasForecast);
            Assert.Equal(PlayerId.Player2, battle.PredictionPanel.Forecast.ActivePlayerId);
            Assert.StartsWith("Продолжает", battle.PredictionPanel.Forecast.OpponentActionName);
        }
        finally
        {
            battle.Stop();
        }
    }
}
