using System;
using System.Collections.Generic;
using Kageyomi.App.Models;
using Kageyomi.App.ViewModels;
using Kageyomi.Core;
using Xunit;

namespace Kageyomi.App.Tests;

public sealed class BattleDeckSelectionTests
{
    [Fact]
    public void ActionKeyFromChoice_MapsAllSupportedKinds()
    {
        Assert.Equal("quick-strike", BattleDeckSelection.ActionKeyFromChoice(DecisionChoice.StartMove("quick_strike")));
        Assert.Equal("heavy-strike", BattleDeckSelection.ActionKeyFromChoice(DecisionChoice.FreeCancel("heavy_strike")));
        Assert.Equal(BattleActionCatalog.Burst, BattleDeckSelection.ActionKeyFromChoice(DecisionChoice.Burst()));
        Assert.Equal(BattleActionCatalog.Hold, BattleDeckSelection.ActionKeyFromChoice(DecisionChoice.Continue()));
        Assert.Equal(BattleActionCatalog.Di, BattleDeckSelection.ActionKeyFromChoice(DecisionChoice.ReactWithDI(DIDirection.Left)));
    }

    [Fact]
    public void FindAvailableOption_SkipsUnavailableAndFindsContextAction()
    {
        var unavailable = new ActionOption("wait", "Wait", null, "desc", unavailableReason: "blocked");
        var available = new ActionOption("step", "Step", null, "desc");
        var di = new ActionOption(BattleActionCatalog.Di, "DI", null, "desc", picker: PickerKind.Di);
        var groups = new[] { new ActionGroup("Move", new[] { unavailable, available }) };
        var context = new[] { di };

        Assert.Null(BattleDeckSelection.FindAvailableOption(groups, context, null));
        Assert.Null(BattleDeckSelection.FindAvailableOption(groups, context, "wait"));
        Assert.Same(available, BattleDeckSelection.FindAvailableOption(groups, context, "step"));
        Assert.Same(di, BattleDeckSelection.FindAvailableOption(groups, context, BattleActionCatalog.Di));
    }

    [Fact]
    public void ResolveFromSnapshot_FiltersOutStaleOptionsAndArmCancel()
    {
        var validPos = new MovementPosition(new DirectionOption("Forward"), new IntensityOption("Med", 2), PointsLeft: false);
        var stalePos = new MovementPosition(new DirectionOption("Back"), new IntensityOption("Low", 1), PointsLeft: true);
        var diOption = BattleParameters.GetDiOption(DIDirection.UpRight);
        var noCancelOption = new ActionOption("step", "Step", null, "desc", picker: PickerKind.Distance, canArmCancel: false);
        var cancelOption = new ActionOption("step", "Step", null, "desc", picker: PickerKind.Distance, canArmCancel: true);

        var staleSnapshot = new BattleDeckSelection.Snapshot("step", stalePos, diOption, null, ArmCancel: true, BuiltDecision: null);
        var resolvedStale = BattleDeckSelection.ResolveFromSnapshot(
            staleSnapshot, noCancelOption, [validPos], [diOption], [], []);

        Assert.Null(resolvedStale.Position);
        Assert.Null(resolvedStale.Spatial);
        Assert.False(resolvedStale.ArmCancel);

        var validSnapshot = new BattleDeckSelection.Snapshot("step", validPos, null, null, ArmCancel: true, BuiltDecision: null);
        var resolvedValid = BattleDeckSelection.ResolveFromSnapshot(
            validSnapshot, cancelOption, [validPos], [diOption], [], []);

        Assert.Same(validPos, resolvedValid.Position);
        Assert.True(resolvedValid.ArmCancel);
    }

    [Fact]
    public void ResolveFromChoice_ResolvesMovementFacingAndDirectionAndDi()
    {
        var leftMed = new MovementPosition(new DirectionOption("Left"), new IntensityOption("Med", 2), PointsLeft: true);
        var rightMed = new MovementPosition(new DirectionOption("Right"), new IntensityOption("Med", 2), PointsLeft: false);
        var stepOption = new ActionOption("step", "Step", null, "desc", picker: PickerKind.Distance, canArmCancel: true);

        var forwardChoice = DecisionChoice.StartMove("step", MoveDirection.Forward, MoveIntensity.Medium, armFreeCancel: true);
        var facingRight = BattleDeckSelection.ResolveFromChoice(
            stepOption, forwardChoice, FacingDirection.Right, [leftMed, rightMed], [], [], []);
        Assert.Same(rightMed, facingRight.Position);
        Assert.True(facingRight.ArmCancel);

        var facingLeft = BattleDeckSelection.ResolveFromChoice(
            stepOption, forwardChoice, FacingDirection.Left, [leftMed, rightMed], [], [], []);
        Assert.Same(leftMed, facingLeft.Position);

        var dirLeft = new DirectionPosition("Left", MoveDirection.Backward, PointsLeft: true);
        var dirRight = new DirectionPosition("Right", MoveDirection.Forward, PointsLeft: false);
        var dirOption = new ActionOption("wave", "Wave", null, "desc", picker: PickerKind.Direction);
        var dirChoice = DecisionChoice.FreeCancel("wave", MoveDirection.Backward, MoveIntensity.Medium, armFreeCancel: false);
        var resolvedDir = BattleDeckSelection.ResolveFromChoice(
            dirOption, dirChoice, FacingDirection.Right, [], [], [], [dirLeft, dirRight]);
        Assert.Same(dirLeft, resolvedDir.DirectionPosition);

        var diChoices = new AvailableChoice
        {
            Kind = ChoiceKind.ReactWithDI,
            DisplayName = "DI",
            Description = "DI",
            IsAvailable = true,
            AllowedDIDirections = [DIDirection.Neutral, DIDirection.UpLeft]
        };
        var diOption = new ActionOption(BattleActionCatalog.Di, "DI", null, "desc", picker: PickerKind.Di) { CoreChoice = diChoices };
        var expectedDi = BattleParameters.GetDiOption(DIDirection.UpLeft);
        var resolvedDi = BattleDeckSelection.ResolveFromChoice(
            diOption, DecisionChoice.ReactWithDI(DIDirection.UpLeft), FacingDirection.Right, [], BattleParameters.Di, [], []);
        Assert.Equal(expectedDi, resolvedDi.Spatial);
    }
}
