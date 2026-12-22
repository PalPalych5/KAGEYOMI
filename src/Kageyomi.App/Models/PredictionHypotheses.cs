using System;
using System.Collections.Generic;
using System.Linq;
using Kageyomi.Core;

namespace Kageyomi.App.Models;

/// <summary>Гипотезы только из публичного окна решений, без доступа к подтверждённым командам.</summary>
internal static class PredictionHypotheses
{
    internal static IReadOnlyList<PredictionHypothesis> Create(PlayerDecisionPrompt? prompt, FighterSnapshot fighter)
    {
        if (prompt is null)
            return Array.Empty<PredictionHypothesis>();

        var options = new List<PredictionHypothesis>();
        foreach (var choice in prompt.AvailableChoices.Where(choice => choice.IsAvailable))
        {
            switch (choice.Kind)
            {
                case ChoiceKind.Continue:
                    options.Add(new("Продолжить", choice.Description, DecisionChoice.Continue()));
                    break;
                case ChoiceKind.Burst:
                    options.Add(new("Всплеск", choice.Description, DecisionChoice.Burst()));
                    break;
                case ChoiceKind.ReactWithDI:
                    var directions = choice.AllowedDIDirections.Count > 0
                        ? choice.AllowedDIDirections : Enum.GetValues<DIDirection>();
                    foreach (var direction in directions)
                        options.Add(new($"Отбрасывание · {BattleParameters.GetDiDirectionName(direction)}",
                            choice.Description, DecisionChoice.ReactWithDI(direction)));
                    break;
                case ChoiceKind.StartMove:
                case ChoiceKind.FreeCancel:
                    AddActionOptions(options, choice, fighter.FreeCancelCharges);
                    break;
            }
        }

        return options.Distinct().ToArray();
    }

    private static void AddActionOptions(List<PredictionHypothesis> options, AvailableChoice choice, int charges)
    {
        if (choice.Action is not { } action)
            return;

        IReadOnlyList<MoveDirection> directions = choice.AllowedDirections.Count > 0
            ? choice.AllowedDirections : [MoveDirection.Neutral];
        IReadOnlyList<MoveIntensity> intensities = choice.AllowedIntensities.Count > 0
            ? choice.AllowedIntensities : [MoveIntensity.Medium];
        bool cancelling = choice.Kind == ChoiceKind.FreeCancel;
        string actionName = BattleActionCatalog.GetActionDisplayName(action.Id);
        if (cancelling)
            actionName = $"Отмена → {actionName}";

        foreach (var direction in directions)
        foreach (var intensity in intensities)
        {
            var name = actionName;
            if (choice.AllowedDirections.Count > 0)
                name += $" · {DirectionName(direction)}";
            if (choice.AllowedIntensities.Count > 0)
                name += $" · {IntensityName(intensity)}";

            DecisionChoice CreateDecision(bool arm) => cancelling
                ? DecisionChoice.FreeCancel(action.Id, direction, intensity, arm)
                : DecisionChoice.StartMove(action.Id, direction, intensity, arm);

            options.Add(new(name, choice.Description, CreateDecision(false)));
            if (choice.CanArmFreeCancel && charges >= (cancelling ? 2 : 1))
                options.Add(new(name + " · с отменой", choice.Description, CreateDecision(true)));
        }
    }

    private static string DirectionName(MoveDirection direction) => direction switch
    {
        MoveDirection.Forward => "вперёд",
        MoveDirection.Backward => "назад",
        _ => "на месте"
    };

    private static string IntensityName(MoveIntensity intensity) => intensity switch
    {
        MoveIntensity.Low => "малая",
        MoveIntensity.High => "большая",
        _ => "средняя"
    };
}
