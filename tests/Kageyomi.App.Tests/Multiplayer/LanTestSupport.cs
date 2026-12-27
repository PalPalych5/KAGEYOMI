using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Kageyomi.App.Multiplayer;
using Kageyomi.Core;
using Kageyomi.Core.Multiplayer;

namespace Kageyomi.App.Tests;

internal sealed class FakeBattleSession : IBattleSession
{
    public FakeBattleSession(FrameSnapshot snapshot)
    {
        Snapshot = snapshot;
    }

    public FrameSnapshot Snapshot { get; set; }
    public DecisionWindow? CurrentWindow => Snapshot.ActiveDecisionWindow;
    public bool IsFinished { get; set; }
    public bool IsNetworked { get; set; } = true;
    public bool IsTraining => false;
    public bool IsResolving => false;
    public bool IsHandoff => false;
    public bool CanRestartInMatch => false;
    public PlayerId? LocalPlayerId { get; set; } = PlayerId.Player1;
    public PlayerId? NextPlayer => null;
    public bool CanSubmit { get; set; } = true;
    public bool CanResolve => false;
    public PlayerId? ActivePlayer => CanSubmit ? LocalPlayerId : null;
    public bool IsWaitingForOpponent { get; set; }
    public bool HasSubmittedLocalChoice { get; set; }
    public bool IsOpponentReady { get; set; }
    public bool LocalRematchRequested { get; set; }
    public bool OpponentRematchRequested { get; set; }
    public bool IsDisconnected { get; set; }
    public string? DisconnectReason { get; set; }
    public DisconnectKind DisconnectKind { get; set; }

    public Func<int, int, PlayerId, DecisionChoice, Task<ValidationResult>>? SubmitHandler { get; set; }

    public event Action? StateChanged;
    public event Action<ResolvedTurn>? TurnResolved;
    public event Action<string>? ChoiceRejected;
    public event Action? MatchReset;
    public event Action<string>? Disconnected;

    public void RaiseStateChanged() => StateChanged?.Invoke();
    public void RaiseTurnResolved(ResolvedTurn turn) => TurnResolved?.Invoke(turn);
    public void RaiseChoiceRejected(string reason) => ChoiceRejected?.Invoke(reason);
    public void RaiseMatchReset() => MatchReset?.Invoke();
    public void RaiseDisconnected(string reason) => Disconnected?.Invoke(reason);

    public Task<ValidationResult> SubmitChoiceAsync(
        int turnIndex,
        int frameIndex,
        PlayerId player,
        DecisionChoice choice,
        CancellationToken cancellationToken = default) =>
        SubmitHandler is not null
            ? SubmitHandler(turnIndex, frameIndex, player, choice)
            : Task.FromResult(ValidationResult.Ok());

    public bool AcceptHandoff() => false;
    public Task<ResolvedTurn> ResolveAsync(CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();
    public Task RequestRematchAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task DeclineRematchAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task DisconnectAsync(string? reason = null) => Task.CompletedTask;
    public GameState? GetPublicStateCopy() => null;
    public MatchRecord? GetMatchRecordCopy() => null;
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

internal sealed class StubNetworkMatchSession : INetworkMatchSession
{
    public NetworkSessionRole Role => NetworkSessionRole.Host;
    public PlayerId LocalPlayerId => PlayerId.Player1;
    public string HostPlayerName => "Хост";
    public string ClientPlayerName => "Гость";
    public NetworkSessionStatus Status => NetworkSessionStatus.InMatch;
    public FrameSnapshot? CurrentSnapshot => null;
    public DecisionWindow? CurrentWindow => null;
    public bool IsFinished => false;
    public bool IsAwaitingLocalChoice => false;
    public bool HasSubmittedLocalChoice => false;
    public bool IsOpponentReady => false;
    public bool LocalRematchRequested => false;
    public bool OpponentRematchRequested => false;
    public string? LastError => null;
    public DisconnectKind DisconnectKind => DisconnectKind.None;

    public event Action? StateChanged { add { } remove { } }
    public event Action<ResolvedTurn>? TurnResolved { add { } remove { } }
    public event Action<string>? ChoiceRejected { add { } remove { } }
    public event Action? MatchReset { add { } remove { } }
    public event Action<string>? Disconnected { add { } remove { } }

    public GameState? GetPublicStateCopy() => null;
    public MatchRecord? GetMatchRecordCopy() => null;
    public Task<ValidationResult> SubmitLocalChoiceAsync(int turnIndex, int frameIndex, DecisionChoice choice, CancellationToken cancellationToken = default) =>
        Task.FromResult(ValidationResult.Ok());
    public Task RequestRematchAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task DeclineRematchAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task DisconnectAsync(string? reason = null) => Task.CompletedTask;
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

internal sealed class QueuedDispatcher
{
    private readonly Queue<Action> _pending = new();

    public int PendingCount => _pending.Count;

    public void Dispatch(Action action) => _pending.Enqueue(action);

    public void Drain()
    {
        while (_pending.Count > 0)
            _pending.Dequeue()();
    }
}

internal sealed class ManualSynchronizationContext : SynchronizationContext
{
    private readonly Queue<(SendOrPostCallback Callback, object? State)> _pending = new();

    public int PendingCount => _pending.Count;

    public override void Post(SendOrPostCallback d, object? state) =>
        _pending.Enqueue((d, state));

    public override void Send(SendOrPostCallback d, object? state) => d(state);

    public bool RunNext()
    {
        if (_pending.Count == 0)
            return false;

        var (callback, state) = _pending.Dequeue();
        var previous = Current;
        SetSynchronizationContext(null);
        try
        {
            callback(state);
        }
        finally
        {
            SetSynchronizationContext(previous);
        }
        return true;
    }
}

internal sealed class ControllableNetworkMatchSession : INetworkMatchSession
{
    public ControllableNetworkMatchSession(FrameSnapshot initialSnapshot)
    {
        CurrentSnapshot = initialSnapshot;
        IsAwaitingLocalChoice = initialSnapshot.ActiveDecisionWindow?.RequiresPlayer(LocalPlayerId) == true;
    }

    public NetworkSessionRole Role => NetworkSessionRole.Host;
    public PlayerId LocalPlayerId => PlayerId.Player1;
    public string HostPlayerName => "Хост";
    public string ClientPlayerName => "Гость";
    public NetworkSessionStatus Status { get; set; } = NetworkSessionStatus.InMatch;
    public FrameSnapshot? CurrentSnapshot { get; set; }
    public DecisionWindow? CurrentWindow => CurrentSnapshot?.ActiveDecisionWindow;
    public bool IsFinished { get; set; }
    public bool IsAwaitingLocalChoice { get; set; }
    public bool HasSubmittedLocalChoice { get; set; }
    public bool IsOpponentReady { get; set; }
    public bool LocalRematchRequested { get; set; }
    public bool OpponentRematchRequested { get; set; }
    public string? LastError { get; set; }
    public DisconnectKind DisconnectKind { get; set; }

    public int DisconnectCalls { get; private set; }
    public int DisposeCalls { get; private set; }
    public Func<ValueTask>? DisposeHandler { get; set; }

    public event Action? StateChanged;
    public event Action<ResolvedTurn>? TurnResolved;
    public event Action<string>? ChoiceRejected;
    public event Action? MatchReset;
    public event Action<string>? Disconnected;

    public void RaiseStateChanged() => StateChanged?.Invoke();
    public void RaiseTurnResolved(ResolvedTurn turn) => TurnResolved?.Invoke(turn);
    public void RaiseChoiceRejected(string reason) => ChoiceRejected?.Invoke(reason);
    public void RaiseMatchReset() => MatchReset?.Invoke();
    public void RaiseDisconnected(string reason) => Disconnected?.Invoke(reason);

    public GameState? GetPublicStateCopy() => null;
    public MatchRecord? GetMatchRecordCopy() => null;

    public Task<ValidationResult> SubmitLocalChoiceAsync(
        int turnIndex,
        int frameIndex,
        DecisionChoice choice,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(ValidationResult.Ok());

    public Task RequestRematchAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task DeclineRematchAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task DisconnectAsync(string? reason = null)
    {
        DisconnectCalls++;
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        DisposeCalls++;
        return DisposeHandler is { } handler ? handler() : ValueTask.CompletedTask;
    }
}
