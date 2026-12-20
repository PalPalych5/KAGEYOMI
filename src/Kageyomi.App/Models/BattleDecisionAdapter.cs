using System;
using System.Linq;
using Kageyomi.App.ViewModels;
using Kageyomi.Core;

namespace Kageyomi.App.Models;

internal static class BattleDecisionAdapter
{
    public static AvailableChoice? FindChoice(PlayerDecisionPrompt? prompt, string key)
    {
        if (prompt is null) return null;

        return key switch
        {
            BattleActionCatalog.Di => prompt.AvailableChoices.FirstOrDefault(c => c.Kind == ChoiceKind.ReactWithDI),
            BattleActionCatalog.Burst => prompt.AvailableChoices.FirstOrDefault(c => c.Kind == ChoiceKind.Burst),
            BattleActionCatalog.Hold => prompt.AvailableChoices.FirstOrDefault(c => c.Kind == ChoiceKind.Continue),
            BattleActionCatalog.Getup => FindActionChoice(prompt, "getup", ChoiceKind.StartMove),
            BattleActionCatalog.TechRoll => FindActionChoice(prompt, "tech_roll", ChoiceKind.StartMove),
            _ => FindActionChoice(prompt, key.Replace('-', '_'))
        };
    }

    /// <summary>
    /// Находит действие в панели приёмов. В обычном окне это StartMove,
    /// а в окне отмены Core отдаёт те же действия как FreeCancel.
    /// </summary>
    internal static AvailableChoice? FindActionChoice(
        PlayerDecisionPrompt? prompt,
        string actionId,
        ChoiceKind? requiredKind = null)
    {
        if (prompt is null) return null;

        return prompt.AvailableChoices.FirstOrDefault(choice =>
            choice.Action is not null &&
            string.Equals(choice.Action.Id, actionId, StringComparison.Ordinal) &&
            (requiredKind is { } kind
                ? choice.Kind == kind
                : choice.Kind is ChoiceKind.StartMove or ChoiceKind.FreeCancel));
    }

    public static DecisionChoice? CreateDecision(
        ActionOption? option,
        MovementPosition? position,
        FacingDirection facing,
        bool armCancel,
        SpatialOption? jump = null,
        DirectionPosition? directionPosition = null,
        SpatialOption? diOption = null)
    {
        if (option?.CoreChoice is not { IsAvailable: true } choice) return null;

        switch (choice.Kind)
        {
            case ChoiceKind.Continue:
                return DecisionChoice.Continue();
            case ChoiceKind.Burst:
                return DecisionChoice.Burst();
            case ChoiceKind.ReactWithDI:
                return CreateDiDecision(choice, diOption);
            case ChoiceKind.StartMove:
            case ChoiceKind.FreeCancel:
                return CreateActionDecision(option, choice, position, facing, armCancel, jump, directionPosition);
            default:
                return null;
        }
    }

    private static DecisionChoice? CreateDiDecision(AvailableChoice choice, SpatialOption? option)
    {
        // В радиальной схеме нейтраль показана выбранной по умолчанию,
        // поэтому отсутствие явного выбора означает нейтральное направление.
        var selected = option ?? BattleParameters.GetDiOption(DIDirection.Neutral);
        if (!BattleParameters.Di.Contains(selected)) return null;

        DIDirection direction;
        try
        {
            direction = BattleParameters.GetDiDirection(selected);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }

        if (choice.AllowedDIDirections.Count > 0 && !choice.AllowedDIDirections.Contains(direction))
            return null;

        return DecisionChoice.ReactWithDI(direction);
    }

    private static DecisionChoice? CreateActionDecision(
        ActionOption option,
        AvailableChoice choice,
        MovementPosition? position,
        FacingDirection facing,
        bool armCancel,
        SpatialOption? jump,
        DirectionPosition? directionPosition)
    {
        if (choice.Action is not { } action) return null;

        var direction = MoveDirection.Neutral;
        var intensity = MoveIntensity.Medium;

        switch (option.Picker)
        {
            case PickerKind.None:
                break;
            case PickerKind.Distance:
                if (position is null || position.IsNeutral || position.Intensity is null) return null;
                direction = position.PointsLeft == (facing == FacingDirection.Left)
                    ? MoveDirection.Forward : MoveDirection.Backward;
                try
                {
                    intensity = BattleParameters.FromIntensityLevel(position.Intensity.Level);
                }
                catch (ArgumentOutOfRangeException)
                {
                    return null;
                }
                break;
            case PickerKind.Jump:
                if (jump is null) return null;
                try
                {
                    direction = BattleParameters.GetJumpDirection(jump);
                    intensity = BattleParameters.GetJumpIntensity(jump);
                }
                catch (ArgumentOutOfRangeException)
                {
                    return null;
                }
                break;
            case PickerKind.Direction:
                if (directionPosition is null) return null;
                direction = directionPosition.Direction;
                break;
            default:
                return null;
        }

        if (choice.AllowedDirections.Count > 0 && !choice.AllowedDirections.Contains(direction)) return null;
        if (choice.AllowedIntensities.Count > 0 && !choice.AllowedIntensities.Contains(intensity)) return null;
        if (armCancel && !choice.CanArmFreeCancel) return null;

        return choice.Kind == ChoiceKind.FreeCancel
            ? DecisionChoice.FreeCancel(action.Id, direction, intensity, armCancel)
            : DecisionChoice.StartMove(action.Id, direction, intensity, armCancel);
    }
}
