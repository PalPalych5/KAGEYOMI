using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Kageyomi.Core;
using Kageyomi.Core.Multiplayer;
using Kageyomi.App.Models.Replay;

namespace Kageyomi.App.Multiplayer;

/// <summary>
/// Локальная игровая сессия.
///
/// Владеет авторитетным состоянием матча и скрытыми
/// подтверждёнными решениями участников.
///
/// Публичные операции должны вызываться последовательно
/// из потока владельца сессии.
/// Расчёт симуляции выполняется вне этого потока.
/// </summary>
internal class LocalMatchSession : IBattleSession
{
    private readonly IGameSimulator _simulator;
    private readonly bool _isTraining;
    private readonly MatchRecorder _recorder;

    private GameState _state;

    private LocalDecisionCollection<PlayerId, DecisionChoice>?
        _decisions;

    public LocalMatchSession(
        IGameSimulator? simulator = null,
        int timeLimitFrames =
            SimulationConstants.DefaultMatchTimeLimitFrames,
        bool trainingMode = false)
    {
        _simulator = simulator ?? new SimulationEngine();
        _isTraining = trainingMode;
        _state = _simulator.CreateInitialState(timeLimitFrames);
        _recorder = Initialize();
    }

    internal LocalMatchSession(
        IGameSimulator simulator,
        GameState initialState,
        bool trainingMode = false)
    {
        ArgumentNullException.ThrowIfNull(simulator);
        ArgumentNullException.ThrowIfNull(initialState);

        _simulator = simulator;
        _isTraining = trainingMode;
        _state = initialState;
        _recorder = Initialize();
    }

    private MatchRecorder Initialize()
    {
        Snapshot = _simulator.CreateSnapshot(_state);
        _decisions = CreateDecisionCollection(Snapshot.ActiveDecisionWindow);
        return new MatchRecorder(_state, Snapshot);
    }

    /// <summary>
    /// Последний авторитетный снимок состояния матча.
    /// Отображаемый кадр воспроизведения хранится отдельно.
    /// </summary>
    public FrameSnapshot Snapshot { get; private set; } = null!;

    /// <summary>Полная история доступна только после завершения матча.</summary>
    internal MatchRecord? CompletedRecord => _recorder.CompletedRecord;

    public DecisionWindow? CurrentWindow =>
        Snapshot.ActiveDecisionWindow;

    public bool IsFinished =>
        Snapshot.MatchStatus == MatchStatus.Finished;

    /// <summary>
    /// Свободная тренировка: один человек управляет обоими бойцами,
    /// экран передачи управления не требуется.
    /// </summary>
    public bool IsTraining => _isTraining;

    public bool IsResolving { get; private set; }

    public bool IsHandoff =>
        !IsFinished &&
        !IsResolving &&
        _decisions is { IsHandoff: true };

    public bool CanSubmit =>
        !IsFinished &&
        !IsResolving &&
        _decisions is { CanSubmit: true };

    public bool CanResolve =>
        !IsFinished &&
        !IsResolving &&
        _decisions is { IsComplete: true };

    public PlayerId? ActivePlayer =>
        CanSubmit &&
        _decisions!.TryGetActivePlayer(out var player)
            ? player
            : null;

    public PlayerId? NextPlayer =>
        IsHandoff &&
        _decisions!.TryGetNextPlayer(out var player)
            ? player
            : null;

    /// <summary>
    /// Проверяет и фиксирует решение текущего игрока.
    /// Подтверждённое решение недоступно другим компонентам
    /// до разрешения всего окна.
    /// </summary>
    public ValidationResult SubmitChoice(
        int turnIndex,
        int frameIndex,
        PlayerId player,
        DecisionChoice choice)
    {
        ArgumentNullException.ThrowIfNull(choice);

        if (IsFinished)
        {
            return ValidationResult.Fail(
                UnavailableReason.MatchFinished,
                "Матч уже завершён.");
        }

        if (CurrentWindow is not { } window ||
            window.TurnIndex != turnIndex ||
            window.FrameIndex != frameIndex)
        {
            return ValidationResult.Fail(
                UnavailableReason.NotInDecisionWindow,
                "Окно решений больше не актуально.");
        }

        if (!CanSubmit || ActivePlayer != player)
        {
            return ValidationResult.Fail(
                UnavailableReason.NotInDecisionWindow,
                "Игрок не может подтвердить решение сейчас.");
        }

        // Правила доступности действий определяет только Core.
        var validation = _simulator.ValidateChoice(
            _state,
            player,
            choice);

        if (!validation.IsValid)
            return validation;

        if (!_decisions!.TrySubmit(player, choice))
        {
            return ValidationResult.Fail(
                UnavailableReason.NotInDecisionWindow,
                "Не удалось зафиксировать решение.");
        }

        return validation;
    }

    /// <summary>
    /// Строит прогноз для текущего публичного окна без изменения авторитетного состояния.
    /// Скрытые подтверждённые решения в расчёт не попадают.
    /// </summary>
    public PredictionResult Predict(
        IReadOnlyList<PlayerChoice> hypotheticalChoices,
        int frameLimit = SimulationConstants.DefaultPredictionFrameLimit,
        bool stopAtNextDecision = true)
    {
        ArgumentNullException.ThrowIfNull(hypotheticalChoices);

        if (IsFinished)
            throw new InvalidOperationException("Нельзя построить прогноз для завершённого матча.");

        if (CurrentWindow is null)
            throw new InvalidOperationException("В текущем состоянии отсутствует активное окно принятия решений.");

        var request = new PredictionRequest
        {
            BaseState = _state.Clone(),
            HypotheticalChoices = hypotheticalChoices,
            FrameLimit = frameLimit,
            StopAtNextDecision = stopAtNextDecision
        };

        return Predict(request);
    }

    internal PredictionResult Predict(PredictionRequest request) => _simulator.Predict(request);

    /// <summary>
    /// Возвращает изолированную копию публичного состояния матча без скрытых решений.
    /// </summary>
    internal GameState GetPublicStateCopy() => _state.Clone();

    /// <summary>
    /// Завершает передачу управления следующему игроку.
    /// </summary>
    public bool AcceptHandoff()
    {
        return IsHandoff &&
               _decisions!.AcceptHandoff();
    }

    /// <summary>
    /// Рассчитывает следующий участок матча после получения
    /// всех необходимых решений.
    ///
    /// Отменённый или неудачный расчёт не изменяет
    /// авторитетное состояние сессии.
    /// </summary>
    public async Task<ResolvedTurn> ResolveAsync(
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!CanResolve ||
            CurrentWindow is not { } window ||
            _decisions is null ||
            !_decisions.TryGetCompletedDecisions(out var decisions))
        {
            throw new InvalidOperationException(
                "Окно решений ещё не готово к разрешению.");
        }

        var choices = Array.AsReadOnly(
            window.Prompts
                .Select(prompt => new PlayerChoice(
                    prompt.PlayerId,
                    decisions[prompt.PlayerId]))
                .ToArray());

        IsResolving = true;

        try
        {
            // Core рассчитывает результат на отдельной копии
            // состояния, не изменяя исходный GameState.
            var result = await Task.Run(
                () => _simulator.ApplyChoicesAndSimulate(
                    _state,
                    choices),
                cancellationToken);

            cancellationToken.ThrowIfCancellationRequested();

            if (result.FrameSnapshots.Count == 0)
            {
                throw new InvalidOperationException(
                    "Core не вернул ни одного кадра.");
            }

            var resolved = new ResolvedTurn(
                window,
                choices,
                result.FrameSnapshots,
                result.CombatEvents,
                result.StopReason,
                result.Outcome);

            var finalSnapshot = resolved.FinalSnapshot;

            // Решения собраны в порядке Prompts. Последний участник держал
            // управление перед расчётом. Не меняем порядок следующего окна Core.
            var nextDecisions = finalSnapshot.MatchStatus == MatchStatus.Finished
                ? null
                : CreateDecisionCollection(finalSnapshot.ActiveDecisionWindow,
                    choices[choices.Count - 1].PlayerId);

            // Записываем только успешно разрешённое окно, до публикации состояния.
            _recorder.Append(resolved);

            // Публикуем результат только после успешного расчёта.
            _state = result.State;
            Snapshot = finalSnapshot;
            _decisions = nextDecisions;

            return resolved;
        }
        finally
        {
            IsResolving = false;
        }
    }

    private
        LocalDecisionCollection<PlayerId, DecisionChoice>?
        CreateDecisionCollection(DecisionWindow? window, PlayerId? previousPlayer = null)
    {
        if (window is null)
            return null;

        if (window.Prompts.Count == 0)
        {
            throw new InvalidOperationException(
                "Core вернул пустое окно решений.");
        }

        bool requiresHandoff = !_isTraining &&
            previousPlayer.HasValue &&
            previousPlayer.Value != window.Prompts[0].PlayerId;
        return new LocalDecisionCollection<PlayerId, DecisionChoice>(
            window.Prompts.Select(prompt => prompt.PlayerId),
            requiresHandoff,
            handoffEnabled: !_isTraining);
    }

    bool IBattleSession.IsNetworked => false;
    bool IBattleSession.CanRestartInMatch => true;
    PlayerId? IBattleSession.LocalPlayerId => null;
    bool IBattleSession.IsWaitingForOpponent => false;
    bool IBattleSession.HasSubmittedLocalChoice => false;
    bool IBattleSession.IsOpponentReady => false;
    bool IBattleSession.LocalRematchRequested => false;
    bool IBattleSession.OpponentRematchRequested => false;
    bool IBattleSession.IsDisconnected => false;
    string? IBattleSession.DisconnectReason => null;
    Kageyomi.Core.Multiplayer.DisconnectKind IBattleSession.DisconnectKind => Kageyomi.Core.Multiplayer.DisconnectKind.None;

    event Action? IBattleSession.StateChanged { add { } remove { } }
    event Action<ResolvedTurn>? IBattleSession.TurnResolved { add { } remove { } }
    event Action<string>? IBattleSession.ChoiceRejected { add { } remove { } }
    event Action? IBattleSession.MatchReset { add { } remove { } }
    event Action<string>? IBattleSession.Disconnected { add { } remove { } }

    Task<ValidationResult> IBattleSession.SubmitChoiceAsync(
        int turnIndex,
        int frameIndex,
        PlayerId player,
        DecisionChoice choice,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(SubmitChoice(turnIndex, frameIndex, player, choice));
    }

    Task IBattleSession.RequestRematchAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    Task IBattleSession.DeclineRematchAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    Task IBattleSession.DisconnectAsync(string? reason) => Task.CompletedTask;

    GameState? IBattleSession.GetPublicStateCopy() => GetPublicStateCopy();

    PredictionResult IBattleSession.Predict(PredictionRequest request) => Predict(request);

    MatchRecord? IBattleSession.GetMatchRecordCopy() =>
        CompletedRecord is { } record ? record with { InitialState = record.InitialState } : null;

    ValueTask IAsyncDisposable.DisposeAsync() => ValueTask.CompletedTask;
}
