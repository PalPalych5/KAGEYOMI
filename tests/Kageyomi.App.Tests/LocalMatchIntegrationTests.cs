using Xunit;
using Kageyomi.App.Multiplayer;
using Kageyomi.App.Models;
using Kageyomi.App.ViewModels;
using Kageyomi.Core;
using Kageyomi.Rendering.Models;

namespace Kageyomi.App.Tests;

/// <summary>
/// Сквозная проверка App -> Core -> App -> Rendering.
/// Заменяется только задержка воспроизведения: игровой расчёт настоящий.
/// </summary>
public sealed class LocalMatchIntegrationTests
{
    private static BattleViewModel CreateBattle() =>
        new(() => new LocalMatchSession(),
            () => new FramePlaybackController((_, _) => Task.CompletedTask));

    [Theory]
    [InlineData(PlayerId.Player1)]
    [InlineData(PlayerId.Player2)]
    public async Task MixedActionsMatchCoreAcrossFourteenDecisionWindows(PlayerId movingPlayer)
    {
        var engine = new SimulationEngine();
        var reference = engine.CreateInitialState();
        var battle = CreateBattle();
        var published = new List<PublishedFrame>();
        var rendered = RenderFrameAdapter.FromSnapshot(battle.Snapshot);
        battle.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName != nameof(BattleViewModel.Snapshot)) return;
            var snapshot = battle.Snapshot;
            rendered = RenderFrameAdapter.FromSnapshot(snapshot, rendered);
            published.Add(new(snapshot, rendered, battle.Frame, battle.Turn,
                battle.Timer, battle.BlueFighter, battle.RedFighter, battle.CanEdit));
        };

        try
        {
            for (int windowIndex = 0; windowIndex < 14; windowIndex++)
            {
                var window = reference.PendingDecisionWindow!;
                var choices = new List<PlayerChoice>();
                int firstPublished = published.Count;
                for (int i = 0; i < window.Prompts.Count; i++)
                {
                    var player = window.Prompts[i].PlayerId;
                    Assert.True(battle.CanEdit);
                    Assert.Equal(player == PlayerId.Player1, battle.IsBlueActive);
                    Assert.Equal(player == PlayerId.Player2, battle.IsRedActive);
                    Assert.Null(battle.InspectedAction);
                    Assert.Null(battle.SelectedPosition);
                    Assert.False(battle.ArmCancel);
                    var before = battle.Snapshot;
                    bool step = player == movingPlayer;
                    string key = step ? "step" : "wait";
                    var option = battle.ActionGroups.SelectMany(g => g.Options)
                        .Single(a => a.Key == key);
                    Assert.True(option.IsAvailable);
                    battle.SelectAction(option);
                    if (step)
                    {
                        // Отступление исключает столкновения в этом сценарии.
                        var fighter = player == PlayerId.Player1 ? before.Player1 : before.Player2;
                        bool pointsLeft = fighter.Facing == FacingDirection.Right;
                        battle.SelectedPosition = battle.MovementPositions.Single(p =>
                            !p.IsNeutral && p.PointsLeft == pointsLeft && p.Intensity!.Level == 2);
                    }
                    choices.Add(new PlayerChoice(player, step
                        ? DecisionChoice.StartMove("step", MoveDirection.Backward, MoveIntensity.Medium)
                        : DecisionChoice.StartMove("wait")));
                    Assert.True(battle.CanLockIn);
                    await battle.LockInAsync();
                    Assert.Null(battle.TurnError);
                    if (i + 1 < window.Prompts.Count)
                    {
                        Assert.True(battle.IsHandoff);
                        Assert.False(battle.CanEdit);
                        Assert.Same(before, battle.Snapshot);
                        Assert.Equal(firstPublished, published.Count);
                        Assert.Null(battle.InspectedAction);
                        Assert.Null(battle.SelectedPosition);
                        battle.AcceptHandoff();
                    }
                }

                var result = engine.ApplyChoicesAndSimulate(reference, choices);
                reference = result.State;
                var actual = published.Skip(firstPublished).ToArray();
                Assert.Equal(result.FrameSnapshots.Count, actual.Length);
                for (int i = 0; i < actual.Length; i++)
                    AssertPublishedFrame(result.FrameSnapshots[i], actual[i]);
                Assert.Equal(reference.FrameIndex, battle.Frame);
                Assert.Equal(reference.TurnIndex, battle.Turn);
                Assert.False(battle.IsTurnRunning);
                var next = reference.PendingDecisionWindow!.Prompts[0].PlayerId;
                var last = window.Prompts[window.Prompts.Count - 1].PlayerId;
                bool mustTransfer = last != next;
                Assert.Equal(mustTransfer, battle.IsHandoff);
                Assert.Equal(!mustTransfer, battle.CanEdit);
                if (mustTransfer)
                {
                    Assert.True(battle.CanAcceptHandoff);
                    Assert.Equal(next == PlayerId.Player2, battle.HandoffToSecondPlayer);
                    Assert.NotNull(battle.HandoffMessage);
                    Assert.False(battle.CanLockIn);
                    var beforeHandoff = battle.Snapshot;
                    int countBeforeHandoff = published.Count;
                    battle.AcceptHandoff();
                    Assert.Same(beforeHandoff, battle.Snapshot);
                    Assert.Equal(countBeforeHandoff, published.Count);
                }
                Assert.False(battle.IsHandoff);
                Assert.True(battle.CanEdit);
                Assert.Equal(next == PlayerId.Player1, battle.IsBlueActive);
                Assert.Equal(next == PlayerId.Player2, battle.IsRedActive);
                Assert.Equal(reference.PendingDecisionWindow!.Prompts.Select(p => p.PlayerId).ToArray(),
                    battle.Snapshot.ActiveDecisionWindow!.Prompts.Select(p => p.PlayerId).ToArray());
            }
            // Суммарная длительность обоих действий различается; проверяем,
            // что были настоящие асимметричные окна и промежуточные позы.
            Assert.Contains(published, p => p.Snapshot.ActiveDecisionWindow?.Prompts.Count == 1);
            Assert.Contains(published, p => movingPlayer == PlayerId.Player1
                ? p.Render.Player1.StepPose is not null : p.Render.Player2.StepPose is not null);
            Assert.Equal(Enumerable.Range(1, battle.Frame).ToArray(),
                published.Select(p => p.Snapshot.FrameIndex).ToArray());
        }
        finally { battle.Stop(); }
    }

    [Fact]
    public async Task TenWaitTurnsKeepFightersAndResourcesStableAndAdvanceTimer()
    {
        var battle = CreateBattle();
        var start = battle.Snapshot;
        var initialBlue = battle.BlueFighter;
        var initialRed = battle.RedFighter;
        int snapshotChanges = 0, timerChanges = 0;
        battle.PropertyChanged += (_, change) =>
        {
            switch (change.PropertyName)
            {
                case nameof(BattleViewModel.Snapshot): snapshotChanges++; break;
                case nameof(BattleViewModel.Timer): timerChanges++; break;
            }
        };
        try
        {
            for (int i = 0; i < 10; i++)
            {
                Assert.True(battle.IsBlueActive);
                await SubmitWait(battle);
                Assert.True(battle.IsHandoff);
                battle.AcceptHandoff();
                Assert.True(battle.IsRedActive);
                await SubmitWait(battle);
                Assert.Null(battle.TurnError);
                Assert.Equal(6 * (i + 1), battle.Frame);
                Assert.True(battle.IsHandoff);
                Assert.False(battle.HandoffToSecondPlayer);
                Assert.False(battle.CanEdit);
                Assert.True(battle.CanAcceptHandoff);
                battle.AcceptHandoff();
                Assert.True(battle.IsBlueActive);
            }
            Assert.Equal(60, battle.Frame);
            Assert.Equal(11, battle.Turn);
            Assert.Equal(MatchClockExpectation.AtElapsedFrame(60), battle.Timer);
            Assert.Equal(start.Player1.Position, battle.Snapshot.Player1.Position);
            Assert.Equal(start.Player2.Position, battle.Snapshot.Player2.Position);
            Assert.Equal(initialBlue.Health, battle.BlueFighter.Health);
            Assert.Equal(initialBlue.MaxHealth, battle.BlueFighter.MaxHealth);
            Assert.Equal(initialBlue.BurstPercent, battle.BlueFighter.BurstPercent);
            Assert.Equal(initialBlue.SuperPercent, battle.BlueFighter.SuperPercent);
            Assert.Equal(initialBlue.AirOptions, battle.BlueFighter.AirOptions);
            Assert.Equal(initialBlue.FreeCancels, battle.BlueFighter.FreeCancels);
            Assert.Equal(initialRed.Health, battle.RedFighter.Health);
            Assert.Equal("Готов", battle.BlueFighter.StatusText);
            Assert.Equal("Готов", battle.RedFighter.StatusText);
            Assert.Equal(60, snapshotChanges);
            Assert.Equal(1, timerChanges);
        }
        finally { battle.Stop(); }
    }

    [Fact]
    public async Task ReturningToMenuDisablesOldBattleAndNewMatchStartsClean()
    {
        var path = Path.Combine(Path.GetTempPath(), $"yomi-integration-{Guid.NewGuid():N}.json");
        var main = new MainViewModel(path);
        try
        {
            main.StartPreparedLocal();
            var old = main.Battle!;
            await SubmitWait(old);
            Assert.True(old.IsHandoff);
            main.IsBattleMenuOpen = true;
            Assert.False(old.CanAcceptHandoff);
            main.ReturnToMenu();
            Assert.Null(main.Battle);
            Assert.True(main.IsMainMenuVisible);
            Assert.False(old.CanEdit);
            Assert.False(old.CanAcceptHandoff);
            main.StartPreparedLocal();
            var fresh = main.Battle!;
            Assert.NotSame(old, fresh);
            Assert.True(fresh.IsBlueActive);
            Assert.False(fresh.IsHandoff);
            Assert.Equal(0, fresh.Frame);
            Assert.Equal(1, fresh.Turn);
            Assert.Equal(MatchClockExpectation.AtElapsedFrame(), fresh.Timer);
            Assert.Null(fresh.InspectedAction);
            old.AcceptHandoff();
            await old.LockInAsync();
            Assert.False(old.CanEdit);
            Assert.Equal(0, old.Frame);
            Assert.Equal(0, fresh.Frame);
        }
        finally
        {
            main.ReturnToMenu();
            if (File.Exists(path)) File.Delete(path);
        }
    }

    private static async Task SubmitWait(BattleViewModel battle)
    {
        battle.SelectAction(battle.ActionGroups.SelectMany(g => g.Options).Single(a => a.Key == "wait"));
        Assert.True(battle.CanLockIn);
        await battle.LockInAsync();
    }

    private static void AssertPublishedFrame(FrameSnapshot expected, PublishedFrame actual)
    {
        var snapshot = actual.Snapshot;
        Assert.Equal(expected.FrameIndex, snapshot.FrameIndex);
        Assert.Equal(expected.TurnIndex, snapshot.TurnIndex);
        Assert.Equal(expected.RemainingMatchFrames, snapshot.RemainingMatchFrames);
        Assert.Equal(expected.MatchStatus, snapshot.MatchStatus);
        Assert.Equal(expected.Player1.Position, snapshot.Player1.Position);
        Assert.Equal(expected.Player2.Position, snapshot.Player2.Position);
        Assert.Equal(expected.Player1.MoveFrame, snapshot.Player1.MoveFrame);
        Assert.Equal(expected.Player2.MoveFrame, snapshot.Player2.MoveFrame);
        Assert.Equal(expected.Player1.CurrentActionId, snapshot.Player1.CurrentActionId);
        Assert.Equal(expected.Player2.CurrentActionId, snapshot.Player2.CurrentActionId);
        Assert.Equal(expected.FrameIndex, actual.HudFrame);
        Assert.Equal(expected.TurnIndex, actual.HudTurn);
        int seconds = (int)Math.Ceiling(expected.RemainingMatchFrames / (double)SimulationConstants.FramesPerSecond);
        Assert.Equal($"{seconds / 60:00}:{seconds % 60:00}", actual.Timer);
        Assert.Equal(expected.FrameIndex, actual.Render.FrameIndex);
        AssertFighter(expected.Player1, actual.Render.Player1, actual.Blue);
        AssertFighter(expected.Player2, actual.Render.Player2, actual.Red);
        Assert.False(actual.CanEdit);
    }

    private static void AssertFighter(FighterSnapshot expected, RenderFighter rendered, FighterHudDisplay hud)
    {
        Assert.Equal(expected.Position.X / (double)SimulationConstants.UnitsPerWorldUnit, rendered.X, 8);
        Assert.Equal(expected.Position.Y / (double)SimulationConstants.UnitsPerWorldUnit, rendered.Y, 8);
        Assert.Equal((int)expected.Facing, rendered.Facing);
        Assert.Equal(expected.Health, hud.Health);
        Assert.Equal(expected.MaxHealth, hud.MaxHealth);
        Assert.Equal(expected.FreeCancelCharges, hud.FreeCancels);
        Assert.Equal(expected.AirOptionsRemaining, hud.AirOptions);
        Assert.Equal((int)Math.Round(100.0 * expected.BurstMeter / SimulationConstants.MaxBurstMeter), hud.BurstPercent);
        Assert.Equal((int)Math.Round(100.0 * expected.SuperMeter / SimulationConstants.MaxSuperMeter), hud.SuperPercent);
        Assert.Equal(expected.ComboHitCount, hud.ComboHitCount);
        Assert.Equal(expected.DISelection, hud.DiSelection);
    }

    private sealed record PublishedFrame(FrameSnapshot Snapshot, RenderFrame Render,
        int HudFrame, int HudTurn, string Timer, FighterHudDisplay Blue,
        FighterHudDisplay Red, bool CanEdit);
}
