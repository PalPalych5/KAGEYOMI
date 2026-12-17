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
            // Free Cancel requires a target action; its UI is outside Issue #8.
            BattleActionCatalog.FreeCancel => null,
            _ => prompt.AvailableChoices.FirstOrDefault(c => c.Kind == ChoiceKind.StartMove &&
                c.Action?.Id == key.Replace('-', '_'))
        };
    }

    public static DecisionChoice? CreateDecision(ActionOption? option, MovementPosition? position,
        FacingDirection facing, bool armCancel)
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
                switch (position.Intensity.Level)
                {
                    case 1: intensity = MoveIntensity.Low; break;
                    case 2: intensity = MoveIntensity.Medium; break;
                    case 3: intensity = MoveIntensity.High; break;
                    default: return null;
                }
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
