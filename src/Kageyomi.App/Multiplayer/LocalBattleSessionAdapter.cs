using System;
using System.Threading;
using System.Threading.Tasks;
using Kageyomi.Core;

namespace Kageyomi.App.Multiplayer;

/// <summary>
/// Адаптер локальной сессии <see cref="LocalMatchSession"/> к единому контракту <see cref="IBattleSession"/>.
/// Сохраняет исходное поведение локального матча и передачи управления.
/// </summary>
internal sealed class LocalBattleSessionAdapter : IBattleSession
{
    private readonly LocalMatchSession _session;

    public LocalBattleSessionAdapter(LocalMatchSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        _session = session;
    }

    public FrameSnapshot Snapshot => _session.Snapshot;
    public DecisionWindow? CurrentWindow => _session.CurrentWindow;
    public bool IsFinished => _session.IsFinished;
    public bool IsNetworked => false;
    public bool IsTraining => _session.IsTraining;
    public bool IsResolving => _session.IsResolving;
    public bool IsHandoff => _session.IsHandoff;
    public bool CanSubmit => _session.CanSubmit;
    public bool CanResolve => _session.CanResolve;
    public bool CanRestartInMatch => true;
    public PlayerId? ActivePlayer => _session.ActivePlayer;
    public PlayerId? LocalPlayerId => null;
    public PlayerId? NextPlayer => _session.NextPlayer;
    public bool IsWaitingForOpponent => false;
    public bool HasSubmittedLocalChoice => false;
    public bool IsOpponentReady => false;
    public bool LocalRematchRequested => false;
    public bool OpponentRematchRequested => false;
    public bool IsDisconnected => false;
    public string? DisconnectReason => null;

#pragma warning disable CS0067 // Локальный бой управляет расчётом напрямую через ResolveAsync.
    public event Action? StateChanged;
    public event Action<ResolvedMatchTurn>? TurnResolved;
    public event Action<string>? ChoiceRejected;
    public event Action? MatchReset;
    public event Action<string>? Disconnected;
#pragma warning restore CS0067

    public Task<ValidationResult> SubmitChoiceAsync(
        int turnIndex,
        int frameIndex,
        PlayerId player,
        DecisionChoice choice,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var result = _session.SubmitChoice(turnIndex, frameIndex, player, choice);
        return Task.FromResult(result);
    }

    public bool AcceptHandoff() => _session.AcceptHandoff();

    public Task<ResolvedMatchTurn> ResolveAsync(CancellationToken cancellationToken = default) =>
        _session.ResolveAsync(cancellationToken);

    public Task RequestRematchAsync(CancellationToken cancellationToken = default) =>
        Task.CompletedTask;

    public Task DeclineRematchAsync(CancellationToken cancellationToken = default) =>
        Task.CompletedTask;

    public Task DisconnectAsync(string? reason = null) =>
        Task.CompletedTask;

    public GameState? GetPublicStateCopy() => _session.GetPublicStateCopy();

    public PredictionResult Predict(PredictionRequest request) => _session.Predict(request);

    /// <summary>Отдельная копия начального GameState завершённого матча.
    /// Коллекции снимков, решений и событий уже неизменяемы.</summary>
    public MatchRecord? GetMatchRecordCopy() =>
        _session.CompletedRecord is { } record ? record with { InitialState = record.InitialState } : null;

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
