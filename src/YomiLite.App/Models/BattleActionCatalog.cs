using System.Collections.Generic;
using YomiLite.App.Localization;
using YomiLite.App.ViewModels;

namespace YomiLite.App.Models;

internal static class BattleActionCatalog
{
    internal const string Di = "di";
    internal const string Burst = "burst";
    internal const string Hold = "hold";
    internal const string FreeCancel = "free-cancel";
    internal const string Getup = "getup";
    internal const string TechRoll = "tech-roll";

    internal static IReadOnlyList<ActionGroup> CreateLocalGroups()
    {
        return
        [
            new("Перемещение",
            [
                Option("step", BattleText.Step, BattleText.StepDescription, PickerKind.Distance, implemented: true),
                Option("dash", "Рывок", "Быстро сблизиться или отступить.", PickerKind.Distance),
                Option("jump", "Прыжок", "Прыжок с выбором направления и высоты.", PickerKind.Jump),
                Option("air-dash", "Воздушный рывок", "Скорректировать движение в воздухе.", PickerKind.Pending),
                Option("wait", BattleText.Wait, BattleText.WaitDescription, implemented: true)
            ]),
            new("Атака",
            [
                Option("quick-strike", "Быстрый удар", "Близкая атака для перехвата инициативы."),
                Option("heavy-strike", "Сильный удар", "Мощная атака с отбрасыванием.", mark: true),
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

    internal static IReadOnlyList<ActionOption> CreateContextActions() =>
    [
        Option(Di, "DI", "Влияет на направление отбрасывания после удара.", PickerKind.Di),
        Option(Burst, "Всплеск", "Попытка выйти из комбо в разрешённом состоянии.", cost: "Стоимость · полная шкала «Всплеск»"),
        Option(Hold, "Продолжить", "Продолжить текущий приём без расхода заряда."),
        Option(FreeCancel, "Отменить приём", "Прервать отмеченный приём в разрешённом окне.", cost: "Стоимость · один заряд отмены"),
        Option(Getup, "Подъём", "Восстановиться после падения на месте."),
        Option(TechRoll, "Перекат", "Восстановиться после падения со смещением.")
    ];

    private static ActionOption Option(string key, string name, string description, PickerKind kind = PickerKind.None,
        string? cost = null, bool mark = false, bool implemented = false) =>
        new(key, name, key, description,
            parameterHint: kind == PickerKind.Pending ? "Параметры воздушного рывка ещё не согласованы." : null,
            resourceCost: cost, picker: kind, canArmCancel: mark, implemented: implemented);
}
