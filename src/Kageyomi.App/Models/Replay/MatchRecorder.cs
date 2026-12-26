using System;
using System.Collections.Generic;
using Kageyomi.App.Multiplayer;
using Kageyomi.Core;
using Kageyomi.Core.Multiplayer;

namespace Kageyomi.App.Models.Replay;

/// <summary>
/// Собирает историю авторитетных результатов симуляции.
/// Один экземпляр соответствует одному матчу и вызывается из потока владельца.
/// </summary>
internal sealed class MatchRecorder
{
    private readonly GameState _initialState;
    private readonly List<DecisionLogEntry> _decisions = new();
    private readonly List<FrameSnapshot> _frames = new();
    private readonly List<CombatEvent> _events = new();

    public MatchRecorder(GameState initialState, FrameSnapshot initialFrame)
    {
        ArgumentNullException.ThrowIfNull(initialState);
        ArgumentNullException.ThrowIfNull(initialFrame);

        if (initialState.FrameIndex != initialFrame.FrameIndex)
            throw new ArgumentException("Начальный снимок не соответствует состоянию матча.", nameof(initialFrame));

        _initialState = initialState.Clone();
        _frames.Add(initialFrame);
        _events.AddRange(initialFrame.Events);
    }

    public MatchRecord? CompletedRecord { get; private set; }

    /// <summary>
    /// Сохраняет подтверждённые решения, фактические кадры и события одного
    /// успешно разрешённого окна. Core возвращает только новые кадры.
    /// </summary>
    public void Append(ResolvedTurn turn)
    {
        ArgumentNullException.ThrowIfNull(turn);

        if (CompletedRecord is not null)
            throw new InvalidOperationException("История завершённого матча уже сформирована.");

        // Сначала проверяем весь участок, не изменяя историю.
        var lastFrame = _frames[^1];
        if (turn.ResolvedWindow.FrameIndex != lastFrame.FrameIndex ||
            turn.ResolvedWindow.TurnIndex != lastFrame.TurnIndex ||
            turn.FrameSnapshots.Count == 0)
        {
            throw new InvalidOperationException("Результат не продолжает текущее окно истории.");
        }

        long expectedIndex = (long)lastFrame.FrameIndex + 1;
        foreach (var frame in turn.FrameSnapshots)
        {
            if (frame.FrameIndex != expectedIndex++)
                throw new InvalidOperationException("Нарушена непрерывность кадров истории.");
        }

        foreach (var choice in turn.AppliedChoices)
        {
            _decisions.Add(new DecisionLogEntry(
                turn.ResolvedWindow.TurnIndex,
                turn.ResolvedWindow.FrameIndex,
                choice.PlayerId,
                choice.Choice));
        }

        _frames.AddRange(turn.FrameSnapshots);
        _events.AddRange(turn.CombatEvents);

        if (turn.FinalSnapshot.MatchStatus == MatchStatus.Finished)
        {
            CompletedRecord = new MatchRecord
            {
                InitialState = _initialState,
                DecisionLog = _decisions,
                FrameSnapshots = _frames,
                CombatEvents = _events,
                Outcome = turn.Outcome
            };

            // MatchRecord копирует коллекции. Освобождаем буферы записи.
            _decisions.Clear();
            _frames.Clear();
            _events.Clear();
        }
    }
}
