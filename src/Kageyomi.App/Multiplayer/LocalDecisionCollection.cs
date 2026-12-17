using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.Linq;

namespace Kageyomi.App.Multiplayer;

// Состояние UI-потока для упорядоченного набора участников из окна решений.
// Подтверждённые выборы никогда не попадают в публичное состояние представления.
internal sealed class LocalDecisionCollection<TPlayer, TChoice>
    where TPlayer : notnull
{
    private readonly TPlayer[] _players;
    private readonly Dictionary<TPlayer, TChoice> _submitted = new();
    private readonly bool _handoffEnabled;
    private int _activeIndex;

    public LocalDecisionCollection(
        IEnumerable<TPlayer> requiredPlayers,
        bool requiresInitialHandoff = false,
        bool handoffEnabled = true)
    {
        _players = requiredPlayers.Distinct().ToArray();
        _handoffEnabled = handoffEnabled;
        IsHandoff = handoffEnabled && requiresInitialHandoff && _players.Length > 0;
        // -1 означает передачу управления первому участнику нового окна.
        // AcceptHandoff переводит индекс в 0 тем же способом, что и внутри окна.
        _activeIndex = IsHandoff ? -1 : 0;
    }

    public bool IsComplete => _submitted.Count == _players.Length;
    public bool IsHandoff { get; private set; }
    public bool CanSubmit => !IsHandoff && !IsComplete;

    public bool TryGetActivePlayer([MaybeNullWhen(false)] out TPlayer player)
    {
        player = CanSubmit ? _players[_activeIndex] : default;
        return CanSubmit;
    }

    public bool TryGetNextPlayer([MaybeNullWhen(false)] out TPlayer player)
    {
        player = IsHandoff ? _players[_activeIndex + 1] : default;
        return IsHandoff;
    }

    public bool TryGetCompletedDecisions([NotNullWhen(true)] out IReadOnlyDictionary<TPlayer, TChoice>? decisions)
    {
        decisions = IsComplete
            ? new ReadOnlyDictionary<TPlayer, TChoice>(new Dictionary<TPlayer, TChoice>(_submitted))
            : null;
        return IsComplete;
    }

    public bool TrySubmit(TPlayer player, TChoice choice)
    {
        if (!TryGetActivePlayer(out var activePlayer) ||
            !EqualityComparer<TPlayer>.Default.Equals(player, activePlayer))
        {
            return false;
        }

        _submitted.Add(player, choice);
        if (IsComplete)
        {
            _activeIndex = _players.Length;
            IsHandoff = false;
        }
        else if (_handoffEnabled)
        {
            IsHandoff = true;
        }
        else
        {
            // В свободной тренировке один человек управляет обоими бойцами:
            // после подтверждения сразу открывается выбор следующего участника.
            _activeIndex++;
            IsHandoff = false;
        }

        return true;
    }

    public bool AcceptHandoff()
    {
        if (!_handoffEnabled || !IsHandoff)
        {
            return false;
        }

        _activeIndex++;
        IsHandoff = false;
        return true;
    }
}
