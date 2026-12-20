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
            ("air-block", "Воздушный блок", "Блокирование в воздухе."),
            ("dodge", "Уклонение", "Уйти от атаки коротким смещением.")
        ]),
        ("Супер", ActionGroupRole.Special,
        [
            ("energy-wave", "Энергетическая волна", "Прямолинейная дальняя атака.")
        ])
    ];

    internal static IReadOnlyList<ActionGroup> CreateLocalGroups(PlayerDecisionPrompt? prompt) =>
        Groups
            .Select(group => new ActionGroup(
                group.Name,
                group.Entries
                    .Select(entry => CreateLocalOption(prompt, entry.Key, entry.Name, entry.Description))
                    .ToArray(),
                group.Role))
            .ToArray();

    internal static IReadOnlyList<ActionOption> CreateContextActions(PlayerDecisionPrompt? prompt)
    {
        bool freeCancel = prompt?.Reasons.Contains(DecisionReason.FreeCancelOpportunity) == true;
        bool hitCancel = prompt?.Reasons.Contains(DecisionReason.HitCancelOpportunity) == true;
        bool reaction = prompt?.Reasons.Any(reason =>
            reason is DecisionReason.HitReaction or DecisionReason.BurstOpportunity) == true;
        bool wakeup = prompt?.Reasons.Contains(DecisionReason.Wakeup) == true;
        bool continuation = prompt?.Reasons.Contains(DecisionReason.Continuation) == true;

        var (holdName, holdDescription) = (freeCancel || hitCancel)
            ? ("Оставить приём", freeCancel
                ? "Не отменять приём; заряд отмены сохранится."
                : "Не прерывать приём; заряд отмены не тратится.")
            : reaction
                ? ("Продолжить", "Продолжить восстановление без изменения отбрасывания и без Всплеска.")
                : continuation
                    ? ("Продолжить", "Продолжить расчёт оставшихся кадров.")
                    : ("Продолжить", "Сохранить текущее состояние.");

        return new[]
        {
            CreateContextOption(
                prompt, Di, "Отбрасывание", "Повлиять на направление отбрасывания после попадания.", null, wakeup),
            CreateContextOption(
                prompt, Burst, "Всплеск", "Выйти из серии и оттолкнуть соперника.",
                "Стоимость: вся шкала «Всплеск»", wakeup),
            CreateContextOption(
                prompt, Hold, holdName, holdDescription, null, wakeup),
            CreateContextOption(
                prompt, Getup, "Подъём", "Встать на месте после падения.", null, wakeup),
            CreateContextOption(
                prompt, TechRoll, "Перекат", "Встать со смещением в выбранную сторону.", null, wakeup)
        };
    }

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

        return key switch
        {
            Burst => "Всплеск",
            Di => "Отбрасывание",
            Hold => "Продолжить",
            Getup => "Подъём",
            TechRoll => "Перекат",
            _ => key
        };
    }

    private static ActionOption CreateLocalOption(
        PlayerDecisionPrompt? prompt,
        string key,
        string name,
        string description)
    {
        var choice = BattleDecisionAdapter.FindChoice(prompt, key);
        bool implemented = choice is not null && choice.UnavailableReason != UnavailableReason.NotImplemented;
        string? unavailable = DescribeActionUnavailable(choice, choice?.Action);
        string? frameDetails = choice?.Action is { } action
            ? $"Длительность: {action.TotalFrames} кадров ({action.StartupFrames}/{action.ActiveFrames}/{action.RecoveryFrames})"
            : null;
        PickerKind picker = ResolvePicker(key, choice);
        string? resourceCost = FormatResourceCost(choice?.Action, choice?.Kind);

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

    private static ActionOption CreateContextOption(
        PlayerDecisionPrompt? prompt,
        string key,
        string name,
        string description,
        string? cost,
        bool wakeup)
    {
        var choice = BattleDecisionAdapter.FindChoice(prompt, key);
        bool implemented = choice?.UnavailableReason != UnavailableReason.NotImplemented;
        string? unavailable = choice is { IsAvailable: true }
            ? null
            : DescribeContextUnavailable(key, choice, wakeup);

        return new ActionOption(key, name, key, description,
            unavailableReason: unavailable,
            resourceCost: cost,
            picker: ResolvePicker(key, choice),
            canArmCancel: false,
            implemented: implemented)
        {
            CoreChoice = choice
        };
    }

    private static string? DescribeContextUnavailable(string key, AvailableChoice? choice, bool wakeup)
    {
        if (key == Hold)
        {
            if (wakeup)
                return "Во время подъёма выберите «Подъём» или «Перекат».";
            return "Сейчас нечего продолжать.";
        }

        if (key == Di)
            return "Доступно при оглушении или падении.";

        if (key == Burst)
        {
            return choice?.UnavailableReason == UnavailableReason.InsufficientBurst
                ? "Шкала «Всплеск» не заполнена."
                : "Доступно при оглушении или падении.";
        }

        if (key is Getup or TechRoll)
            return "Доступно после падения, когда можно подняться.";

        return "Действие сейчас недоступно.";
    }

    private static string? DescribeActionUnavailable(AvailableChoice? choice, ActionDefinition? action)
    {
        if (choice is null)
            return "Действие недоступно в этом окне.";
        if (choice.IsAvailable)
            return null;

        return choice.UnavailableReason switch
        {
            UnavailableReason.NotImplemented => "Действие пока не реализовано.",
            UnavailableReason.MoveInProgress => "Сейчас выполняется другое действие.",
            UnavailableReason.InHitstun => "Недоступно при оглушении.",
            UnavailableReason.InBlockstun => "Недоступно при блоке.",
            UnavailableReason.InKnockdown => "Недоступно, пока идёт подъём.",
            UnavailableReason.WrongGroundState => DescribeWrongState(action),
            UnavailableReason.InsufficientSuper => "Не хватает шкалы «Супер».",
            UnavailableReason.InsufficientBurst => "Шкала «Всплеск» не заполнена.",
            UnavailableReason.NoAirOptions => "Воздушный рывок уже использован до приземления.",
            UnavailableReason.NoFreeCancelCharges => "Не осталось зарядов отмены.",
            UnavailableReason.MoveNotCancelable => "Приём нельзя отменить в этом окне.",
            UnavailableReason.NotInDecisionWindow => "Сейчас нет окна выбора.",
            UnavailableReason.InvalidParameters => "Недопустимые параметры действия.",
            UnavailableReason.MatchFinished => "Матч завершён.",
            _ => "Действие сейчас недоступно."
        };
    }

    private static string DescribeWrongState(ActionDefinition? action)
    {
        if (action is null)
            return "Недоступно в этом положении.";
        if (action.AllowedStates.HasFlag(AllowedFighterState.Knockdown))
            return "Доступно после падения.";
        if (action.AllowedStates == AllowedFighterState.Air)
            return "Доступно только в воздухе.";
        if (action.AllowedStates == AllowedFighterState.Ground)
            return "Доступно только на земле.";
        return "Недоступно в этом положении.";
    }

    private static PickerKind ResolvePicker(string key, AvailableChoice? choice)
    {
        if (key == Di)
            return PickerKind.Di;

        if (choice is not { Action: not null } ||
            choice.Kind is not (ChoiceKind.StartMove or ChoiceKind.FreeCancel))
        {
            return PickerKind.None;
        }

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

    private static string? FormatResourceCost(ActionDefinition? action, ChoiceKind? kind = null)
    {
        var parts = new List<string>();
        if (kind == ChoiceKind.FreeCancel)
            parts.Add("1 заряд");
        if (action is not null)
        {
            var cost = action.ResourceCost;
            if (cost.SuperCost > 0)
                parts.Add($"Супер {cost.SuperCost}");
            if (cost.BurstCost > 0)
                parts.Add($"Всплеск {cost.BurstCost}");
            if (cost.FreeCancelCost > 0)
                parts.Add($"Отмена {cost.FreeCancelCost}");
            if (cost.AirOptionCost > 0)
                parts.Add(cost.AirOptionCost == 1
                    ? "1 воздушная возможность"
                    : $"{cost.AirOptionCost} воздушных возможностей");
        }

        if (parts.Count == 0)
            return null;

        return "Стоимость: " + string.Join(" · ", parts);
    }
}
