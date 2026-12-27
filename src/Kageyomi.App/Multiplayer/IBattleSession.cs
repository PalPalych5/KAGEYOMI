using System;
using System.Threading;
using System.Threading.Tasks;
using Kageyomi.Core;
using Kageyomi.Core.Multiplayer;

namespace Kageyomi.App.Multiplayer;

/// <summary>
/// Единый контракт игровой сессии для локального и сетевого боя.
/// Позволяет <c>BattleViewModel</c> использовать общий интерфейс выбора действий,
/// воспроизведения кадров и обработки завершения матча без дублирования логики.
/// </summary>
internal interface IBattleSession : IAsyncDisposable
{
    FrameSnapshot Snapshot { get; }
    DecisionWindow? CurrentWindow { get; }

    bool IsFinished { get; }
    bool IsNetworked { get; }
    bool IsTraining { get; }
    bool IsResolving { get; }
    bool IsHandoff { get; }
    bool CanSubmit { get; }
    bool CanResolve { get; }
    bool CanRestartInMatch { get; }

    PlayerId? ActivePlayer { get; }
    PlayerId? LocalPlayerId { get; }
    PlayerId? NextPlayer { get; }

    bool IsWaitingForOpponent { get; }
    bool HasSubmittedLocalChoice { get; }
    bool IsOpponentReady { get; }
    bool LocalRematchRequested { get; }
    bool OpponentRematchRequested { get; }
    bool IsDisconnected { get; }
    string? DisconnectReason { get; }
    DisconnectKind DisconnectKind { get; }

    Task<ValidationResult> SubmitChoiceAsync(
        int turnIndex,
        int frameIndex,
        PlayerId player,
        DecisionChoice choice,
        CancellationToken cancellationToken = default);

    bool AcceptHandoff();

    Task<ResolvedTurn> ResolveAsync(CancellationToken cancellationToken = default);

    Task RequestRematchAsync(CancellationToken cancellationToken = default);

    Task DeclineRematchAsync(CancellationToken cancellationToken = default);

    Task DisconnectAsync(string? reason = null);

    /// <summary>
    /// Возвращает изолированную копию публичного <see cref="GameState"/> без скрытых
    /// решений соперника для расчёта прогноза.
    /// </summary>
    GameState? GetPublicStateCopy();

    private static readonly SimulationEngine DefaultSimulator = new();

    /// <summary>
    /// Считает прогноз по переданной изолированной копии публичного состояния.
    /// Сетевой режим использует стандартный Core; локальный — симулятор своей сессии.
    /// </summary>
    PredictionResult Predict(PredictionRequest request) => DefaultSimulator.Predict(request);

    /// <summary>
    /// Возвращает копию истории матча для повтора и проверки синхронизации.
    /// </summary>
    MatchRecord? GetMatchRecordCopy();

    event Action? StateChanged;
    event Action<ResolvedTurn>? TurnResolved;
    event Action<string>? ChoiceRejected;
    event Action? MatchReset;
    event Action<string>? Disconnected;
}
