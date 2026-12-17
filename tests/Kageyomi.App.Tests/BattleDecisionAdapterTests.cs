using System.Linq;
using Xunit;
using Kageyomi.App.Models;
using Kageyomi.App.Multiplayer;
using Kageyomi.Core;

namespace Kageyomi.App.Tests;

public sealed class BattleDecisionAdapterTests
{
   [Fact]
   public void CatalogUsesCoreAvailability()
   {
      var session = new LocalMatchSession();
      var prompt = session.CurrentWindow!.GetPrompt(PlayerId.Player1)!;
      var actions = BattleActionCatalog.CreateLocalGroups(prompt).SelectMany(g => g.Options).ToArray();

      // Берём ожидаемые доступные приёмы прямо из Core
      var expectedAvailableIds = prompt.AvailableChoices
          .Where(c => c.IsAvailable && c.Action is not null)
          .Select(c => c.Action!.Id)
          .OrderBy(id => id)
          .ToArray();

      var actualAvailableIds = actions
          .Where(a => a.IsAvailable)
          .Select(a => a.CoreChoice?.Action?.Id)
          .OrderBy(id => id)
          .ToArray();

      Assert.NotEmpty(expectedAvailableIds);
      Assert.Equal(expectedAvailableIds, actualAvailableIds);

      // Каждая привязанная кнопка в App должна повторять доступность из CoreChoice
      Assert.All(
          actions.Where(a => a.CoreChoice is not null),
          a => Assert.Equal(a.CoreChoice!.IsAvailable, a.IsAvailable));

      var step = actions.Single(a => a.Key == "step");
      Assert.Equal(step.CoreChoice!.CanArmFreeCancel, step.CanArmCancel);

      var quickStrike = actions.Single(a => a.Key == "quick-strike");
      Assert.Equal("quick_strike", quickStrike.CoreChoice!.Action!.Id);
      Assert.Equal(quickStrike.CoreChoice.IsAvailable, quickStrike.IsAvailable);
   }

   [Theory]
    [InlineData(true, false, MoveDirection.Forward)]
    [InlineData(true, true, MoveDirection.Backward)]
    [InlineData(false, true, MoveDirection.Forward)]
    [InlineData(false, false, MoveDirection.Backward)]
    public void MovementUsesActualFacing(bool facesRight, bool pointsLeft, MoveDirection expectedDirection)
    {
        var session = new LocalMatchSession();
        var prompt = session.CurrentWindow!.GetPrompt(PlayerId.Player1);
        var step = BattleActionCatalog.CreateLocalGroups(prompt).SelectMany(g => g.Options).Single(a => a.Key == "step");
        var position = BattleParameters.MovementPositions(facesRight).Single(p => !p.IsNeutral && p.PointsLeft == pointsLeft && p.Intensity!.Level == 3);
        var facing = facesRight ? FacingDirection.Right : FacingDirection.Left;
        var choice = Assert.IsType<DecisionChoice.StartMoveChoice>(BattleDecisionAdapter.CreateDecision(step, position, facing, false));
        Assert.Equal("step", choice.ActionId);
        Assert.Equal(expectedDirection, choice.Direction);
        Assert.Equal(MoveIntensity.High, choice.Intensity);
    }

    [Fact]
    public void WaitUsesDefaultParameters()
    {
        var session = new LocalMatchSession();
        var prompt = session.CurrentWindow!.GetPrompt(PlayerId.Player1);
        var wait = BattleActionCatalog.CreateLocalGroups(prompt).SelectMany(g => g.Options).Single(a => a.Key == "wait");
        var choice = Assert.IsType<DecisionChoice.StartMoveChoice>(BattleDecisionAdapter.CreateDecision(wait, null, FacingDirection.Right, false));
        Assert.Equal("wait", choice.ActionId);
        Assert.Equal(MoveDirection.Neutral, choice.Direction);
        Assert.Equal(MoveIntensity.Medium, choice.Intensity);
        Assert.False(choice.ArmFreeCancel);
    }

    [Fact]
    public void StepRequiresMovementParameters()
    {
        var session = new LocalMatchSession();
        var prompt = session.CurrentWindow!.GetPrompt(PlayerId.Player1);
        var step = BattleActionCatalog.CreateLocalGroups(prompt).SelectMany(g => g.Options).Single(a => a.Key == "step");
        Assert.Null(BattleDecisionAdapter.CreateDecision(step, null, FacingDirection.Right, false));
    }

    [Fact]
    public void MissingPromptDoesNotEnableAnyActions()
    {
        var actions = BattleActionCatalog.CreateLocalGroups(null).SelectMany(g => g.Options);
        Assert.All(actions, a => Assert.False(a.IsAvailable));
    }
}
