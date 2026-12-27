using System.Collections.Generic;
using System.Linq;
using Xunit;
using Kageyomi.Core;

namespace Kageyomi.Core.Tests
{
   public class CoreContractsTests
   {
      private readonly DefaultActionCatalog _catalog = new();
      private readonly IGameSimulator _simulator;

      public CoreContractsTests()
      {
         _simulator = new SimulationEngine(_catalog);
      }

      [Fact]
      public void CreateInitialState_SetsOpposingFightersResourcesAndFirstWindow()
      {
         var state = _simulator.CreateInitialState();

         Assert.Equal(0, state.FrameIndex);
         Assert.Equal(1, state.TurnIndex);
         Assert.Equal(SimulationConstants.DefaultMatchTimeLimitFrames, state.RemainingMatchFrames);
         Assert.Equal(ArenaState.Default, state.Arena);
         Assert.Equal(MatchStatus.Planning, state.MatchStatus);

         Assert.Equal(PlayerId.Player1, state.Player1.Id);
         Assert.Equal(PlayerId.Player2, state.Player2.Id);
         Assert.Equal(-SimulationConstants.DefaultSpawnOffsetX, state.Player1.Position.X);
         Assert.Equal(SimulationConstants.DefaultSpawnOffsetX, state.Player2.Position.X);
         Assert.Equal(FacingDirection.Right, state.Player1.Facing);
         Assert.Equal(FacingDirection.Left, state.Player2.Facing);

         Assert.Equal(SimulationConstants.DefaultMaxHealth, state.Player1.Health);
         Assert.Equal(SimulationConstants.MaxBurstMeter, state.Player1.BurstMeter);
         Assert.Equal(0, state.Player1.StateFrame);

         Assert.NotNull(state.PendingDecisionWindow);
         Assert.True(state.PendingDecisionWindow!.RequiresPlayer(PlayerId.Player1));
         Assert.True(state.PendingDecisionWindow.RequiresPlayer(PlayerId.Player2));
      }

      [Fact]
      public void GameState_Clone_IsCompletelyIndependentFromOriginal()
      {
         var original = _simulator.CreateInitialState();
         original.NextProjectileId = 4;
         original.Player1.StateFrame = 12;
         original.Player1.HasPendingHitReaction = true;
         original.Player1.AppliedDIDuringCurrentStun = DIDirection.UpRight;
         original.Projectiles.Add(new ProjectileState
         {
            Id = 1,
            OwnerId = PlayerId.Player1,
            Position = new IntVector2(100, 900),
            Damage = 12
         });

         var copy = original.Clone();

         copy.FrameIndex = 50;
         copy.NextProjectileId = 10;
         copy.Player1.Health = 25;
         copy.Player1.Position = new IntVector2(999, 300);
         copy.Player1.Velocity = new IntVector2(50, -20);
         copy.Player1.SuperMeter = 80;
         copy.Player1.StateFrame = 99;
         copy.Player1.HasPendingHitReaction = false;
         copy.Player1.AppliedDIDuringCurrentStun = DIDirection.DownLeft;
         copy.Player1.Combo.HitCount = 4;
         copy.Player1.Combo.DamageScalingMilli = 700;
         copy.Player1.AttackHitRegistry.Add(PlayerId.Player2);
         copy.Projectiles[0].HasHit = true;
         copy.Projectiles[0].Position = new IntVector2(2000, 900);
         copy.Projectiles.Add(new ProjectileState { Id = 2, OwnerId = PlayerId.Player2 });

         Assert.Equal(0, original.FrameIndex);
         Assert.Equal(4, original.NextProjectileId);
         Assert.Equal(SimulationConstants.DefaultMaxHealth, original.Player1.Health);
         Assert.Equal(-SimulationConstants.DefaultSpawnOffsetX, original.Player1.Position.X);
         Assert.Equal(IntVector2.Zero, original.Player1.Velocity);
         Assert.Equal(0, original.Player1.SuperMeter);
         Assert.Equal(12, original.Player1.StateFrame);
         Assert.True(original.Player1.HasPendingHitReaction);
         Assert.Equal(DIDirection.UpRight, original.Player1.AppliedDIDuringCurrentStun);
         Assert.Equal(0, original.Player1.Combo.HitCount);
         Assert.Equal(1000, original.Player1.Combo.DamageScalingMilli);
         Assert.Empty(original.Player1.AttackHitRegistry);
         Assert.Single(original.Projectiles);
         Assert.False(original.Projectiles[0].HasHit);
         Assert.Equal(100, original.Projectiles[0].Position.X);
      }

      [Fact]
      public void FrameSnapshot_And_DecisionWindow_AreImmutableWhenSourceListsMutate()
      {
         var state = _simulator.CreateInitialState();
         state.Player1.StateFrame = 7;

         var eventsList = new List<CombatEvent>
         {
            new() { FrameIndex = 1, Type = CombatEventType.Hit, ActorId = PlayerId.Player1 }
         };

         var directionsList = new List<MoveDirection> { MoveDirection.Forward };
         var choicesList = new List<AvailableChoice>
         {
            new()
            {
               Kind = ChoiceKind.StartMove,
               DisplayName = "Шаг",
               AllowedDirections = directionsList
            }
         };
         var reasonsList = new List<DecisionReason> { DecisionReason.Ready };
         var promptsList = new List<PlayerDecisionPrompt>
         {
            new(PlayerId.Player1, reasonsList, choicesList)
         };
         var window = new DecisionWindow(1, 0, promptsList);
         state.PendingDecisionWindow = window;

         var snapshot = _simulator.CreateSnapshot(state, eventsList);

         eventsList.Add(new CombatEvent { FrameIndex = 1, Type = CombatEventType.Knockout });
         directionsList.Add(MoveDirection.Backward);
         choicesList.Clear();
         reasonsList.Clear();
         promptsList.Clear();
         state.Player1.Health = 1;
         state.Player1.Position = new IntVector2(4000, 500);

         Assert.Single(snapshot.Events);
         Assert.Equal(SimulationConstants.DefaultMaxHealth, snapshot.Player1.Health);
         Assert.Equal(-SimulationConstants.DefaultSpawnOffsetX, snapshot.Player1.Position.X);
         Assert.Equal(7, snapshot.Player1.StateFrame);

         Assert.Single(snapshot.ActiveDecisionWindow!.Prompts);
         var p1Prompt = snapshot.ActiveDecisionWindow.GetPrompt(PlayerId.Player1)!;
         Assert.Single(p1Prompt.Reasons);
         Assert.Single(p1Prompt.AvailableChoices);
         Assert.Single(p1Prompt.AvailableChoices[0].AllowedDirections);
      }

      [Fact]
      public void IntRect_Intersects_HandlesOverlappingTouchingAndDegenerateRects()
      {
         var main = new IntRect(0, 0, 100, 100);

         Assert.True(main.Intersects(new IntRect(50, 50, 100, 100)));
         Assert.False(main.Intersects(new IntRect(200, 0, 50, 50)));

         Assert.False(main.Intersects(new IntRect(100, 0, 50, 100)));
         Assert.False(main.Intersects(new IntRect(0, 100, 100, 50)));

         Assert.False(main.Intersects(new IntRect(50, 50, 0, 20)));
         Assert.False(main.Intersects(new IntRect(50, 50, 20, 0)));
         Assert.False(new IntRect(50, 50, 0, 0).Intersects(main));

         Assert.True(main.TryGetIntersection(new IntRect(40, 60, 100, 100), out var intersection));
         Assert.Equal(new IntRect(40, 60, 60, 40), intersection);
         Assert.Equal(new IntVector2(70, 80), intersection.Center);
      }

      [Fact]
      public void SnapshotMapper_ToWorldRect_MirrorsCorrectlyByFacing()
      {
         var origin = new IntVector2(1000, 0);
         var localBox = new IntRect(200, 500, 400, 300);

         var facingRight = SnapshotMapper.ToWorldRect(origin, FacingDirection.Right, localBox);
         var facingLeft = SnapshotMapper.ToWorldRect(origin, FacingDirection.Left, localBox);

         Assert.Equal(new IntRect(1200, 500, 400, 300), facingRight);
         Assert.Equal(new IntRect(400, 500, 400, 300), facingLeft);
      }

      [Fact]
      public void DecisionWindow_RequiresPlayerAndGetPrompt_WorkForOneAndTwoPlayers()
      {
         var onePlayerWindow = new DecisionWindow(
             2,
             10,
             new[] { new PlayerDecisionPrompt(PlayerId.Player2, new[] { DecisionReason.HitReaction }, Array.Empty<AvailableChoice>()) });

         Assert.False(onePlayerWindow.RequiresPlayer(PlayerId.Player1));
         Assert.True(onePlayerWindow.RequiresPlayer(PlayerId.Player2));
         Assert.Null(onePlayerWindow.GetPrompt(PlayerId.Player1));
         Assert.NotNull(onePlayerWindow.GetPrompt(PlayerId.Player2));
      }

      [Fact]
      public void GetAvailableChoices_MarksOnlyImplementedActionsAndContextsAvailable()
      {
         var state = _simulator.CreateInitialState();
         var choices = _simulator.GetAvailableChoices(state, PlayerId.Player1);

         var step = choices.Single(c => c.Action?.Id == "step");
         Assert.True(step.IsAvailable);
         Assert.True(step.CanArmFreeCancel);

         var wait = choices.Single(c => c.Action?.Id == "wait");
         Assert.True(wait.IsAvailable);
         Assert.False(wait.CanArmFreeCancel);

         var quickStrike = choices.Single(c => c.Action?.Id == "quick_strike");
         Assert.True(quickStrike.IsAvailable);

         var airStrike = choices.Single(c => c.Action?.Id == "air_strike");
         Assert.False(airStrike.IsAvailable);
         Assert.Equal(UnavailableReason.WrongGroundState, airStrike.UnavailableReason);

         var highBlock = choices.Single(c => c.Action?.Id == "high_block");
         Assert.True(highBlock.IsAvailable);

         var lowBlock = choices.Single(c => c.Action?.Id == "low_block");
         Assert.True(lowBlock.IsAvailable);

         var airBlock = choices.Single(c => c.Action?.Id == "air_block");
         Assert.False(airBlock.IsAvailable);
         Assert.Equal(UnavailableReason.WrongGroundState, airBlock.UnavailableReason);

         var energyWave = choices.Single(c => c.Action?.Id == "energy_wave");
         Assert.False(energyWave.IsAvailable);
         Assert.Equal(UnavailableReason.InsufficientSuper, energyWave.UnavailableReason);

         var fullSuperState = state.Clone();
         fullSuperState.Player1.SuperMeter = SimulationConstants.MaxSuperMeter;
         Assert.True(_simulator.GetAvailableChoices(fullSuperState, PlayerId.Player1)
             .Single(c => c.Action?.Id == "energy_wave").IsAvailable);

         var hitstunState = state.Clone();
         hitstunState.Player1.HitstunFrames = 5;
         var hitstunChoices = _simulator.GetAvailableChoices(hitstunState, PlayerId.Player1);
         Assert.True(hitstunChoices.Single(c => c.Kind == ChoiceKind.ReactWithDI).IsAvailable);
         Assert.True(hitstunChoices.Single(c => c.Kind == ChoiceKind.Burst).IsAvailable);
         Assert.True(hitstunChoices.Single(c => c.Kind == ChoiceKind.Continue).IsAvailable);

         hitstunState.Player1.BurstMeter = 50;
         var lowBurstChoices = _simulator.GetAvailableChoices(hitstunState, PlayerId.Player1);
         var burstChoice = lowBurstChoices.Single(c => c.Kind == ChoiceKind.Burst);
         Assert.False(burstChoice.IsAvailable);
         Assert.Equal(UnavailableReason.InsufficientBurst, burstChoice.UnavailableReason);
      }

      [Fact]
      public void GetAvailableChoices_ReflectsGroundAndAirMovementAvailability()
      {
         var state = _simulator.CreateInitialState();
         var groundChoices = _simulator.GetAvailableChoices(state, PlayerId.Player1);

         Assert.True(groundChoices.Single(c => c.Action?.Id == "dash").IsAvailable);
         Assert.True(groundChoices.Single(c => c.Action?.Id == "jump").IsAvailable);

         var groundAirDash = groundChoices.Single(c => c.Action?.Id == "air_dash");
         Assert.False(groundAirDash.IsAvailable);
         Assert.Equal(UnavailableReason.WrongGroundState, groundAirDash.UnavailableReason);

         var airState = state.Clone();
         airState.Player1.Grounded = false;
         airState.Player1.Position = new IntVector2(-1500, 1000);
         var airChoices = _simulator.GetAvailableChoices(airState, PlayerId.Player1);

         Assert.True(airChoices.Single(c => c.Action?.Id == "air_dash").IsAvailable);
         Assert.True(airChoices.Single(c => c.Action?.Id == "wait").IsAvailable);
         Assert.Equal(UnavailableReason.WrongGroundState, airChoices.Single(c => c.Action?.Id == "step").UnavailableReason);
         Assert.Equal(UnavailableReason.WrongGroundState, airChoices.Single(c => c.Action?.Id == "dash").UnavailableReason);
         Assert.Equal(UnavailableReason.WrongGroundState, airChoices.Single(c => c.Action?.Id == "jump").UnavailableReason);

         airState.Player1.AirOptionsRemaining = 0;
         var exhaustedAirChoices = _simulator.GetAvailableChoices(airState, PlayerId.Player1);
         var exhaustedAirDash = exhaustedAirChoices.Single(c => c.Action?.Id == "air_dash");
         Assert.False(exhaustedAirDash.IsAvailable);
         Assert.Equal(UnavailableReason.NoAirOptions, exhaustedAirDash.UnavailableReason);
      }

      [Fact]
      public void Simulator_ValidateChoice_ValidatesWindowUnimplementedAndDefaultParameters()
      {
         var state = _simulator.CreateInitialState();

         Assert.True(_simulator.ValidateChoice(
             state, PlayerId.Player1, DecisionChoice.StartMove("step", MoveDirection.Forward, MoveIntensity.Medium)).IsValid);
         Assert.True(_simulator.ValidateChoice(
             state, PlayerId.Player1, DecisionChoice.StartMove("wait")).IsValid);

         var waitWithDirection = _simulator.ValidateChoice(
             state, PlayerId.Player1, DecisionChoice.StartMove("wait", MoveDirection.Forward));
         Assert.False(waitWithDirection.IsValid);
         Assert.Equal(UnavailableReason.InvalidParameters, waitWithDirection.Reason);

         var waitWithIntensity = _simulator.ValidateChoice(
             state, PlayerId.Player1, DecisionChoice.StartMove("wait", MoveDirection.Neutral, MoveIntensity.High));
         Assert.False(waitWithIntensity.IsValid);
         Assert.Equal(UnavailableReason.InvalidParameters, waitWithIntensity.Reason);

         Assert.True(_simulator.ValidateChoice(
             state, PlayerId.Player1, DecisionChoice.StartMove("step", MoveDirection.Forward, MoveIntensity.Medium, armFreeCancel: true)).IsValid);

         var waitWithFreeCancel = _simulator.ValidateChoice(
             state, PlayerId.Player1, DecisionChoice.StartMove("wait", armFreeCancel: true));
         Assert.False(waitWithFreeCancel.IsValid);
         Assert.Equal(UnavailableReason.NoFreeCancelCharges, waitWithFreeCancel.Reason);

         var zeroChargeState = state.Clone();
         zeroChargeState.Player1.FreeCancelCharges = 0;
         zeroChargeState.PendingDecisionWindow = new DecisionWindow(
             1,
             0,
             new[]
             {
                new PlayerDecisionPrompt(
                    PlayerId.Player1,
                    new[] { DecisionReason.Ready },
                    _simulator.GetAvailableChoices(zeroChargeState, PlayerId.Player1))
             });
         var stepWithoutCharges = _simulator.ValidateChoice(
             zeroChargeState, PlayerId.Player1, DecisionChoice.StartMove("step", MoveDirection.Forward, MoveIntensity.Medium, armFreeCancel: true));
         Assert.False(stepWithoutCharges.IsValid);
         Assert.Equal(UnavailableReason.NoFreeCancelCharges, stepWithoutCharges.Reason);

         var energyWaveNoSuper = _simulator.ValidateChoice(state, PlayerId.Player1, DecisionChoice.StartMove("energy_wave"));
         Assert.False(energyWaveNoSuper.IsValid);
         Assert.Equal(UnavailableReason.InsufficientSuper, energyWaveNoSuper.Reason);

         var fullSuperState = state.Clone();
         fullSuperState.Player1.SuperMeter = SimulationConstants.MaxSuperMeter;
         fullSuperState.PendingDecisionWindow = new DecisionWindow(
             1,
             0,
             new[]
             {
                new PlayerDecisionPrompt(
                    PlayerId.Player1,
                    new[] { DecisionReason.Ready },
                    _simulator.GetAvailableChoices(fullSuperState, PlayerId.Player1))
             });
         Assert.True(_simulator.ValidateChoice(fullSuperState, PlayerId.Player1, DecisionChoice.StartMove("energy_wave")).IsValid);

         var hitstunState = state.Clone();
         hitstunState.Player1.HitstunFrames = 5;
         hitstunState.PendingDecisionWindow = new DecisionWindow(
             1,
             0,
             new[]
             {
                new PlayerDecisionPrompt(
                    PlayerId.Player1,
                    new[] { DecisionReason.HitReaction, DecisionReason.BurstOpportunity },
                    _simulator.GetAvailableChoices(hitstunState, PlayerId.Player1))
             });
         Assert.True(_simulator.ValidateChoice(hitstunState, PlayerId.Player1, DecisionChoice.Burst()).IsValid);
         Assert.True(_simulator.ValidateChoice(hitstunState, PlayerId.Player1, DecisionChoice.ReactWithDI(DIDirection.UpRight)).IsValid);
         Assert.True(_simulator.ValidateChoice(hitstunState, PlayerId.Player1, DecisionChoice.Continue()).IsValid);

         var lowBurstState = hitstunState.Clone();
         lowBurstState.Player1.BurstMeter = 50;
         lowBurstState.PendingDecisionWindow = new DecisionWindow(
             1,
             0,
             new[]
             {
                new PlayerDecisionPrompt(
                    PlayerId.Player1,
                    new[] { DecisionReason.HitReaction },
                    _simulator.GetAvailableChoices(lowBurstState, PlayerId.Player1))
             });
         var lowBurstResult = _simulator.ValidateChoice(lowBurstState, PlayerId.Player1, DecisionChoice.Burst());
         Assert.False(lowBurstResult.IsValid);
         Assert.Equal(UnavailableReason.InsufficientBurst, lowBurstResult.Reason);

         var noWindowState = state.Clone();
         noWindowState.PendingDecisionWindow = null;
         var noWindowResult = _simulator.ValidateChoice(noWindowState, PlayerId.Player1, DecisionChoice.StartMove("wait"));
         Assert.False(noWindowResult.IsValid);
         Assert.Equal(UnavailableReason.NotInDecisionWindow, noWindowResult.Reason);
      }
   }
}