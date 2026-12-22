using System;
using System.Collections.Generic;
using Kageyomi.Core;

namespace Kageyomi.App.Multiplayer;

/// <summary>
/// Формирует запрос прогноза исключительно из публичного состояния и явных гипотез.
/// Не обращается к коллекции подтверждённых решений и не подтверждает ход.
/// </summary>
internal static class BattlePrediction
{
    internal static bool TryCalculate(
        IBattleSession session,
        FrameSnapshot displayedSnapshot,
        DecisionChoice playerChoice,
        DecisionChoice? opponentHypothesis,
        out PredictionResult? result,
        out string? error)
    {
        result = null;
        error = null;

        if (!session.CanSubmit || session.IsHandoff || session.IsResolving ||
            session.IsFinished || session.IsDisconnected ||
            session.ActivePlayer is not { } activePlayer ||
            session.CurrentWindow is not { } window ||
            displayedSnapshot.TurnIndex != window.TurnIndex ||
            displayedSnapshot.FrameIndex != window.FrameIndex)
        {
            error = "Прогноз доступен только в текущем окне выбора действия.";
            return false;
        }

        var state = session.GetPublicStateCopy();
        if (state?.PendingDecisionWindow is not { } publicWindow ||
            state.MatchStatus != MatchStatus.Planning ||
            state.TurnIndex != window.TurnIndex ||
            state.FrameIndex != window.FrameIndex ||
            publicWindow.TurnIndex != window.TurnIndex ||
            publicWindow.FrameIndex != window.FrameIndex ||
            !publicWindow.RequiresPlayer(activePlayer))
        {
            error = "Публичное состояние боя ещё не готово для прогноза.";
            return false;
        }

        var opponent = activePlayer == PlayerId.Player1 ? PlayerId.Player2 : PlayerId.Player1;
        var choices = new List<PlayerChoice> { new(activePlayer, playerChoice) };

        if (publicWindow.RequiresPlayer(opponent))
        {
            if (opponentHypothesis is null)
            {
                error = "Выберите предполагаемое действие соперника.";
                return false;
            }

            choices.Add(new PlayerChoice(opponent, opponentHypothesis));
        }
        else if (opponentHypothesis is not null)
        {
            error = "Соперник не принимает решение в этом окне.";
            return false;
        }

        PredictionResult prediction;
        try
        {
            prediction = session.Predict(new PredictionRequest
            {
                BaseState = state,
                HypotheticalChoices = choices,
                StopAtNextDecision = true
            });
        }
        catch (ArgumentException ex)
        {
            error = ex.Message;
            return false;
        }
        catch (InvalidOperationException ex)
        {
            error = ex.Message;
            return false;
        }

        // Во время расчёта сетевой матч мог перейти к другому окну.
        if (!session.CanSubmit || session.IsDisconnected || session.IsFinished ||
            session.ActivePlayer != activePlayer ||
            session.CurrentWindow is not { } currentWindow ||
            currentWindow.TurnIndex != window.TurnIndex ||
            currentWindow.FrameIndex != window.FrameIndex)
        {
            error = "Условия изменились — выполните прогноз заново.";
            return false;
        }

        result = prediction;
        return true;
    }
}
