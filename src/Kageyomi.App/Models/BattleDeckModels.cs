using System;
using System.Collections.Generic;
using System.Linq;
using Kageyomi.App.Localization;
using Kageyomi.Core;
using ReactiveUI;

namespace Kageyomi.App.ViewModels;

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
