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
            // Свободная отмена требует выбранный приём; её интерфейс вне Issue #8.
            BattleActionCatalog.FreeCancel => null,
            _ => prompt.AvailableChoices.FirstOrDefault(c => c.Kind == ChoiceKind.StartMove &&
                c.Action?.Id == key.Replace('-', '_'))
        };
    }

    public static DecisionChoice? CreateDecision(
        ActionOption? option,
        MovementPosition? position,
        FacingDirection facing,
        bool armCancel,
        SpatialOption? jump = null,
        DirectionPosition? directionPosition = null)
    {
        if (option?.CoreChoice is not { IsAvailable: true } choice) return null;
        if (choice.Kind == ChoiceKind.Continue) return DecisionChoice.Continue();
        if (choice.Kind != ChoiceKind.StartMove || choice.Action is not { } action) return null;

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
        return DecisionChoice.StartMove(action.Id, direction, intensity, armCancel);
    }
}
