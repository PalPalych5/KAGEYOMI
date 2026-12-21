using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Xunit;
using Kageyomi.App.Localization;
using Kageyomi.App.Models;
using Kageyomi.App.Multiplayer;
using Kageyomi.App.ViewModels;
using Kageyomi.Core;

namespace Kageyomi.App.Tests;

public sealed class BattleActionIntegrationTests
{
    private static BattleViewModel CreateBattle(
        SimulationEngine engine,
        GameState? state = null,
        string? playerOneName = null,
        string? playerTwoName = null)
    {
        var initial = state;
        return new BattleViewModel(
            () => initial is null
                ? new LocalMatchSession(engine)
                : new LocalMatchSession(engine, initial.Clone()),
            () => new FramePlaybackController((_, _) => Task.CompletedTask),
            playerOneName,
            playerTwoName);
    }

    private static GameState WithPrompt(
        SimulationEngine engine,
        GameState state,
        DecisionReason reason,
        params PlayerId[] players)
    {
        var prompts = players
            .Select(player => new PlayerDecisionPrompt(
                player,
                [reason],
                engine.GetAvailableChoices(state, player)))
            .ToArray();
        state.PendingDecisionWindow = new DecisionWindow(state.TurnIndex, state.FrameIndex, prompts);
        return state;
    }

    private static GameState WithPromptReasons(
        SimulationEngine engine,
        GameState state,
        DecisionReason[] reasons,
        params PlayerId[] players)
    {
        var prompts = players
            .Select(player => new PlayerDecisionPrompt(
                player,
                reasons,
                engine.GetAvailableChoices(state, player)))
            .ToArray();
        state.PendingDecisionWindow = new DecisionWindow(state.TurnIndex, state.FrameIndex, prompts);
        return state;
    }

    private static ActionOption FindAction(BattleViewModel battle, string key) =>
        battle.ActionGroups.SelectMany(group => group.Options).Single(option => option.Key == key);

    [Fact]
    public async Task JumpCanBeConfirmedThroughSpatialPicker()
    {
        var engine = new SimulationEngine();
        var battle = CreateBattle(engine);
        try
        {
            var jump = FindAction(battle, "jump");
            battle.SelectAction(jump);

            Assert.False(battle.IsFacingLeft);
            Assert.True(jump.IsAvailable);
            Assert.True(battle.ShowJump);
            Assert.Equal(6, battle.JumpOptions.Count);
            Assert.False(battle.CanLockIn);

            battle.SpatialSelection = battle.JumpOptions.Single(option => option.Name == "Высоко вперёд");
            Assert.True(battle.CanLockIn);

            await battle.LockInAsync();
            Assert.True(battle.IsHandoff);
            var changed = new List<string?>();
            battle.PropertyChanged += (_, change) => changed.Add(change.PropertyName);
            battle.AcceptHandoff();
            Assert.True(battle.IsRedActive);
            Assert.True(battle.IsFacingLeft);
            Assert.Contains(nameof(BattleViewModel.IsFacingLeft), changed);

            battle.SelectAction(FindAction(battle, "wait"));
            Assert.True(battle.CanLockIn);
            await battle.LockInAsync();

            Assert.Null(battle.TurnError);
            Assert.True(battle.Frame > 0);
            Assert.True(battle.Snapshot.Player1.Position.Y > 0);
        }
        finally
        {
            battle.Stop();
        }
    }

    [Fact]
    public async Task DodgeRequiresDirectionAndCanBeConfirmed()
    {
        var engine = new SimulationEngine();
        var battle = CreateBattle(engine);
        try
        {
            var dodge = FindAction(battle, "dodge");
            battle.SelectAction(dodge);

            Assert.True(dodge.IsAvailable);
            Assert.True(battle.ShowDirection);
            Assert.Equal(2, battle.DirectionPositions.Count);
            Assert.False(battle.CanLockIn);

            battle.SelectedDirectionPosition = battle.DirectionPositions[0];
            Assert.True(battle.CanLockIn);

            await battle.LockInAsync();
            Assert.True(battle.IsHandoff);
            battle.AcceptHandoff();
            battle.SelectAction(FindAction(battle, "wait"));
            await battle.LockInAsync();

            Assert.Null(battle.TurnError);
            Assert.True(battle.Frame > 0);
        }
        finally
        {
            battle.Stop();
        }
    }

    [Fact]
    public void DashFiltersInvalidMediumIntensity()
    {
        var engine = new SimulationEngine();
        var battle = CreateBattle(engine);
        try
        {
            var dash = FindAction(battle, "dash");
            battle.SelectAction(dash);

            Assert.True(battle.ShowParameters);
            var selectable = battle.MovementPositions.Where(position => !position.IsNeutral).ToArray();
            Assert.NotEmpty(selectable);
            Assert.DoesNotContain(selectable, position => position.Intensity?.Level == 2);

            battle.SelectedPosition = selectable[0];
            Assert.True(battle.CanLockIn);
        }
        finally
        {
            battle.Stop();
        }
    }

    [Theory]
    [InlineData(PlayerId.Player1, MoveDirection.Forward, 1400)]
    [InlineData(PlayerId.Player1, MoveDirection.Backward, -1400)]
    [InlineData(PlayerId.Player2, MoveDirection.Forward, -1400)]
    [InlineData(PlayerId.Player2, MoveDirection.Backward, 1400)]
    public async Task TechRollCanBeConfirmedInBothDirectionsForBothPlayers(
        PlayerId player,
        MoveDirection direction,
        int expectedDeltaX)
    {
        var engine = new SimulationEngine();
        var state = engine.CreateInitialState();
        state.Player1.Position = new IntVector2(-6000, state.Arena.FloorY);
        state.Player2.Position = new IntVector2(6000, state.Arena.FloorY);
        var subject = state.GetFighter(player);
        var opponent = player == PlayerId.Player1 ? state.Player2 : state.Player1;
        subject.IsKnockedDown = true;
        subject.KnockdownFrames = 0;
        subject.Grounded = true;
        subject.CurrentMoveId = null;
        subject.HitstunFrames = 0;
        subject.BlockstunFrames = 0;
        opponent.CurrentMoveId = "heavy_strike";
        opponent.MoveFrame = 0;
        opponent.MovePhase = MovePhase.Startup;
        state.PendingDecisionWindow = new DecisionWindow(
            state.TurnIndex,
            state.FrameIndex,
            [new PlayerDecisionPrompt(player, [DecisionReason.Wakeup], engine.GetAvailableChoices(state, player))]);

        var battle = CreateBattle(engine, state);
        try
        {
            Assert.Equal("Восстановление", battle.DecisionCardTitle);
            Assert.Equal("Выберите способ подъёма", battle.DecisionCardExplanation);
            Assert.Null(battle.DecisionCardCost);
            Assert.True(battle.TechRoll.IsAvailable);
            Assert.Equal(PickerKind.Direction, battle.TechRoll.Picker);

            battle.SelectAction(battle.TechRoll);
            Assert.True(battle.ShowDirection);
            Assert.False(battle.CanLockIn);

            var directionPosition = battle.DirectionPositions.Single(p => p.Direction == direction);
            bool subjectFacesRight = subject.Facing == FacingDirection.Right;
            bool expectedPointsLeft = direction == MoveDirection.Forward
                ? !subjectFacesRight
                : subjectFacesRight;
            Assert.Equal(expectedPointsLeft, directionPosition.PointsLeft);
            Assert.Equal("distance-1", directionPosition.MarkerKey);

            battle.SelectedDirectionPosition = directionPosition;
            Assert.True(battle.CanLockIn);

            int startX = subject.Position.X;
            await battle.LockInAsync();

            Assert.Null(battle.TurnError);
            Assert.True(battle.Frame >= 14, $"Frame={battle.Frame}");
            var final = player == PlayerId.Player1 ? battle.Snapshot.Player1 : battle.Snapshot.Player2;
            Assert.Equal(startX + expectedDeltaX, final.Position.X);
            Assert.False(final.IsKnockedDown);
            Assert.Equal(0, final.KnockdownFrames);
            Assert.Null(final.CurrentActionId);
            Assert.Equal(FighterAnimationState.Idle, final.AnimationState);
            Assert.Equal(0, final.HitstunFrames);
            Assert.Equal(0, final.BlockstunFrames);
            Assert.True(battle.Snapshot.ActiveDecisionWindow!.RequiresPlayer(player));
            Assert.Equal(
                DecisionReason.Ready,
                battle.Snapshot.ActiveDecisionWindow.GetPrompt(player)!.Reasons.Single());
            Assert.Equal("Выберите действие", battle.DecisionCardTitle);
            Assert.Null(battle.DecisionCardExplanation);
            Assert.False(battle.HasDecisionCardCost);
        }
        finally
        {
            battle.Stop();
        }
    }

    [Fact]
    public async Task AirDashCanBeConfirmedAndConsumesAirOption()
    {
        var engine = new SimulationEngine();
        var state = engine.CreateInitialState();
        state.Player1.Grounded = false;
        state.Player1.Position = new IntVector2(state.Player1.Position.X, 2000);
        state.Player1.AirOptionsRemaining = 1;
        state.Player2.CurrentMoveId = "heavy_strike";
        state.Player2.MoveFrame = 0;
        state.Player2.MovePhase = MovePhase.Startup;
        WithPrompt(engine, state, DecisionReason.Ready, PlayerId.Player1);

        var battle = CreateBattle(engine, state);
        try
        {
            var airDash = FindAction(battle, "air-dash");
            Assert.True(airDash.IsAvailable);
            Assert.True(airDash.HasResourceCost);
            battle.SelectAction(airDash);
            Assert.True(battle.ShowDirection);

            int startX = battle.Snapshot.Player1.Position.X;
            battle.SelectedDirectionPosition = battle.DirectionPositions
                .Single(position => position.Direction == MoveDirection.Forward);
            Assert.True(battle.CanLockIn);

            await battle.LockInAsync();

            Assert.Null(battle.TurnError);
            Assert.True(battle.Frame > 0, $"Frame={battle.Frame}");
            Assert.Equal(0, battle.Snapshot.Player1.AirOptionsRemaining);
            Assert.True(battle.Snapshot.Player1.Position.X > startX,
                $"startX={startX}, endX={battle.Snapshot.Player1.Position.X}, frame={battle.Frame}");
        }
        finally
        {
            battle.Stop();
        }
    }

    [Fact]
    public async Task DirectionSelectionKeepsStableItemsSourceAndBothDirectionsWork()
    {
        var engine = new SimulationEngine();
        var battle = CreateBattle(engine);
        try
        {
            battle.SelectAction(FindAction(battle, "dodge"));
            var directions = battle.DirectionPositions;
            Assert.Equal(2, directions.Count);

            var changed = new List<string?>();
            battle.PropertyChanged += (_, change) => changed.Add(change.PropertyName);

            battle.SelectedDirectionPosition = directions[0];
            Assert.Same(directions, battle.DirectionPositions);
            Assert.Same(directions[0], battle.SelectedDirectionPosition);
            Assert.DoesNotContain(nameof(BattleViewModel.DirectionPositions), changed);
            Assert.True(battle.CanLockIn);

            battle.SelectedDirectionPosition = directions[1];
            Assert.Same(directions, battle.DirectionPositions);
            Assert.Same(directions[1], battle.SelectedDirectionPosition);
            Assert.DoesNotContain(nameof(BattleViewModel.DirectionPositions), changed);
            Assert.True(battle.CanLockIn);
        }
        finally
        {
            battle.Stop();
        }
    }

    [Fact]
    public void JumpSelectionKeepsStableOptionsAndDoesNotRebuildPicker()
    {
        var engine = new SimulationEngine();
        var battle = CreateBattle(engine);
        try
        {
            battle.SelectAction(FindAction(battle, "jump"));
            var options = battle.JumpOptions;
            Assert.Equal(6, options.Count);

            var changed = new List<string?>();
            battle.PropertyChanged += (_, change) => changed.Add(change.PropertyName);

            battle.SpatialSelection = options[0];
            Assert.Same(options, battle.JumpOptions);
            Assert.DoesNotContain(nameof(BattleViewModel.JumpOptions), changed);
            Assert.True(battle.CanLockIn);

            battle.SpatialSelection = options[3];
            Assert.Same(options, battle.JumpOptions);
            Assert.Same(options[3], battle.SpatialSelection);
            Assert.DoesNotContain(nameof(BattleViewModel.JumpOptions), changed);
            Assert.True(battle.CanLockIn);
        }
        finally
        {
            battle.Stop();
        }
    }

    [Theory]
    [InlineData(PlayerId.Player1, false)]
    [InlineData(PlayerId.Player1, true)]
    [InlineData(PlayerId.Player2, false)]
    [InlineData(PlayerId.Player2, true)]
    public async Task AllJumpTrajectoriesFollowFighterFacingIncludingAfterSideSwap(PlayerId player, bool swapped)
    {
        var engine = new SimulationEngine();
        bool facesRight = (player == PlayerId.Player1) != swapped;

        foreach (var definition in BattleParameters.Jump)
        {
            var state = engine.CreateInitialState();
            var subject = player == PlayerId.Player1 ? state.Player1 : state.Player2;
            var opponent = player == PlayerId.Player1 ? state.Player2 : state.Player1;
            subject.Position = new IntVector2(facesRight ? -6000 : 6000, state.Arena.FloorY);
            subject.Facing = facesRight ? FacingDirection.Right : FacingDirection.Left;
            subject.Grounded = true;
            opponent.Position = new IntVector2(facesRight ? 6000 : -6000, state.Arena.FloorY);
            opponent.Facing = facesRight ? FacingDirection.Left : FacingDirection.Right;
            opponent.Grounded = true;
            opponent.CurrentMoveId = "heavy_strike";
            opponent.MoveFrame = 0;
            opponent.MovePhase = MovePhase.Startup;
            state.PendingDecisionWindow = new DecisionWindow(
                state.TurnIndex,
                state.FrameIndex,
                [new PlayerDecisionPrompt(player, [DecisionReason.Ready], engine.GetAvailableChoices(state, player))]);

            var battle = CreateBattle(engine, state);
            try
            {
                Assert.Equal(player == PlayerId.Player2, battle.IsSecondPlayer);
                Assert.Equal(!facesRight, battle.IsFacingLeft);

                battle.SelectAction(FindAction(battle, "jump"));
                Assert.True(battle.ShowJump);
                var selected = battle.JumpOptions.Single(option => option.Name == definition.Name);
                battle.SpatialSelection = selected;
                Assert.True(battle.CanLockIn, $"{player}, swapped={swapped}, {definition.Name}: jump was not lockable.");

                int startX = (player == PlayerId.Player1 ? battle.Snapshot.Player1 : battle.Snapshot.Player2).Position.X;
                await battle.LockInAsync();

                Assert.Null(battle.TurnError);
                var finalFighter = player == PlayerId.Player1 ? battle.Snapshot.Player1 : battle.Snapshot.Player2;
                int deltaX = finalFighter.Position.X - startX;
                var direction = BattleParameters.GetJumpDirection(definition);
                if (direction == MoveDirection.Neutral)
                {
                    Assert.Equal(0, deltaX);
                }
                else
                {
                    int expectedSign = (direction == MoveDirection.Forward ? 1 : -1) * (facesRight ? 1 : -1);
                    Assert.True(
                        Math.Sign(deltaX) == expectedSign,
                        $"{player}, swapped={swapped}, {definition.Name}, facesRight={facesRight}: " +
                        $"startX={startX}, endX={finalFighter.Position.X}, expected sign {expectedSign}.");
                }
            }
            finally
            {
                battle.Stop();
            }
        }
    }

    [Fact]
    public async Task FighterStatusReturnsToReadyAfterActionCompletes()
    {
        var engine = new SimulationEngine();
        var state = engine.CreateInitialState();
        state.Player2.CurrentMoveId = "heavy_strike";
        state.Player2.MoveFrame = 0;
        state.Player2.MovePhase = MovePhase.Startup;
        WithPrompt(engine, state, DecisionReason.Ready, PlayerId.Player1);

        var battle = CreateBattle(engine, state);
        try
        {
            var step = FindAction(battle, "step");
            battle.SelectAction(step);
            Assert.True(battle.ShowParameters);
            battle.SelectedPosition = battle.MovementPositions
                .Last(position => !position.IsNeutral && position.Intensity?.Level == 3);
            Assert.True(battle.CanLockIn);

            await battle.LockInAsync();

            Assert.Null(battle.TurnError);
            Assert.True(battle.Frame >= 10);
            Assert.Null(battle.Snapshot.Player1.CurrentActionId);
            Assert.Equal(FighterAnimationState.Idle, battle.Snapshot.Player1.AnimationState);
            Assert.Equal("Готов", battle.BlueFighter.StatusText);
            Assert.Equal("Готов", battle.BlueFighter.StatusTooltip);
        }
        finally
        {
            battle.Stop();
        }
    }

    [Fact]
    public async Task AttacksWhiffAtSpawnAndHitAfterClosingDistance()
    {
        var engine = new SimulationEngine();
        var battle = CreateBattle(engine);
        try
        {
            int initialDistance = Math.Abs(
                battle.Snapshot.Player2.Position.X - battle.Snapshot.Player1.Position.X);
            Assert.Equal(3000, initialDistance);

            int steps = 0;
            bool attackStarted = false;
            int iterations = 0;
            while (battle.Snapshot.Player2.Health == 100 && iterations++ < 40)
            {
                if (battle.IsHandoff)
                {
                    battle.AcceptHandoff();
                    continue;
                }
                if (!battle.CanEdit)
                    break;

                bool playerOne = !battle.IsSecondPlayer;
                ActionOption option;
                if (playerOne && steps < 2)
                {
                    option = FindAction(battle, "step");
                    battle.SelectAction(option);
                    battle.SelectedPosition = battle.MovementPositions
                        .Last(position => !position.IsNeutral &&
                            position.Intensity?.Level == 3 &&
                            position.PointsLeft == battle.IsSecondPlayer);
                    steps++;
                }
                else if (playerOne)
                {
                    option = FindAction(battle, "quick-strike");
                    battle.SelectAction(option);
                    attackStarted = true;
                }
                else
                {
                    option = FindAction(battle, "wait");
                    battle.SelectAction(option);
                }

                Assert.True(battle.CanLockIn, $"iter={iterations}, option={option.Key}");
                await battle.LockInAsync();
            }

            Assert.True(steps >= 2);
            Assert.True(attackStarted);
            Assert.Equal(94, battle.Snapshot.Player2.Health);
            Assert.True(battle.HasBattleHistory);
            var latest = battle.BattleHistory[^1];
            Assert.Equal(battle.BattleHistory.Count, battle.BattleHistoryRecent.Count);
            Assert.Equal(battle.BattleHistory[^1], battle.BattleHistoryRecent[0]);
            Assert.Equal("Быстрый удар", latest.EventText);
            Assert.Equal(6, latest.Damage);
            Assert.Equal("−6", latest.DamageText);
            Assert.Null(latest.Consequence);
            Assert.Equal($"{latest.ActorLabel} Быстрый удар −6", latest.PlainText);
            Assert.DoesNotContain("HP", latest.PlainText);
            Assert.DoesNotContain("«", latest.PlainText);
            Assert.DoesNotContain("→", latest.PlainText);
            Assert.DoesNotContain("урона", latest.PlainText);
            Assert.DoesNotContain("Попадание", latest.PlainText);
            Assert.DoesNotContain("применяет", latest.PlainText);
        }
        finally
        {
            battle.Stop();
        }
    }

    [Fact]
    public async Task FighterHudTooltipUpdatesWhenFighterStateChanges()
    {
        var engine = new SimulationEngine();
        var state = engine.CreateInitialState();
        state.Player1.Position = new IntVector2(-350, state.Arena.FloorY);
        state.Player2.Position = new IntVector2(350, state.Arena.FloorY);
        WithPrompt(engine, state, DecisionReason.Ready, PlayerId.Player1, PlayerId.Player2);

        var battle = CreateBattle(engine, state, "Ая", "Рэн");
        var redChanges = new List<string?>();
        try
        {
            Assert.Equal("Готов", battle.RedFighter.StatusTooltip);
            battle.PropertyChanged += (_, change) =>
            {
                if (change.PropertyName == nameof(BattleViewModel.RedFighter))
                    redChanges.Add(battle.RedFighter.StatusTooltip);
            };

            battle.SelectAction(FindAction(battle, "quick-strike"));
            await battle.LockInAsync();
            battle.AcceptHandoff();
            battle.SelectAction(FindAction(battle, "wait"));
            await battle.LockInAsync();

            Assert.Null(battle.TurnError);
            Assert.NotEmpty(redChanges);
            Assert.Contains("Оглушение, осталось кадров:", battle.RedFighter.StatusTooltip);
            Assert.Contains("Влияние на отбрасывание:", battle.RedFighter.StatusTooltip);
            Assert.NotEqual("Готов", battle.RedFighter.StatusTooltip);
        }
        finally
        {
            battle.Stop();
        }
    }

    [Fact]
    public async Task CombatEventsDecisionReasonAndStatusUpdateDuringBattle()
    {
        var engine = new SimulationEngine();
        var state = engine.CreateInitialState();
        state.Player1.Position = new IntVector2(-350, state.Arena.FloorY);
        state.Player2.Position = new IntVector2(350, state.Arena.FloorY);
        WithPrompt(engine, state, DecisionReason.Ready, PlayerId.Player1, PlayerId.Player2);

        var battle = CreateBattle(engine, state, "Ая", "Рэн");
        var redStatuses = new List<string>();
        try
        {
            Assert.Equal("Выберите действие", battle.DecisionCardTitle);
            Assert.Null(battle.DecisionCardExplanation);
            Assert.False(battle.HasDecisionCardCost);
            battle.PropertyChanged += (_, change) =>
            {
                if (change.PropertyName == nameof(BattleViewModel.RedFighter))
                    redStatuses.Add(battle.RedFighter.StatusText);
            };

            battle.SelectAction(FindAction(battle, "quick-strike"));
            Assert.True(battle.CanLockIn);
            await battle.LockInAsync();

            Assert.True(battle.IsHandoff);
            Assert.False(battle.HasBattleHistory);
            Assert.Empty(battle.BattleHistory);
            Assert.NotNull(battle.HandoffMessage);
            Assert.Equal("Выберите действие", battle.DecisionCardTitle);
            Assert.Null(battle.DecisionCardExplanation);
            Assert.False(battle.HasDecisionCardCost);

            battle.AcceptHandoff();
            battle.SelectAction(FindAction(battle, "wait"));
            await battle.LockInAsync();

            Assert.Null(battle.TurnError);
            Assert.True(battle.Frame > 0);
            Assert.Equal(94, battle.Snapshot.Player2.Health);
            Assert.True(battle.HasBattleHistory);
            var entry = Assert.Single(battle.BattleHistory);
            Assert.True(entry.IsLatest);
            Assert.Equal("Ая", entry.ActorName);
            Assert.Equal(BattleHistoryTone.PlayerOne, entry.ActorTone);
            Assert.Equal("Быстрый удар", entry.EventText);
            Assert.Equal(6, entry.Damage);
            Assert.Equal("−6", entry.DamageText);
            Assert.Null(entry.Consequence);
            Assert.Equal("Ая: Быстрый удар −6", entry.PlainText);
            Assert.DoesNotContain("Рэн", entry.PlainText);
            Assert.DoesNotContain("HP", entry.PlainText);
            Assert.DoesNotContain("«", entry.PlainText);
            Assert.DoesNotContain("→", entry.PlainText);
            Assert.DoesNotContain("урона", entry.PlainText);
            Assert.DoesNotContain("Попадание", entry.PlainText);
            Assert.DoesNotContain("Player", entry.PlainText);
            Assert.Contains("Оглушение", redStatuses);

            battle.RestartMatch();
            Assert.False(battle.HasBattleHistory);
            Assert.Empty(battle.BattleHistory);
        }
        finally
        {
            battle.Stop();
        }
    }

    [Fact]
    public async Task HitCancelUsesActionTileAndRecordsChronicle()
    {
        var engine = new SimulationEngine();
        var state = engine.CreateInitialState();
        state.Player1.CurrentMoveId = "quick_strike";
        state.Player1.MoveFrame = 5;
        state.Player1.HasPendingHitCancel = true;
        state.Player2.HitstunFrames = 10;
        WithPrompt(engine, state, DecisionReason.HitCancelOpportunity, PlayerId.Player1);
        var battle = CreateBattle(engine, state);
        try
        {
            Assert.Equal("Продолжение серии", battle.DecisionCardTitle);
            Assert.Equal("Выберите новый приём", battle.DecisionCardExplanation);
            Assert.Equal("Без расхода зарядов", battle.DecisionCardCost);
            Assert.Equal("Оставить приём", battle.Hold.Name);
            Assert.Contains("заряд отмены не тратится", battle.Hold.Description);
            var sweep = FindAction(battle, "sweep");
            Assert.True(sweep.IsAvailable);
            Assert.Equal(ChoiceKind.StartMove, sweep.CoreChoice!.Kind);
            battle.SelectAction(sweep);
            Assert.True(battle.CanLockIn);
            Assert.Equal("Без расхода зарядов", battle.DecisionCardCost);
            Assert.Equal("Подтвердить: новый приём после попадания, без расхода зарядов.", battle.ConfirmationHelp);

            await battle.LockInAsync();

            Assert.Null(battle.TurnError);
            Assert.Equal(2, battle.Snapshot.Player1.FreeCancelCharges);
            Assert.Contains(battle.BattleHistory, entry => entry.EventText == "Продолжение серии");
        }
        finally
        {
            battle.Stop();
        }
    }

    [Theory]
    [InlineData(PlayerId.Player1)]
    [InlineData(PlayerId.Player2)]
    public async Task DiCanBeConfirmedForBothPlayersAndUpdatesHudModel(PlayerId player)
    {
        var engine = new SimulationEngine();
        var state = engine.CreateInitialState();
        var subject = state.GetFighter(player);
        subject.HitstunFrames = 20;
        subject.HasPendingHitReaction = true;
        WithPromptReasons(engine, state,
            [DecisionReason.HitReaction, DecisionReason.BurstOpportunity], player);
        var battle = CreateBattle(engine, state);
        try
        {
            Assert.Equal("Получен удар", battle.DecisionCardTitle);
            Assert.Equal("Выберите реакцию", battle.DecisionCardExplanation);
            Assert.Null(battle.DecisionCardCost);
            Assert.True(battle.Di.IsAvailable);
            Assert.True(battle.IsDiAvailable);
            Assert.Equal("Отбрасывание", battle.Di.Name);
            Assert.Equal("Продолжить", battle.Hold.Name);
            Assert.Equal("Продолжить восстановление без изменения отбрасывания и без Всплеска.", battle.Hold.Description);
            battle.SelectAction(battle.Di);
            Assert.True(battle.ShowDi);
            Assert.Equal("Нейтраль", battle.DiSelection.Name);
            Assert.True(battle.CanLockIn);

            var upLeft = BattleParameters.Di.Single(option => option.Name == "Вверх-влево");
            battle.DiSelection = upLeft;
            Assert.True(battle.CanLockIn);
            Assert.Equal(upLeft, battle.DiSelection);

            await battle.LockInAsync();

            Assert.Null(battle.TurnError);
            var snapshot = player == PlayerId.Player1 ? battle.Snapshot.Player1 : battle.Snapshot.Player2;
            var hud = player == PlayerId.Player1 ? battle.BlueFighter : battle.RedFighter;
            Assert.Equal(DIDirection.UpLeft, snapshot.DISelection);
            Assert.Equal(DIDirection.UpLeft, hud.DiSelection);
            Assert.Equal("Вверх-влево", hud.DiDirectionName);
            Assert.Contains("Влияние на отбрасывание: Вверх-влево", hud.StatusTooltip);
        }
        finally
        {
            battle.Stop();
        }
    }

    [Theory]
    [InlineData(PlayerId.Player1)]
    [InlineData(PlayerId.Player2)]
    public async Task EnergyWaveCanBeSelectedConfirmedAndUpdatesSuperAndChronicle(PlayerId player)
    {
        var engine = new SimulationEngine();
        var opponent = player == PlayerId.Player1 ? PlayerId.Player2 : PlayerId.Player1;
        var state = engine.CreateInitialState();
        state.GetFighter(player).SuperMeter = SimulationConstants.MaxSuperMeter;
        var opponentState = state.GetFighter(opponent);
        opponentState.CurrentMoveId = "heavy_strike";
        opponentState.MoveFrame = 0;
        opponentState.MovePhase = MovePhase.Startup;
        WithPrompt(engine, state, DecisionReason.Ready, player);
        var battle = CreateBattle(engine, state);
        try
        {
            var energyWave = FindAction(battle, "energy-wave");
            Assert.True(energyWave.IsAvailable);
            Assert.Contains("Супер 100", energyWave.ResourceCost);
            battle.SelectAction(energyWave);
            Assert.True(battle.CanLockIn);

            await battle.LockInAsync();

            Assert.Null(battle.TurnError);
            var subject = player == PlayerId.Player1 ? battle.Snapshot.Player1 : battle.Snapshot.Player2;
            var target = player == PlayerId.Player1 ? battle.Snapshot.Player2 : battle.Snapshot.Player1;
            var hud = player == PlayerId.Player1 ? battle.BlueFighter : battle.RedFighter;
            Assert.Equal(0, subject.SuperMeter);
            Assert.Equal(0, hud.SuperPercent);
            int damage = new DefaultActionCatalog().GetById("energy_wave")!.Damage;
            Assert.Equal(SimulationConstants.DefaultMaxHealth - damage, target.Health);
            var actorName = player == PlayerId.Player1 ? BattleText.PlayerOne : BattleText.PlayerTwo;
            Assert.Contains(battle.BattleHistory, entry =>
                entry.EventText == "Энергетическая волна" &&
                entry.Consequence == "запуск" &&
                entry.ActorName == actorName);
            Assert.Contains(battle.BattleHistory, entry =>
                entry.ActorName == actorName &&
                entry.EventText == "Энергетическая волна" &&
                entry.Damage == damage);
        }
        finally
        {
            battle.Stop();
        }
    }

    [Fact]
    public void ParameterCardUsesSingleDescriptionForCombinedControlStates()
    {
        var engine = new SimulationEngine();
        var battle = CreateBattle(engine);
        try
        {
            battle.SelectAction(FindAction(battle, "step"));
            Assert.True(battle.ShowParameters);
            Assert.True(battle.ShowParameterDescription);
            Assert.True(battle.CanArmCancel);

            battle.ArmCancel = true;
            Assert.True(battle.CanArmCancel);
            Assert.True(battle.ShowParameters);
            Assert.True(battle.ShowParameterDescription);
            Assert.True(FindAction(battle, "step").CanArmCancel);

            battle.SelectAction(FindAction(battle, "quick-strike"));
            battle.ArmCancel = true;
            Assert.True(battle.CanArmCancel);
            Assert.True(battle.HasParameters);
            Assert.False(battle.ShowParameters);

            battle.SelectAction(FindAction(battle, "dash"));
            Assert.True(battle.ShowParameters);
            Assert.True(battle.ShowParameterDescription);

            battle.SelectAction(FindAction(battle, "jump"));
            Assert.True(battle.ShowJump);
            Assert.True(battle.HasParameters);
            Assert.False(battle.ShowParameterDescription);

            battle.SelectAction(FindAction(battle, "dodge"));
            Assert.True(battle.ShowDirection);
            Assert.True(battle.ShowParameterDescription);
        }
        finally
        {
            battle.Stop();
        }
    }

    [Fact]
    public void EnergyWaveIsUnavailableWithoutFullSuper()
    {
        var engine = new SimulationEngine();
        var battle = CreateBattle(engine);
        try
        {
            var energyWave = FindAction(battle, "energy-wave");
            Assert.False(energyWave.IsAvailable);
            Assert.Contains("Супер", energyWave.AvailabilityText);
            battle.SelectAction(energyWave);
            Assert.Null(battle.InspectedAction);
            Assert.Null(battle.SelectedAction);
            Assert.False(battle.CanLockIn);
        }
        finally
        {
            battle.Stop();
        }
    }
}
