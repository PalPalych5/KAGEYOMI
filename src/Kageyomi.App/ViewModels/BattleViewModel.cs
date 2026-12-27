using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using ReactiveUI;
using ReactiveUI.Binding;
using ReactiveUI.Primitives;
using Kageyomi.App.Localization;
using Kageyomi.App.Models;
using Kageyomi.App.Multiplayer;
using Kageyomi.Core;

namespace Kageyomi.App.ViewModels;

public sealed class BattleViewModel : ViewModelBase
{
    private readonly Func<IBattleSession> _createSession;
    private readonly Func<FramePlaybackController> _createPlayback;
    private IBattleSession _session;
    private FramePlaybackController _playback;
    private CancellationTokenSource? _turnCancellation;
    private readonly Queue<ResolvedMatchTurn> _pendingNetworkTurns = new();
    private ResolvedMatchTurn? _activeNetworkTurn;
    private bool _isPlayingNetworkTurns;
    private bool _isSubmitting;
    private bool _isPaused;
    private bool _stopped;
    private int _choiceRejectionVersion;
    private string? _turnError;
    private bool _turnErrorFromDisconnect;
    private string? _networkDisconnectReason;
    private string? _networkDisconnectTitle;
    private string? _networkDisconnectDetail;
    private FrameSnapshot _snapshot;
    private BattleHudState _hud;
    private ActionOption? _inspectedAction;
    private MovementPosition? _selectedPosition;
    private DirectionPosition? _selectedDirectionPosition;
    private IReadOnlyList<ActionGroup> _actionGroups = Array.Empty<ActionGroup>();
    private IReadOnlyList<ActionOption> _contextActions = Array.Empty<ActionOption>();
    private IReadOnlyList<MovementPosition> _movementPositions;
    private IReadOnlyList<SpatialOption> _jumpOptions;
    private IReadOnlyList<DirectionPosition> _directionPositions;
    private string? _submissionError;
    private readonly List<CombatEvent> _historyEvents = new();
    private readonly HashSet<CombatEvent> _recordedCombatEvents = new();
    private IReadOnlyList<BattleHistoryEntry> _battleHistory = Array.Empty<BattleHistoryEntry>();
    private IReadOnlyList<BattleHistoryEntry> _battleHistoryRecent = Array.Empty<BattleHistoryEntry>();

    private SpatialOption? _spatialSelection;
    private bool _armCancel;
    private bool _isEditingOpponentHypothesis;
    private bool _suppressDeckForecastUpdate;
    private DeckSelectionSnapshot? _savedOwnSelection;
    private DeckSelectionSnapshot? _savedOpponentSelection;

    private sealed record DeckSelectionSnapshot(
        string? ActionKey,
        MovementPosition? Position,
        SpatialOption? Spatial,
        DirectionPosition? DirectionPosition,
        bool ArmCancel,
        DecisionChoice? BuiltDecision);
    private bool _showActionNames = true;
    private bool _matchFinishedSignaled;
    private bool _isPredictionOpen;
    private bool _refreshingPrediction;
    private (IBattleSession Session, PlayerId Player, int Turn, int Frame)? _predictionContext;
    private DecisionChoice? _lastPredictedChoice;
    private DecisionChoice? _lastPredictedHypothesis;
    private string _playerOneName;
    private string _playerTwoName;
    private readonly bool _isTraining;

    public BattleViewModel() : this(() => new LocalMatchSession(),
        () => new FramePlaybackController(), BattleText.PlayerOne, BattleText.PlayerTwo) { }

    internal BattleViewModel(Func<LocalMatchSession> createSession,
        Func<FramePlaybackController> createPlayback,
        string? playerOneName = null,
        string? playerTwoName = null,
        bool isTraining = false)
        : this(
            () => new LocalBattleSessionAdapter(createSession()),
            createPlayback,
            playerOneName,
            playerTwoName,
            isTraining)
    {
    }

    internal BattleViewModel(IBattleSession session,
        Func<FramePlaybackController> createPlayback,
        string? playerOneName = null,
        string? playerTwoName = null)
        : this(
            () => session,
            createPlayback,
            playerOneName,
            playerTwoName,
            session.IsTraining)
    {
    }

    internal BattleViewModel(Func<IBattleSession> createSession,
        Func<FramePlaybackController> createPlayback,
        string? playerOneName = null,
        string? playerTwoName = null,
        bool isTraining = false)
    {
        _createSession = createSession;
        _createPlayback = createPlayback;
        _playerOneName = MatchConfiguration.NormalizeName(playerOneName, BattleText.PlayerOne);
        _playerTwoName = MatchConfiguration.NormalizeName(playerTwoName, BattleText.PlayerTwo);
        _isTraining = isTraining;
        _session = _createSession();
        _playback = _createPlayback();
        _snapshot = _session.Snapshot;
        if (_session.IsDisconnected)
            ApplyDisconnectStatus(_session.DisconnectReason, setTurnError: _snapshot.MatchStatus != MatchStatus.Finished);
        _hud = BattleHudState.FromSnapshot(_snapshot, _playerOneName, _playerTwoName);
        _movementPositions = GetMovementPositions();
        _jumpOptions = GetJumpOptions();
        _directionPositions = GetDirectionPositions();
        _actionGroups = BattleActionCatalog.CreateLocalGroups(ActivePrompt);
        _contextActions = BattleActionCatalog.CreateContextActions(ActivePrompt);
        SubscribeToSession(_session);

        LockInCommand = ReactiveCommand.CreateFromTask(
            LockInAsync,
            this.WhenAnyValue(vm => vm.CanLockIn));
        SelectActionCommand = ReactiveCommand.Create<ActionOption>(SelectAction);
        SelectActionTileCommand = new ActionTileSelectionCommand(SelectAction);
        AcceptHandoffCommand = ReactiveCommand.Create(
            AcceptHandoff,
            this.WhenAnyValue(vm => vm.CanAcceptHandoff));
        RestartMatchCommand = ReactiveCommand.Create(RestartMatch);
        PredictionPanel.OpponentChanged += (_, _) => RefreshPrediction();
        PredictionPanel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(PredictionPanelViewModel.AdvantageCompactText)
                or nameof(PredictionPanelViewModel.HasNonZeroAdvantage))
            {
                this.RaisePropertyChanged(nameof(ActiveRibbonDisplayText));
            }
        };
        RefreshPrediction();
    }

    public event Action? MatchReset;
    public event Action<string>? Disconnected;
    public event Action? NetworkStateChanged;

    /// <summary>Новый логический кадр показан на экране (не вызывается при простой перерисовке).</summary>
    internal event Action<FrameSnapshot>? FrameDisplayed;
    /// <summary>Новые боевые события, впервые попавшие в хронику текущего матча.</summary>
    internal event Action<IReadOnlyList<CombatEvent>>? CombatEventsPublished;
    /// <summary>Матч впервые достиг состояния Finished (ровно один раз на матч).</summary>
    internal event Action<MatchOutcome>? MatchFinished;
    /// <summary>Команда игрока отклонена проверкой или хостом.</summary>
    internal event Action? InputRejected;
    /// <summary>Локальный матч перезапущен (реванш) без пересоздания BattleViewModel.</summary>
    internal event Action? MatchRestarted;

    public bool IsNetworked => _session.IsNetworked;
    public bool CanRestartInMatch => !_stopped && _session.CanRestartInMatch;
    public PlayerId? LocalPlayerId => _session.LocalPlayerId;
    public bool IsWaitingForOpponent => !_stopped && !IsTurnRunning && TurnError is null && _session.IsWaitingForOpponent;
    public bool IsOpponentReady => !_stopped && _session.IsOpponentReady;
    public bool LocalRematchRequested => _session.LocalRematchRequested;
    public bool OpponentRematchRequested => _session.OpponentRematchRequested;
    public bool IsDisconnected => _session.IsDisconnected;
    public string? NetworkDisconnectReason => _networkDisconnectReason;
    public bool CanReturnToMenuFromTerminal => IsNetworked && IsDisconnected && ShowTerminalStatus;

    public string ResolutionStatusTitle
    {
        get
        {
            if (IsWaitingForOpponent)
            {
                return _session.HasSubmittedLocalChoice
                    ? "Выбор подтверждён"
                    : "Ход соперника";
            }

            return "Выборы собраны";
        }
    }

    public string ResolutionStatusDetail =>
        IsWaitingForOpponent
            ? "Ожидание решения соперника…"
            : string.Empty;

    public bool HasResolutionStatusDetail => !string.IsNullOrWhiteSpace(ResolutionStatusDetail);

    public string ResolutionStatusText
    {
        get
        {
            if (IsWaitingForOpponent)
            {
                return _session.HasSubmittedLocalChoice
                    ? "Выбор подтверждён. Ожидание соперника…"
                    : "Ожидание решения соперника…";
            }

            return "Выборы собраны.";
        }
    }

    public string TerminalStatusTitle
    {
        get
        {
            if (IsNetworked && IsDisconnected && !string.IsNullOrWhiteSpace(_networkDisconnectTitle))
                return _networkDisconnectTitle;
            if (TurnError is not null)
                return "Ошибка боя";
            if (IsMatchFinished)
                return FormatOutcome(Snapshot.Outcome);
            return string.Empty;
        }
    }

    public string TerminalStatusDetail
    {
        get
        {
            if (IsNetworked && IsDisconnected)
                return _networkDisconnectDetail ?? "Сетевое соединение завершено.";
            if (TurnError is not null)
                return TurnError;
            return TerminalHintText;
        }
    }

    public string TerminalHintText => IsNetworked
        ? "Через меню можно вернуться в главное меню или выйти."
        : "Через меню можно начать новый матч или выйти.";

    public GameState? GetPublicStateCopy() => _session.GetPublicStateCopy();

    public MatchRecord? GetMatchRecordCopy() => _session.GetMatchRecordCopy();

    public Task RequestRematchAsync(CancellationToken cancellationToken = default) =>
        _session.RequestRematchAsync(cancellationToken);

    public Task DeclineRematchAsync(CancellationToken cancellationToken = default) =>
        _session.DeclineRematchAsync(cancellationToken);

    public FrameSnapshot Snapshot => _snapshot;

    public bool ShowActionNames
    {
        get => _showActionNames;
        set => this.RaiseAndSetIfChanged(ref _showActionNames, value);
    }

    public bool IsTraining => _isTraining;

    public FighterHudDisplay BlueFighter => _hud.BlueFighter;
    public FighterHudDisplay RedFighter => _hud.RedFighter;
    public string Timer => _hud.Timer;
    public int Turn => _hud.Turn;
    public int Frame => _hud.Frame;
    public IReadOnlyList<BattleHistoryEntry> BattleHistory => _battleHistory;
    public IReadOnlyList<BattleHistoryEntry> BattleHistoryRecent => _battleHistoryRecent;
    public bool HasBattleHistory => _battleHistory.Count > 0;

    public string PlayerOneName
    {
        get => _playerOneName;
        set
        {
            var normalized = MatchConfiguration.NormalizeName(value, BattleText.PlayerOne);
            if (_playerOneName == normalized) return;
            this.RaiseAndSetIfChanged(ref _playerOneName, normalized);
            PublishSnapshot(_snapshot, emitAudio: false);
            RebuildBattleHistory();
            RefreshPrediction();
            this.RaisePropertyChanged(nameof(CurrentPlayer));
            this.RaisePropertyChanged(nameof(ActivePlayerLabel));
            this.RaisePropertyChanged(nameof(ActiveRibbonText));
        this.RaisePropertyChanged(nameof(ActiveRibbonDisplayText));
            this.RaisePropertyChanged(nameof(HasLongActivePlayerName));
            this.RaisePropertyChanged(nameof(HandoffMessage));
            this.RaisePropertyChanged(nameof(TerminalStatus));
        }
    }

    public string PlayerTwoName
    {
        get => _playerTwoName;
        set
        {
            var normalized = MatchConfiguration.NormalizeName(value, BattleText.PlayerTwo);
            if (_playerTwoName == normalized) return;
            this.RaiseAndSetIfChanged(ref _playerTwoName, normalized);
            PublishSnapshot(_snapshot, emitAudio: false);
            RebuildBattleHistory();
            RefreshPrediction();
            this.RaisePropertyChanged(nameof(CurrentPlayer));
            this.RaisePropertyChanged(nameof(ActivePlayerLabel));
            this.RaisePropertyChanged(nameof(ActiveRibbonText));
        this.RaisePropertyChanged(nameof(ActiveRibbonDisplayText));
            this.RaisePropertyChanged(nameof(HasLongActivePlayerName));
            this.RaisePropertyChanged(nameof(HandoffMessage));
            this.RaisePropertyChanged(nameof(TerminalStatus));
        }
    }

    /// <summary>
    /// Публикует один и тот же кадр для сцены и HUD. emitAudio=false используется для
    /// служебных/восстановительных публикаций, чтобы не порождать звук по кадру,
    /// который не был реально показан как часть воспроизведения боя.
    /// </summary>
    private void PublishSnapshot(FrameSnapshot snapshot, bool emitAudio = true)
    {
        var previous = _hud;
        var next = BattleHudState.FromSnapshot(snapshot, _playerOneName, _playerTwoName);
        bool blueChanged = previous.BlueFighter != next.BlueFighter;
        bool redChanged = previous.RedFighter != next.RedFighter;

        // Обновляем обе модели до уведомлений, чтобы обработчики видели
        // согласованные данные, в том числе при перезапуске.
        // Сохраняем ссылки на неизменившиеся модели HUD.
        _hud = next with
        {
            BlueFighter = blueChanged ? next.BlueFighter : previous.BlueFighter,
            RedFighter = redChanged ? next.RedFighter : previous.RedFighter
        };
        bool snapshotChanged = !Equals(_snapshot, snapshot);
        FacingDirection activeFacingBefore = ActiveFighter.Facing;
        _snapshot = snapshot;
        bool activeFacingChanged = ActiveFighter.Facing != activeFacingBefore;

        if (snapshotChanged) this.RaisePropertyChanged(nameof(Snapshot));
        if (activeFacingChanged) this.RaisePropertyChanged(nameof(IsFacingLeft));
        if (blueChanged) this.RaisePropertyChanged(nameof(BlueFighter));
        if (redChanged) this.RaisePropertyChanged(nameof(RedFighter));
        if (previous.Timer != next.Timer) this.RaisePropertyChanged(nameof(Timer));
        if (previous.Turn != next.Turn) this.RaisePropertyChanged(nameof(Turn));
        if (previous.Frame != next.Frame) this.RaisePropertyChanged(nameof(Frame));
        if (blueChanged || redChanged) this.RaisePropertyChanged(nameof(CancelMarkHelp));
        RecordCombatEvents(snapshot.Events, emitFeedback: emitAudio);
        if (snapshotChanged && emitAudio)
            FrameDisplayed?.Invoke(snapshot);
        if (_snapshot.MatchStatus == MatchStatus.Finished && !_matchFinishedSignaled)
        {
            _matchFinishedSignaled = true;
            MatchFinished?.Invoke(_snapshot.Outcome);
        }
    }

    private void RecordCombatEvents(IReadOnlyList<CombatEvent>? events, bool emitFeedback = true)
    {
        if (events is null || events.Count == 0)
            return;

        bool added = false;
        List<CombatEvent>? addedEvents = null;
        foreach (var combatEvent in events)
        {
            if (combatEvent is null || !_recordedCombatEvents.Add(combatEvent))
                continue;

            _historyEvents.Add(combatEvent);
            if (emitFeedback)
            {
                addedEvents ??= new List<CombatEvent>();
                addedEvents.Add(combatEvent);
            }
            added = true;
        }

        if (added)
            RebuildBattleHistory();
        if (addedEvents is { Count: > 0 })
            CombatEventsPublished?.Invoke(addedEvents);
    }

    private void RebuildBattleHistory()
    {
        var next = BattleHistoryFormatter.Format(
            _historyEvents,
            _playerOneName,
            _playerTwoName,
            BattleHistoryFormatter.DefaultEntryLimit);
        _battleHistory = next;
        _battleHistoryRecent = next.Count == 0
            ? Array.Empty<BattleHistoryEntry>()
            : Array.AsReadOnly(next.Reverse().ToArray());
        this.RaisePropertyChanged(nameof(BattleHistory));
        this.RaisePropertyChanged(nameof(BattleHistoryRecent));
        this.RaisePropertyChanged(nameof(HasBattleHistory));
    }

    private void ClearBattleHistory()
    {
        if (_historyEvents.Count == 0 && _battleHistory.Count == 0)
            return;

        _historyEvents.Clear();
        _recordedCombatEvents.Clear();
        _battleHistory = Array.Empty<BattleHistoryEntry>();
        _battleHistoryRecent = Array.Empty<BattleHistoryEntry>();
        this.RaisePropertyChanged(nameof(BattleHistory));
        this.RaisePropertyChanged(nameof(BattleHistoryRecent));
        this.RaisePropertyChanged(nameof(HasBattleHistory));
    }

    private PlayerDecisionPrompt? OwnPrompt =>
        HasDecisionInput && _session.ActivePlayer is { } player
            ? _session.CurrentWindow?.GetPrompt(player)
            : null;

    private PlayerDecisionPrompt? OpponentPrompt =>
        HasDecisionInput && _session.ActivePlayer is { } player
            ? _session.CurrentWindow?.GetPrompt(player == PlayerId.Player1 ? PlayerId.Player2 : PlayerId.Player1)
            : null;

    private PlayerDecisionPrompt? ActivePrompt =>
        _isEditingOpponentHypothesis ? OpponentPrompt : OwnPrompt;

    private FighterSnapshot ActiveFighter
    {
        get
        {
            var fighterId = _session.ActivePlayer ?? _session.LocalPlayerId ?? PlayerId.Player1;
            if (_isEditingOpponentHypothesis)
                fighterId = fighterId == PlayerId.Player1 ? PlayerId.Player2 : PlayerId.Player1;
            return fighterId == PlayerId.Player2
                ? Snapshot.Player2
                : Snapshot.Player1;
        }
    }

    private string GetPlayerName(PlayerId player) =>
        player == PlayerId.Player1
            ? _playerOneName
            : _playerTwoName;

    public string CurrentPlayer =>
        CanEdit && _session.ActivePlayer is { } player
            ? GetPlayerName(player)
            : string.Empty;

    /// <summary>
    /// Подпись активного выбора в верхней ленте. В тренировке явно показывает режим,
    /// чтобы один человек понимал, что скрытой передачи управления нет.
    /// </summary>
    public string ActivePlayerLabel =>
        CanEdit && _session.ActivePlayer is { } player
            ? IsTraining
                ? $"Тренировка · {GetPlayerName(player)}"
                : string.Format(BattleText.ActiveFighter, GetPlayerName(player))
            : string.Empty;

    /// <summary>
    /// Текст кистевой ленты выбора. Короткое имя сохраняет фразу «… выбирает»,
    /// длинное показывается целиком без глагола, чтобы не обрезаться посреди имени.
    /// </summary>
    public string ActiveRibbonText
    {
        get
        {
            if (!CanEdit || _session.ActivePlayer is not { } player)
                return string.Empty;

            var name = GetPlayerName(player);
            return IsTraining || name.Length <= 12
                ? ActivePlayerLabel
                : name;
        }
    }

    public bool HasLongActivePlayerName => ActiveRibbonText.Length > 16;

    public bool IsSecondPlayer => _session.ActivePlayer == PlayerId.Player2;
    public bool IsFacingLeft => ActiveFighter.Facing == FacingDirection.Left;
    public bool IsBlueActive => CanEdit && !IsSecondPlayer;
    public bool IsRedActive => CanEdit && IsSecondPlayer;
    public bool IsHandoff => !_stopped && !IsTurnRunning && TurnError is null && _session.IsHandoff;
    public bool CanAcceptHandoff => !_isPaused && IsHandoff;
    public bool HandoffToSecondPlayer => IsHandoff && _session.NextPlayer == PlayerId.Player2;
    public string? HandoffMessage =>
        IsHandoff && _session.NextPlayer is { } player
            ? string.Format(BattleText.HandoffTo, GetPlayerName(player))
            : null;

    public IReadOnlyList<ActionGroup> ActionGroups => _actionGroups;

    public ReactiveCommand<ActionOption, RxVoid> SelectActionCommand { get; }
    /// <summary>
    /// Команда выбора для плиток действий: не сбрасывает CanExecute во время синхронного выполнения,
    /// чтобы ReactiveCommand.IsExecuting не вызывал коллективное мигание :disabled на всех доступных плитках.
    /// Доступность плиток контролируется исключительно через IsEnabled (IsAvailable / CanEdit).
    /// </summary>
    public ICommand SelectActionTileCommand { get; }
    public ReactiveCommand<RxVoid, RxVoid> LockInCommand { get; }
    public ReactiveCommand<RxVoid, RxVoid> AcceptHandoffCommand { get; }
    public ReactiveCommand<RxVoid, RxVoid> RestartMatchCommand { get; }

    public ActionOption? InspectedAction => _inspectedAction;
    public ActionOption? SelectedAction => InspectedAction is
        { IsAvailable: true, CoreChoice: not null } action ? action : null;
    public IReadOnlyList<ActionOption> ContextActions => _contextActions;
    public ActionOption Di => FindContextAction(BattleActionCatalog.Di);
    public ActionOption Burst => FindContextAction(BattleActionCatalog.Burst);
    public ActionOption Hold => FindContextAction(BattleActionCatalog.Hold);
    public ActionOption Getup => FindContextAction(BattleActionCatalog.Getup);
    public ActionOption TechRoll => FindContextAction(BattleActionCatalog.TechRoll);

    private ActionOption FindContextAction(string key) => ContextActions.Single(action => action.Key == key);

    public DirectionOption? SelectedDirection => SelectedPosition?.Direction;
    public IntensityOption? SelectedIntensity => SelectedPosition?.Intensity;
    public IReadOnlyList<MovementPosition> MovementPositions => _movementPositions;
    public IReadOnlyList<DirectionPosition> DirectionPositions => _directionPositions;
    public DirectionPosition? SelectedDirectionPosition
    {
        get => _selectedDirectionPosition;
        set
        {
            if (!CanEdit || !ShowDirection || value == _selectedDirectionPosition ||
                (value is not null && !DirectionPositions.Contains(value)))
            {
                return;
            }

            this.RaiseAndSetIfChanged(ref _selectedDirectionPosition, value, nameof(SelectedDirectionPosition));
            RefreshDecisionPreview();
        }
    }
    public MovementPosition? SelectedPosition
    {
        get => _selectedPosition;
        set
        {
            if (!CanEdit || !ShowParameters || value == _selectedPosition ||
                (value is not null && !MovementPositions.Contains(value)))
            {
                return;
            }

            SetPosition(value);
        }
    }

    private void SetPosition(MovementPosition? position)
    {
        this.RaiseAndSetIfChanged(ref _selectedPosition, position, nameof(SelectedPosition));
        this.RaisePropertyChanged(nameof(SelectedDirection));
        this.RaisePropertyChanged(nameof(SelectedIntensity));
        RefreshDecisionPreview();
    }

    public bool ShowJump => InspectedAction?.Picker == PickerKind.Jump;
    public bool ShowDirection => InspectedAction?.Picker == PickerKind.Direction;
    public bool ShowDi => InspectedAction?.Picker == PickerKind.Di;
    public bool CanArmCancel => InspectedAction?.CanArmCancel == true;
    public bool HasParameters => ShowParameters || ShowJump || ShowDirection || CanArmCancel;
    public bool IsDiAvailable => CanEdit && Di.IsAvailable;
    /// <summary>
    /// Для карточки с параметрами описание выводится один раз над элементами управления.
    /// У прыжка описание остаётся частью горизонтальной строки с пространственной схемой.
    /// </summary>
    public bool ShowParameterDescription => HasParameters && !ShowJump;
    public IReadOnlyList<SpatialOption> JumpOptions => _jumpOptions;
    public IReadOnlyList<SpatialOption> DiOptions => BattleParameters.Di;
    public SpatialOption DiSelection
    {
        get => ShowDi && SpatialSelection is { } option ? option : BattleParameters.Di[4];
        set
        {
            if (!CanEdit || !BattleParameters.Di.Contains(value) || !Di.IsAvailable) return;
            SelectAction(Di);
            SpatialSelection = value;
        }
    }

    public string CancelMarkHelp =>
        $"Приём можно будет прервать в окне отмены. Заряд отмены тратится только при самой отмене; " +
        $"отметка «Отмена приёма» и «Оставить приём» заряд не тратят. Заряды: {(IsDeckOpponentColor ? RedFighter : BlueFighter).FreeCancels}.";

    public SpatialOption? SpatialSelection
    {
        get => _spatialSelection;
        set
        {
            if (!CanEdit || value == _spatialSelection || (value is not null && !(ShowDi ? DiOptions.Contains(value) : ShowJump && JumpOptions.Contains(value)))) return;
            this.RaiseAndSetIfChanged(ref _spatialSelection, value);
            RefreshDecisionPreview();
        }
    }

    public bool ArmCancel
    {
        get => _armCancel;
        set
        {
            if (value && !CanArmCancel) return;
            this.RaiseAndSetIfChanged(ref _armCancel, value);
            RefreshDecisionPreview();
        }
    }

    public bool IsTurnRunning => _turnCancellation is not null || _isPlayingNetworkTurns;
    public bool IsMatchFinished => !_stopped && !IsTurnRunning &&
        Snapshot.MatchStatus == MatchStatus.Finished;
    public string? TurnError => _turnError;

    public bool ShowTerminalStatus => !_stopped &&
        (IsMatchFinished || TurnError is not null);
    public bool ShowResolutionStatus => !_stopped && !ShowTerminalStatus &&
        (IsTurnRunning || _session.CanResolve || IsWaitingForOpponent);
    public bool IsConfirmed => ShowResolutionStatus || ShowTerminalStatus;

    public string TerminalStatus => TurnError ?? (IsMatchFinished
        ? FormatOutcome(Snapshot.Outcome)
        : string.Empty);

    private string FormatOutcome(MatchOutcome outcome)
    {
        if (outcome.Type == MatchOutcomeType.Draw)
        {
            return outcome.Reason switch
            {
                MatchEndReason.DoubleKnockout => "Двойной нокаут. Ничья.",
                MatchEndReason.TimeExpired => "Время вышло. Ничья.",
                _ => "Ничья."
            };
        }

        if (outcome.Winner is not { } winner)
            return "Матч завершён.";

        string reason = outcome.Type switch
        {
            MatchOutcomeType.Knockout => "Нокаут",
            MatchOutcomeType.TimeoutWin => "Время вышло",
            _ => "Матч завершён"
        };
        return $"{reason}. Победил {GetPlayerName(winner)}.";
    }

    private bool HasDecisionInput => !_stopped && !_isSubmitting && !IsTurnRunning &&
        TurnError is null && _session.CanSubmit;
    public bool CanEdit => !_isPaused && HasDecisionInput;

    private DecisionChoice? BuildDecision() =>
        BattleDecisionAdapter.CreateDecision(
            SelectedAction,
            SelectedPosition,
            ActiveFighter.Facing,
            ArmCancel,
            jump: SpatialSelection,
            directionPosition: SelectedDirectionPosition,
            diOption: DiSelection);

    public bool CanEditOpponentHypothesis =>
        CanEdit && PredictionPanel.OpponentRequiresChoice && PredictionPanel.HasOpponentOptions;

    public string OpponentTabTooltip => CanEditOpponentHypothesis
        ? "Задайте предполагаемое действие соперника для расчёта прогноза. Ваше действие сохраняется."
        : "Соперник продолжает текущее действие — выбор гипотезы не требуется.";

    public string ActiveRibbonDisplayText =>
        CanEdit && PredictionPanel.HasNonZeroAdvantage
            ? $"{ActiveRibbonText}   {PredictionPanel.AdvantageText}"
            : ActiveRibbonText;

    public bool IsEditingOpponentHypothesis
    {
        get => _isEditingOpponentHypothesis;
        set => SetEditingOpponentHypothesis(value);
    }

    public bool IsEditingOwnAction
    {
        get => !_isEditingOpponentHypothesis;
        set
        {
            if (value) SetEditingOpponentHypothesis(false);
        }
    }

    public bool IsDeckOpponentColor => _isEditingOpponentHypothesis ? !IsSecondPlayer : IsSecondPlayer;
    public bool IsDeckBlueColor => !IsDeckOpponentColor;

    public void SetEditingOpponentHypothesis(bool editOpponent)
    {
        if (editOpponent && !CanEditOpponentHypothesis)
            return;
        if (_isEditingOpponentHypothesis == editOpponent)
            return;

        _suppressDeckForecastUpdate = true;
        try
        {
            if (editOpponent)
            {
                _savedOwnSelection = CaptureDeckSelection();
                _isEditingOpponentHypothesis = true;
                LoadPlayerOptions();
                if (_savedOpponentSelection is { } saved)
                    RestoreDeckSelection(saved);
                else
                    RestoreDeckFromHypothesis(PredictionPanel.SelectedOpponent);
            }
            else
            {
                _savedOpponentSelection = CaptureDeckSelection();
                _isEditingOpponentHypothesis = false;
                LoadPlayerOptions();
                if (_savedOwnSelection is { } saved)
                    RestoreDeckSelection(saved);
                else
                    SelectAction(null);
            }
        }
        finally
        {
            _suppressDeckForecastUpdate = false;
        }

        NotifyDeckModeChanged();
        RefreshDecisionPreview(clearSubmissionError: false);
    }

    private void NotifyDeckModeChanged()
    {
        this.RaisePropertyChanged(nameof(IsEditingOpponentHypothesis));
        this.RaisePropertyChanged(nameof(IsEditingOwnAction));
        this.RaisePropertyChanged(nameof(IsDeckOpponentColor));
        this.RaisePropertyChanged(nameof(IsDeckBlueColor));
        this.RaisePropertyChanged(nameof(CanEditOpponentHypothesis));
        this.RaisePropertyChanged(nameof(OpponentTabTooltip));
        this.RaisePropertyChanged(nameof(IsFacingLeft));
        this.RaisePropertyChanged(nameof(CanLockIn));
        this.RaisePropertyChanged(nameof(ConfirmationHelp));
        this.RaisePropertyChanged(nameof(CancelMarkHelp));
    }

    private DeckSelectionSnapshot CaptureDeckSelection() => new(
        InspectedAction?.Key,
        SelectedPosition,
        SpatialSelection,
        SelectedDirectionPosition,
        ArmCancel,
        BuildDecision());

    private void RestoreDeckSelection(DeckSelectionSnapshot saved)
    {
        var option = saved.ActionKey is null
            ? null
            : ActionGroups.SelectMany(g => g.Options)
                .Concat(ContextActions)
                .FirstOrDefault(o => o.Key == saved.ActionKey && o.IsAvailable);

        if (InspectedAction is not null)
            InspectedAction.IsSelected = false;

        _inspectedAction = option;
        if (option is not null)
            option.IsSelected = true;

        this.RaisePropertyChanged(nameof(InspectedAction));
        this.RaisePropertyChanged(nameof(SelectedAction));

        _movementPositions = GetMovementPositions();
        _jumpOptions = GetJumpOptions();
        _directionPositions = GetDirectionPositions();
        this.RaisePropertyChanged(nameof(MovementPositions));
        this.RaisePropertyChanged(nameof(JumpOptions));
        this.RaisePropertyChanged(nameof(DirectionPositions));

        _selectedPosition = saved.Position is { } pos && _movementPositions.Contains(pos) ? pos : null;
        _spatialSelection = saved.Spatial is { } sp &&
            (option?.Picker == PickerKind.Di
                ? DiOptions.Contains(sp)
                : option?.Picker == PickerKind.Jump && _jumpOptions.Contains(sp))
            ? sp
            : null;
        _selectedDirectionPosition = saved.DirectionPosition is { } dp && _directionPositions.Contains(dp) ? dp : null;
        _armCancel = saved.ArmCancel && option?.CanArmCancel == true;

        this.RaisePropertyChanged(nameof(SelectedPosition));
        this.RaisePropertyChanged(nameof(SelectedDirection));
        this.RaisePropertyChanged(nameof(SelectedIntensity));
        this.RaisePropertyChanged(nameof(SpatialSelection));
        this.RaisePropertyChanged(nameof(DiSelection));
        this.RaisePropertyChanged(nameof(SelectedDirectionPosition));
        this.RaisePropertyChanged(nameof(ArmCancel));
        this.RaisePropertyChanged(nameof(ShowParameters));
        this.RaisePropertyChanged(nameof(ShowJump));
        this.RaisePropertyChanged(nameof(ShowDirection));
        this.RaisePropertyChanged(nameof(ShowDi));
        this.RaisePropertyChanged(nameof(CanArmCancel));
        this.RaisePropertyChanged(nameof(HasParameters));
        this.RaisePropertyChanged(nameof(ShowParameterDescription));
        this.RaisePropertyChanged(nameof(DecisionCardTitle));
        this.RaisePropertyChanged(nameof(DecisionCardExplanation));
        this.RaisePropertyChanged(nameof(DecisionCardCost));
        this.RaisePropertyChanged(nameof(HasDecisionCardExplanation));
        this.RaisePropertyChanged(nameof(HasDecisionCardCost));
        this.RaisePropertyChanged(nameof(ShowParameterResourceCost));
        this.RaisePropertyChanged(nameof(IsDiAvailable));
    }

    private void RestoreDeckFromHypothesis(PredictionHypothesis? hypothesis)
    {
        if (hypothesis?.DecisionChoice is not { } choice)
        {
            SelectAction(null);
            return;
        }

        string? actionKey = choice switch
        {
            DecisionChoice.StartMoveChoice m => m.ActionId.Replace('_', '-'),
            DecisionChoice.FreeCancelChoice c => c.NextActionId.Replace('_', '-'),
            DecisionChoice.BurstChoice => BattleActionCatalog.Burst,
            DecisionChoice.ContinueChoice => BattleActionCatalog.Hold,
            DecisionChoice.ReactWithDIChoice => BattleActionCatalog.Di,
            _ => null
        };

        var option = actionKey is null
            ? null
            : ActionGroups.SelectMany(g => g.Options)
                .Concat(ContextActions)
                .FirstOrDefault(o => o.Key == actionKey && o.IsAvailable);

        if (option is null)
        {
            SelectAction(null);
            return;
        }

        if (InspectedAction is not null)
            InspectedAction.IsSelected = false;

        _inspectedAction = option;
        option.IsSelected = true;
        this.RaisePropertyChanged(nameof(InspectedAction));
        this.RaisePropertyChanged(nameof(SelectedAction));

        _movementPositions = GetMovementPositions();
        _jumpOptions = GetJumpOptions();
        _directionPositions = GetDirectionPositions();
        this.RaisePropertyChanged(nameof(MovementPositions));
        this.RaisePropertyChanged(nameof(JumpOptions));
        this.RaisePropertyChanged(nameof(DirectionPositions));

        _selectedPosition = null;
        _spatialSelection = null;
        _selectedDirectionPosition = null;
        _armCancel = false;

        if (choice is DecisionChoice.ReactWithDIChoice diChoice)
        {
            _spatialSelection = DiOptions.FirstOrDefault(o =>
                BattleDecisionAdapter.CreateDecision(option, null, ActiveFighter.Facing, false, diOption: o) == diChoice);
        }
        else if (choice is DecisionChoice.StartMoveChoice sm)
        {
            _armCancel = sm.ArmFreeCancel && option.CanArmCancel;
            ApplyMoveChoiceParameters(option, sm.Direction, sm.Intensity);
        }
        else if (choice is DecisionChoice.FreeCancelChoice fc)
        {
            _armCancel = fc.ArmFreeCancel && option.CanArmCancel;
            ApplyMoveChoiceParameters(option, fc.Direction, fc.Intensity);
        }

        this.RaisePropertyChanged(nameof(SelectedPosition));
        this.RaisePropertyChanged(nameof(SelectedDirection));
        this.RaisePropertyChanged(nameof(SelectedIntensity));
        this.RaisePropertyChanged(nameof(SpatialSelection));
        this.RaisePropertyChanged(nameof(DiSelection));
        this.RaisePropertyChanged(nameof(SelectedDirectionPosition));
        this.RaisePropertyChanged(nameof(ArmCancel));
        this.RaisePropertyChanged(nameof(ShowParameters));
        this.RaisePropertyChanged(nameof(ShowJump));
        this.RaisePropertyChanged(nameof(ShowDirection));
        this.RaisePropertyChanged(nameof(ShowDi));
        this.RaisePropertyChanged(nameof(CanArmCancel));
        this.RaisePropertyChanged(nameof(HasParameters));
        this.RaisePropertyChanged(nameof(ShowParameterDescription));
        this.RaisePropertyChanged(nameof(DecisionCardTitle));
        this.RaisePropertyChanged(nameof(DecisionCardExplanation));
        this.RaisePropertyChanged(nameof(DecisionCardCost));
        this.RaisePropertyChanged(nameof(HasDecisionCardExplanation));
        this.RaisePropertyChanged(nameof(HasDecisionCardCost));
        this.RaisePropertyChanged(nameof(ShowParameterResourceCost));
        this.RaisePropertyChanged(nameof(IsDiAvailable));
    }

    private void ApplyMoveChoiceParameters(ActionOption option, MoveDirection direction, MoveIntensity intensity)
    {
        bool wantLeft = direction == MoveDirection.Forward
            ? ActiveFighter.Facing == FacingDirection.Left
            : direction == MoveDirection.Backward && ActiveFighter.Facing != FacingDirection.Left;

        if (option.UsesMovementParameters && _movementPositions.Count > 0)
        {
            _selectedPosition = _movementPositions.FirstOrDefault(p =>
                (direction == MoveDirection.Neutral && p.IsNeutral)
                || (!p.IsNeutral && p.PointsLeft == wantLeft && p.Intensity?.Level == IntensityLevel(intensity)))
                ?? _movementPositions.FirstOrDefault();
        }
        else if (option.Picker == PickerKind.Jump && _jumpOptions.Count > 0)
        {
            _spatialSelection = _jumpOptions.FirstOrDefault(j =>
                BattleDecisionAdapter.CreateDecision(option, null, ActiveFighter.Facing, _armCancel, jump: j)
                is DecisionChoice.StartMoveChoice jc && jc.Direction == direction && jc.Intensity == intensity)
                ?? _jumpOptions.FirstOrDefault();
        }
        else if (option.Picker == PickerKind.Direction && _directionPositions.Count > 0)
        {
            _selectedDirectionPosition = _directionPositions.FirstOrDefault(d =>
                (direction == MoveDirection.Neutral && d.PointsLeft == false)
                || (direction != MoveDirection.Neutral && d.PointsLeft == wantLeft))
                ?? _directionPositions.FirstOrDefault();
        }
    }

    private static int IntensityLevel(MoveIntensity intensity) => intensity switch
    {
        MoveIntensity.Low => 1,
        MoveIntensity.High => 3,
        _ => 2
    };

    private DecisionChoice? BuildOwnDecision() =>
        _isEditingOpponentHypothesis ? _savedOwnSelection?.BuiltDecision : BuildDecision();

    /// <summary>Прогноз использует ту же команду с параметрами, что и подтверждение хода.</summary>
    internal bool TryPredict(
        DecisionChoice? opponentHypothesis,
        out PredictionResult? result,
        out string? error)
    {
        if (!CanEdit || BuildOwnDecision() is not { } choice)
        {
            result = null;
            error = "Выберите доступное действие и его параметры.";
            return false;
        }

        return BattlePrediction.TryCalculate(
            _session, Snapshot, choice, opponentHypothesis, out result, out error);
    }

    public PredictionPanelViewModel PredictionPanel { get; } = new() { UsesExternalHypothesisPicker = true };

    public bool IsPredictionOpen
    {
        get => _isPredictionOpen;
        set
        {
            if (_isPredictionOpen == value || (value && !CanEdit))
                return;

            this.RaiseAndSetIfChanged(ref _isPredictionOpen, value);
            RefreshPrediction();
        }
    }

    private void ResetPrediction()
    {
        bool wasEditingOpponent = _isEditingOpponentHypothesis;
        _isEditingOpponentHypothesis = false;
        _savedOwnSelection = null;
        _savedOpponentSelection = null;
        _predictionContext = null;
        _lastPredictedChoice = null;
        _lastPredictedHypothesis = null;
        PredictionPanel.ClearForecast(markStale: false);
        PredictionPanel.SelectedOpponent = null;
        if (PredictionPanel.HasOpponentOptions)
            PredictionPanel.SetOpponentOptions(null);
        PredictionPanel.EmptyStateText = PredictionPanelViewModel.DefaultEmptyStateText;
        PredictionPanel.OpponentRequiresChoice = true;
        if (wasEditingOpponent)
        {
            LoadPlayerOptions();
            NotifyDeckModeChanged();
        }
        else
        {
            this.RaisePropertyChanged(nameof(CanEditOpponentHypothesis));
            this.RaisePropertyChanged(nameof(OpponentTabTooltip));
        }
    }

    private void ResetPredictionAndClose()
    {
        ResetPrediction();
        if (_isPredictionOpen)
            this.RaiseAndSetIfChanged(ref _isPredictionOpen, false, nameof(IsPredictionOpen));
    }

    private void RefreshPrediction()
    {
        if (_refreshingPrediction)
            return;

        _refreshingPrediction = true;
        try
        {
            // Пауза временно запрещает редактирование, но не завершает окно решений.
            if (!HasDecisionInput || _session.ActivePlayer is not { } player ||
                _session.CurrentWindow is not { } window ||
                window.FrameIndex != Snapshot.FrameIndex || window.TurnIndex != Snapshot.TurnIndex)
            {
                ResetPredictionAndClose();
                return;
            }

            var context = (_session, player, window.TurnIndex, window.FrameIndex);
            if (_isPaused)
            {
                // На паузе не проигрываем и не рассчитываем прогноз. Если окно
                // то же, сохраняем список и выбранное предположение до возобновления.
                // Смена игрока, кадра или сессии по-прежнему уничтожает старую гипотезу.
                if (_predictionContext is { } pausedContext && pausedContext == context)
                    PredictionPanel.ClearForecast(markStale: false);
                else
                    ResetPredictionAndClose();
                return;
            }

            var opponent = player == PlayerId.Player1 ? PlayerId.Player2 : PlayerId.Player1;
            var opponentPrompt = window.GetPrompt(opponent);
            var opponentFighter = opponent == PlayerId.Player1 ? Snapshot.Player1 : Snapshot.Player2;
            if (_predictionContext is not { } previous || previous != context)
            {
                ResetPrediction();
                _predictionContext = context;
                PredictionPanel.ActivePlayerId = player;
                PredictionPanel.OpponentRequiresChoice = opponentPrompt is not null;
                PredictionPanel.SetOpponentOptions(PredictionHypotheses.Create(opponentPrompt, opponentFighter));
                // Это предположение по публичному списку, а не скрытая команда второго игрока.
                PredictionPanel.SelectedOpponent = PredictionPanel.OpponentOptions.FirstOrDefault(option =>
                    option.DecisionChoice == DecisionChoice.StartMove("wait"))
                    ?? PredictionPanel.OpponentOptions.FirstOrDefault(option => option.DecisionChoice is DecisionChoice.ContinueChoice)
                    ?? PredictionPanel.OpponentOptions.FirstOrDefault();
            }

            PredictionPanel.PlayerName = GetPlayerName(player);
            PredictionPanel.OpponentName = GetPlayerName(opponent);

            var hypothesis = PredictionPanel.SelectedOpponent;
            this.RaisePropertyChanged(nameof(CanEditOpponentHypothesis));
            if (BuildOwnDecision() is not { } choice)
            {
                PredictionPanel.ClearForecast(markStale: false);
                PredictionPanel.EmptyStateText = "Выберите своё действие и его параметры.";
                return;
            }

            if (opponentPrompt is not null &&
                (hypothesis?.DecisionChoice is null || !PredictionPanel.OpponentOptions.Contains(hypothesis)))
            {
                PredictionPanel.ClearForecast(markStale: false);
                PredictionPanel.EmptyStateText = "Выберите предполагаемое действие соперника.";
                return;
            }

            var opponentChoice = opponentPrompt is null ? null : hypothesis?.DecisionChoice;
            if (PredictionPanel.HasForecast && _lastPredictedChoice == choice &&
                _lastPredictedHypothesis == opponentChoice)
                return;

            if (!TryPredict(opponentChoice, out var result, out var error) || result is null)
            {
                PredictionPanel.ClearForecast(markStale: false);
                PredictionPanel.EmptyStateText = error ?? "Прогноз недоступен.";
                return;
            }

            _lastPredictedChoice = choice;
            _lastPredictedHypothesis = opponentChoice;
            string opponentAction = opponentPrompt is null
                ? DescribeOngoingAction(opponentFighter)
                : hypothesis!.Name;
            PredictionPanel.EmptyStateText = "Измените действие или гипотезу, чтобы пересчитать прогноз.";
            PredictionPanel.ShowForecast(result, Snapshot, DecisionSummary, opponentAction, player);
        }
        finally
        {
            _refreshingPrediction = false;
        }
    }

    private static string DescribeOngoingAction(FighterSnapshot fighter)
    {
        string action = BattleActionCatalog.GetActionDisplayName(fighter.CurrentActionId);
        return string.IsNullOrWhiteSpace(action)
            ? "Продолжает текущее состояние"
            : $"Продолжает: {action}";
    }

    public bool CanLockIn => !_isPaused && CanEdit && !_isEditingOpponentHypothesis && BuildDecision() is not null;

    public string ConfirmationHelp
    {
        get
        {
            if (_submissionError is not null) return _submissionError;
            if (InspectedAction?.AvailabilityText is { } unavailable) return unavailable;
            if (InspectedAction is null)
                return DecisionCardExplanation ?? DecisionCardTitle;
            if (!CanLockIn) return "Выберите допустимые параметры.";
            return DescribeConfirmation(InspectedAction);
        }
    }

    private string DescribeConfirmation(ActionOption action)
    {
        if (action.CoreChoice?.Kind == ChoiceKind.FreeCancel)
            return "Подтвердить отмену приёма: стоимость 1 заряд.";

        if (action.Key == BattleActionCatalog.Hold)
        {
            if (IsFreeCancelPrompt || IsHitCancelPrompt)
                return "Подтвердить: оставить приём, без расхода зарядов.";
            if (IsHitReactionPrompt)
                return "Подтвердить: продолжить восстановление.";
            return "Подтвердить выбор.";
        }

        if (action.CoreChoice?.Kind == ChoiceKind.StartMove && IsHitCancelPrompt)
            return "Подтвердить: новый приём после попадания, без расхода зарядов.";

        if (action.Key == BattleActionCatalog.Burst)
            return "Подтвердить «Всплеск»: вся шкала «Всплеск».";

        if (action.Key == BattleActionCatalog.Di)
            return "Подтвердить влияние на отбрасывание.";

        if (action.Key == BattleActionCatalog.Getup)
            return "Подтвердить подъём.";

        if (action.Key == BattleActionCatalog.TechRoll)
            return "Подтвердить перекат.";

        return "Подтвердить выбор.";
    }

    public bool HasSelectedAction => InspectedAction is not null;
    public string CurrentActionLabel => InspectedAction?.Name ?? "Выберите действие";
    public string? DecisionDescription => InspectedAction?.Description;

    private bool HasPromptReason(DecisionReason reason) =>
        ActivePrompt?.Reasons.Contains(reason) == true;

    private bool IsFreeCancelPrompt => HasPromptReason(DecisionReason.FreeCancelOpportunity);
    private bool IsHitCancelPrompt => HasPromptReason(DecisionReason.HitCancelOpportunity);
    private bool IsHitReactionPrompt =>
        HasPromptReason(DecisionReason.HitReaction) || HasPromptReason(DecisionReason.BurstOpportunity);
    private bool IsWakeupPrompt => HasPromptReason(DecisionReason.Wakeup);
    private bool IsContinuationPrompt => HasPromptReason(DecisionReason.Continuation);

    public string DecisionCardTitle
    {
        get
        {
            if (InspectedAction is { } action)
                return action.Name;
            if (IsFreeCancelPrompt)
                return "Отмена приёма";
            if (IsHitCancelPrompt)
                return "Продолжение серии";
            if (IsHitReactionPrompt)
                return "Получен удар";
            if (IsWakeupPrompt)
                return "Восстановление";
            if (IsContinuationPrompt)
                return "Продолжение хода";
            return "Выберите действие";
        }
    }

    public string? DecisionCardExplanation
    {
        get
        {
            if (InspectedAction is { } action)
                return action.Description;
            if (IsFreeCancelPrompt || IsHitCancelPrompt)
                return "Выберите новый приём";
            if (IsHitReactionPrompt)
                return "Выберите реакцию";
            if (IsWakeupPrompt)
                return "Выберите способ подъёма";
            if (IsContinuationPrompt)
                return "Продолжите расчёт хода";
            return null;
        }
    }

    public string? DecisionCardCost
    {
        get
        {
            if (InspectedAction is { } action)
            {
                if (IsFreeCancelPrompt)
                {
                    if (action.CoreChoice?.Kind == ChoiceKind.FreeCancel)
                        return action.ResourceCost;
                    if (action.Key == BattleActionCatalog.Hold)
                        return "Без расхода зарядов";
                    return action.ResourceCost;
                }
                if (IsHitCancelPrompt)
                {
                    if (action.CoreChoice?.Kind == ChoiceKind.StartMove)
                    {
                        return string.IsNullOrWhiteSpace(action.ResourceCost)
                            ? "Без расхода зарядов"
                            : $"Без расхода зарядов · {action.ResourceCost}";
                    }
                    if (action.Key == BattleActionCatalog.Hold)
                        return "Без расхода зарядов";
                    return action.ResourceCost;
                }
                return action.ResourceCost;
            }
            if (IsFreeCancelPrompt)
                return "Стоимость: 1 заряд";
            if (IsHitCancelPrompt)
                return "Без расхода зарядов";
            return null;
        }
    }

    public bool HasDecisionCardExplanation => !string.IsNullOrWhiteSpace(DecisionCardExplanation);
    public bool HasDecisionCardCost => !string.IsNullOrWhiteSpace(DecisionCardCost);

    private string DescribeTargetSelection() =>
        string.Join(" · ", new[]
        {
            InspectedAction?.Name,
            SelectedDirection?.Name,
            SelectedIntensity?.Name,
            SpatialSelection?.Name,
            SelectedDirectionPosition?.Name
        }.OfType<string>());

    public string DecisionSummary
    {
        get
        {
            if (ShowTerminalStatus)
                return TerminalStatus;
            if (IsTurnRunning)
                return "Расчёт и воспроизведение хода.";
            if (IsWaitingForOpponent)
                return ResolutionStatusText;
            if (IsConfirmed)
                return "Выборы собраны.";

            if (InspectedAction is { } action)
            {
                if (action.CoreChoice?.Kind == ChoiceKind.FreeCancel)
                {
                    string source = BattleActionCatalog.GetActionDisplayName(ActiveFighter.CurrentActionId);
                    if (string.IsNullOrWhiteSpace(source)) source = "приём";
                    return $"Отмена приёма: {source} → {DescribeTargetSelection()} · стоимость 1 заряд";
                }
                if (action.CoreChoice?.Kind == ChoiceKind.StartMove && IsHitCancelPrompt)
                    return $"Продолжение серии: {DescribeTargetSelection()} · без расхода зарядов";
            }

            var parts = new List<string> { DescribeTargetSelection() };
            if (ArmCancel && InspectedAction?.CanArmCancel == true)
                parts.Add("С отменой");
            return string.Join(" · ", parts.Where(part => !string.IsNullOrWhiteSpace(part)));
        }
    }

    public bool ShowParameters => InspectedAction?.UsesMovementParameters == true;
    public bool ShowParameterResourceCost =>
        HasSelectedAction && HasParameters && HasDecisionCardCost && !ShowJump;

    public bool CancelCurrentSelection()
    {
        if (!CanEdit)
            return false;

        if (_isEditingOpponentHypothesis)
        {
            SetEditingOpponentHypothesis(false);
            return true;
        }

        if (!HasSelectedAction)
            return false;

        SelectAction(null);
        return true;
    }

    internal void SelectAction(ActionOption? action)
    {
        if (InspectedAction == action || (action is not null &&
            (action.IsAvailable == false || !CanEdit ||
             (!ActionGroups.Any(group => group.Options.Contains(action)) && !ContextActions.Contains(action)))))
            return;

        if (InspectedAction is not null)
            InspectedAction.IsSelected = false;

        this.RaiseAndSetIfChanged(ref _inspectedAction, action, nameof(InspectedAction));
        this.RaisePropertyChanged(nameof(SelectedAction));
        this.RaiseAndSetIfChanged(ref _selectedPosition, null, nameof(SelectedPosition));
        this.RaisePropertyChanged(nameof(SelectedDirection));
        this.RaisePropertyChanged(nameof(SelectedIntensity));
        this.RaiseAndSetIfChanged(ref _spatialSelection, null, nameof(SpatialSelection));
        this.RaiseAndSetIfChanged(ref _selectedDirectionPosition, null, nameof(SelectedDirectionPosition));
        this.RaiseAndSetIfChanged(ref _armCancel, false, nameof(ArmCancel));
        this.RaiseAndSetIfChanged(ref _movementPositions, GetMovementPositions(), nameof(MovementPositions));
        this.RaiseAndSetIfChanged(ref _jumpOptions, GetJumpOptions(), nameof(JumpOptions));
        this.RaiseAndSetIfChanged(ref _directionPositions, GetDirectionPositions(), nameof(DirectionPositions));

        if (action is not null)
        {
            action.IsSelected = true;
        }

        this.RaisePropertyChanged(nameof(ShowParameters));
        this.RaisePropertyChanged(nameof(ShowJump));
        this.RaisePropertyChanged(nameof(ShowDirection));
        this.RaisePropertyChanged(nameof(ShowDi));
        this.RaisePropertyChanged(nameof(CanArmCancel));
        this.RaisePropertyChanged(nameof(HasParameters));
        this.RaisePropertyChanged(nameof(ShowParameterDescription));
        RefreshDecisionPreview();
    }

    private void RefreshDecisionPreview(bool clearSubmissionError = true)
    {
        if (clearSubmissionError)
            _submissionError = null;
        this.RaisePropertyChanged(nameof(CanLockIn));
        this.RaisePropertyChanged(nameof(ConfirmationHelp));
        this.RaisePropertyChanged(nameof(DecisionSummary));
        this.RaisePropertyChanged(nameof(DiSelection));
        this.RaisePropertyChanged(nameof(DecisionDescription));
        this.RaisePropertyChanged(nameof(DecisionCardTitle));
        this.RaisePropertyChanged(nameof(DecisionCardExplanation));
        this.RaisePropertyChanged(nameof(DecisionCardCost));
        this.RaisePropertyChanged(nameof(HasDecisionCardExplanation));
        this.RaisePropertyChanged(nameof(HasDecisionCardCost));
        this.RaisePropertyChanged(nameof(ShowParameterResourceCost));
        this.RaisePropertyChanged(nameof(HasSelectedAction));
        this.RaisePropertyChanged(nameof(CurrentActionLabel));
        this.RaisePropertyChanged(nameof(IsDiAvailable));
        if (!_suppressDeckForecastUpdate && _isEditingOpponentHypothesis)
        {
            var hypChoice = BuildDecision();
            if (hypChoice is not null)
            {
                var match = PredictionPanel.OpponentOptions.FirstOrDefault(o => o.DecisionChoice == hypChoice);
                if (match is not null && !ReferenceEquals(PredictionPanel.SelectedOpponent, match))
                    PredictionPanel.SelectedOpponent = match;
            }
            return;
        }
        if (!_suppressDeckForecastUpdate)
            RefreshPrediction();
    }

    internal async Task LockInAsync()
    {
        if (_isEditingOpponentHypothesis ||
            !CanLockIn ||
            _session.ActivePlayer is not { } player ||
            _session.CurrentWindow is not { } window ||
            BuildDecision() is not { } choice)
        {
            return;
        }

        var session = _session;
        var rejectionVersion = _choiceRejectionVersion;
        bool submittedSuccessfully = false;
        _isSubmitting = true;
        try
        {
            // Новый осмысленный запуск отправки снимает прошлую ошибку.
            _submissionError = null;
            RefreshWindow();
            var result = await session.SubmitChoiceAsync(
                window.TurnIndex,
                window.FrameIndex,
                player,
                choice);

            if (_stopped || !ReferenceEquals(_session, session))
                return;

            bool rejectedDuringSubmission = _choiceRejectionVersion != rejectionVersion;

            if (!result.IsValid)
            {
                if (!rejectedDuringSubmission)
                {
                    _submissionError = string.IsNullOrWhiteSpace(result.ErrorMessage)
                        ? "Команда отклонена."
                        : result.ErrorMessage;
                    InputRejected?.Invoke();
                }
                return;
            }

            // Успешная запись в сокет не означает, что хост принял команду.
            // Если отклонение пришло во время отправки, сохраняем его сообщение
            // и выбранное действие, чтобы игрок мог повторить попытку.
            if (rejectedDuringSubmission)
                return;

            _submissionError = null;
            submittedSuccessfully = true;
            SelectAction(null);
        }
        finally
        {
            _isSubmitting = false;
            if (!_stopped && (!submittedSuccessfully || !ReferenceEquals(_session, session)))
            {
                LoadPlayerOptions();
                RefreshWindow();
            }
        }

        if (_stopped || !ReferenceEquals(_session, session))
            return;

        if (!_session.IsNetworked && _session.CanResolve)
        {
            await ResolveTurnAsync();
        }
        else
        {
            LoadPlayerOptions();
            RefreshWindow();
        }
    }

    private async Task ResolveTurnAsync()
    {
        // Владелец операции привязан к конкретной сессии и проигрывателю.
        // После перезапуска или выхода старый результат не попадёт в UI.
        var session = _session;
        var playback = _playback;
        var cancellation = new CancellationTokenSource();
        _turnCancellation = cancellation;
        var token = cancellation.Token;

        Task<ResolvedMatchTurn>? resolution = null;
        try
        {
            _submissionError = null;
            RefreshWindow();
            resolution = session.ResolveAsync(token);
            // Core пока не принимает CancellationToken. При завершении
            // сессии прекращаем ожидание и не блокируем команды нового матча.
            var turn = await resolution.WaitAsync(token);
            token.ThrowIfCancellationRequested();

            await playback.PlayAsync(turn.FrameSnapshots,
                frame =>
                {
                    if (ReferenceEquals(_turnCancellation, cancellation) &&
                        !token.IsCancellationRequested)
                    {
                        PublishSnapshot(frame);
                    }
                }, token);

            if (!ReferenceEquals(_turnCancellation, cancellation) || token.IsCancellationRequested)
                return;

            RecordCombatEvents(turn.CombatEvents, emitFeedback: false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Сессия была заменена или завершена владельцем.
            // Изолированный расчёт может ещё завершаться на рабочем потоке.
            // Наблюдаем возможную ошибку, не публикуя его результат.
            if (resolution is not null)
                _ = ObserveAbandonedResolutionAsync(resolution);
        }
        catch (Exception error)
        {
            Trace.TraceError("Ошибка расчёта/воспроизведения хода: {0}", error);
            if (ReferenceEquals(_turnCancellation, cancellation))
            {
                // Не позволяем играть из состояния, которое могло разойтись
                // с последним показанным кадром. Требуется перезапуск матча.
                _turnError = "Ошибка расчёта или воспроизведения. Перезапустите матч.";
                _turnErrorFromDisconnect = false;
            }
        }
        finally
        {
            if (ReferenceEquals(_turnCancellation, cancellation))
            {
                _turnCancellation = null;
                LoadPlayerOptions();
                RefreshWindow();
            }

            cancellation.Dispose();
        }
    }

    private static async Task ObserveAbandonedResolutionAsync(Task resolution)
    {
        try { await resolution; }
        catch (OperationCanceledException) { }
        catch (Exception error)
        {
            Trace.TraceError("Ошибка отменённого расчёта: {0}", error);
        }
    }

    internal void SetPlaybackPaused(bool paused)
    {
        if (_stopped || _isPaused == paused) return;
        _isPaused = paused;
        _playback.SetPaused(paused);
        RefreshWindow();
    }

    private void CancelTurn()
    {
        // CTS освобождается только владельцем незавершённой операции.
        var cancellation = _turnCancellation;
        _turnCancellation = null;
        cancellation?.Cancel();
    }

    internal void Stop()
    {
        if (_stopped) return;
        _stopped = true;
        _pendingNetworkTurns.Clear();
        _activeNetworkTurn = null;
        _isPlayingNetworkTurns = false;
        UnsubscribeFromSession(_session);
        CancelTurn();
        SelectAction(null);
        if (_session.IsNetworked)
            _ = ObserveAbandonedResolutionAsync(_session.DisposeAsync().AsTask());
        LoadPlayerOptions();
        RefreshWindow();
    }

    internal async Task DisposeSessionAsync()
    {
        Stop();
        await _session.DisposeAsync().ConfigureAwait(false);
    }

    internal void AcceptHandoff()
    {
        if (CanAcceptHandoff && _session.AcceptHandoff())
        {
            _submissionError = null;
            LoadPlayerOptions();
            RefreshWindow();
        }
    }

    internal void RestartMatch()
    {
        if (_stopped || !_session.CanRestartInMatch) return;

        IsPredictionOpen = false;
        _predictionContext = null;
        CancelTurn();
        SelectAction(null);
        _pendingNetworkTurns.Clear();
        _activeNetworkTurn = null;
        _isPlayingNetworkTurns = false;
        UnsubscribeFromSession(_session);
        _session = _createSession();
        SubscribeToSession(_session);
        _playback = _createPlayback();
        _playback.SetPaused(_isPaused);
        _turnError = null;
        _turnErrorFromDisconnect = false;
        _matchFinishedSignaled = false;
        ClearBattleHistory();

        PublishSnapshot(_session.Snapshot, emitAudio: false);

        _submissionError = null;
        LoadPlayerOptions();
        RefreshWindow();
        MatchRestarted?.Invoke();
    }

    private void SubscribeToSession(IBattleSession session)
    {
        session.StateChanged += OnSessionStateChanged;
        session.TurnResolved += OnSessionTurnResolved;
        session.ChoiceRejected += OnSessionChoiceRejected;
        session.MatchReset += OnSessionMatchReset;
        session.Disconnected += OnSessionDisconnected;
    }

    private void UnsubscribeFromSession(IBattleSession session)
    {
        session.StateChanged -= OnSessionStateChanged;
        session.TurnResolved -= OnSessionTurnResolved;
        session.ChoiceRejected -= OnSessionChoiceRejected;
        session.MatchReset -= OnSessionMatchReset;
        session.Disconnected -= OnSessionDisconnected;
    }

    private void OnSessionStateChanged()
    {
        if (_stopped)
            return;

        if (_session.IsDisconnected && _networkDisconnectReason is null)
            ApplyDisconnectStatus(_session.DisconnectReason, setTurnError: !IsSessionAuthoritativelyFinished());
        ClearStaleDisconnectTurnError();

        LoadPlayerOptions();
        RefreshWindow();
        NetworkStateChanged?.Invoke();
    }

    private void OnSessionTurnResolved(ResolvedMatchTurn turn)
    {
        if (_stopped)
            return;

        _pendingNetworkTurns.Enqueue(turn);
        bool clearedStaleError = ClearStaleDisconnectTurnError();
        if (!_isPlayingNetworkTurns)
            _ = DrainNetworkTurnsAsync();
        else if (clearedStaleError)
            RefreshWindow();
    }

    private async Task DrainNetworkTurnsAsync()
    {
        if (_isPlayingNetworkTurns || _stopped)
            return;

        _isPlayingNetworkTurns = true;
        var session = _session;
        var playback = _playback;
        var cancellation = new CancellationTokenSource();
        _turnCancellation = cancellation;
        var token = cancellation.Token;

        try
        {
            _submissionError = null;
            RefreshWindow();
            while (!_stopped &&
                   ReferenceEquals(_session, session) &&
                   ReferenceEquals(_turnCancellation, cancellation) &&
                   _pendingNetworkTurns.TryDequeue(out var turn))
            {
                _activeNetworkTurn = turn;
                await playback.PlayAsync(
                    turn.FrameSnapshots,
                    frame =>
                    {
                        if (ReferenceEquals(_turnCancellation, cancellation) &&
                            !token.IsCancellationRequested)
                        {
                            PublishSnapshot(frame);
                        }
                    },
                    token);

                if (_stopped ||
                    !ReferenceEquals(_session, session) ||
                    !ReferenceEquals(_turnCancellation, cancellation) ||
                    token.IsCancellationRequested)
                {
                    break;
                }

                if (turn.FrameSnapshots.Count > 0)
                    PublishSnapshot(turn.FinalSnapshot, emitAudio: false);

                RecordCombatEvents(turn.CombatEvents, emitFeedback: false);
                _activeNetworkTurn = null;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception error)
        {
            Trace.TraceError("Ошибка воспроизведения сетевого хода: {0}", error);
            if (ReferenceEquals(_turnCancellation, cancellation))
            {
                _turnError = "Ошибка воспроизведения хода.";
                _turnErrorFromDisconnect = false;
            }
        }
        finally
        {
            if (ReferenceEquals(_turnCancellation, cancellation))
            {
                _activeNetworkTurn = null;
                _isPlayingNetworkTurns = false;
                _turnCancellation = null;
                LoadPlayerOptions();
                RefreshWindow();
            }

            cancellation.Dispose();
        }
    }

    private void OnSessionChoiceRejected(string reason)
    {
        if (_stopped)
            return;

        _choiceRejectionVersion++;
        _submissionError = string.IsNullOrWhiteSpace(reason) ? "Команда отклонена хостом." : reason;
        InputRejected?.Invoke();
        LoadPlayerOptions();
        RefreshWindow();
    }

    private void OnSessionMatchReset()
    {
        if (_stopped)
            return;

        _pendingNetworkTurns.Clear();
        _activeNetworkTurn = null;
        _isPlayingNetworkTurns = false;
        CancelTurn();
        IsPredictionOpen = false;
        _predictionContext = null;
        SelectAction(null);
        _playback = _createPlayback();
        _playback.SetPaused(_isPaused);
        _turnError = null;
        _turnErrorFromDisconnect = false;
        _networkDisconnectReason = null;
        _networkDisconnectTitle = null;
        _networkDisconnectDetail = null;
        _submissionError = null;
        _matchFinishedSignaled = false;
        ClearBattleHistory();
        PublishSnapshot(_session.Snapshot, emitAudio: false);
        LoadPlayerOptions();
        RefreshWindow();
        MatchReset?.Invoke();
        NetworkStateChanged?.Invoke();
    }

    private void OnSessionDisconnected(string reason)
    {
        if (_stopped)
            return;

        bool isFinished = IsSessionAuthoritativelyFinished();
        if (isFinished)
        {
            if (_activeNetworkTurn is { } activeTurn)
                RecordCombatEvents(activeTurn.CombatEvents, emitFeedback: false);
            foreach (var pendingTurn in _pendingNetworkTurns)
                RecordCombatEvents(pendingTurn.CombatEvents, emitFeedback: false);

            if (_snapshot.MatchStatus != MatchStatus.Finished)
            {
                var finishedSnapshot = GetAuthoritativeFinishedSnapshot();
                if (finishedSnapshot is not null)
                    PublishSnapshot(finishedSnapshot, emitAudio: false);
            }
        }

        _pendingNetworkTurns.Clear();
        _activeNetworkTurn = null;
        _isPlayingNetworkTurns = false;
        CancelTurn();
        SelectAction(null);
        // Если матч уже завершён (в том числе по авторитетному состоянию сессии
        // во время анимации последнего хода), не выставляем TurnError, чтобы экран
        // результатов всё равно открылся и корректно заблокировал сетевой реванш.
        ApplyDisconnectStatus(reason, setTurnError: !isFinished);
        LoadPlayerOptions();
        RefreshWindow();
        Disconnected?.Invoke(_networkDisconnectReason ?? "Соединение завершено.");
        NetworkStateChanged?.Invoke();
    }

    private bool IsSessionAuthoritativelyFinished() =>
        _snapshot.MatchStatus == MatchStatus.Finished ||
        _session.IsFinished ||
        _session.Snapshot.MatchStatus == MatchStatus.Finished ||
        _activeNetworkTurn?.FinalSnapshot.MatchStatus == MatchStatus.Finished ||
        _pendingNetworkTurns.Any(turn => turn.FinalSnapshot.MatchStatus == MatchStatus.Finished);

    private FrameSnapshot? GetAuthoritativeFinishedSnapshot()
    {
        if (_session.Snapshot.MatchStatus == MatchStatus.Finished)
            return _session.Snapshot;

        for (var i = _pendingNetworkTurns.Count - 1; i >= 0; i--)
        {
            var candidate = _pendingNetworkTurns.ElementAt(i).FinalSnapshot;
            if (candidate.MatchStatus == MatchStatus.Finished)
                return candidate;
        }

        if (_activeNetworkTurn?.FinalSnapshot is { MatchStatus: MatchStatus.Finished } activeFinal)
            return activeFinal;

        return null;
    }

    private void ApplyDisconnectStatus(string? rawReason, bool setTurnError)
    {
        var (title, detail) = NetworkBattleSessionAdapter.FormatDisconnectStatus(rawReason);
        _networkDisconnectTitle = title;
        _networkDisconnectDetail = detail;
        _networkDisconnectReason = string.IsNullOrWhiteSpace(detail) ? title : $"{title}. {detail}";
        if (setTurnError)
        {
            _turnError = _networkDisconnectReason;
            _turnErrorFromDisconnect = true;
        }
        else if (_turnErrorFromDisconnect)
        {
            _turnError = null;
            _turnErrorFromDisconnect = false;
        }
    }

    private bool ClearStaleDisconnectTurnError()
    {
        if (!_turnErrorFromDisconnect || !IsSessionAuthoritativelyFinished())
            return false;

        _turnError = null;
        _turnErrorFromDisconnect = false;
        return true;
    }

    private IReadOnlyList<MovementPosition> GetMovementPositions()
    {
        bool facesRight = ActiveFighter.Facing == FacingDirection.Right;
        var action = InspectedAction;
        if (action?.Picker == PickerKind.Distance)
            return BattleParameters.MovementPositions(
                facesRight,
                action.AllowedDirections,
                action.AllowedIntensities);
        return BattleParameters.MovementPositions(facesRight);
    }

    private IReadOnlyList<SpatialOption> GetJumpOptions() =>
        InspectedAction?.Picker == PickerKind.Jump
            ? BattleParameters.JumpOptions(InspectedAction.AllowedDirections, InspectedAction.AllowedIntensities)
            : BattleParameters.Jump;

    private IReadOnlyList<DirectionPosition> GetDirectionPositions() =>
        InspectedAction?.Picker == PickerKind.Direction
            ? BattleParameters.DirectionPositions(
                ActiveFighter.Facing == FacingDirection.Right,
                InspectedAction.AllowedDirections)
            : Array.Empty<DirectionPosition>();

    private void LoadPlayerOptions()
    {
        _actionGroups = BattleActionCatalog.CreateLocalGroups(ActivePrompt);
        _contextActions = BattleActionCatalog.CreateContextActions(ActivePrompt);

        ReconcileInspectedAction();

        this.RaisePropertyChanged(nameof(ActionGroups));
        this.RaisePropertyChanged(nameof(ContextActions));
        this.RaisePropertyChanged(nameof(Di));
        this.RaisePropertyChanged(nameof(Burst));
        this.RaisePropertyChanged(nameof(Hold));
        this.RaisePropertyChanged(nameof(Getup));
        this.RaisePropertyChanged(nameof(TechRoll));

        this.RaiseAndSetIfChanged(ref _movementPositions,
            GetMovementPositions(), nameof(MovementPositions));
        this.RaiseAndSetIfChanged(ref _jumpOptions,
            GetJumpOptions(), nameof(JumpOptions));
        this.RaiseAndSetIfChanged(ref _directionPositions,
            GetDirectionPositions(), nameof(DirectionPositions));

        ValidateSelectedParameters();

        this.RaisePropertyChanged(nameof(DecisionCardTitle));
        this.RaisePropertyChanged(nameof(DecisionCardExplanation));
        this.RaisePropertyChanged(nameof(DecisionCardCost));
        this.RaisePropertyChanged(nameof(HasDecisionCardExplanation));
        this.RaisePropertyChanged(nameof(HasDecisionCardCost));
        this.RaisePropertyChanged(nameof(IsDiAvailable));
        this.RaisePropertyChanged(nameof(ShowParameterResourceCost));
    }

    private void ReconcileInspectedAction()
    {
        if (_inspectedAction is not { } previous)
            return;

        var matched = _actionGroups
            .SelectMany(group => group.Options)
            .Concat(_contextActions)
            .FirstOrDefault(option => string.Equals(option.Key, previous.Key, StringComparison.Ordinal));

        if (matched is { IsAvailable: true })
        {
            if (!ReferenceEquals(previous, matched))
            {
                previous.IsSelected = false;
                matched.IsSelected = true;
                this.RaiseAndSetIfChanged(ref _inspectedAction, matched, nameof(InspectedAction));
                this.RaisePropertyChanged(nameof(SelectedAction));
            }
            else
            {
                matched.IsSelected = true;
            }
            return;
        }

        if (_isSubmitting)
            return;

        previous.IsSelected = false;
        this.RaiseAndSetIfChanged(ref _inspectedAction, null, nameof(InspectedAction));
        this.RaisePropertyChanged(nameof(SelectedAction));
        this.RaiseAndSetIfChanged(ref _selectedPosition, null, nameof(SelectedPosition));
        this.RaisePropertyChanged(nameof(SelectedDirection));
        this.RaisePropertyChanged(nameof(SelectedIntensity));
        this.RaiseAndSetIfChanged(ref _spatialSelection, null, nameof(SpatialSelection));
        this.RaiseAndSetIfChanged(ref _selectedDirectionPosition, null, nameof(SelectedDirectionPosition));
        this.RaiseAndSetIfChanged(ref _armCancel, false, nameof(ArmCancel));
        this.RaisePropertyChanged(nameof(HasSelectedAction));
        this.RaisePropertyChanged(nameof(CurrentActionLabel));
        this.RaisePropertyChanged(nameof(ShowParameters));
        this.RaisePropertyChanged(nameof(ShowJump));
        this.RaisePropertyChanged(nameof(ShowDirection));
        this.RaisePropertyChanged(nameof(ShowDi));
        this.RaisePropertyChanged(nameof(CanArmCancel));
        this.RaisePropertyChanged(nameof(HasParameters));
        this.RaisePropertyChanged(nameof(ShowParameterDescription));
    }

    private void ValidateSelectedParameters()
    {
        if (_inspectedAction is not { } action)
            return;

        if (_selectedPosition is not null && !_movementPositions.Contains(_selectedPosition))
        {
            this.RaiseAndSetIfChanged(ref _selectedPosition, null, nameof(SelectedPosition));
            this.RaisePropertyChanged(nameof(SelectedDirection));
            this.RaisePropertyChanged(nameof(SelectedIntensity));
        }

        if (_spatialSelection is not null)
        {
            var validSpatial = ShowDi ? DiOptions.Contains(_spatialSelection) : ShowJump && JumpOptions.Contains(_spatialSelection);
            if (!validSpatial)
                this.RaiseAndSetIfChanged(ref _spatialSelection, null, nameof(SpatialSelection));
        }

        if (_selectedDirectionPosition is not null && !_directionPositions.Contains(_selectedDirectionPosition))
            this.RaiseAndSetIfChanged(ref _selectedDirectionPosition, null, nameof(SelectedDirectionPosition));

        if (_armCancel && !action.CanArmCancel)
            this.RaiseAndSetIfChanged(ref _armCancel, false, nameof(ArmCancel));
    }

    private void RefreshWindow()
    {
        this.RaisePropertyChanged(nameof(IsTurnRunning));
        this.RaisePropertyChanged(nameof(IsMatchFinished));
        this.RaisePropertyChanged(nameof(CanRestartInMatch));
        this.RaisePropertyChanged(nameof(IsWaitingForOpponent));
        this.RaisePropertyChanged(nameof(IsOpponentReady));
        this.RaisePropertyChanged(nameof(LocalRematchRequested));
        this.RaisePropertyChanged(nameof(OpponentRematchRequested));
        this.RaisePropertyChanged(nameof(IsDisconnected));
        this.RaisePropertyChanged(nameof(NetworkDisconnectReason));
        this.RaisePropertyChanged(nameof(CanReturnToMenuFromTerminal));
        this.RaisePropertyChanged(nameof(ResolutionStatusTitle));
        this.RaisePropertyChanged(nameof(ResolutionStatusDetail));
        this.RaisePropertyChanged(nameof(HasResolutionStatusDetail));
        this.RaisePropertyChanged(nameof(ResolutionStatusText));
        this.RaisePropertyChanged(nameof(TerminalStatusTitle));
        this.RaisePropertyChanged(nameof(TerminalStatusDetail));
        this.RaisePropertyChanged(nameof(TerminalHintText));
        this.RaisePropertyChanged(nameof(TurnError));
        this.RaisePropertyChanged(nameof(ShowTerminalStatus));
        this.RaisePropertyChanged(nameof(ShowResolutionStatus));
        this.RaisePropertyChanged(nameof(TerminalStatus));
        this.RaisePropertyChanged(nameof(CurrentPlayer));
        this.RaisePropertyChanged(nameof(ActivePlayerLabel));
        this.RaisePropertyChanged(nameof(ActiveRibbonText));
        this.RaisePropertyChanged(nameof(ActiveRibbonDisplayText));
        this.RaisePropertyChanged(nameof(HasLongActivePlayerName));
        this.RaisePropertyChanged(nameof(IsSecondPlayer));
        this.RaisePropertyChanged(nameof(IsFacingLeft));
        this.RaisePropertyChanged(nameof(CancelMarkHelp));
        this.RaisePropertyChanged(nameof(IsHandoff));
        this.RaisePropertyChanged(nameof(CanAcceptHandoff));
        this.RaisePropertyChanged(nameof(HandoffMessage));
        this.RaisePropertyChanged(nameof(HandoffToSecondPlayer));
        this.RaisePropertyChanged(nameof(IsConfirmed));
        this.RaisePropertyChanged(nameof(CanEdit));
        this.RaisePropertyChanged(nameof(IsBlueActive));
        this.RaisePropertyChanged(nameof(IsRedActive));
        this.RaisePropertyChanged(nameof(DecisionCardTitle));
        this.RaisePropertyChanged(nameof(DecisionCardExplanation));
        this.RaisePropertyChanged(nameof(DecisionCardCost));
        this.RaisePropertyChanged(nameof(HasDecisionCardExplanation));
        this.RaisePropertyChanged(nameof(HasDecisionCardCost));
        this.RaisePropertyChanged(nameof(IsDiAvailable));
        this.RaisePropertyChanged(nameof(CanEditOpponentHypothesis));
        this.RaisePropertyChanged(nameof(OpponentTabTooltip));
        RefreshDecisionPreview(clearSubmissionError: false);
    }
    private sealed class ActionTileSelectionCommand(Action<ActionOption?> execute) : ICommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter)
        {
            if (parameter is ActionOption option)
                execute(option);
            else if (parameter is null)
                execute(null);
        }
    }
}

public enum ActionGroupRole { Movement, Attack, Defense, Special }

public sealed record ActionGroup(string Name, IReadOnlyList<ActionOption> Options, ActionGroupRole Role = ActionGroupRole.Movement)
{
    public bool IsAttack => Role == ActionGroupRole.Attack;
    public bool IsDefense => Role == ActionGroupRole.Defense;
    public bool IsSpecial => Role == ActionGroupRole.Special;
}

public sealed record MovementPosition(DirectionOption? Direction, IntensityOption? Intensity, bool PointsLeft = false)
{
    public string Name => Direction is null
        ? BattleText.ClearStep
        : $"{Direction.Name} · {Intensity!.Name}";

    public bool IsNeutral => Direction is null;

    public string MarkerKey => IsNeutral ? "neutral" : $"distance-{Intensity!.Level}";

    public override string ToString() => Name;
}

public sealed record DirectionOption(string Name)
{
    public override string ToString() => Name;
}

public sealed record IntensityOption(string Name, int Level)
{
    public override string ToString() => Name;
}

public sealed record DirectionPosition(string Name, MoveDirection Direction, bool PointsLeft)
{
    public string MarkerKey => "distance-1";

    public override string ToString() => Name;
}

public enum PickerKind { None, Distance, Jump, Direction, Di }

public sealed class ActionOption(string key, string name, string? iconKey,
    string description, string? unavailableReason = null,
    string? frameDetails = null, string? resourceCost = null, PickerKind picker = PickerKind.None,
    bool canArmCancel = false, bool implemented = true) : ReactiveObject
{
    private bool _isSelected;

    internal AvailableChoice? CoreChoice { get; init; }

    public IReadOnlyList<MoveDirection> AllowedDirections =>
        CoreChoice?.AllowedDirections ?? Array.Empty<MoveDirection>();
    public IReadOnlyList<MoveIntensity> AllowedIntensities =>
        CoreChoice?.AllowedIntensities ?? Array.Empty<MoveIntensity>();

    public string Key { get; } = key;
    public string Name { get; } = name;
    public string? IconKey { get; } = iconKey;
    public bool ExpandCompactLabel => Key is "jump";
    public bool NeedsWideTile => Key is "energy-wave" or "hold";

    public string DisplayName => Key switch
    {
        "air-dash" => "Возд.\nрывок",
        "air-strike" => "Возд.\nудар",
        "air-block" => "Возд.\nблок",
        "quick-strike" => "Быстрый\nудар",
        "heavy-strike" => "Сильный\nудар",
        "high-block" => "Верхний\nблок",
        "low-block" => "Нижний\nблок",
        "energy-wave" => "Энерго-\nволна",
        _ => Name
    };

    public string MediumDisplayName => Key switch
    {
        "quick-strike" => "Быстр.\nудар",
        "heavy-strike" => "Сильн.\nудар",
        "high-block" => "Верх.\nблок",
        "low-block" => "Ниж.\nблок",
        _ => DisplayName
    };

    // Для 1080–1215 px плитки уже, чем в остальном medium-диапазоне:
    // длинные однословные подписи не помещаются и переносятся по буквам.
    public string NarrowMediumDisplayName => Key switch
    {
        "wait" => "Ожид.",
        "dodge" => "Уклон.",
        "sweep" => "Подс.",
        "uppercut" => "Аппер.",
        _ => MediumDisplayName
    };

    public string CompactDisplayName => Key switch
    {
        "jump" => "Прыж.",
        "air-dash" => "Возд.\nрывок",
        "wait" => "Ждать",
        "quick-strike" => "Быстр.\nудар",
        "heavy-strike" => "Сильн.\nудар",
        "sweep" => "Подс.",
        "uppercut" => "Аппер.",
        "air-strike" => "Возд.\nудар",
        "high-block" => "Верх.\nблок",
        "low-block" => "Ниж.\nблок",
        "air-block" => "Возд.\nблок",
        "dodge" => "Уклон",
        "energy-wave" => "Энерго-\nволна",
        _ => DisplayName
    };
    public bool HasIcon => IconKey is not null;
    public string Description { get; } = description;
    public bool IsImplemented { get; } = implemented;
    public bool IsAvailable => IsImplemented && UnavailableReason is null;
    public string? AvailabilityText =>
        UnavailableReason ??
        (!IsImplemented ? "Действие пока не реализовано." : null);
    public string? UnavailableReason { get; } = unavailableReason;
    public string? TooltipParameters => UsesMovementParameters ? BattleText.StepParameters : null;
    public string? FrameDetails { get; } = frameDetails;
    public string? ResourceCost { get; } = resourceCost;
    public bool HasFrameDetails => !string.IsNullOrWhiteSpace(FrameDetails);
    public bool HasResourceCost => !string.IsNullOrWhiteSpace(ResourceCost);
    public string Tooltip => string.Join("\n",
        new[] { Name, Description, TooltipParameters, FrameDetails, ResourceCost, AvailabilityText }
            .Where(line => !string.IsNullOrWhiteSpace(line)));
    public PickerKind Picker { get; } = picker;
    public bool UsesMovementParameters => Picker == PickerKind.Distance;
    public bool CanArmCancel { get; } = canArmCancel;

    public bool IsSelected
    {
        get => _isSelected;
        internal set => this.RaiseAndSetIfChanged(ref _isSelected, value);
    }
}
