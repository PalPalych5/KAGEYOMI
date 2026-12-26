using System.Collections.Generic;
using System.Linq;
using Kageyomi.App.ViewModels;
using Kageyomi.Core;

namespace Kageyomi.App.Models;

/// <summary>
/// Состояние редактирования боевой колоды: переключение между собственным ходом и гипотезой соперника,
/// хранение снимков выбора и преобразование параметров приёма в/из <see cref="DecisionChoice"/>.
/// Не зависит от Avalonia и ReactiveUI.
/// </summary>
internal sealed class BattleDeckSelection
{
    public sealed record Snapshot(
        string? ActionKey,
        MovementPosition? Position,
        SpatialOption? Spatial,
        DirectionPosition? DirectionPosition,
        bool ArmCancel,
        DecisionChoice? BuiltDecision);

    public sealed record ResolvedSelection(
        ActionOption? Option,
        MovementPosition? Position,
        SpatialOption? Spatial,
        DirectionPosition? DirectionPosition,
        bool ArmCancel);

    public bool IsEditingOpponentHypothesis { get; set; }
    public Snapshot? OwnSnapshot { get; set; }
    public Snapshot? OpponentSnapshot { get; set; }

    public bool ResetModeAndSnapshots()
    {
        bool wasEditingOpponent = IsEditingOpponentHypothesis;
        IsEditingOpponentHypothesis = false;
        OwnSnapshot = null;
        OpponentSnapshot = null;
        return wasEditingOpponent;
    }

    public static ActionOption? FindAvailableOption(
        IReadOnlyList<ActionGroup> actionGroups,
        IReadOnlyList<ActionOption> contextActions,
        string? actionKey)
    {
        if (actionKey is null)
            return null;

        return actionGroups.SelectMany(g => g.Options)
            .Concat(contextActions)
            .FirstOrDefault(o => o.Key == actionKey && o.IsAvailable);
    }

    public static string? ActionKeyFromChoice(DecisionChoice choice) => choice switch
    {
        DecisionChoice.StartMoveChoice m => m.ActionId.Replace('_', '-'),
        DecisionChoice.FreeCancelChoice c => c.NextActionId.Replace('_', '-'),
        DecisionChoice.BurstChoice => BattleActionCatalog.Burst,
        DecisionChoice.ContinueChoice => BattleActionCatalog.Hold,
        DecisionChoice.ReactWithDIChoice => BattleActionCatalog.Di,
        _ => null
    };

    public static ResolvedSelection ResolveFromSnapshot(
        Snapshot saved,
        ActionOption? option,
        IReadOnlyList<MovementPosition> movementPositions,
        IReadOnlyList<SpatialOption> diOptions,
        IReadOnlyList<SpatialOption> jumpOptions,
        IReadOnlyList<DirectionPosition> directionPositions)
    {
        var position = saved.Position is { } pos && movementPositions.Contains(pos) ? pos : null;
        var spatial = saved.Spatial is { } sp &&
            (option?.Picker == PickerKind.Di
                ? diOptions.Contains(sp)
                : option?.Picker == PickerKind.Jump && jumpOptions.Contains(sp))
            ? sp
            : null;
        var directionPosition = saved.DirectionPosition is { } dp && directionPositions.Contains(dp) ? dp : null;
        var armCancel = saved.ArmCancel && option?.CanArmCancel == true;

        return new ResolvedSelection(option, position, spatial, directionPosition, armCancel);
    }

    public static ResolvedSelection ResolveFromChoice(
        ActionOption option,
        DecisionChoice choice,
        FacingDirection facing,
        IReadOnlyList<MovementPosition> movementPositions,
        IReadOnlyList<SpatialOption> diOptions,
        IReadOnlyList<SpatialOption> jumpOptions,
        IReadOnlyList<DirectionPosition> directionPositions)
    {
        MovementPosition? position = null;
        SpatialOption? spatial = null;
        DirectionPosition? directionPosition = null;
        bool armCancel = false;

        if (choice is DecisionChoice.ReactWithDIChoice diChoice)
        {
            spatial = diOptions.FirstOrDefault(o =>
                BattleDecisionAdapter.CreateDecision(option, null, facing, false, diOption: o) == diChoice);
        }
        else if (choice is DecisionChoice.StartMoveChoice sm)
        {
            armCancel = sm.ArmFreeCancel && option.CanArmCancel;
            (position, spatial, directionPosition) = ResolveMoveParameters(
                option, sm.Direction, sm.Intensity, facing, armCancel, movementPositions, jumpOptions, directionPositions);
        }
        else if (choice is DecisionChoice.FreeCancelChoice fc)
        {
            armCancel = fc.ArmFreeCancel && option.CanArmCancel;
            (position, spatial, directionPosition) = ResolveMoveParameters(
                option, fc.Direction, fc.Intensity, facing, armCancel, movementPositions, jumpOptions, directionPositions);
        }

        return new ResolvedSelection(option, position, spatial, directionPosition, armCancel);
    }

    private static (MovementPosition? Position, SpatialOption? Spatial, DirectionPosition? DirectionPosition)
        ResolveMoveParameters(
            ActionOption option,
            MoveDirection direction,
            MoveIntensity intensity,
            FacingDirection facing,
            bool armCancel,
            IReadOnlyList<MovementPosition> movementPositions,
            IReadOnlyList<SpatialOption> jumpOptions,
            IReadOnlyList<DirectionPosition> directionPositions)
    {
        bool wantLeft = direction == MoveDirection.Forward
            ? facing == FacingDirection.Left
            : direction == MoveDirection.Backward && facing != FacingDirection.Left;

        if (option.UsesMovementParameters && movementPositions.Count > 0)
        {
            var position = movementPositions.FirstOrDefault(p =>
                (direction == MoveDirection.Neutral && p.IsNeutral)
                || (!p.IsNeutral && p.PointsLeft == wantLeft && p.Intensity?.Level == IntensityLevel(intensity)))
                ?? movementPositions.FirstOrDefault();
            return (position, null, null);
        }

        if (option.Picker == PickerKind.Jump && jumpOptions.Count > 0)
        {
            var spatial = jumpOptions.FirstOrDefault(j =>
                BattleDecisionAdapter.CreateDecision(option, null, facing, armCancel, jump: j)
                is DecisionChoice.StartMoveChoice jc && jc.Direction == direction && jc.Intensity == intensity)
                ?? jumpOptions.FirstOrDefault();
            return (null, spatial, null);
        }

        if (option.Picker == PickerKind.Direction && directionPositions.Count > 0)
        {
            var directionPosition = directionPositions.FirstOrDefault(d =>
                (direction == MoveDirection.Neutral && !d.PointsLeft)
                || (direction != MoveDirection.Neutral && d.PointsLeft == wantLeft))
                ?? directionPositions.FirstOrDefault();
            return (null, null, directionPosition);
        }

        return (null, null, null);
    }

    private static int IntensityLevel(MoveIntensity intensity) => intensity switch
    {
        MoveIntensity.Low => 1,
        MoveIntensity.High => 3,
        _ => 2
    };
}
