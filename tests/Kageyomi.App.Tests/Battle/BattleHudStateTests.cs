using Kageyomi.App.Localization;
using Kageyomi.App.Models;
using Kageyomi.Core;
using Xunit;

namespace Kageyomi.App.Tests.Battle;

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
        Assert.Equal(MatchClockExpectation.AtElapsedFrame(), hud.Timer);
        Assert.Equal(BattleText.PlayerOne, hud.BlueFighter.Name);
        Assert.Equal(BattleText.PlayerTwo, hud.RedFighter.Name);
        Assert.Equal(snapshot.Player1.Health, hud.BlueFighter.Health);
        Assert.Equal(snapshot.Player2.Health, hud.RedFighter.Health);
        Assert.Equal(100, hud.BlueFighter.BurstPercent);
        Assert.Equal(0, hud.RedFighter.SuperPercent);
        Assert.Equal(snapshot.Player1.AirOptionsRemaining, hud.BlueFighter.AirOptions);
        Assert.Equal(snapshot.Player2.FreeCancelCharges, hud.RedFighter.FreeCancels);
        Assert.Equal("Готов", hud.BlueFighter.StatusText);
        Assert.Equal("Готов", hud.RedFighter.StatusText);
        Assert.Equal("Готов", hud.BlueFighter.StatusTooltip);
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

        Assert.Equal(new FighterHudDisplay(BattleText.PlayerOne, 68, 120, 75, 45, 1, 0, "Готов", "Готов"), hud.BlueFighter);
        Assert.Equal(new FighterHudDisplay(BattleText.PlayerTwo, 42, 90, 50, 80, 0, 2, "Готов", "Готов"), hud.RedFighter);
        Assert.Equal(240, hud.Frame);
        Assert.Equal(18, hud.Turn);
        Assert.Equal("00:41", hud.Timer);
    }

    [Fact]
    public void MapsFighterStatesFromCoreSnapshot()
    {
        var engine = new SimulationEngine();
        var initial = engine.CreateSnapshot(engine.CreateInitialState());
        var hitstun = BattleHudState.FromSnapshot(initial with
        {
            Player1 = initial.Player1 with
            {
                AnimationState = FighterAnimationState.Hitstun,
                HitstunFrames = 8
            }
        });
        Assert.Equal("Оглушение", hitstun.BlueFighter.StatusText);
        Assert.Contains("Оглушение, осталось кадров: 8", hitstun.BlueFighter.StatusTooltip);

        var knockdown = BattleHudState.FromSnapshot(initial with
        {
            Player2 = initial.Player2 with
            {
                AnimationState = FighterAnimationState.Knockdown,
                IsKnockedDown = true,
                KnockdownFrames = 5
            }
        });
        Assert.Equal("Сбит с ног", knockdown.RedFighter.StatusText);
        Assert.Contains("Восстановление после падения, осталось кадров: 5", knockdown.RedFighter.StatusTooltip);

        var wakeup = BattleHudState.FromSnapshot(initial with
        {
            Player2 = initial.Player2 with
            {
                AnimationState = FighterAnimationState.Knockdown,
                IsKnockedDown = true,
                KnockdownFrames = 0
            }
        });
        Assert.Equal("Можно подняться", wakeup.RedFighter.StatusText);
        Assert.Contains("Можно подняться", wakeup.RedFighter.StatusTooltip);

        var attack = BattleHudState.FromSnapshot(initial with
        {
            Player1 = initial.Player1 with
            {
                AnimationState = FighterAnimationState.AttackActive,
                CurrentActionId = "quick_strike",
                MovePhase = MovePhase.Active,
                MoveFrame = 4
            }
        });
        Assert.Equal("Быстрый удар · Активная фаза", attack.BlueFighter.StatusText);
        Assert.Contains("Действие: Быстрый удар", attack.BlueFighter.StatusTooltip);
        Assert.Contains("Активная фаза, кадр 4", attack.BlueFighter.StatusTooltip);

        var victory = BattleHudState.FromSnapshot(initial with
        {
            Player1 = initial.Player1 with { AnimationState = FighterAnimationState.Victory }
        });
        Assert.Equal("Победа", victory.BlueFighter.StatusText);

        var burst = BattleHudState.FromSnapshot(initial with
        {
            Player1 = initial.Player1 with
            {
                AnimationState = FighterAnimationState.Burst,
                CurrentActionId = "burst"
            }
        });
        Assert.Equal("Всплеск", burst.BlueFighter.StatusText);
        Assert.Contains("Действие: Всплеск", burst.BlueFighter.StatusTooltip);
    }

    [Fact]
    public void MapsComboAndDiStateToHudModelWithoutNewVisibleElements()
    {
        var engine = new SimulationEngine();
        var initial = engine.CreateSnapshot(engine.CreateInitialState());
        var snapshot = initial with
        {
            Player1 = initial.Player1 with
            {
                ComboHitCount = 3,
                DISelection = DIDirection.UpLeft,
                AnimationState = FighterAnimationState.Hitstun,
                HitstunFrames = 7
            },
            Player2 = initial.Player2 with
            {
                DISelection = DIDirection.DownRight,
                IsKnockedDown = true,
                KnockdownFrames = 4,
                AnimationState = FighterAnimationState.Knockdown
            }
        };

        var hud = BattleHudState.FromSnapshot(snapshot);

        Assert.Equal(3, hud.BlueFighter.ComboHitCount);
        Assert.Equal(DIDirection.UpLeft, hud.BlueFighter.DiSelection);
        Assert.Equal("Вверх-влево", hud.BlueFighter.DiDirectionName);
        Assert.Contains("Комбо: 3", hud.BlueFighter.StatusTooltip);
        Assert.Contains("Влияние на отбрасывание: Вверх-влево", hud.BlueFighter.StatusTooltip);
        Assert.Equal(DIDirection.DownRight, hud.RedFighter.DiSelection);
        Assert.Equal("Вниз-вправо", hud.RedFighter.DiDirectionName);
        Assert.Contains("Влияние на отбрасывание: Вниз-вправо", hud.RedFighter.StatusTooltip);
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
            Assert.Equal(initial.BlueFighter.Name, hud.BlueFighter.Name);
            Assert.Equal(initial.BlueFighter.Health, hud.BlueFighter.Health);
            Assert.Equal(initial.BlueFighter.MaxHealth, hud.BlueFighter.MaxHealth);
            Assert.Equal(initial.BlueFighter.BurstPercent, hud.BlueFighter.BurstPercent);
            Assert.Equal(initial.BlueFighter.SuperPercent, hud.BlueFighter.SuperPercent);
            Assert.Equal(initial.BlueFighter.AirOptions, hud.BlueFighter.AirOptions);
            Assert.Equal(initial.BlueFighter.FreeCancels, hud.BlueFighter.FreeCancels);
            Assert.Equal(initial.RedFighter.Health, hud.RedFighter.Health);
            Assert.Equal(snapshot.Player1.CurrentActionId == "wait" ? "Ожидание" : "Готов",
                hud.BlueFighter.StatusText);
            Assert.Equal(MatchClockExpectation.AtElapsedFrame(snapshot.FrameIndex), hud.Timer);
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
        Assert.Equal(MatchClockExpectation.AtElapsedFrame(), restarted.Timer);
        Assert.Equal(0, restarted.Frame);
        Assert.Equal(1, restarted.Turn);
    }
}
