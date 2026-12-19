using System;
using System.Collections.Generic;
using System.Linq;
using Kageyomi.App.Localization;
using Kageyomi.App.ViewModels;
using Kageyomi.Core;

namespace Kageyomi.App.Models;

internal static class BattleActionCatalog
{
    internal const string Di = "di";
    internal const string Burst = "burst";
    internal const string Hold = "hold";
    internal const string FreeCancel = "free-cancel";
    internal const string Getup = "getup";
    internal const string TechRoll = "tech-roll";

    private static readonly (string Name, ActionGroupRole Role, (string Key, string Name, string Description)[] Entries)[] Groups =
    [
        ("Перемещение", ActionGroupRole.Movement,
        [
            ("step", BattleText.Step, BattleText.StepDescription),
            ("dash", "Рывок", "Быстро сблизиться или отступить."),
            ("jump", "Прыжок", "Подняться в воздух с выбором направления и высоты."),
            ("air-dash", "Воздушный рывок", "Скорректировать движение в воздухе."),
            ("wait", BattleText.Wait, BattleText.WaitDescription)
        ]),
        ("Атака", ActionGroupRole.Attack,
        [
            ("quick-strike", "Быстрый удар", "Близкая атака для перехвата инициативы."),
            ("heavy-strike", "Сильный удар", "Мощная атака с отбрасыванием."),
            ("sweep", "Подсечка", "Низкая атака, способная сбить с ног."),
            ("uppercut", "Апперкот", "Удар снизу вверх против прыжка."),
            ("air-strike", "Воздушный удар", "Атаковать в воздухе."),
            ("grab", "Захват", "Ближний приём, обходящий обычный блок.")
        ]),
        ("Защита", ActionGroupRole.Defense,
        [
            ("high-block", "Верхний блок", "Защита от верхних и подходящих средних атак."),
            ("low-block", "Нижний блок", "Защита от нижних и подходящих средних атак."),
            ("air-block", "Воздушный блок", "Защита в воздухе."),
            ("dodge", "Уклонение", "Уйти от атаки коротким смещением.")
        ]),
        ("Супер", ActionGroupRole.Special,
        [
            ("energy-wave", "Энергетическая волна", "Прямолинейная дальняя атака.")
        ])
    ];

    private static readonly (string Key, string Name, string Description, string? Cost)[] ContextEntries =
    [
        (Di, "DI", "Влияет на направление отбрасывания после удара.", null),
        (Burst, "Всплеск", "Попытка выйти из комбо в разрешённом состоянии.", "Стоимость · полная шкала «Всплеск»"),
        (Hold, "Продолжить", "Сохранить выполнение текущего приёма.", null),
        (FreeCancel, "Отменить приём", "Прервать отмеченный приём в разрешённом окне.", "Стоимость · один заряд отмены"),
        (Getup, "Подъём", "Восстановиться после падения на месте.", null),
        (TechRoll, "Перекат", "Восстановиться после падения со смещением.", null)
    ];

    internal static IReadOnlyList<ActionGroup> CreateLocalGroups(PlayerDecisionPrompt? prompt) =>
        Groups
            .Select(group => new ActionGroup(
                group.Name,
                group.Entries
                    .Select(entry => CreateOption(prompt, entry.Key, entry.Name, entry.Description))
                    .ToArray(),
                group.Role))
            .ToArray();

    internal static IReadOnlyList<ActionOption> CreateContextActions(PlayerDecisionPrompt? prompt) =>
        ContextEntries
            .Select(entry => CreateOption(prompt, entry.Key, entry.Name, entry.Description, entry.Cost))
            .ToArray();

    internal static string GetActionDisplayName(string? actionId)
    {
        if (string.IsNullOrWhiteSpace(actionId))
            return string.Empty;

        string key = actionId.Replace('_', '-');
        foreach (var group in Groups)
        {
            foreach (var entry in group.Entries)
            {
                if (string.Equals(entry.Key, key, StringComparison.Ordinal))
                    return entry.Name;
            }
        }

        return key;
    }

    private static ActionOption CreateOption(PlayerDecisionPrompt? prompt, string key, string name,
        string description, string? cost = null)
    {
        var choice = BattleDecisionAdapter.FindChoice(prompt, key);
        bool implemented = choice is not null && choice.UnavailableReason != UnavailableReason.NotImplemented;
        string? unavailable = choice switch
        {
            null => "Действие недоступно в текущем окне.",
            { IsAvailable: true } => null,
            _ => choice.UnavailableMessage ?? "Действие недоступно."
        };
        string? frameDetails = choice?.Action is { } action
            ? $"Длительность: {action.TotalFrames} кадров ({action.StartupFrames}/{action.ActiveFrames}/{action.RecoveryFrames})"
            : null;
        PickerKind picker = ResolvePicker(key, choice);
        string? resourceCost = cost ?? FormatResourceCost(choice?.Action);

        return new ActionOption(key, name, key, description,
            unavailableReason: unavailable,
            frameDetails: frameDetails,
            resourceCost: resourceCost,
            picker: picker,
            canArmCancel: choice?.CanArmFreeCancel == true,
            implemented: implemented)
        {
            CoreChoice = choice
        };
    }

    private static PickerKind ResolvePicker(string key, AvailableChoice? choice)
    {
        if (key == Di)
            return PickerKind.Di;

        if (choice is not { Kind: ChoiceKind.StartMove, Action: not null })
            return PickerKind.None;

        var directions = choice.AllowedDirections;
        var intensities = choice.AllowedIntensities;

        if (directions.Count > 0 && intensities.Count > 0)
        {
            return directions.Contains(MoveDirection.Neutral)
                ? PickerKind.Jump
                : PickerKind.Distance;
        }

        return directions.Count > 0 ? PickerKind.Direction : PickerKind.None;
    }

    private static string? FormatResourceCost(ActionDefinition? action)
    {
        if (action is null)
            return null;

        var cost = action.ResourceCost;
        var parts = new List<string>();
        if (cost.SuperCost > 0)
            parts.Add($"Супер: {cost.SuperCost}");
        if (cost.BurstCost > 0)
            parts.Add($"Всплеск: {cost.BurstCost}");
        if (cost.FreeCancelCost > 0)
            parts.Add($"Отмена: {cost.FreeCancelCost}");
        if (cost.AirOptionCost > 0)
            parts.Add(cost.AirOptionCost == 1
                ? "1 воздушная возможность"
                : $"{cost.AirOptionCost} воздушных возможностей");

        return parts.Count == 0 ? null : "Стоимость · " + string.Join(", ", parts);
    }
}
