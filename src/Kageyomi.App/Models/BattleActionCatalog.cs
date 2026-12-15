using System.Collections.Generic;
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

    internal static IReadOnlyList<ActionGroup> CreateLocalGroups(PlayerDecisionPrompt? prompt)
    {
        ActionOption Option(string key, string name, string description, PickerKind kind = PickerKind.None,
            string? cost = null) => CreateOption(prompt, key, name, description, kind, cost);

        return
        [
            new("Перемещение",
            [
                Option("step", BattleText.Step, BattleText.StepDescription, PickerKind.Distance),
                Option("dash", "Рывок", "Быстро сблизиться или отступить.", PickerKind.Distance),
                Option("jump", "Прыжок", "Подняться в воздух с выбором направления и высоты.", PickerKind.Jump),
                Option("air-dash", "Воздушный рывок", "Скорректировать движение в воздухе.", PickerKind.Pending),
                Option("wait", BattleText.Wait, BattleText.WaitDescription)
            ]),
            new("Атака",
            [
                Option("quick-strike", "Быстрый удар", "Близкая атака для перехвата инициативы."),
                Option("heavy-strike", "Сильный удар", "Мощная атака с отбрасыванием."),
                Option("sweep", "Подсечка", "Низкая атака, способная сбить с ног."),
                Option("uppercut", "Апперкот", "Удар снизу вверх против прыжка."),
                Option("air-strike", "Воздушный удар", "Атаковать в воздухе."),
                Option("grab", "Захват", "Ближний приём, обходящий обычный блок.")
            ], ActionGroupRole.Attack),
            new("Защита",
            [
                Option("high-block", "Верхний блок", "Защита от верхних и подходящих средних атак."),
                Option("low-block", "Нижний блок", "Защита от нижних и подходящих средних атак."),
                Option("air-block", "Воздушный блок", "Защита в воздухе."),
                Option("dodge", "Уклонение", "Уйти от атаки коротким смещением.")
            ], ActionGroupRole.Defense),
            new("Супер",
            [
                Option("energy-wave", "Энергетическая волна", "Прямолинейная дальняя атака.",
                    cost: "Стоимость · полная шкала «Супер»")
            ], ActionGroupRole.Special)
        ];
    }

    internal static IReadOnlyList<ActionOption> CreateContextActions(PlayerDecisionPrompt? prompt) =>
    [
        CreateOption(prompt, Di, "DI", "Влияет на направление отбрасывания после удара.", PickerKind.Di),
        CreateOption(prompt, Burst, "Всплеск", "Попытка выйти из комбо в разрешённом состоянии.", cost: "Стоимость · полная шкала «Всплеск»"),
        CreateOption(prompt, Hold, "Продолжить", "Сохранить выполнение текущего приёма."),
        CreateOption(prompt, FreeCancel, "Отменить приём", "Прервать отмеченный приём в разрешённом окне.", cost: "Стоимость · один заряд отмены"),
        CreateOption(prompt, Getup, "Подъём", "Восстановиться после падения на месте."),
        CreateOption(prompt, TechRoll, "Перекат", "Восстановиться после падения со смещением.")
    ];

    private static ActionOption CreateOption(PlayerDecisionPrompt? prompt, string key, string name,
        string description, PickerKind kind = PickerKind.None, string? cost = null)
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

        return new ActionOption(key, name, key, description,
            parameterHint: kind == PickerKind.Pending ? "Параметры действия недоступны." : null,
            unavailableReason: unavailable, frameDetails: frameDetails, resourceCost: cost,
            picker: kind, canArmCancel: choice?.CanArmFreeCancel == true, implemented: implemented)
        {
            CoreChoice = choice
        };
    }
}
