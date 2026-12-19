using System;
using System.Linq;
using Xunit;
using Kageyomi.App.Localization;
using Kageyomi.App.Models;
using Kageyomi.App.Multiplayer;
using Kageyomi.App.ViewModels;
using Kageyomi.Core;

namespace Kageyomi.App.Tests;

public sealed class BattleDecisionAdapterTests
{
    private static (SimulationEngine Engine, GameState State, PlayerDecisionPrompt Prompt) CreatePrompt(
        Action<GameState>? configure = null,
        DecisionReason reason = DecisionReason.Ready,
        PlayerId player = PlayerId.Player1)
    {
        var engine = new SimulationEngine();
        var state = engine.CreateInitialState();
        configure?.Invoke(state);
        var prompt = new PlayerDecisionPrompt(
            player,
            [reason],
            engine.GetAvailableChoices(state, player));
        state.PendingDecisionWindow = new DecisionWindow(
            state.TurnIndex,
            state.FrameIndex,
            [prompt]);
        return (engine, state, prompt);
    }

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

    [Fact]
    public void DirectionPositionsMirrorCorrectlyForBothPlayers()
    {
        var allowed = new[] { MoveDirection.Forward, MoveDirection.Backward };
        var facesRight = BattleParameters.DirectionPositions(true, allowed);
        Assert.Equal(2, facesRight.Count);
        Assert.Equal("Назад", facesRight[0].Name);
        Assert.Equal(MoveDirection.Backward, facesRight[0].Direction);
        Assert.True(facesRight[0].PointsLeft);
        Assert.Equal("Вперёд", facesRight[1].Name);
        Assert.Equal(MoveDirection.Forward, facesRight[1].Direction);
        Assert.False(facesRight[1].PointsLeft);

        var facesLeft = BattleParameters.DirectionPositions(false, allowed);
        Assert.Equal(2, facesLeft.Count);
        Assert.Equal("Вперёд", facesLeft[0].Name);
        Assert.Equal(MoveDirection.Forward, facesLeft[0].Direction);
        Assert.True(facesLeft[0].PointsLeft);
        Assert.Equal("Назад", facesLeft[1].Name);
        Assert.Equal(MoveDirection.Backward, facesLeft[1].Direction);
        Assert.False(facesLeft[1].PointsLeft);
    }

    [Theory]
    [InlineData(FacingDirection.Right)]
    [InlineData(FacingDirection.Left)]
    public void JumpMapsAllTrajectoriesToCoreSchemaAndValidates(FacingDirection facing)
    {
        var (engine, state, prompt) = CreatePrompt();
        var jump = BattleActionCatalog.CreateLocalGroups(prompt).SelectMany(g => g.Options).Single(a => a.Key == "jump");

        Assert.True(jump.IsAvailable);
        Assert.Equal(PickerKind.Jump, jump.Picker);
        Assert.Equal(6, BattleParameters.JumpOptions(jump.AllowedDirections, jump.AllowedIntensities).Count);

        var expected = new (string Name, MoveDirection Direction, MoveIntensity Intensity)[]
        {
            ("Высоко назад", MoveDirection.Backward, MoveIntensity.High),
            ("Вертикально · высоко", MoveDirection.Neutral, MoveIntensity.High),
            ("Высоко вперёд", MoveDirection.Forward, MoveIntensity.High),
            ("Низко назад", MoveDirection.Backward, MoveIntensity.Low),
            ("Вертикально · низко", MoveDirection.Neutral, MoveIntensity.Low),
            ("Низко вперёд", MoveDirection.Forward, MoveIntensity.Low)
        };

        foreach (var item in expected)
        {
            var option = BattleParameters.Jump.Single(o => o.Name == item.Name);
            var choice = Assert.IsType<DecisionChoice.StartMoveChoice>(
                BattleDecisionAdapter.CreateDecision(jump, null, facing, false, jump: option));
            Assert.Equal("jump", choice.ActionId);
            Assert.Equal(item.Direction, choice.Direction);
            Assert.Equal(item.Intensity, choice.Intensity);
            Assert.True(engine.ValidateChoice(state, PlayerId.Player1, choice).IsValid, item.Name);
        }

        Assert.Null(BattleDecisionAdapter.CreateDecision(jump, null, facing, false));
    }

    [Fact]
    public void DashOffersOnlyCoreAllowedIntensities()
    {
        var (engine, state, prompt) = CreatePrompt();
        var dash = BattleActionCatalog.CreateLocalGroups(prompt).SelectMany(g => g.Options).Single(a => a.Key == "dash");

        Assert.True(dash.IsAvailable);
        Assert.Equal(PickerKind.Distance, dash.Picker);
        Assert.Equal(new[] { MoveIntensity.Low, MoveIntensity.High }, dash.AllowedIntensities.ToArray());

        var positions = BattleParameters.MovementPositions(
            facesRight: true,
            dash.AllowedDirections,
            dash.AllowedIntensities);
        Assert.Equal(5, positions.Count);
        Assert.DoesNotContain(positions, position => position.Intensity?.Level == 2);

        foreach (var position in positions.Where(p => !p.IsNeutral))
        {
            var choice = Assert.IsType<DecisionChoice.StartMoveChoice>(
                BattleDecisionAdapter.CreateDecision(dash, position, FacingDirection.Right, false));
            Assert.Equal("dash", choice.ActionId);
            Assert.True(engine.ValidateChoice(state, PlayerId.Player1, choice).IsValid);
        }

        var invalidMedium = new MovementPosition(
            new DirectionOption(BattleText.Forward),
            BattleParameters.Intensities[1]);
        Assert.Null(BattleDecisionAdapter.CreateDecision(dash, invalidMedium, FacingDirection.Right, false));
    }

    [Fact]
    public void DodgeRequiresDirectionAndValidatesAgainstCore()
    {
        var (engine, state, prompt) = CreatePrompt();
        var dodge = BattleActionCatalog.CreateLocalGroups(prompt).SelectMany(g => g.Options).Single(a => a.Key == "dodge");

        Assert.True(dodge.IsAvailable);
        Assert.Equal(PickerKind.Direction, dodge.Picker);
        Assert.Equal(2, BattleParameters.DirectionPositions(true, dodge.AllowedDirections).Count);
        Assert.Null(BattleDecisionAdapter.CreateDecision(dodge, null, FacingDirection.Right, false));

        foreach (var position in BattleParameters.DirectionPositions(true, dodge.AllowedDirections))
        {
            var choice = Assert.IsType<DecisionChoice.StartMoveChoice>(
                BattleDecisionAdapter.CreateDecision(dodge, null, FacingDirection.Right, false, directionPosition: position));
            Assert.Equal("dodge", choice.ActionId);
            Assert.Equal(MoveIntensity.Medium, choice.Intensity);
            Assert.True(engine.ValidateChoice(state, PlayerId.Player1, choice).IsValid);
        }
    }

    [Fact]
    public void AirDashUsesDirectionAndReportsAirOptionAvailability()
    {
        var engine = new SimulationEngine();
        GameState CreateAirState(bool withAirOption)
        {
            var state = engine.CreateInitialState();
            state.Player1.Grounded = false;
            state.Player1.Position = new IntVector2(state.Player1.Position.X, 2000);
            state.Player1.AirOptionsRemaining = withAirOption ? 1 : 0;
            var prompt = new PlayerDecisionPrompt(
                PlayerId.Player1,
                [DecisionReason.Ready],
                engine.GetAvailableChoices(state, PlayerId.Player1));
            state.PendingDecisionWindow = new DecisionWindow(state.TurnIndex, state.FrameIndex, [prompt]);
            return state;
        }

        var state = CreateAirState(true);
        var prompt = state.PendingDecisionWindow!.GetPrompt(PlayerId.Player1)!;
        var airDash = BattleActionCatalog.CreateLocalGroups(prompt)
            .SelectMany(g => g.Options)
            .Single(a => a.Key == "air-dash");

        Assert.True(airDash.IsAvailable);
        Assert.Equal(PickerKind.Direction, airDash.Picker);
        Assert.True(airDash.HasResourceCost);
        Assert.Contains("воздушн", airDash.ResourceCost);

        foreach (var position in BattleParameters.DirectionPositions(true, airDash.AllowedDirections))
        {
            var choice = Assert.IsType<DecisionChoice.StartMoveChoice>(
                BattleDecisionAdapter.CreateDecision(airDash, null, FacingDirection.Right, false, directionPosition: position));
            Assert.Equal("air_dash", choice.ActionId);
            Assert.True(engine.ValidateChoice(state, PlayerId.Player1, choice).IsValid);
        }

        var exhausted = CreateAirState(false);
        var exhaustedPrompt = exhausted.PendingDecisionWindow!.GetPrompt(PlayerId.Player1)!;
        var unavailable = BattleActionCatalog.CreateLocalGroups(exhaustedPrompt)
            .SelectMany(g => g.Options)
            .Single(a => a.Key == "air-dash");
        Assert.False(unavailable.IsAvailable);
        Assert.Contains("Воздушный рывок уже использован", unavailable.UnavailableReason);
        Assert.Null(BattleDecisionAdapter.CreateDecision(unavailable, null, FacingDirection.Right, false,
            directionPosition: new DirectionPosition(BattleText.Forward, MoveDirection.Forward, false)));
    }

    [Fact]
    public void TechRollRequiresDirectionWhileGetupUsesDefaults()
    {
        var (engine, state, prompt) = CreatePrompt(
            gameState =>
            {
                gameState.Player1.IsKnockedDown = true;
                gameState.Player1.KnockdownFrames = 0;
            },
            reason: DecisionReason.Wakeup);

        var context = BattleActionCatalog.CreateContextActions(prompt).ToDictionary(a => a.Key);
        var getup = context[BattleActionCatalog.Getup];
        var techRoll = context[BattleActionCatalog.TechRoll];

        Assert.True(getup.IsAvailable);
        Assert.Equal(PickerKind.None, getup.Picker);
        var getupChoice = Assert.IsType<DecisionChoice.StartMoveChoice>(
            BattleDecisionAdapter.CreateDecision(getup, null, FacingDirection.Right, false));
        Assert.Equal("getup", getupChoice.ActionId);
        Assert.True(engine.ValidateChoice(state, PlayerId.Player1, getupChoice).IsValid);

        Assert.True(techRoll.IsAvailable);
        Assert.Equal(PickerKind.Direction, techRoll.Picker);
        Assert.Null(BattleDecisionAdapter.CreateDecision(techRoll, null, FacingDirection.Right, false));
        foreach (var position in BattleParameters.DirectionPositions(true, techRoll.AllowedDirections))
        {
            var choice = Assert.IsType<DecisionChoice.StartMoveChoice>(
                BattleDecisionAdapter.CreateDecision(techRoll, null, FacingDirection.Right, false, directionPosition: position));
            Assert.Equal("tech_roll", choice.ActionId);
            Assert.True(engine.ValidateChoice(state, PlayerId.Player1, choice).IsValid);
        }
    }

    [Fact]
    public void HoldMapsToCoreContinueChoice()
    {
        var (engine, state, prompt) = CreatePrompt(
            gameState =>
            {
                gameState.Player1.CurrentMoveId = "step";
                gameState.Player1.MoveFrame = 3;
                gameState.Player1.MovePhase = MovePhase.Active;
            });

        var hold = BattleActionCatalog.CreateContextActions(prompt)
            .Single(a => a.Key == BattleActionCatalog.Hold);
        Assert.True(hold.IsAvailable);
        var choice = Assert.IsType<DecisionChoice.ContinueChoice>(
            BattleDecisionAdapter.CreateDecision(hold, null, FacingDirection.Right, false));
        Assert.True(engine.ValidateChoice(state, PlayerId.Player1, choice).IsValid);
    }
}
