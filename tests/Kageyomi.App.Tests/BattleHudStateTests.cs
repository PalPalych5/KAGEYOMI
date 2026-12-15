using Xunit;
using Kageyomi.App.Localization;
using Kageyomi.App.Models;
using Kageyomi.Core;

namespace Kageyomi.App.Tests;

public sealed class BattleHudStateTests
{
    [Fact]
    public void InitialHudUsesTheActualCoreSnapshot()
    {
        var engine = new SimulationEngine();
        var snapshot = engine.CreateSnapshot(engine.CreateInitialState());
        var hud = BattleHudState.FromSnapshot(snapshot);

        Assert.Equal(0, hud.Frame);
        Assert.Equal(1, hud.Turn);
        Assert.Equal("00:45", hud.Timer);
        Assert.Equal(BattleText.PlayerOne, hud.BlueFighter.Name);
        Assert.Equal(BattleText.PlayerTwo, hud.RedFighter.Name);
        Assert.Equal(snapshot.Player1.Health, hud.BlueFighter.Health);
        Assert.Equal(snapshot.Player2.Health, hud.RedFighter.Health);
        Assert.Equal(100, hud.BlueFighter.BurstPercent);
        Assert.Equal(0, hud.RedFighter.SuperPercent);
        Assert.Equal(snapshot.Player1.AirOptionsRemaining, hud.BlueFighter.AirOptions);
        Assert.Equal(snapshot.Player2.FreeCancelCharges, hud.RedFighter.FreeCancels);
    }

    [Fact]
    public void MapsDifferentHealthAndResourcesForEachPlayer()
    {
        var engine = new SimulationEngine();
        var initial = engine.CreateSnapshot(engine.CreateInitialState());
        var snapshot = initial with
        {
            FrameIndex = 240,
            TurnIndex = 18,
            RemainingMatchFrames = 2460,
            Player1 = initial.Player1 with
            {
                Health = 68, MaxHealth = 120, BurstMeter = 75,
                SuperMeter = 45, AirOptionsRemaining = 1, FreeCancelCharges = 0
            },
            Player2 = initial.Player2 with
            {
                Health = 42, MaxHealth = 90, BurstMeter = 50,
                SuperMeter = 80, AirOptionsRemaining = 0, FreeCancelCharges = 2
            }
        };
        var hud = BattleHudState.FromSnapshot(snapshot);

        Assert.Equal(new FighterHudDisplay(BattleText.PlayerOne, 68, 120, 75, 45, 1, 0), hud.BlueFighter);
        Assert.Equal(new FighterHudDisplay(BattleText.PlayerTwo, 42, 90, 50, 80, 0, 2), hud.RedFighter);
        Assert.Equal(240, hud.Frame);
        Assert.Equal(18, hud.Turn);
        Assert.Equal("00:41", hud.Timer);
    }

    [Theory]
    [InlineData(2700, "00:45")]
    [InlineData(2699, "00:45")]
    [InlineData(2640, "00:44")]
    [InlineData(61, "00:02")]
    [InlineData(60, "00:01")]
    [InlineData(1, "00:01")]
    [InlineData(0, "00:00")]
    [InlineData(-1, "00:00")]
    [InlineData(3601, "01:01")]
    [InlineData(360000, "100:00")]
    public void TimerUsesRemainingSimulationFrames(int frames, string expected)
    {
        Assert.Equal(expected, BattleHudState.FormatTimer(frames));
    }

    [Fact]
    public void WaitUpdatesFrameAndTurnWithoutChangingFighterHud()
    {
        var engine = new SimulationEngine();
        var state = engine.CreateInitialState();
        var initial = BattleHudState.FromSnapshot(engine.CreateSnapshot(state));
        var result = engine.ApplyChoicesAndSimulate(state,
        [
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("wait")),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
        ]);

        int expectedFrame = 0;
        foreach (var snapshot in result.FrameSnapshots)
        {
            var hud = BattleHudState.FromSnapshot(snapshot);
            Assert.Equal(++expectedFrame, hud.Frame);
            Assert.Equal(snapshot.TurnIndex, hud.Turn);
            Assert.Equal(initial.BlueFighter, hud.BlueFighter);
            Assert.Equal(initial.RedFighter, hud.RedFighter);
            Assert.Equal("00:45", hud.Timer);
        }
        var final = BattleHudState.FromSnapshot(result.FrameSnapshots[^1]);
        Assert.Equal(6, final.Frame);
        Assert.Equal(2, final.Turn);
    }

    [Fact]
    public void TimeoutAndRestartUseTheirOwnSnapshots()
    {
        var engine = new SimulationEngine();
        var state = engine.CreateInitialState(4);
        var result = engine.ApplyChoicesAndSimulate(state,
        [
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("wait")),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
        ]);
        var finished = BattleHudState.FromSnapshot(result.FrameSnapshots[^1]);
        Assert.Equal("00:00", finished.Timer);
        Assert.Equal(4, finished.Frame);

        var restarted = BattleHudState.FromSnapshot(engine.CreateSnapshot(engine.CreateInitialState()));
        Assert.Equal("00:45", restarted.Timer);
        Assert.Equal(0, restarted.Frame);
        Assert.Equal(1, restarted.Turn);
    }
}
