using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Kageyomi.Core;
using Kageyomi.Core.Multiplayer;

namespace Kageyomi.App.Multiplayer;

/// <summary>
/// Адаптер сетевой сессии <see cref="INetworkMatchSession"/> к единому контракту <see cref="IBattleSession"/>.
/// Переводит все события с фонового потока чтения в поток UI через переданный диспетчер
/// и гарантирует отписку и освобождение ресурсов при завершении.
/// </summary>
internal sealed class NetworkBattleSessionAdapter : IBattleSession
{
    private readonly INetworkMatchSession _session;
    private readonly Action<Action> _dispatch;
    private readonly Lock _disposeGate = new();
    private FrameSnapshot _snapshot;
    private volatile bool _isDisconnected;
    private bool _disconnectNotified;
    private string? _disconnectReason;
    private DisconnectKind _disconnectKind;
    private volatile bool _disposed;
    private Task? _disposeTask;

    public NetworkBattleSessionAdapter(INetworkMatchSession session, Action<Action> dispatch)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(dispatch);

        _session = session;
        _dispatch = dispatch;
        _snapshot = session.CurrentSnapshot
            ?? throw new InvalidOperationException("Сетевая сессия не содержит начального снимка состояния.");

        if (session.Status is NetworkSessionStatus.Disconnected or NetworkSessionStatus.Faulted)
        {
            _isDisconnected = true;
            _disconnectKind = session.DisconnectKind;
            _disconnectReason = NormalizeDisconnectReason(session.DisconnectKind, session.LastError);
        }

        _session.StateChanged += OnSessionStateChanged;
        _session.TurnResolved += OnSessionTurnResolved;
        _session.ChoiceRejected += OnSessionChoiceRejected;
        _session.MatchReset += OnSessionMatchReset;
        _session.Disconnected += OnSessionDisconnected;
    }

    public FrameSnapshot Snapshot => _snapshot;
    public DecisionWindow? CurrentWindow => _snapshot.ActiveDecisionWindow;
    public bool IsFinished => _snapshot.MatchStatus == MatchStatus.Finished || _session.IsFinished;
    public bool IsNetworked => true;
    public bool IsTraining => false;
    public bool IsResolving => false;
    public bool IsHandoff => false;
    public bool CanRestartInMatch => false;
    public PlayerId? LocalPlayerId => _session.LocalPlayerId;
    public PlayerId? NextPlayer => null;

    public bool CanSubmit =>
        !_disposed &&
        !_isDisconnected &&
        _session.IsAwaitingLocalChoice;

    public bool CanResolve => false;

    public PlayerId? ActivePlayer => CanSubmit ? _session.LocalPlayerId : null;

    public bool IsWaitingForOpponent =>
        !_disposed &&
        !_isDisconnected &&
        !IsFinished &&
        _session.Status == NetworkSessionStatus.InMatch &&
        !_session.IsAwaitingLocalChoice;

    public bool HasSubmittedLocalChoice => _session.HasSubmittedLocalChoice;
    public bool IsOpponentReady => _session.IsOpponentReady;
    public bool LocalRematchRequested => _session.LocalRematchRequested;
    public bool OpponentRematchRequested => _session.OpponentRematchRequested;
    public bool IsDisconnected => _isDisconnected || _session.Status is NetworkSessionStatus.Disconnected or NetworkSessionStatus.Faulted;
    public string? DisconnectReason => _disconnectReason ?? _session.LastError;
    public DisconnectKind DisconnectKind => _disconnectKind != DisconnectKind.None ? _disconnectKind : _session.DisconnectKind;

    public event Action? StateChanged;
    public event Action<ResolvedTurn>? TurnResolved;
    public event Action<string>? ChoiceRejected;
    public event Action? MatchReset;
    public event Action<string>? Disconnected;

    public Task<ValidationResult> SubmitChoiceAsync(
        int turnIndex,
        int frameIndex,
        PlayerId player,
        DecisionChoice choice,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(choice);

        if (_disposed || IsDisconnected)
            return Task.FromResult(ValidationResult.Fail(UnavailableReason.NotInDecisionWindow, "Соединение разорвано."));

        if (player != _session.LocalPlayerId)
            return Task.FromResult(ValidationResult.Fail(UnavailableReason.NotInDecisionWindow, "Нельзя отправлять команду за соперника."));

        return _session.SubmitLocalChoiceAsync(turnIndex, frameIndex, choice, cancellationToken);
    }

    public bool AcceptHandoff() => false;

    public Task<ResolvedTurn> ResolveAsync(CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("В сетевом матче разрешение хода приходит через событие TurnResolved.");

    public Task RequestRematchAsync(CancellationToken cancellationToken = default) =>
        _disposed || IsDisconnected
            ? Task.CompletedTask
            : _session.RequestRematchAsync(cancellationToken);

    public Task DeclineRematchAsync(CancellationToken cancellationToken = default) =>
        _disposed || IsDisconnected
            ? Task.CompletedTask
            : _session.DeclineRematchAsync(cancellationToken);

    public Task DisconnectAsync(string? reason = null) =>
        _disposed
            ? Task.CompletedTask
            : _session.DisconnectAsync(reason);

    public GameState? GetPublicStateCopy() => _session.GetPublicStateCopy();

    public MatchRecord? GetMatchRecordCopy() => _session.GetMatchRecordCopy();

    public ValueTask DisposeAsync()
    {
        Task disposeTask;
        lock (_disposeGate)
        {
            if (_disposeTask is null)
            {
                bool shouldNotifyPeer = !_isDisconnected &&
                    _session.Status is NetworkSessionStatus.InMatch or NetworkSessionStatus.Finished or NetworkSessionStatus.Handshaking;

                _disposed = true;
                _session.StateChanged -= OnSessionStateChanged;
                _session.TurnResolved -= OnSessionTurnResolved;
                _session.ChoiceRejected -= OnSessionChoiceRejected;
                _session.MatchReset -= OnSessionMatchReset;
                _session.Disconnected -= OnSessionDisconnected;

                _disposeTask = DisposeCoreAsync(shouldNotifyPeer);
            }

            disposeTask = _disposeTask;
        }

        return new ValueTask(disposeTask);
    }

    private async Task DisposeCoreAsync(bool shouldNotifyPeer)
    {
        if (shouldNotifyPeer)
        {
            try
            {
                await _session.DisconnectAsync(PeerLeftReason).ConfigureAwait(false);
            }
            catch (Exception error)
            {
                // Не блокируем освобождение ресурсов при сбое отправки уведомления о выходе.
                Trace.TraceWarning($"Disconnect notification failed during dispose: {error.Message}");
            }
        }

        await _session.DisposeAsync().ConfigureAwait(false);
    }

    internal const string PeerLeftReason = "Соперник покинул матч.";

    internal static (string Title, string Detail) FormatDisconnectStatus(DisconnectKind kind, string? rawReason = null)
    {
        var text = (rawReason ?? string.Empty).Trim();
        return kind switch
        {
            DisconnectKind.PeerLeft or DisconnectKind.SessionClosed or DisconnectKind.None =>
                ("Соперник покинул матч", "Сетевое соединение завершено."),
            DisconnectKind.CancelledBeforeStart =>
                ("Матч отменён", "Соперник отменил запуск боя."),
            DisconnectKind.TransportError =>
                ("Соединение потеряно", "Проверьте подключение к локальной сети."),
            DisconnectKind.ProtocolError =>
                ("Ошибка протокола", text.Length > 0 ? text : "Несовместимое или повреждённое сообщение."),
            _ => ("Соединение завершено", text)
        };
    }

    private void OnSessionStateChanged()
    {
        DispatchIfActive(() =>
        {
            if (_session.Status is NetworkSessionStatus.Disconnected or NetworkSessionStatus.Faulted)
            {
                bool becameDisconnected;
                lock (_disposeGate)
                {
                    becameDisconnected = !_isDisconnected;
                    _isDisconnected = true;
                }

                if (becameDisconnected)
                {
                    _disconnectKind = _session.DisconnectKind;
                    _disconnectReason = NormalizeDisconnectReason(_session.DisconnectKind, _session.LastError);
                }
            }

            StateChanged?.Invoke();
        });
    }

    private void OnSessionTurnResolved(ResolvedTurn turn)
    {
        DispatchIfActive(() =>
        {
            if (turn.FrameSnapshots.Count > 0)
                _snapshot = turn.FinalSnapshot;

            TurnResolved?.Invoke(turn);
        });
    }

    private void OnSessionChoiceRejected(string reason)
    {
        DispatchIfActive(() => ChoiceRejected?.Invoke(reason));
    }

    private void OnSessionMatchReset()
    {
        // Захватываем именно снимок реванша при получении события,
        // а не более поздний кадр к моменту обработки на UI-потоке.
        var initial = _session.CurrentSnapshot;
        DispatchIfActive(() =>
        {
            if (initial is not null)
                _snapshot = initial;

            MatchReset?.Invoke();
        });
    }

    private void OnSessionDisconnected(string reason)
    {
        DispatchIfActive(() =>
        {
            lock (_disposeGate)
                _isDisconnected = true;

            // Состояние отключения и факт доставки уведомления разделены:
            // StateChanged мог обработаться раньше и уже выставить _isDisconnected,
            // но событие Disconnected всё равно должно быть доставлено ровно один раз.
            if (_disconnectNotified)
                return;

            _disconnectKind = _session.DisconnectKind;
            _disconnectReason = NormalizeDisconnectReason(_session.DisconnectKind, reason);
            _disconnectNotified = true;
            Disconnected?.Invoke(_disconnectReason);
        });
    }

    private void DispatchIfActive(Action action)
    {
        if (_disposed)
            return;

        _dispatch(() =>
        {
            if (_disposed)
                return;

            action();
        });
    }

    private static string NormalizeDisconnectReason(DisconnectKind kind, string? reason)
    {
        var (title, detail) = FormatDisconnectStatus(kind, reason);
        return string.IsNullOrWhiteSpace(detail) ? title : $"{title}. {detail}";
    }
}
