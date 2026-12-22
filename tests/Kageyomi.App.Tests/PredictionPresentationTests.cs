using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Kageyomi.App.Models;
using Kageyomi.App.ViewModels;
using Kageyomi.Core;
using Xunit;

namespace Kageyomi.App.Tests;

public sealed class PredictionPresentationTests
{
    private static readonly SimulationEngine Engine = new();

    private static FrameSnapshot InitialSnapshot() => Engine.CreateSnapshot(Engine.CreateInitialState());

    private static (FrameSnapshot BaseSnapshot, PredictionResult Result) Predict(
        string playerAction,
        MoveDirection playerDirection,
        MoveIntensity playerIntensity,
        string opponentAction,
        MoveDirection opponentDirection,
        MoveIntensity opponentIntensity,
        int frameLimit = SimulationConstants.DefaultPredictionFrameLimit,
        int timeLimitFrames = SimulationConstants.DefaultMatchTimeLimitFrames)
    {
        var state = Engine.CreateInitialState(timeLimitFrames);
        var baseSnapshot = Engine.CreateSnapshot(state);
        var result = Engine.Predict(new PredictionRequest
        {
            BaseState = state,
            FrameLimit = frameLimit,
            HypotheticalChoices = new[]
            {
                new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove(playerAction, playerDirection, playerIntensity)),
                new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove(opponentAction, opponentDirection, opponentIntensity))
            }
        });

        return (baseSnapshot, result);
    }

    private static (FrameSnapshot BaseSnapshot, PredictionResult Result) PredictWaitVsStep(
        int frameLimit = SimulationConstants.DefaultPredictionFrameLimit)
        => Predict(
            "wait", MoveDirection.Neutral, MoveIntensity.Medium,
            "step", MoveDirection.Forward, MoveIntensity.Medium,
            frameLimit: frameLimit);

    private static (FrameSnapshot BaseSnapshot, PredictionResult Result) PredictStepVsWait()
        => Predict(
            "step", MoveDirection.Forward, MoveIntensity.Medium,
            "wait", MoveDirection.Neutral, MoveIntensity.Medium);

    private static (FrameSnapshot BaseSnapshot, PredictionResult Result) PredictWaitVsWait(
        int timeLimitFrames = SimulationConstants.DefaultMatchTimeLimitFrames)
        => Predict(
            "wait", MoveDirection.Neutral, MoveIntensity.Medium,
            "wait", MoveDirection.Neutral, MoveIntensity.Medium,
            timeLimitFrames: timeLimitFrames);

    private static PredictionHypothesis WaitHypothesis() =>
        new("Ожидание", "Короткая пауза перед следующим действием.",
            DecisionChoice.StartMove("wait"), "wait");

    private static PredictionHypothesis StepHypothesis() =>
        new("Шаг вперёд", "Сблизиться с соперником.",
            DecisionChoice.StartMove("step", MoveDirection.Forward, MoveIntensity.Medium), "step-forward");

    private static GameState FinishedState(MatchOutcome outcome)
    {
        var finished = Engine.CreateInitialState();
        finished.MatchStatus = MatchStatus.Finished;
        finished.Outcome = outcome;
        finished.PendingDecisionWindow = null;
        return finished;
    }

    [Fact]
    public void Create_FromRealPrediction_ShowsActionsFramesResourcesAndNextWindow()
    {
        var (baseSnapshot, result) = PredictWaitVsStep();

        var forecast = PredictionPresentation.Create(
            result, baseSnapshot, PlayerId.Player1, "Ожидание", "Шаг вперёд (средняя)");

        Assert.True(forecast.HasForecast);
        Assert.Equal("Ожидание", forecast.PlayerActionName);
        Assert.Equal("Шаг вперёд (средняя)", forecast.OpponentActionName);
        Assert.Equal("Игрок 1", forecast.PlayerName);
        Assert.Equal("Игрок 2", forecast.OpponentName);

        Assert.Equal(6, result.FrameSnapshots.Count);
        Assert.Equal(6, forecast.FrameCount);
        Assert.Equal("6 кадров", forecast.FrameCountText);
        Assert.Equal(1, forecast.StartTurnIndex);
        Assert.Equal(0, forecast.StartFrameIndex);
        Assert.Equal("От хода 1, кадра 0", forecast.StartContextText);

        Assert.Equal(PredictionEndpointKind.NextDecisionWindow, forecast.EndpointKind);
        Assert.Equal("Следующее окно решений", forecast.EndpointLabel);
        Assert.Equal("Ход 2 · кадр 6", forecast.EndpointText);
        Assert.False(forecast.IsMatchFinished);
        Assert.True(forecast.IsEndpointKnown);

        // Wait (6 кадров) против Step (10 кадров): игрок готов на 4 кадра раньше.
        Assert.Equal(4, forecast.FrameAdvantage);
        Assert.Equal(4, forecast.FrameAdvantageFrames);
        Assert.Equal(PredictionFrameAdvantageKind.PlayerEarlier, forecast.FrameAdvantageKind);
        Assert.Equal("Вы получаете решение раньше на 4 кадра", forecast.FrameAdvantageText);
        Assert.True(forecast.IsPlayerEarlier);
        Assert.True(forecast.IsFrameAdvantageKnown);
        Assert.False(forecast.IsOpponentEarlier);
        Assert.False(forecast.IsFrameAdvantageEqual);

        Assert.False(forecast.IsTruncated);
        Assert.Null(forecast.TruncationWarning);

        Assert.False(forecast.HasEvents);
        Assert.Empty(forecast.Events);
        Assert.Equal(PredictionPresentation.NoEventsText, forecast.EventsEmptyText);

        // Настоящий ноль из ResourceDeltas — это данные, а не отсутствие данных.
        Assert.True(forecast.HasResourceData);
        Assert.Equal(new[] { "Здоровье", "Супер", "Всплеск", "Отмена" }, forecast.PlayerChanges.Select(change => change.Label));
        Assert.Equal(new[] { "Здоровье", "Супер", "Всплеск", "Отмена" }, forecast.OpponentChanges.Select(change => change.Label));
        Assert.All(forecast.PlayerChanges, change =>
        {
            Assert.Equal(PlayerId.Player1, change.PlayerId);
            Assert.Equal(0, change.Delta);
            Assert.Equal("0", change.ValueText);
            Assert.True(change.HasData);
            Assert.True(change.IsZero);
            Assert.False(change.IsPositive);
            Assert.False(change.IsNegative);
            Assert.False(change.HasChange);
        });
        Assert.All(forecast.OpponentChanges, change =>
        {
            Assert.Equal(PlayerId.Player2, change.PlayerId);
            Assert.Equal(0, change.Delta);
            Assert.Equal("0", change.ValueText);
        });
    }

    [Fact]
    public void Create_EqualFrameAdvantage_ReportsEqualOpportunities()
    {
        var (baseSnapshot, result) = PredictWaitVsWait();

        Assert.Equal(0, result.FrameAdvantageP1);
        var forecast = PredictionPresentation.Create(result, baseSnapshot, PlayerId.Player1, "Ожидание", "Ожидание");

        Assert.Equal(PredictionFrameAdvantageKind.Equal, forecast.FrameAdvantageKind);
        Assert.Equal(0, forecast.FrameAdvantage);
        Assert.Equal(0, forecast.FrameAdvantageFrames);
        Assert.Equal(PredictionPresentation.EqualFrameAdvantageText, forecast.FrameAdvantageText);
        Assert.Contains("Равные возможности", forecast.FrameAdvantageText);
        Assert.True(forecast.IsFrameAdvantageEqual);
        Assert.True(forecast.IsFrameAdvantageKnown);
        Assert.False(forecast.IsPlayerEarlier);
        Assert.False(forecast.IsOpponentEarlier);
        Assert.Equal("Ход 2 · кадр 6", forecast.EndpointText);
        Assert.Equal(6, forecast.FrameCount);
    }

    [Fact]
    public void Create_OpponentEarlier_NamesOpponentAndCountsFrames()
    {
        var (baseSnapshot, result) = PredictStepVsWait();

        Assert.Equal(-4, result.FrameAdvantageP1);
        var forecast = PredictionPresentation.Create(
            result, baseSnapshot, PlayerId.Player1, "Шаг вперёд", "Ожидание", playerName: "Рэн", opponentName: "Каэдэ");

        Assert.Equal(PredictionFrameAdvantageKind.OpponentEarlier, forecast.FrameAdvantageKind);
        Assert.Equal(-4, forecast.FrameAdvantage);
        Assert.Equal(4, forecast.FrameAdvantageFrames);
        Assert.Equal("Каэдэ получает решение раньше на 4 кадра", forecast.FrameAdvantageText);
        Assert.True(forecast.IsOpponentEarlier);
        Assert.True(forecast.IsFrameAdvantageKnown);
        Assert.False(forecast.IsPlayerEarlier);
        Assert.Equal("Рэн", forecast.PlayerName);
        Assert.Equal("Каэдэ", forecast.OpponentName);
        Assert.Equal("Ход 2 · кадр 6", forecast.EndpointText);
        Assert.Equal(6, forecast.FrameCount);
    }

    [Fact]
    public void Create_TruncatedForecast_WarnsAndDoesNotInventEndpointOrAdvantage()
    {
        var (baseSnapshot, result) = PredictWaitVsStep(frameLimit: 3);

        Assert.True(result.Truncated);
        var forecast = PredictionPresentation.Create(result, baseSnapshot, PlayerId.Player1, "Ожидание", "Шаг вперёд");

        Assert.True(forecast.HasForecast);
        Assert.True(forecast.IsTruncated);
        Assert.Equal(PredictionPresentation.TruncationWarningText, forecast.TruncationWarning);
        Assert.Contains("лимит кадров", forecast.TruncationWarning!);
        Assert.Equal(3, forecast.FrameCount);
        Assert.Equal("3 кадра", forecast.FrameCountText);
        Assert.Equal(PredictionEndpointKind.NotReached, forecast.EndpointKind);
        Assert.Equal(PredictionPresentation.EndpointNotReachedText, forecast.EndpointText);
        Assert.False(forecast.IsEndpointKnown);
        Assert.False(forecast.IsMatchFinished);
        Assert.Equal(PredictionFrameAdvantageKind.Unknown, forecast.FrameAdvantageKind);
        Assert.Null(forecast.FrameAdvantage);
        Assert.Null(forecast.FrameAdvantageFrames);
        Assert.Equal(PredictionPresentation.UndefinedText, forecast.FrameAdvantageText);
        Assert.False(forecast.IsFrameAdvantageKnown);
    }

    [Fact]
    public void Create_RealTimeoutPrediction_ReportsMatchFinishedAndEventMessage()
    {
        var (baseSnapshot, result) = PredictWaitVsWait(timeLimitFrames: 3);

        Assert.False(result.Truncated);
        Assert.Null(result.EndpointDecisionWindow);
        Assert.Equal(3, result.FrameSnapshots.Count);
        Assert.Equal(MatchOutcomeType.Draw, result.FinalState!.Outcome.Type);

        var forecast = PredictionPresentation.Create(result, baseSnapshot, PlayerId.Player1, "Ожидание", "Ожидание");

        Assert.Equal(PredictionEndpointKind.MatchFinished, forecast.EndpointKind);
        Assert.Equal("Завершение матча", forecast.EndpointLabel);
        Assert.Equal("Ничья", forecast.EndpointText);
        Assert.True(forecast.IsMatchFinished);
        Assert.True(forecast.IsEndpointKnown);
        Assert.False(forecast.IsTruncated);
        Assert.Null(forecast.TruncationWarning);
        Assert.Equal(PredictionFrameAdvantageKind.Unknown, forecast.FrameAdvantageKind);
        Assert.Null(forecast.FrameAdvantage);
        Assert.Equal("3 кадра", forecast.FrameCountText);

        var combatEvent = Assert.Single(result.CombatEvents);
        Assert.Equal(CombatEventType.Draw, combatEvent.Type);
        var shownEvent = Assert.Single(forecast.Events);
        Assert.True(forecast.HasEvents);
        Assert.Equal(3, shownEvent.FrameIndex);
        Assert.Equal("Кадр 3", shownEvent.FrameText);
        Assert.Equal(CombatEventType.Draw, shownEvent.Type);
        Assert.Equal("Ничья", shownEvent.TypeLabel);
        Assert.Equal(combatEvent.Message, shownEvent.Text);
        Assert.Equal("Время матча истекло: ничья.", shownEvent.Text);
    }

    [Fact]
    public void Create_FinishedMatchWithWinner_UsesPlayerNames()
    {
        var baseSnapshot = InitialSnapshot();
        var finished = FinishedState(MatchOutcome.TimeoutWin(PlayerId.Player2));
        var result = new PredictionResult
        {
            FrameSnapshots = [Engine.CreateSnapshot(finished)],
            FinalState = finished,
            FrameAdvantageP1 = null
        };

        var forecast = PredictionPresentation.Create(
            result, baseSnapshot, PlayerId.Player1, "Ожидание", "Ожидание", playerName: "Рэн", opponentName: "Каэдэ");

        Assert.Equal(PredictionEndpointKind.MatchFinished, forecast.EndpointKind);
        Assert.Equal("Победа Каэдэ по очкам здоровья", forecast.EndpointText);
        Assert.True(forecast.IsMatchFinished);
        Assert.Equal(1, forecast.FrameCount);
        Assert.Equal("1 кадр", forecast.FrameCountText);
    }

    [Fact]
    public void Create_KnockoutPrediction_ReportsKnockoutWinner()
    {
        var baseSnapshot = InitialSnapshot();
        var finished = FinishedState(MatchOutcome.Knockout(PlayerId.Player1));
        var result = new PredictionResult
        {
            FrameSnapshots = [Engine.CreateSnapshot(finished)],
            FinalState = finished
        };

        var forecast = PredictionPresentation.Create(
            result, baseSnapshot, PlayerId.Player1, "Быстрый удар", "Верхний блок", playerName: "Рэн", opponentName: "Каэдэ");

        Assert.Equal(PredictionEndpointKind.MatchFinished, forecast.EndpointKind);
        Assert.Equal("Победа Рэн нокаутом", forecast.EndpointText);
    }

    [Fact]
    public void Create_FinishedMatchWithoutOutcome_UsesNeutralCompletionText()
    {
        var baseSnapshot = InitialSnapshot();
        var finished = FinishedState(MatchOutcome.None);
        var result = new PredictionResult
        {
            FrameSnapshots = [Engine.CreateSnapshot(finished)],
            FinalState = finished
        };

        var forecast = PredictionPresentation.Create(result, baseSnapshot, PlayerId.Player1, "Ожидание", "Ожидание");

        Assert.Equal(PredictionEndpointKind.MatchFinished, forecast.EndpointKind);
        Assert.Equal(PredictionPresentation.MatchFinishedText, forecast.EndpointText);
    }

    [Fact]
    public void Create_ManualResourceDeltas_FormatsBothSignsForBothPlayers()
    {
        var baseSnapshot = InitialSnapshot();
        var result = new PredictionResult
        {
            ResourceDeltas =
            [
                new ResourceDelta(PlayerId.Player1, HealthDelta: -24, SuperDelta: 15, BurstDelta: -100, FreeCancelChargesDelta: -1),
                new ResourceDelta(PlayerId.Player2, HealthDelta: -7, SuperDelta: 10, BurstDelta: -100, FreeCancelChargesDelta: 2)
            ],
            FrameAdvantageP1 = 3
        };

        var forecast = PredictionPresentation.Create(result, baseSnapshot, PlayerId.Player1, "Быстрый удар", "Верхний блок");

        Assert.True(forecast.HasResourceData);
        Assert.Equal(4, forecast.PlayerChanges.Count);
        Assert.Equal(4, forecast.OpponentChanges.Count);
        Assert.Equal(new[] { "Здоровье", "Супер", "Всплеск", "Отмена" }, forecast.PlayerChanges.Select(change => change.Label));
        Assert.Equal(new[] { "−24", "+15", "−100", "−1" }, forecast.PlayerChanges.Select(change => change.ValueText));
        Assert.Equal(new[] { "−7", "+10", "−100", "+2" }, forecast.OpponentChanges.Select(change => change.ValueText));
        Assert.Equal(new int?[] { -24, 15, -100, -1 }, forecast.PlayerChanges.Select(change => change.Delta));
        Assert.Equal(new int?[] { -7, 10, -100, 2 }, forecast.OpponentChanges.Select(change => change.Delta));

        Assert.True(forecast.PlayerChanges[0].IsNegative);
        Assert.True(forecast.PlayerChanges[1].IsPositive);
        Assert.True(forecast.PlayerChanges[2].IsNegative);
        Assert.True(forecast.PlayerChanges[3].IsNegative);
        Assert.True(forecast.OpponentChanges[1].IsPositive);
        Assert.True(forecast.OpponentChanges[3].IsPositive);
        Assert.All(forecast.PlayerChanges.Concat(forecast.OpponentChanges), change =>
        {
            Assert.True(change.HasData);
            Assert.True(change.HasChange);
            Assert.False(change.IsZero);
        });

        Assert.Equal(PredictionResourceKind.Health, forecast.PlayerChanges[0].Kind);
        Assert.Equal(PredictionResourceKind.Super, forecast.PlayerChanges[1].Kind);
        Assert.Equal(PredictionResourceKind.Burst, forecast.PlayerChanges[2].Kind);
        Assert.Equal(PredictionResourceKind.FreeCancel, forecast.PlayerChanges[3].Kind);

        Assert.Equal("Вы получаете решение раньше на 3 кадра", forecast.FrameAdvantageText);
        Assert.Equal(PredictionFrameAdvantageKind.PlayerEarlier, forecast.FrameAdvantageKind);
    }

    [Fact]
    public void Create_PlayerTwoPerspective_MapsOwnAndOpponentResourcesAdvantageAndOutcome()
    {
        var baseSnapshot = InitialSnapshot();
        var finished = FinishedState(MatchOutcome.Knockout(PlayerId.Player2));
        var result = new PredictionResult
        {
            FrameSnapshots = [Engine.CreateSnapshot(finished)],
            FinalState = finished,
            ResourceDeltas =
            [
                new ResourceDelta(PlayerId.Player1, HealthDelta: -24, SuperDelta: 15, BurstDelta: -100, FreeCancelChargesDelta: -1),
                new ResourceDelta(PlayerId.Player2, HealthDelta: -7, SuperDelta: 10, BurstDelta: -100, FreeCancelChargesDelta: 2)
            ],
            FrameAdvantageP1 = 3
        };

        var forecast = PredictionPresentation.Create(
            result, baseSnapshot, PlayerId.Player2, "Быстрый удар", "Верхний блок",
            playerName: "Каэдэ", opponentName: "Рэн");

        Assert.Equal(PlayerId.Player2, forecast.ActivePlayerId);
        Assert.Equal(PlayerId.Player1, forecast.OpponentPlayerId);
        Assert.Equal("Каэдэ", forecast.PlayerName);
        Assert.Equal("Рэн", forecast.OpponentName);

        Assert.All(forecast.PlayerChanges, change => Assert.Equal(PlayerId.Player2, change.PlayerId));
        Assert.Equal(new[] { "−7", "+10", "−100", "+2" }, forecast.PlayerChanges.Select(change => change.ValueText));
        Assert.Equal(new int?[] { -7, 10, -100, 2 }, forecast.PlayerChanges.Select(change => change.Delta));
        Assert.All(forecast.OpponentChanges, change => Assert.Equal(PlayerId.Player1, change.PlayerId));
        Assert.Equal(new[] { "−24", "+15", "−100", "−1" }, forecast.OpponentChanges.Select(change => change.ValueText));
        Assert.Equal(new int?[] { -24, 15, -100, -1 }, forecast.OpponentChanges.Select(change => change.Delta));

        // Положительный FrameAdvantageP1 — преимущество Player1, для активного Player2 это отставание.
        Assert.Equal(3, forecast.FrameAdvantageP1);
        Assert.Equal(-3, forecast.FrameAdvantage);
        Assert.Equal(3, forecast.FrameAdvantageFrames);
        Assert.Equal(PredictionFrameAdvantageKind.OpponentEarlier, forecast.FrameAdvantageKind);
        Assert.Equal("Рэн получает решение раньше на 3 кадра", forecast.FrameAdvantageText);
        Assert.True(forecast.IsOpponentEarlier);
        Assert.False(forecast.IsPlayerEarlier);

        Assert.Equal(PredictionEndpointKind.MatchFinished, forecast.EndpointKind);
        Assert.Equal("Победа Каэдэ нокаутом", forecast.EndpointText);
    }

    [Fact]
    public void Create_PlayerTwoPerspective_RealPredictionReportsOwnAndOpponentAdvantage()
    {
        // Step (10 кадров) против Wait (6 кадров): Player1 медленнее, раньше готов Player2.
        var (baseSnapshot, result) = PredictStepVsWait();
        Assert.Equal(-4, result.FrameAdvantageP1);

        var playerTwoEarlier = PredictionPresentation.Create(
            result, baseSnapshot, PlayerId.Player2, "Ожидание", "Шаг вперёд",
            playerName: "Каэдэ", opponentName: "Рэн");

        Assert.Equal(4, playerTwoEarlier.FrameAdvantage);
        Assert.Equal(-4, playerTwoEarlier.FrameAdvantageP1);
        Assert.Equal(4, playerTwoEarlier.FrameAdvantageFrames);
        Assert.Equal(PredictionFrameAdvantageKind.PlayerEarlier, playerTwoEarlier.FrameAdvantageKind);
        Assert.Equal("Вы получаете решение раньше на 4 кадра", playerTwoEarlier.FrameAdvantageText);
        Assert.True(playerTwoEarlier.IsPlayerEarlier);
        Assert.False(playerTwoEarlier.IsOpponentEarlier);

        // Wait (6 кадров) против Step (10 кадров): раньше готов Player1, для Player2 это отставание.
        var (waitBaseSnapshot, waitResult) = PredictWaitVsStep();
        Assert.Equal(4, waitResult.FrameAdvantageP1);

        var playerTwoLater = PredictionPresentation.Create(
            waitResult, waitBaseSnapshot, PlayerId.Player2, "Шаг вперёд", "Ожидание",
            playerName: "Каэдэ", opponentName: "Рэн");

        Assert.Equal(-4, playerTwoLater.FrameAdvantage);
        Assert.Equal(4, playerTwoLater.FrameAdvantageP1);
        Assert.Equal(4, playerTwoLater.FrameAdvantageFrames);
        Assert.Equal(PredictionFrameAdvantageKind.OpponentEarlier, playerTwoLater.FrameAdvantageKind);
        Assert.Equal("Рэн получает решение раньше на 4 кадра", playerTwoLater.FrameAdvantageText);
        Assert.True(playerTwoLater.IsOpponentEarlier);
        Assert.False(playerTwoLater.IsPlayerEarlier);
    }

    [Fact]
    public void Create_PlayerTwoPerspective_MapsPlayerOneWinnerToOpponentName()
    {
        var baseSnapshot = InitialSnapshot();
        var finished = FinishedState(MatchOutcome.TimeoutWin(PlayerId.Player1));
        var result = new PredictionResult
        {
            FrameSnapshots = [Engine.CreateSnapshot(finished)],
            FinalState = finished
        };

        var forecast = PredictionPresentation.Create(
            result, baseSnapshot, PlayerId.Player2, "Ожидание", "Ожидание",
            playerName: "Каэдэ", opponentName: "Рэн");

        Assert.Equal(PredictionEndpointKind.MatchFinished, forecast.EndpointKind);
        Assert.Equal("Победа Рэн по очкам здоровья", forecast.EndpointText);
    }

    [Fact]
    public void Create_PlayerTwoPerspective_UsesSwappedDefaultNamesAndReadsPlayerTwoDeltas()
    {
        var forecast = PredictionPresentation.Create(
            new PredictionResult(), InitialSnapshot(), PlayerId.Player2);

        Assert.Equal(PlayerId.Player2, forecast.ActivePlayerId);
        Assert.Equal(PlayerId.Player1, forecast.OpponentPlayerId);
        Assert.Equal("Игрок 2", forecast.PlayerName);
        Assert.Equal("Игрок 1", forecast.OpponentName);

        var result = new PredictionResult
        {
            ResourceDeltas = [new ResourceDelta(PlayerId.Player2, -5, 0, 0, 0)]
        };
        var withDelta = PredictionPresentation.Create(result, InitialSnapshot(), PlayerId.Player2);

        Assert.True(withDelta.HasResourceData);
        Assert.Equal("−5", withDelta.PlayerChanges[0].ValueText);
        Assert.Equal(PlayerId.Player2, withDelta.PlayerChanges[0].PlayerId);
        Assert.Equal(0, withDelta.PlayerChanges[1].Delta);
        Assert.All(withDelta.OpponentChanges, change =>
        {
            Assert.Equal(PlayerId.Player1, change.PlayerId);
            Assert.Null(change.Delta);
            Assert.Equal("—", change.ValueText);
            Assert.False(change.HasData);
        });
    }

    [Fact]
    public void Create_UnknownActivePlayer_IsRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            PredictionPresentation.Create(new PredictionResult(), InitialSnapshot(), (PlayerId)99));
    }

    [Fact]
    public void Create_MissingPlayerDelta_MarksUnavailableInsteadOfZero()
    {
        var baseSnapshot = InitialSnapshot();
        var result = new PredictionResult
        {
            ResourceDeltas = [new ResourceDelta(PlayerId.Player1, -5, 0, 0, 0)]
        };

        var forecast = PredictionPresentation.Create(result, baseSnapshot, PlayerId.Player1, "Быстрый удар", "Ожидание");

        Assert.True(forecast.HasResourceData);
        Assert.Equal("−5", forecast.PlayerChanges[0].ValueText);
        Assert.True(forecast.PlayerChanges[0].HasData);
        Assert.Equal(0, forecast.PlayerChanges[1].Delta);

        Assert.All(forecast.OpponentChanges, change =>
        {
            Assert.Null(change.Delta);
            Assert.Equal("—", change.ValueText);
            Assert.False(change.HasData);
            Assert.False(change.IsZero);
            Assert.False(change.HasChange);
            Assert.False(change.IsPositive);
            Assert.False(change.IsNegative);
        });
    }

    [Fact]
    public void Create_EmptyPredictionResult_DoesNotInventDataAndUsesDefaultLabels()
    {
        var baseSnapshot = InitialSnapshot();
        var forecast = PredictionPresentation.Create(new PredictionResult(), baseSnapshot, PlayerId.Player1);

        Assert.True(forecast.HasForecast);
        Assert.Equal(PredictionPresentation.UnspecifiedActionName, forecast.PlayerActionName);
        Assert.Equal(PredictionPresentation.UnspecifiedActionName, forecast.OpponentActionName);
        Assert.Equal("Игрок 1", forecast.PlayerName);
        Assert.Equal("Игрок 2", forecast.OpponentName);
        Assert.Equal(0, forecast.FrameCount);
        Assert.Equal("0 кадров", forecast.FrameCountText);
        Assert.Equal(PredictionEndpointKind.Unknown, forecast.EndpointKind);
        Assert.Equal(PredictionPresentation.UndefinedText, forecast.EndpointText);
        Assert.False(forecast.IsEndpointKnown);
        Assert.Equal(PredictionFrameAdvantageKind.Unknown, forecast.FrameAdvantageKind);
        Assert.Null(forecast.FrameAdvantage);
        Assert.Null(forecast.FrameAdvantageFrames);
        Assert.Equal(PredictionPresentation.UndefinedText, forecast.FrameAdvantageText);
        Assert.Null(forecast.TruncationWarning);
        Assert.False(forecast.IsTruncated);
        Assert.False(forecast.HasResourceData);
        Assert.Equal(PredictionPresentation.NoResourceDataText, forecast.ResourceDataMissingText);
        Assert.All(forecast.PlayerChanges.Concat(forecast.OpponentChanges), change =>
        {
            Assert.Null(change.Delta);
            Assert.Equal("—", change.ValueText);
            Assert.False(change.HasData);
            Assert.False(change.IsZero);
            Assert.False(change.HasChange);
        });
        Assert.False(forecast.HasEvents);
        Assert.Empty(forecast.Events);
        Assert.Equal(PredictionPresentation.NoEventsText, forecast.EventsEmptyText);
        Assert.Equal("От хода 1, кадра 0", forecast.StartContextText);
    }

    [Fact]
    public void None_RepresentsAbsenceOfForecast()
    {
        Assert.False(PredictionPresentation.None.HasForecast);
        Assert.False(PredictionPresentation.None.HasEvents);
        Assert.False(PredictionPresentation.None.HasResourceData);
        Assert.False(PredictionPresentation.None.IsTruncated);
        Assert.Equal(PredictionFrameAdvantageKind.Unknown, PredictionPresentation.None.FrameAdvantageKind);
        Assert.Equal(PredictionEndpointKind.Unknown, PredictionPresentation.None.EndpointKind);
        Assert.Equal(0, PredictionPresentation.None.FrameCount);
    }

    [Fact]
    public void Create_Events_PrefersMessageAndFallsBackToRussianTypeLabel()
    {
        var baseSnapshot = InitialSnapshot();
        var result = new PredictionResult
        {
            CombatEvents =
            [
                new CombatEvent
                {
                    FrameIndex = 4, Type = CombatEventType.Hit,
                    ActorId = PlayerId.Player1, TargetId = PlayerId.Player2,
                    Message = "  Чистое попадание в корпус.  "
                },
                new CombatEvent
                {
                    FrameIndex = 5, Type = CombatEventType.Block,
                    ActorId = PlayerId.Player2, TargetId = PlayerId.Player1
                },
                new CombatEvent
                {
                    FrameIndex = 6, Type = CombatEventType.FreeCancel,
                    ActorId = PlayerId.Player1, Message = "   "
                },
                new CombatEvent
                {
                    FrameIndex = 7, Type = CombatEventType.ProjectileSpawned,
                    ActorId = PlayerId.Player1
                }
            ]
        };

        var forecast = PredictionPresentation.Create(result, baseSnapshot, PlayerId.Player1, "Быстрый удар", "Верхний блок");

        Assert.True(forecast.HasEvents);
        Assert.Equal(4, forecast.Events.Count);
        Assert.Equal(new[] { 4, 5, 6, 7 }, forecast.Events.Select(shown => shown.FrameIndex));
        Assert.Equal(new[] { "Кадр 4", "Кадр 5", "Кадр 6", "Кадр 7" }, forecast.Events.Select(shown => shown.FrameText));
        Assert.Equal("Чистое попадание в корпус.", forecast.Events[0].Text);
        Assert.Equal("Попадание", forecast.Events[0].TypeLabel);
        Assert.Equal(CombatEventType.Hit, forecast.Events[0].Type);
        Assert.Equal("Блок", forecast.Events[1].Text);
        Assert.Equal("Блок", forecast.Events[1].TypeLabel);
        Assert.Equal("Отмена приёма", forecast.Events[2].Text);
        Assert.Equal("Появление снаряда", forecast.Events[3].Text);
    }

    [Fact]
    public void Create_NewCombatEventsWithoutMessagesUseRussianTypeLabels()
    {
        var result = new PredictionResult
        {
            CombatEvents =
            [
                new CombatEvent { FrameIndex = 1, Type = CombatEventType.Burst, ActorId = PlayerId.Player1 },
                new CombatEvent { FrameIndex = 2, Type = CombatEventType.HitCancel, ActorId = PlayerId.Player2 },
                new CombatEvent { FrameIndex = 3, Type = CombatEventType.ProjectileExpired, ActorId = PlayerId.Player1 }
            ]
        };

        var forecast = PredictionPresentation.Create(result, InitialSnapshot(), PlayerId.Player1);

        Assert.Equal(
            new[] { "Всплеск", "Продолжение серии", "Исчезновение снаряда" },
            forecast.Events.Select(item => item.Text).ToArray());
        Assert.Equal(
            new[] { "Всплеск", "Продолжение серии", "Исчезновение снаряда" },
            forecast.Events.Select(item => item.TypeLabel).ToArray());
    }

    [Fact]
    public void ViewModel_StartsEmpty_WithDefaultNamesAndEmptyStateText()
    {
        var viewModel = new PredictionPanelViewModel();

        Assert.False(viewModel.HasForecast);
        Assert.Same(PredictionPresentation.None, viewModel.Forecast);
        Assert.False(viewModel.Forecast.HasForecast);
        Assert.Equal(PlayerId.Player1, viewModel.ActivePlayerId);
        Assert.Equal(PredictionPresentation.DefaultPlayerName, viewModel.PlayerName);
        Assert.Equal(PredictionPresentation.DefaultOpponentName, viewModel.OpponentName);
        Assert.Null(viewModel.SelectedOpponent);
        Assert.False(viewModel.HasSelectedOpponent);
        Assert.Empty(viewModel.OpponentOptions);
        Assert.False(viewModel.HasOpponentOptions);
        Assert.False(viewModel.IsStale);
        Assert.Equal(PredictionPanelViewModel.DefaultEmptyStateText, viewModel.EmptyStateText);
        Assert.False(string.IsNullOrWhiteSpace(viewModel.EmptyStateText));
        Assert.False(string.IsNullOrWhiteSpace(viewModel.StaleText));
        Assert.False(string.IsNullOrWhiteSpace(viewModel.NoOpponentOptionsText));
    }

    [Fact]
    public void SelectingOpponent_RaisesEvent_AndChangingHypothesisClearsForecastAsStale()
    {
        var viewModel = new PredictionPanelViewModel();
        var wait = WaitHypothesis();
        var step = StepHypothesis();
        var changes = new List<PredictionHypothesis?>();
        int changeCount = 0;
        viewModel.OpponentChanged += (_, hypothesis) =>
        {
            changeCount++;
            changes.Add(hypothesis);
        };

        viewModel.SetOpponentOptions([wait, step], opponentName: "Каэдэ");

        Assert.True(viewModel.HasOpponentOptions);
        Assert.Equal(2, viewModel.OpponentOptions.Count);
        Assert.Equal("Каэдэ", viewModel.OpponentName);
        Assert.Null(viewModel.SelectedOpponent);
        Assert.Equal(0, changeCount);

        viewModel.SelectedOpponent = wait;

        Assert.Same(wait, viewModel.SelectedOpponent);
        Assert.True(viewModel.HasSelectedOpponent);
        Assert.Equal(1, changeCount);
        Assert.Same(wait, changes[0]);

        var (baseSnapshot, result) = PredictWaitVsStep();
        viewModel.ShowForecast(result, baseSnapshot, "Ожидание");

        Assert.True(viewModel.HasForecast);
        Assert.False(viewModel.IsStale);
        Assert.Equal("Каэдэ", viewModel.Forecast.OpponentName);
        Assert.Equal("Ожидание", viewModel.Forecast.OpponentActionName);

        // Повторный выбор той же гипотезы ничего не меняет и не поднимает событие.
        viewModel.SelectOpponent(wait);
        Assert.Equal(1, changeCount);
        Assert.True(viewModel.HasForecast);

        // Смена гипотезы снимает прогноз и помечает его устаревшим.
        viewModel.SelectOpponent(step);

        Assert.Same(step, viewModel.SelectedOpponent);
        Assert.Equal(2, changeCount);
        Assert.Same(step, changes[1]);
        Assert.False(viewModel.HasForecast);
        Assert.Same(PredictionPresentation.None, viewModel.Forecast);
        Assert.True(viewModel.IsStale);

        viewModel.SelectOpponent(step);
        Assert.Equal(2, changeCount);

        // Новый расчёт сбрасывает признак устаревания.
        viewModel.ShowForecast(result, baseSnapshot, "Ожидание", "Шаг вперёд (средняя)");
        Assert.True(viewModel.HasForecast);
        Assert.False(viewModel.IsStale);
        Assert.Equal("Шаг вперёд (средняя)", viewModel.Forecast.OpponentActionName);

        // ClearForecast убирает устаревший прогноз и показывает пометку устаревания.
        viewModel.ClearForecast();
        Assert.False(viewModel.HasForecast);
        Assert.True(viewModel.IsStale);
        Assert.Equal(PredictionPanelViewModel.DefaultEmptyStateText, viewModel.EmptyStateText);

        viewModel.ClearForecast();
        Assert.False(viewModel.HasForecast);
        Assert.True(viewModel.IsStale);

        viewModel.ShowForecast(result, baseSnapshot, "Ожидание");
        Assert.True(viewModel.HasForecast);
        Assert.False(viewModel.IsStale);

        viewModel.ClearForecast(markStale: false);
        Assert.False(viewModel.HasForecast);
        Assert.False(viewModel.IsStale);
    }

    [Fact]
    public void SetOpponentOptions_KeepsEqualSelection_AndClearsWhenHypothesisDisappears()
    {
        var viewModel = new PredictionPanelViewModel();
        var wait = WaitHypothesis();
        var step = StepHypothesis();
        var changes = new List<PredictionHypothesis?>();
        viewModel.OpponentChanged += (_, hypothesis) => changes.Add(hypothesis);

        viewModel.SetOpponentOptions([wait, step]);
        viewModel.SelectOpponent(wait);
        var (baseSnapshot, result) = PredictWaitVsStep();
        viewModel.ShowForecast(result, baseSnapshot, "Ожидание");
        Assert.True(viewModel.HasForecast);
        Assert.Single(changes);

        // Новые экземпляры равных гипотез: выбор и прогноз сохраняются, событие не поднимается.
        viewModel.SetOpponentOptions([WaitHypothesis(), StepHypothesis()]);

        Assert.True(viewModel.HasSelectedOpponent);
        Assert.Equal(wait, viewModel.SelectedOpponent);
        Assert.NotSame(wait, viewModel.SelectedOpponent);
        Assert.True(viewModel.HasForecast);
        Assert.False(viewModel.IsStale);
        Assert.Single(changes);

        // Набор гипотез изменился, но выбранная гипотеза осталась: выбор сохранён,
        // старый прогноз снимается как устаревший, событие не поднимается.
        viewModel.SetOpponentOptions([wait, new PredictionHypothesis("Шаг назад", "Отступить.")]);

        Assert.Equal(wait, viewModel.SelectedOpponent);
        Assert.True(viewModel.HasSelectedOpponent);
        Assert.False(viewModel.HasForecast);
        Assert.True(viewModel.IsStale);
        Assert.Single(changes);

        // Выбранной гипотезы больше нет в списке: выбор снят, прогноз устарел, событие получило null.
        viewModel.ShowForecast(result, baseSnapshot, "Ожидание");
        Assert.True(viewModel.HasForecast);
        viewModel.SetOpponentOptions([step]);

        Assert.Null(viewModel.SelectedOpponent);
        Assert.False(viewModel.HasSelectedOpponent);
        Assert.False(viewModel.HasForecast);
        Assert.True(viewModel.IsStale);
        Assert.Equal(2, changes.Count);
        Assert.Null(changes[1]);
        Assert.True(viewModel.HasOpponentOptions);

        viewModel.SetOpponentOptions(null);

        Assert.Empty(viewModel.OpponentOptions);
        Assert.False(viewModel.HasOpponentOptions);
    }

    [Fact]
    public void ShowForecast_UsesDefaultsTrimsLabels_AndRebuildsWhenNamesChange()
    {
        var viewModel = new PredictionPanelViewModel();
        var step = StepHypothesis();
        viewModel.SetOpponentOptions([step]);
        viewModel.SelectOpponent(step);
        var (baseSnapshot, result) = PredictStepVsWait(); // раньше решение получает соперник

        viewModel.ShowForecast(result, baseSnapshot, "   ", null);

        Assert.True(viewModel.HasForecast);
        Assert.Equal(PredictionPresentation.UnspecifiedActionName, viewModel.Forecast.PlayerActionName);
        Assert.Equal("Шаг вперёд", viewModel.Forecast.OpponentActionName);
        Assert.Equal("Игрок 1", viewModel.Forecast.PlayerName);
        Assert.Equal("Игрок 2", viewModel.Forecast.OpponentName);
        Assert.Contains("Игрок 2", viewModel.Forecast.FrameAdvantageText);
        Assert.Contains("4 кадра", viewModel.Forecast.FrameAdvantageText);

        viewModel.OpponentName = "Каэдэ";

        Assert.True(viewModel.HasForecast);
        Assert.Equal("Каэдэ", viewModel.Forecast.OpponentName);
        Assert.Contains("Каэдэ", viewModel.Forecast.FrameAdvantageText);
        Assert.DoesNotContain("Игрок 2", viewModel.Forecast.FrameAdvantageText);

        viewModel.PlayerName = "Рэн";
        Assert.True(viewModel.HasForecast);
        Assert.Equal("Рэн", viewModel.Forecast.PlayerName);

        viewModel.PlayerName = "  ";
        viewModel.OpponentName = "";
        Assert.Equal("Игрок 1", viewModel.Forecast.PlayerName);
        Assert.Equal("Игрок 2", viewModel.Forecast.OpponentName);

        viewModel.ShowForecast(result, baseSnapshot, "  Шаг вперёд  ", "  Ожидание  ");
        Assert.Equal("Шаг вперёд", viewModel.Forecast.PlayerActionName);
        Assert.Equal("Ожидание", viewModel.Forecast.OpponentActionName);
    }

    [Fact]
    public void ViewModel_ActivePlayerTwo_SwapsDefaultsAndRebuildsForecastForActivePlayer()
    {
        var viewModel = new PredictionPanelViewModel();
        var (baseSnapshot, result) = PredictWaitVsStep(); // раньше готов Player1

        viewModel.ShowForecast(result, baseSnapshot, "Шаг вперёд", "Ожидание", PlayerId.Player2);

        Assert.Equal(PlayerId.Player2, viewModel.ActivePlayerId);
        Assert.Equal("Игрок 2", viewModel.PlayerName);
        Assert.Equal("Игрок 1", viewModel.OpponentName);
        Assert.True(viewModel.HasForecast);
        Assert.Equal(PlayerId.Player2, viewModel.Forecast.ActivePlayerId);
        Assert.Equal(PlayerId.Player1, viewModel.Forecast.OpponentPlayerId);
        Assert.All(viewModel.Forecast.PlayerChanges, change => Assert.Equal(PlayerId.Player2, change.PlayerId));
        Assert.All(viewModel.Forecast.OpponentChanges, change => Assert.Equal(PlayerId.Player1, change.PlayerId));
        Assert.Equal(PredictionFrameAdvantageKind.OpponentEarlier, viewModel.Forecast.FrameAdvantageKind);
        Assert.Equal("Игрок 1 получает решение раньше на 4 кадра", viewModel.Forecast.FrameAdvantageText);

        viewModel.ActivePlayerId = PlayerId.Player1;

        Assert.Equal(PlayerId.Player1, viewModel.ActivePlayerId);
        Assert.Equal("Игрок 1", viewModel.PlayerName);
        Assert.Equal("Игрок 2", viewModel.OpponentName);
        Assert.Equal(PlayerId.Player1, viewModel.Forecast.ActivePlayerId);
        Assert.Equal(PredictionFrameAdvantageKind.PlayerEarlier, viewModel.Forecast.FrameAdvantageKind);
        Assert.Equal("Вы получаете решение раньше на 4 кадра", viewModel.Forecast.FrameAdvantageText);
    }

    [Fact]
    public void ViewModel_RaisesPropertyChanged_ForForecastSelectionAndStaleBindings()
    {
        var viewModel = new PredictionPanelViewModel();
        var changed = new List<string?>();
        viewModel.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        var wait = WaitHypothesis();
        viewModel.SetOpponentOptions([wait]);
        Assert.Contains(nameof(PredictionPanelViewModel.OpponentOptions), changed);
        Assert.Contains(nameof(PredictionPanelViewModel.HasOpponentOptions), changed);

        changed.Clear();
        viewModel.SelectedOpponent = wait;
        Assert.Contains(nameof(PredictionPanelViewModel.SelectedOpponent), changed);
        Assert.Contains(nameof(PredictionPanelViewModel.HasSelectedOpponent), changed);

        changed.Clear();
        var (baseSnapshot, result) = PredictWaitVsStep();
        viewModel.ShowForecast(result, baseSnapshot, "Ожидание");
        Assert.Contains(nameof(PredictionPanelViewModel.Forecast), changed);
        Assert.Contains(nameof(PredictionPanelViewModel.HasForecast), changed);

        changed.Clear();
        viewModel.SelectedOpponent = StepHypothesis();
        Assert.Contains(nameof(PredictionPanelViewModel.Forecast), changed);
        Assert.Contains(nameof(PredictionPanelViewModel.HasForecast), changed);
        Assert.Contains(nameof(PredictionPanelViewModel.IsStale), changed);

        changed.Clear();
        viewModel.ShowForecast(result, baseSnapshot, "Ожидание", "Шаг вперёд");
        Assert.Contains(nameof(PredictionPanelViewModel.Forecast), changed);
        Assert.Contains(nameof(PredictionPanelViewModel.HasForecast), changed);
        Assert.Contains(nameof(PredictionPanelViewModel.IsStale), changed);

        changed.Clear();
        viewModel.OpponentName = "Каэдэ";
        Assert.Contains(nameof(PredictionPanelViewModel.OpponentName), changed);
        Assert.Contains(nameof(PredictionPanelViewModel.Forecast), changed);

        changed.Clear();
        viewModel.EmptyStateText = "Выберите гипотезу.";
        Assert.Contains(nameof(PredictionPanelViewModel.EmptyStateText), changed);
        Assert.Equal("Выберите гипотезу.", viewModel.EmptyStateText);

        viewModel.EmptyStateText = "   ";
        Assert.Equal(PredictionPanelViewModel.DefaultEmptyStateText, viewModel.EmptyStateText);
    }

    [Fact]
    public void EmptyStateText_CanBeCustomizedAndFallsBackWhenBlank()
    {
        var viewModel = new PredictionPanelViewModel { EmptyStateText = "Выберите действие соперника." };

        Assert.Equal("Выберите действие соперника.", viewModel.EmptyStateText);

        viewModel.EmptyStateText = "   ";
        Assert.Equal(PredictionPanelViewModel.DefaultEmptyStateText, viewModel.EmptyStateText);
    }

    [Fact]
    public void ProductionPredictionCode_RestrictsSimulationToDedicatedComponents()
    {
        foreach (string source in ReadProductionPredictionFiles())
        {
            Assert.DoesNotContain("SimulationEngine", source);
            Assert.DoesNotContain("IGameSimulator", source);
            Assert.DoesNotContain("PredictionRequest", source);
            Assert.DoesNotContain(".Predict(", source);
            Assert.DoesNotContain("LocalMatchSession", source);
        }

        // Запрос прогноза и вызов Core допустимы только в выделенном слое сессий.
        // Представление и остальные компоненты App не запускают симуляцию напрямую.
        var appRoot = Path.Combine(FindRepoRoot(), "src", "Kageyomi.App");
        string sessionPath = Path.GetFullPath(Path.Combine(appRoot, "Multiplayer", "LocalMatchSession.cs"));
        var allowedPaths = new[]
        {
            sessionPath,
            Path.GetFullPath(Path.Combine(appRoot, "Multiplayer", "IBattleSession.cs")),
            Path.GetFullPath(Path.Combine(appRoot, "Multiplayer", "LocalBattleSessionAdapter.cs")),
            Path.GetFullPath(Path.Combine(appRoot, "Multiplayer", "BattlePrediction.cs"))
        }.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var violations = new List<string>();
        foreach (string path in Directory.EnumerateFiles(appRoot, "*", SearchOption.AllDirectories)
                     .Where(path => path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
                                 || path.EndsWith(".axaml", StringComparison.OrdinalIgnoreCase))
                     .Where(path => !IsBuildOutput(path)))
        {
            if (allowedPaths.Contains(Path.GetFullPath(path)))
                continue;

            string source = File.ReadAllText(path);
            string relativePath = Path.GetRelativePath(appRoot, path);
            if (source.Contains(".Predict(", StringComparison.Ordinal))
                violations.Add($"Прямой вызов Predict вне слоя сессий: {relativePath}");
            if (source.Contains("PredictionRequest", StringComparison.Ordinal))
                violations.Add($"Создание или передача PredictionRequest вне слоя сессий: {relativePath}");
        }

        Assert.Empty(violations);

        string sessionSource = File.ReadAllText(sessionPath);
        Assert.Contains("PredictionRequest", sessionSource);
        Assert.Contains("_simulator.Predict(request)", sessionSource);
    }

    [Fact]
    public void PredictionPanel_IsWiredOnlyIntoBattleScreen()
    {
        var appRoot = Path.Combine(FindRepoRoot(), "src", "Kageyomi.App");
        string[] ownFiles = ProductionPredictionFilePaths(appRoot);
        string[] markers = ["PredictionPanel", "PredictionPresentation"];

        var referencingFiles = Directory
            .EnumerateFiles(appRoot, "*", SearchOption.AllDirectories)
            .Where(path => path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
                        || path.EndsWith(".axaml", StringComparison.OrdinalIgnoreCase))
            .Where(path => !IsBuildOutput(path))
            .Where(path => markers.Any(marker => File.ReadAllText(path).Contains(marker, StringComparison.Ordinal)))
            .Select(Path.GetFullPath)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        string battleView = Path.Combine(appRoot, "Views", "BattleView.axaml");
        string battleViewModel = Path.Combine(appRoot, "ViewModels", "BattleViewModel.cs");
        // The HUD selector binds to PredictionPanelViewModel only on the battle screen.
        string opponentPicker = Path.Combine(appRoot, "Views", "Ui", "OpponentForecastPicker.axaml");
        var expected = ownFiles.Concat(new[] { battleView, battleViewModel, opponentPicker })
            .Select(Path.GetFullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);

        Assert.Contains("<ui:OpponentForecastPicker", File.ReadAllText(battleView));
        Assert.Contains("DataContext=\"{Binding PredictionPanel}\"", File.ReadAllText(battleView));

        Assert.Equal(
            expected.OrderBy(path => path, StringComparer.OrdinalIgnoreCase),
            referencingFiles.OrderBy(path => path, StringComparer.OrdinalIgnoreCase));

        foreach (string relativePath in new[]
                 {
                     Path.Combine("Views", "BattleView.axaml.cs"),
                     Path.Combine("Views", "MainWindow.axaml"),
                     Path.Combine("Views", "MainWindow.axaml.cs")
                 })
        {
            string text = File.ReadAllText(Path.Combine(appRoot, relativePath));
            Assert.DoesNotContain("PredictionPanel", text);
            Assert.DoesNotContain("PredictionPresentation", text);
        }
    }

    [Fact]
    public void FrameAdvantageTooltip_IsOutsideHudLayoutAndHasAnInteractiveTarget()
    {
        string path = Path.Combine(FindRepoRoot(), "src", "Kageyomi.App", "Views", "BattleView.axaml");
        var xaml = XDocument.Load(path);
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var hud = Assert.Single(xaml.Descendants(), e => (string?)e.Attribute(x + "Name") == "HudBar");
        var overlay = Assert.Single(xaml.Descendants(), e => (string?)e.Attribute(x + "Name") == "FrameAdvantageOverlay");
        Assert.Same(hud.Parent, overlay.Parent);
        Assert.Equal("Canvas", overlay.Name.LocalName);
        // Пустая область слоя не должна перекрывать ввод на арене.
        Assert.Equal("{x:Null}", (string?)overlay.Attribute("Background"));
        var tooltip = Assert.Single(overlay.Descendants(), e =>
            (string?)e.Attribute("ToolTip.Tip") == "{Binding PredictionPanel.Forecast.FrameAdvantageText}");
        Assert.Equal("Transparent", (string?)tooltip.Attribute("Background"));
        Assert.DoesNotContain(tooltip.AncestorsAndSelf(), e =>
            (string?)e.Attribute("IsHitTestVisible") == "False");
        Assert.DoesNotContain(hud.Descendants(), e =>
            (string?)e.Attribute("Text") == "{Binding PredictionPanel.AdvantageText}");
    }

    [Fact]
    public void Escape_ClosesEitherForecastPickerBeforeCancelingSelectionOrPausing()
    {
        string views = Path.Combine(FindRepoRoot(), "src", "Kageyomi.App", "Views");
        string source = File.ReadAllText(Path.Combine(views, "BattleView.axaml.cs"));
        int handlerStart = source.IndexOf("private void OnCancelKey(", StringComparison.Ordinal);
        int handlerEnd = source.IndexOf("protected override void OnKeyDown(", handlerStart, StringComparison.Ordinal);
        string handler = source[handlerStart..handlerEnd];
        int close = handler.IndexOf("BlueForecastPicker.TryClosePopup() || RedForecastPicker.TryClosePopup()", StringComparison.Ordinal);
        int cancel = handler.IndexOf("battle.CancelCurrentSelection()", StringComparison.Ordinal);
        int pause = handler.IndexOf("MenuRequested?.Invoke", StringComparison.Ordinal);
        Assert.True(close >= 0 && cancel > close && pause > cancel);
        Assert.Contains("e.Handled = true;", handler[close..cancel]);
        Assert.Contains("return;", handler[close..cancel]);

        string picker = File.ReadAllText(Path.Combine(views, "Ui", "OpponentForecastPicker.axaml.cs"));
        Assert.Contains("OptionsScroll.AddHandler(KeyDownEvent, OnPopupKeyDown", picker);
        Assert.Contains("e.Key == Key.Escape && TryClosePopup()", picker);
    }

    [Fact]
    public void PredictionPanelXaml_UsesLocalShadowInkStylesAndExposesRequiredStates()
    {
        string xaml = File.ReadAllText(Path.Combine(
            FindRepoRoot(), "src", "Kageyomi.App", "Views", "Ui", "PredictionPanel.axaml"));

        Assert.Contains("x:Class=\"Kageyomi.App.Views.Ui.PredictionPanel\"", xaml);
        Assert.Contains("ScrollViewer", xaml);
        Assert.Contains("Text=\"Прогноз\"", xaml);
        Assert.Contains("DisplayFont", xaml);
        Assert.Contains("UiFont", xaml);
        Assert.Contains("Text=\"Ваше действие\"", xaml);
        Assert.Contains("Text=\"Действие соперника\"", xaml);
        Assert.Contains("Text=\"Кадровое преимущество\"", xaml);
        Assert.Contains("Text=\"Изменение ресурсов\"", xaml);
        Assert.Contains("Text=\"События\"", xaml);
        Assert.Contains("Content=\"Очистить прогноз\"", xaml);
        Assert.Contains("SelectedItem=\"{Binding SelectedOpponent, Mode=TwoWay}\"", xaml);
        Assert.Contains("{Binding EmptyStateText}", xaml);
        Assert.Contains("{Binding IsStale}", xaml);
        Assert.Contains("{Binding Forecast.FrameAdvantageText}", xaml);
        Assert.Contains("{Binding Forecast.TruncationWarning}", xaml);
        Assert.Contains("{Binding Forecast.PlayerChanges}", xaml);
        Assert.Contains("{Binding Forecast.OpponentChanges}", xaml);
        Assert.DoesNotContain("WashiUiStyles", xaml);
        Assert.DoesNotContain("StyleInclude", xaml);
        Assert.DoesNotContain("BattleView", xaml);

        // Панель не имеет жёсткой высоты: корневой Border только с MinWidth и общим ScrollViewer.
        int rootStart = xaml.IndexOf("<Border x:Name=\"PanelRoot\"", StringComparison.Ordinal);
        Assert.True(rootStart >= 0, "Корневой Border#PanelRoot не найден.");
        int rootEnd = xaml.IndexOf('>', rootStart);
        Assert.True(rootEnd > rootStart);
        string rootTag = xaml[rootStart..rootEnd];
        Assert.Contains("MinWidth=\"280\"", rootTag);
        Assert.DoesNotContain("Height=", rootTag);
        Assert.DoesNotContain("MaxHeight=", rootTag);
    }

    private static string[] ProductionPredictionFilePaths(string appRoot) =>
    [
        Path.Combine(appRoot, "Models", "PredictionPresentation.cs"),
        Path.Combine(appRoot, "ViewModels", "PredictionPanelViewModel.cs"),
        Path.Combine(appRoot, "Views", "Ui", "PredictionPanel.axaml"),
        Path.Combine(appRoot, "Views", "Ui", "PredictionPanel.axaml.cs")
    ];

    private static string[] ReadProductionPredictionFiles()
    {
        var appRoot = Path.Combine(FindRepoRoot(), "src", "Kageyomi.App");
        return ProductionPredictionFilePaths(appRoot).Select(File.ReadAllText).ToArray();
    }

    private static bool IsBuildOutput(string path)
    {
        string separator = Path.DirectorySeparatorChar.ToString();
        return path.Contains($"{separator}obj{separator}", StringComparison.OrdinalIgnoreCase)
            || path.Contains($"{separator}bin{separator}", StringComparison.OrdinalIgnoreCase);
    }

    private static string FindRepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "KAGEYOMI.slnx")))
            directory = directory.Parent;

        return directory?.FullName ?? throw new DirectoryNotFoundException("Repository root not found.");
    }
}
