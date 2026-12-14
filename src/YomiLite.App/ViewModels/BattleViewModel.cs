using System;
using System.Collections.Generic;
using System.Linq;
using System.Reactive;
using ReactiveUI;
using YomiLite.App.Localization;
using YomiLite.App.Models;
using YomiLite.App.Multiplayer;
using YomiLite.Core;

namespace YomiLite.App.ViewModels;

public sealed class BattleViewModel : ViewModelBase
{
    private readonly IGameSimulator _simulator = new SimulationEngine();
    private FrameSnapshot _snapshot;
    private ActionOption? _inspectedAction;
    private MovementPosition? _selectedPosition;
    private LocalDecisionCollection<DemoParticipant, (string Action, MovementPosition? Position)> _window =
        new(DemoBattleData.RequiredPlayers);
    private readonly IReadOnlyList<ActionGroup> _actionGroups = BattleActionCatalog.CreateLocalGroups();
    private IReadOnlyList<MovementPosition> _movementPositions;

    private SpatialOption? _spatialSelection;
    private bool _armCancel;
    private bool _showActionNames = true;

    public BattleViewModel()
    {
        _snapshot = CreateInitialSnapshot();
        _movementPositions = GetMovementPositions();
        LockInCommand = ReactiveCommand.Create(
            LockIn,
            this.WhenAnyValue(vm => vm.CanLockIn));
        SelectActionCommand = ReactiveCommand.Create<ActionOption>(SelectAction);
        AcceptHandoffCommand = ReactiveCommand.Create(AcceptHandoff, this.WhenAnyValue(vm => vm.IsHandoff));
        ResetDemoCommand = ReactiveCommand.Create(ResetDemo);
    }

    public FrameSnapshot Snapshot => _snapshot;

    public bool ShowActionNames
    {
        get => _showActionNames;
        set => this.RaiseAndSetIfChanged(ref _showActionNames, value);
    }

    public FighterHudDisplay BlueFighter => DemoBattleData.BlueFighter;
    public FighterHudDisplay RedFighter => DemoBattleData.RedFighter;
    public string Timer => DemoBattleData.Timer;
    public int Turn => DemoBattleData.Turn;
    public int Frame => DemoBattleData.Frame;
    public string CurrentPlayer => _window.TryGetActivePlayer(out var player) ? player.Name : string.Empty;
    public bool IsSecondPlayer => _window.TryGetActivePlayer(out var player) && player == DemoBattleData.RedPlayer;
    public bool IsBlueActive => CanEdit && !IsSecondPlayer;
    public bool IsRedActive => CanEdit && IsSecondPlayer;
    public bool IsHandoff => _window.IsHandoff;
    public bool HandoffToSecondPlayer => _window.TryGetNextPlayer(out var player) && player == DemoBattleData.RedPlayer;
    public string? HandoffMessage => _window.TryGetNextPlayer(out var player)
        ? string.Format(BattleText.HandoffTo, player.Name)
        : null;

    public IReadOnlyList<ActionGroup> ActionGroups => _actionGroups;

    public ReactiveCommand<ActionOption, Unit> SelectActionCommand { get; }
    public ReactiveCommand<Unit, Unit> LockInCommand { get; }
    public ReactiveCommand<Unit, Unit> AcceptHandoffCommand { get; }
    public ReactiveCommand<Unit, Unit> ResetDemoCommand { get; }

    public ActionOption? InspectedAction => _inspectedAction;
    public ActionOption? SelectedAction => InspectedAction is { IsAvailable: true } action ? action : null;
    public IReadOnlyList<ActionOption> ContextActions { get; } = BattleActionCatalog.CreateContextActions();
    public ActionOption Di => FindContextAction(BattleActionCatalog.Di);
    public ActionOption Burst => FindContextAction(BattleActionCatalog.Burst);
    public ActionOption Hold => FindContextAction(BattleActionCatalog.Hold);
    public ActionOption FreeCancel => FindContextAction(BattleActionCatalog.FreeCancel);
    public ActionOption Getup => FindContextAction(BattleActionCatalog.Getup);
    public ActionOption TechRoll => FindContextAction(BattleActionCatalog.TechRoll);

    private ActionOption FindContextAction(string key) => ContextActions.Single(action => action.Key == key);

    public DirectionOption? SelectedDirection => SelectedPosition?.Direction;
    public IntensityOption? SelectedIntensity => SelectedPosition?.Intensity;
    public IReadOnlyList<MovementPosition> MovementPositions => _movementPositions;
    public string LeftDirection => _movementPositions[0].Direction!.Name;
    public string RightDirection => _movementPositions[^1].Direction!.Name;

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
    public bool ShowDi => InspectedAction?.Picker == PickerKind.Di;
    public bool ShowHint => !ShowParameters && !ShowJump && !ShowDi && ParameterHint is not null;
    public bool CanArmCancel => InspectedAction?.CanArmCancel == true;
    public bool HasParameters => ShowParameters || ShowJump || ShowHint || CanArmCancel;
    public IReadOnlyList<SpatialOption> JumpOptions => BattleParameters.Jump;
    public IReadOnlyList<SpatialOption> DiOptions => BattleParameters.Di;
    public SpatialOption DiSelection
    {
        get => ShowDi && SpatialSelection is { } option ? option : BattleParameters.Di[4];
        set
        {
            if (!CanEdit || !BattleParameters.Di.Contains(value)) return;
            SelectAction(Di);
            SpatialSelection = value;
        }
    }

    public string CancelMarkHelp =>
        $"Отметка приёма позволяет отменить его позже в разрешённом окне. Заряд тратится при выборе отмены. " +
        $"При продолжении приёма или отсутствии окна заряд сохраняется. Зарядов: {(IsSecondPlayer ? RedFighter : BlueFighter).FreeCancels}.";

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

    public bool IsConfirmed => _window.IsComplete;
    public bool CanEdit => _window.CanSubmit;
    public bool CanLockIn => CanEdit && SelectedAction is { IsAvailable: true } &&
        (SelectedAction.Picker switch
        {
            PickerKind.Distance => SelectedDirection is not null && SelectedIntensity is not null,
            PickerKind.Jump or PickerKind.Di => SpatialSelection is not null,
            PickerKind.Pending => false,
            _ => true
        });
    public string ConfirmationHelp => InspectedAction?.AvailabilityText ?? (CanLockIn
        ? "Подтвердить выбор. Пробел работает при фокусе на арене или кнопке."
        : InspectedAction is null ? "Выберите действие." : "Выберите направление и дистанцию.");
    public bool HasSelectedAction => InspectedAction is not null;
    public string CurrentActionLabel => InspectedAction?.Name ?? "Выберите действие";
    public string? DecisionDescription => InspectedAction?.Description;
    public string DecisionSummary => IsConfirmed
        ? BattleText.DemoWindowComplete
        : string.Join(" · ", new[] { InspectedAction?.Name, SelectedDirection?.Name, SelectedIntensity?.Name,
            SpatialSelection?.Name, ArmCancel ? "Отмена отмечена" : null }.OfType<string>());
    public string? ParameterSummary => ShowParameters && SelectedDirection is not null
        ? $"{SelectedDirection.Name} · {SelectedIntensity!.Name}"
        : SpatialSelection?.Name;
    public bool ShowParameters => InspectedAction?.UsesMovementParameters == true;
    public string? ParameterHint => InspectedAction?.ParameterHint;

    public bool CancelCurrentSelection()
    {
        if (!CanEdit || !HasSelectedAction)
            return false;

        SelectAction(null);
        return true;
    }

    private void SelectAction(ActionOption? action)
    {
        if (InspectedAction == action || (action is not null &&
            (!CanEdit || (!ActionGroups.Any(group => group.Options.Contains(action)) && !ContextActions.Contains(action)))))
            return;

        if (InspectedAction is not null)
            InspectedAction.IsSelected = false;

        this.RaiseAndSetIfChanged(ref _inspectedAction, action, nameof(InspectedAction));
        this.RaisePropertyChanged(nameof(SelectedAction));
        this.RaiseAndSetIfChanged(ref _selectedPosition, null, nameof(SelectedPosition));
        this.RaisePropertyChanged(nameof(SelectedDirection));
        this.RaisePropertyChanged(nameof(SelectedIntensity));
        this.RaiseAndSetIfChanged(ref _spatialSelection, null, nameof(SpatialSelection));
        this.RaiseAndSetIfChanged(ref _armCancel, false, nameof(ArmCancel));

        if (action is not null)
        {
            action.IsSelected = true;
        }

        this.RaisePropertyChanged(nameof(ShowParameters));
        this.RaisePropertyChanged(nameof(ParameterHint));
        this.RaisePropertyChanged(nameof(ShowJump));
        this.RaisePropertyChanged(nameof(ShowDi));
        this.RaisePropertyChanged(nameof(ShowHint));
        this.RaisePropertyChanged(nameof(CanArmCancel));
        this.RaisePropertyChanged(nameof(HasParameters));
        RefreshDecisionPreview();
    }

    private void RefreshDecisionPreview()
    {
        this.RaisePropertyChanged(nameof(CanLockIn));
        this.RaisePropertyChanged(nameof(ConfirmationHelp));
        this.RaisePropertyChanged(nameof(DecisionSummary));
        this.RaisePropertyChanged(nameof(ParameterSummary));
        this.RaisePropertyChanged(nameof(DiSelection));
        this.RaisePropertyChanged(nameof(DecisionDescription));
        this.RaisePropertyChanged(nameof(HasSelectedAction));
        this.RaisePropertyChanged(nameof(CurrentActionLabel));
    }

    private void LockIn()
    {
        if (!CanLockIn || SelectedAction is not { } action || !_window.TryGetActivePlayer(out var player))
            return;

        if (!_window.TrySubmit(player, (action.Key, ShowParameters ? SelectedPosition : null)))
            return;

        SelectAction(null);
        RefreshWindow();
    }

    private void AcceptHandoff()
    {
        if (_window.AcceptHandoff())
        {
            LoadPlayerOptions();
            RefreshWindow();
        }
    }

    private FrameSnapshot CreateInitialSnapshot() =>
        _simulator.CreateSnapshot(_simulator.CreateInitialState());

    private void ResetDemo()
    {
        this.RaiseAndSetIfChanged(ref _snapshot, CreateInitialSnapshot(), nameof(Snapshot));
        SelectAction(null);
        _window = new(DemoBattleData.RequiredPlayers);
        LoadPlayerOptions();
        RefreshWindow();
    }

    private IReadOnlyList<MovementPosition> GetMovementPositions() =>
        DemoBattleData.MovementPositions(
            _window.TryGetActivePlayer(out var player) ? player.FacesRight : DemoBattleData.BluePlayer.FacesRight);

    private void LoadPlayerOptions()
    {
        this.RaiseAndSetIfChanged(ref _movementPositions,
            GetMovementPositions(), nameof(MovementPositions));
        this.RaisePropertyChanged(nameof(LeftDirection));
        this.RaisePropertyChanged(nameof(RightDirection));
    }

    private void RefreshWindow()
    {
        this.RaisePropertyChanged(nameof(CurrentPlayer));
        this.RaisePropertyChanged(nameof(IsSecondPlayer));
        this.RaisePropertyChanged(nameof(CancelMarkHelp));
        this.RaisePropertyChanged(nameof(IsHandoff));
        this.RaisePropertyChanged(nameof(HandoffMessage));
        this.RaisePropertyChanged(nameof(HandoffToSecondPlayer));
        this.RaisePropertyChanged(nameof(IsConfirmed));
        this.RaisePropertyChanged(nameof(CanEdit));
        this.RaisePropertyChanged(nameof(IsBlueActive));
        this.RaisePropertyChanged(nameof(IsRedActive));
        RefreshDecisionPreview();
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

public enum PickerKind { None, Distance, Jump, Di, Pending }

public sealed class ActionOption(string key, string name, string? iconKey,
    string description, string? parameterHint = null, string? unavailableReason = null,
    string? frameDetails = null, string? resourceCost = null, PickerKind picker = PickerKind.None,
    bool canArmCancel = false, bool implemented = true) : ReactiveObject
{
    private bool _isSelected;

    public string Key { get; } = key;
    public string Name { get; } = name;
    public string? IconKey { get; } = iconKey;
    public bool ExpandCompactLabel => Key is "jump" or "sweep" or "uppercut";
    public bool NeedsWideTile => Key is "energy-wave" or "hold";

    public string DisplayName => Key.StartsWith("air-", StringComparison.Ordinal) ? Name.Replace(' ', '\n') : Name;
    public string MediumDisplayName => Key switch
    {
        "air-dash" or "air-strike" or "air-block" or "energy-wave" => CompactDisplayName,
        _ => DisplayName
    };

    public string CompactDisplayName => Key switch
    {
        "jump" => "Прыж.",
        "air-dash" => "Возд.\nрывок",
        "wait" => "Ждать",
        "quick-strike" => "Быстр.\nудар",
        "heavy-strike" => "Сильн.\nудар",
        "sweep" => "Подсеч.",
        "uppercut" => "Апперк.",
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
    public string? AvailabilityText => !IsImplemented ? "Это действие пока доступно только для просмотра." :
        UnavailableReason is null ? null : UnavailableReason;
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
    public string? ParameterHint { get; } = parameterHint;

    public bool IsSelected
    {
        get => _isSelected;
        internal set => this.RaiseAndSetIfChanged(ref _isSelected, value);
    }
}
