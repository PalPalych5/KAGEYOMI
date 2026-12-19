using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Kageyomi.App.Localization;
using Kageyomi.App.Multiplayer;
using Kageyomi.App.ViewModels;
using Kageyomi.Core;
using Xunit;

namespace Kageyomi.App.Tests;

public sealed class PlayerNameConsistencyTests
{
    private const string LongOne = "Александр Македонский Великий Полководец";
    private const string LongTwo = "Великий Красный Самурай из Киото и Эдо";

    [Fact]
    public void CustomNamesAppearInHudBeforeFirstAction()
    {
        var battle = CreateBattle("Ая", "Рэн");
        try
        {
            Assert.Equal("Ая", battle.BlueFighter.Name);
            Assert.Equal("Рэн", battle.RedFighter.Name);
            Assert.Equal("Ая выбирает", battle.ActivePlayerLabel);
            Assert.Equal("Ая выбирает", battle.ActiveRibbonText);
            Assert.False(battle.HasLongActivePlayerName);
            Assert.False(battle.BlueFighter.HasLongName);
            Assert.Equal("Ая", battle.CurrentPlayer);
        }
        finally
        {
            battle.Stop();
        }
    }

    [Fact]
    public void DefaultAndBlankNamesUseConsistentFallbacksInHud()
    {
        var battle = CreateBattle("   ", null);
        try
        {
            Assert.Equal(BattleText.PlayerOne, battle.BlueFighter.Name);
            Assert.Equal(BattleText.PlayerTwo, battle.RedFighter.Name);
            Assert.Equal(BattleText.PlayerOne, battle.CurrentPlayer);
        }
        finally
        {
            battle.Stop();
        }
    }

    [Fact]
    public async Task LongNamesSurviveHudHandoffAndRematch()
    {
        var battle = CreateBattle(LongOne, LongTwo);
        try
        {
            Assert.Equal(LongOne, battle.BlueFighter.Name);
            Assert.Equal(LongTwo, battle.RedFighter.Name);
            Assert.Equal($"{LongOne} выбирает", battle.ActivePlayerLabel);
            Assert.Equal(LongOne, battle.ActiveRibbonText);
            Assert.True(battle.HasLongActivePlayerName);
            Assert.True(battle.BlueFighter.HasLongName);
            Assert.True(battle.RedFighter.HasLongName);

            await SubmitWait(battle);

            Assert.Equal(LongOne, battle.BlueFighter.Name);
            Assert.Equal(LongTwo, battle.RedFighter.Name);
            Assert.True(battle.IsHandoff);
            Assert.Equal($"Передайте управление: {LongTwo}", battle.HandoffMessage);
            Assert.False(battle.CanEdit);

            battle.PlayerTwoName = "Рэн";
            Assert.Equal($"Передайте управление: Рэн", battle.HandoffMessage);
            Assert.Equal("Рэн", battle.RedFighter.Name);
            Assert.Equal(LongOne, battle.BlueFighter.Name);

            battle.AcceptHandoff();
            Assert.Equal("Рэн выбирает", battle.ActiveRibbonText);
            Assert.False(battle.HasLongActivePlayerName);
            await SubmitWait(battle);
            Assert.Equal(6, battle.Frame);

            battle.RestartMatch();

            Assert.Equal(LongOne, battle.BlueFighter.Name);
            Assert.Equal("Рэн", battle.RedFighter.Name);
            Assert.Equal(0, battle.Frame);
            Assert.True(battle.IsBlueActive);
            Assert.Equal($"{LongOne} выбирает", battle.ActivePlayerLabel);
            Assert.Equal(LongOne, battle.ActiveRibbonText);
        }
        finally
        {
            battle.Stop();
        }
    }

    [Fact]
    public async Task ChangingNamesUpdatesHudAndActiveLabelImmediately()
    {
        var battle = CreateBattle("Ая", "Рэн");
        try
        {
            battle.PlayerOneName = "Новая Ая";
            Assert.Equal("Новая Ая", battle.BlueFighter.Name);
            Assert.Equal("Новая Ая", battle.CurrentPlayer);
            Assert.Equal("Новая Ая выбирает", battle.ActivePlayerLabel);

            await SubmitWait(battle);
            battle.AcceptHandoff();
            battle.PlayerTwoName = "Новый Рэн";
            Assert.Equal("Новый Рэн", battle.RedFighter.Name);
            Assert.Equal("Новый Рэн", battle.CurrentPlayer);
            Assert.Equal("Новый Рэн выбирает", battle.ActivePlayerLabel);
        }
        finally
        {
            battle.Stop();
        }
    }

    [Theory]
    [InlineData(PlayerId.Player1, "Ая", "Рэн", "Время вышло. Победил Ая.")]
    [InlineData(PlayerId.Player2, "Ая", "Рэн", "Время вышло. Победил Рэн.")]
    public async Task TimeoutStatusUsesParticipantNamesAndRenamesLive(
        PlayerId winner, string firstName, string secondName, string expected)
    {
        var simulator = new HealthAdjustedSimulator(winner);
        var battle = new BattleViewModel(
            () => new LocalMatchSession(simulator, timeLimitFrames: 6),
            () => new FramePlaybackController((_, _) => Task.CompletedTask),
            firstName,
            secondName);
        try
        {
            await SubmitWait(battle);
            battle.AcceptHandoff();
            await SubmitWait(battle);

            Assert.True(battle.IsMatchFinished);
            Assert.Equal(expected, battle.TerminalStatus);

            var renamed = winner == PlayerId.Player1 ? "Победитель I" : "Победитель II";
            if (winner == PlayerId.Player1) battle.PlayerOneName = renamed;
            else battle.PlayerTwoName = renamed;
            Assert.Equal($"Время вышло. Победил {renamed}.", battle.TerminalStatus);
            Assert.Equal(renamed, (winner == PlayerId.Player1 ? battle.BlueFighter : battle.RedFighter).Name);
        }
        finally
        {
            battle.Stop();
        }
    }

    private static BattleViewModel CreateBattle(string? first, string? second) =>
        new(
            () => new LocalMatchSession(),
            () => new FramePlaybackController((_, _) => Task.CompletedTask),
            first,
            second);

    private static async Task SubmitWait(BattleViewModel battle)
    {
        var wait = battle.ActionGroups.SelectMany(group => group.Options)
            .Single(option => option.Key == "wait");
        battle.SelectAction(wait);
        Assert.True(battle.CanLockIn);
        await battle.LockInAsync();
    }

    /// <summary>Даёт завершённый матч с победителем по времени, не меняя правила Core.</summary>
    private sealed class HealthAdjustedSimulator : IGameSimulator
    {
        private readonly SimulationEngine _inner = new();
        private readonly PlayerId _winner;

        public HealthAdjustedSimulator(PlayerId winner) => _winner = winner;

        public GameState CreateInitialState(int timeLimitFrames = SimulationConstants.DefaultMatchTimeLimitFrames)
        {
            var state = _inner.CreateInitialState(timeLimitFrames);
            if (_winner == PlayerId.Player1)
                state.Player2.Health = Math.Max(1, state.Player2.Health - 10);
            else
                state.Player1.Health = Math.Max(1, state.Player1.Health - 10);
            return state;
        }

        public FrameSnapshot CreateSnapshot(GameState state, IReadOnlyList<CombatEvent>? events = null) =>
            _inner.CreateSnapshot(state, events);

        public IReadOnlyList<AvailableChoice> GetAvailableChoices(GameState state, PlayerId playerId) =>
            _inner.GetAvailableChoices(state, playerId);

        public ValidationResult ValidateChoice(GameState state, PlayerId playerId, DecisionChoice choice) =>
            _inner.ValidateChoice(state, playerId, choice);

        public SimulationResult ApplyChoicesAndSimulate(GameState state, IReadOnlyList<PlayerChoice> choices) =>
            _inner.ApplyChoicesAndSimulate(state, choices);

        public PredictionResult Predict(PredictionRequest request) => _inner.Predict(request);
    }
}
