using System;
using System.Linq;
using Xunit;
using Kageyomi.Core;

namespace Kageyomi.Core.Tests
{
   public class MovementSimulationTests
   {
      private readonly DefaultActionCatalog _catalog = new();
      private readonly IGameSimulator _simulator;

      public MovementSimulationTests()
      {
         _simulator = new SimulationEngine(_catalog);
      }

      [Fact]
      public void Dash_ForwardAndBackward_AppliesStartupActiveRecoveryAndDistances()
      {
         var state = _simulator.CreateInitialState();

         var result = _simulator.ApplyChoicesAndSimulate(state, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("dash", MoveDirection.Forward, MoveIntensity.Low)),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("dash", MoveDirection.Backward, MoveIntensity.High))
         });

         Assert.Equal(16, result.FrameSnapshots.Count);

         // Кадры 1-2: Startup — смещение 0
         Assert.Equal(0, result.FrameSnapshots[0].Player1.FrameDisplacement.X);
         Assert.Equal(0, result.FrameSnapshots[1].Player1.FrameDisplacement.X);
         Assert.Equal(FighterAnimationState.Dash, result.FrameSnapshots[0].Player1.AnimationState);

         // Кадры 11-16: Recovery — смещение 0
         Assert.Equal(0, result.FrameSnapshots[10].Player1.FrameDisplacement.X);
         Assert.Equal(0, result.FrameSnapshots[15].Player1.FrameDisplacement.X);

         int expectedP1X = -SimulationConstants.DefaultSpawnOffsetX + 8 * SimulationConstants.DashLowSpeedPerFrame;
         int expectedP2X = SimulationConstants.DefaultSpawnOffsetX + 8 * SimulationConstants.DashHighSpeedPerFrame;
         Assert.Equal(expectedP1X, result.State.Player1.Position.X);
         Assert.Equal(expectedP2X, result.State.Player2.Position.X);

         // Неверная интенсивность или нейтральное направление отклоняются
         Assert.Throws<InvalidOperationException>(() =>
             _simulator.ApplyChoicesAndSimulate(state, new[]
             {
                new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("dash", MoveDirection.Neutral, MoveIntensity.Low)),
                new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
             }));
         Assert.Throws<InvalidOperationException>(() =>
             _simulator.ApplyChoicesAndSimulate(state, new[]
             {
                new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("dash", MoveDirection.Forward, MoveIntensity.Medium)),
                new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
             }));
      }

      [Fact]
      public void Jump_LowAndHighTrajectories_ApplyGravityAndOpenAirborneDecisionWindow()
      {
         var state = _simulator.CreateInitialState();

         var result = _simulator.ApplyChoicesAndSimulate(state, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("jump", MoveDirection.Neutral, MoveIntensity.Low)),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("jump", MoveDirection.Forward, MoveIntensity.High))
         });

         Assert.Equal(13, result.FrameSnapshots.Count);

         // Кадры 1-3: подготовка к прыжку на земле
         Assert.True(result.FrameSnapshots[0].Player1.Grounded);
         Assert.True(result.FrameSnapshots[1].Player1.Grounded);
         Assert.True(result.FrameSnapshots[2].Player1.Grounded);
         Assert.Equal(0, result.FrameSnapshots[2].Player1.Position.Y);

         // Кадр 4: отрыв от земли
         Assert.False(result.FrameSnapshots[3].Player1.Grounded);
         Assert.Equal(SimulationConstants.JumpLowVerticalVelocity, result.FrameSnapshots[3].Player1.Position.Y);
         Assert.Equal(SimulationConstants.JumpHighVerticalVelocity, result.FrameSnapshots[3].Player2.Position.Y);

         // На 13-м кадре оба в воздухе, открывается воздушное окно решений
         Assert.False(result.State.Player1.Grounded);
         Assert.False(result.State.Player2.Grounded);
         Assert.True(result.State.Player2.Position.Y > result.State.Player1.Position.Y);
         Assert.Equal(SimulationConstants.DefaultSpawnOffsetX - 10 * SimulationConstants.JumpHighHorizontalSpeed, result.State.Player2.Position.X);
         Assert.True(result.NextDecisionWindow!.RequiresPlayer(PlayerId.Player1));
         Assert.True(result.NextDecisionWindow.RequiresPlayer(PlayerId.Player2));
      }

      [Fact]
      public void AirDash_ConsumesAirOption_BlocksReuseInAir_AndRestoresOnLanding()
      {
         var state = _simulator.CreateInitialState();

         // 1. P1 прыгает вверх (13 кадров), P2 ждёт (6 + 6 + 1 кадров до выхода P1 в воздух)
         var jumpTurn = _simulator.ApplyChoicesAndSimulate(state, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("jump", MoveDirection.Neutral, MoveIntensity.High)),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });
         var waitTurn = _simulator.ApplyChoicesAndSimulate(jumpTurn.State, new[]
         {
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });
         var finishJumpTurn = _simulator.ApplyChoicesAndSimulate(waitTurn.State, new[]
         {
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });

         Assert.Equal(13, finishJumpTurn.State.FrameIndex);
         Assert.True(finishJumpTurn.NextDecisionWindow!.RequiresPlayer(PlayerId.Player1));
         Assert.False(finishJumpTurn.State.Player1.Grounded);
         Assert.Equal(1, finishJumpTurn.State.Player1.AirOptionsRemaining);

         // 2. P1 делает Air Dash вперёд (13 кадров -> завершится на кадре 26), P2 доигрывает Wait (5 кадров -> кадр 18)
         var airDashTurn = _simulator.ApplyChoicesAndSimulate(finishJumpTurn.State, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("air_dash", MoveDirection.Forward))
         });

         Assert.Equal(5, airDashTurn.FrameSnapshots.Count);
         Assert.Equal("air_dash", airDashTurn.State.Player1.CurrentMoveId);
         Assert.Equal(0, airDashTurn.State.Player1.AirOptionsRemaining);
         Assert.Equal(FighterAnimationState.AirDash, airDashTurn.FrameSnapshots[1].Player1.AnimationState);

         // Доигрываем оставшиеся 8 кадров Air Dash
         var finishAirDash = _simulator.ApplyChoicesAndSimulate(airDashTurn.State, new[]
         {
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });
         var afterAirDash = _simulator.ApplyChoicesAndSimulate(finishAirDash.State, new[]
         {
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });

         Assert.True(afterAirDash.NextDecisionWindow!.RequiresPlayer(PlayerId.Player1));
         Assert.False(afterAirDash.State.Player1.Grounded);
         Assert.Equal(0, afterAirDash.State.Player1.AirOptionsRemaining);

         var secondAirDashValidation = _simulator.ValidateChoice(
             afterAirDash.State,
             PlayerId.Player1,
             DecisionChoice.StartMove("air_dash", MoveDirection.Backward));
         Assert.False(secondAirDashValidation.IsValid);
         Assert.Equal(UnavailableReason.NoAirOptions, secondAirDashValidation.Reason);

         // 3. Падение до приземления: в воздухе Wait показывает позу Jump, а при касании пола восстанавливается AirOptions
         var current = afterAirDash.State;
         bool sawAirWaitAsJump = false;
         for (int step = 0; step < 16 && !current.Player1.Grounded; step++)
         {
            var choices = current.PendingDecisionWindow!.Prompts
                .Select(p => new PlayerChoice(p.PlayerId, DecisionChoice.StartMove("wait")))
                .ToArray();
            var sim = _simulator.ApplyChoicesAndSimulate(current, choices);
            if (sim.FrameSnapshots.Any(s => !s.Player1.Grounded && s.Player1.AnimationState == FighterAnimationState.Jump))
               sawAirWaitAsJump = true;
            current = sim.State;
         }

         Assert.True(sawAirWaitAsJump);
         Assert.True(current.Player1.Grounded);
         Assert.Equal(0, current.Player1.Position.Y);
         Assert.Equal(SimulationConstants.DefaultMaxAirOptions, current.Player1.AirOptionsRemaining);
      }

      [Fact]
      public void Jump_CrossUpOverOpponent_SwapsSidesAndUpdatesFacingOnLanding()
      {
         var state = _simulator.CreateInitialState();
         state.Player1.Position = new IntVector2(-1000, 0);
         state.Player2.Position = new IntVector2(1000, 0);

         var current = state;
         for (int turn = 0; turn < 12; turn++)
         {
            var prompts = current.PendingDecisionWindow!.Prompts;
            var choices = prompts.Select(p =>
            {
               if (turn == 0 && p.PlayerId == PlayerId.Player1)
                  return new PlayerChoice(p.PlayerId, DecisionChoice.StartMove("jump", MoveDirection.Forward, MoveIntensity.High));

               return new PlayerChoice(p.PlayerId, DecisionChoice.StartMove("wait"));
            }).ToArray();

            var res = _simulator.ApplyChoicesAndSimulate(current, choices);
            current = res.State;

            if (turn > 1 && current.Player1.Grounded)
               break;
         }

         Assert.True(current.Player1.Grounded);
         Assert.True(current.Player1.Position.X > current.Player2.Position.X);
         Assert.Equal(FacingDirection.Left, current.Player1.Facing);
         Assert.Equal(FacingDirection.Right, current.Player2.Facing);
      }

      [Fact]
      public void LandingDuringAirDash_CancelsMoveSnapsToFloorAndRestoresAirOption()
      {
         var state = _simulator.CreateInitialState();
         state.Player1.Position = new IntVector2(-1500, 30);
         state.Player1.Grounded = false;
         state.Player1.AirOptionsRemaining = 1;

         // Обновляем окно решений, чтобы оно соответствовало воздушному состоянию Player1
         state.PendingDecisionWindow = new DecisionWindow(
             state.TurnIndex,
             state.FrameIndex,
             new[]
             {
                new PlayerDecisionPrompt(
                    PlayerId.Player1,
                    new[] { DecisionReason.Ready },
                    _simulator.GetAvailableChoices(state, PlayerId.Player1)),
                state.PendingDecisionWindow!.GetPrompt(PlayerId.Player2)!
             });

         // Ход 1 (кадры 1..6): P1 выполняет AirDash (13 кадров), P2 выполняет Wait (6 кадров)
         var turn1 = _simulator.ApplyChoicesAndSimulate(state, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("air_dash", MoveDirection.Forward)),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });

         // Ход 2 (кадры 7..12): P2 ждёт, P1 в Recovery начинает падать (30 -> 5 -> -45 => 0 на кадре 12)
         // Приземление на 12-м кадре досрочно завершает 13-кадровый AirDash и восстанавливает AirOptions
         var turn2 = _simulator.ApplyChoicesAndSimulate(turn1.State, new[]
         {
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });

         Assert.Equal(12, turn2.State.FrameIndex);
         Assert.True(turn2.State.Player1.Grounded);
         Assert.Equal(0, turn2.State.Player1.Position.Y);
         Assert.Equal(IntVector2.Zero, turn2.State.Player1.Velocity);
         Assert.Null(turn2.State.Player1.CurrentMoveId);
         Assert.Equal(1, turn2.State.Player1.AirOptionsRemaining);
         Assert.True(turn2.NextDecisionWindow!.RequiresPlayer(PlayerId.Player1));
      }

      [Fact]
      public void AirborneMovement_NeverLeavesArenaBounds()
      {
         var state = _simulator.CreateInitialState();
         int maxX = state.Arena.RightBound - SimulationConstants.FighterPushboxHalfWidth;
         state.Player1.Position = new IntVector2(maxX - 300, 0);
         state.Player2.Position = new IntVector2(-5000, 0);

         var jumpRes = _simulator.ApplyChoicesAndSimulate(state, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("jump", MoveDirection.Forward, MoveIntensity.High)),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });

         Assert.All(jumpRes.FrameSnapshots, s =>
         {
            Assert.InRange(s.Player1.Position.X, state.Arena.LeftBound + SimulationConstants.FighterPushboxHalfWidth, maxX);
            Assert.True(s.Player1.Position.Y >= state.Arena.FloorY);
         });
      }
      [Fact]
      public void AirborneWait_ResetsStateFrameToZeroOnLanding()
      {
         var state = _simulator.CreateInitialState();
         state.Player1.Position = new IntVector2(-1500, 200);
         state.Player1.Grounded = false;
         state.Player1.Velocity = new IntVector2(0, -50);

         state.PendingDecisionWindow = new DecisionWindow(
             state.TurnIndex,
             state.FrameIndex,
             new[]
             {
                new PlayerDecisionPrompt(
                    PlayerId.Player1,
                    new[] { DecisionReason.Ready },
                    _simulator.GetAvailableChoices(state, PlayerId.Player1)),
                state.PendingDecisionWindow!.GetPrompt(PlayerId.Player2)!
             });

         var result = _simulator.ApplyChoicesAndSimulate(state, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("wait")),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });

         // Кадр 1 (Y = 150, vy = -75): Jump, StateFrame = 1
         Assert.False(result.FrameSnapshots[0].Player1.Grounded);
         Assert.Equal(FighterAnimationState.Jump, result.FrameSnapshots[0].Player1.AnimationState);
         Assert.Equal(1, result.FrameSnapshots[0].Player1.StateFrame);

         // Кадр 2 (Y = 75, vy = -100): всё ещё в воздухе, StateFrame = 2
         Assert.False(result.FrameSnapshots[1].Player1.Grounded);
         Assert.Equal(FighterAnimationState.Jump, result.FrameSnapshots[1].Player1.AnimationState);
         Assert.Equal(2, result.FrameSnapshots[1].Player1.StateFrame);

         // Кадр 3 (75 - 100 <= 0 -> Y = 0): приземление во время Wait -> переход Jump -> Idle сбрасывает StateFrame в 0
         Assert.True(result.FrameSnapshots[2].Player1.Grounded);
         Assert.Equal(FighterAnimationState.Idle, result.FrameSnapshots[2].Player1.AnimationState);
         Assert.Equal(0, result.FrameSnapshots[2].Player1.StateFrame);

         // Кадр 4: продолжение Wait на земле -> StateFrame увеличивается до 1
         Assert.Equal(FighterAnimationState.Idle, result.FrameSnapshots[3].Player1.AnimationState);
         Assert.Equal(1, result.FrameSnapshots[3].Player1.StateFrame);
      }

      [Fact]
      public void Freefall_ResetsStateFrameToZeroOnLanding_WhenPredictStopAtNextDecisionIsFalse()
      {
         var state = _simulator.CreateInitialState();
         state.Player1.Position = new IntVector2(-1500, 400);
         state.Player1.Grounded = false;
         state.Player1.AirOptionsRemaining = 1;

         state.PendingDecisionWindow = new DecisionWindow(
             state.TurnIndex,
             state.FrameIndex,
             new[]
             {
                new PlayerDecisionPrompt(
                    PlayerId.Player1,
                    new[] { DecisionReason.Ready },
                    _simulator.GetAvailableChoices(state, PlayerId.Player1)),
                state.PendingDecisionWindow!.GetPrompt(PlayerId.Player2)!
             });

         // Кадры 1..13: AirDash (13f), на кадре 13 завершается на Y=250 (vy=-100),
         // кадры 14..15: свободное падение (CurrentMoveId == null), кадр 16: приземление
         var prediction = _simulator.Predict(new PredictionRequest
         {
            BaseState = state,
            HypotheticalChoices = new[]
            {
               new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("air_dash", MoveDirection.Forward)),
               new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
            },
            FrameLimit = 18,
            StopAtNextDecision = false
         });

         // Кадры 14 и 15 (индексы 13, 14): свободное падение без активного приёма
         Assert.Null(prediction.FrameSnapshots[13].Player1.CurrentActionId);
         Assert.Equal(FighterAnimationState.Jump, prediction.FrameSnapshots[13].Player1.AnimationState);
         Assert.Equal(1, prediction.FrameSnapshots[13].Player1.StateFrame);

         Assert.Null(prediction.FrameSnapshots[14].Player1.CurrentActionId);
         Assert.Equal(FighterAnimationState.Jump, prediction.FrameSnapshots[14].Player1.AnimationState);
         Assert.Equal(2, prediction.FrameSnapshots[14].Player1.StateFrame);

         // Кадр 16 (индекс 15): приземление в свободном падении сбрасывает StateFrame в 0
         Assert.True(prediction.FrameSnapshots[15].Player1.Grounded);
         Assert.Null(prediction.FrameSnapshots[15].Player1.CurrentActionId);
         Assert.Equal(FighterAnimationState.Idle, prediction.FrameSnapshots[15].Player1.AnimationState);
         Assert.Equal(0, prediction.FrameSnapshots[15].Player1.StateFrame);

         // Кадр 17 (индекс 16): на земле в Idle -> StateFrame = 1
         Assert.Equal(FighterAnimationState.Idle, prediction.FrameSnapshots[16].Player1.AnimationState);
         Assert.Equal(1, prediction.FrameSnapshots[16].Player1.StateFrame);
      }

      [Fact]
      public void Predict_AccountsForEarlyLandingOfAirDash_InFrameAdvantageP1()
      {
         var state = _simulator.CreateInitialState();
         state.Player1.Position = new IntVector2(-1500, 30);
         state.Player1.Grounded = false;
         state.Player1.AirOptionsRemaining = 1;

         state.PendingDecisionWindow = new DecisionWindow(
             state.TurnIndex,
             state.FrameIndex,
             new[]
             {
                new PlayerDecisionPrompt(
                    PlayerId.Player1,
                    new[] { DecisionReason.Ready },
                    _simulator.GetAvailableChoices(state, PlayerId.Player1)),
                state.PendingDecisionWindow!.GetPrompt(PlayerId.Player2)!
             });

         var choices = new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("air_dash", MoveDirection.Forward)),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         };

         var prediction = _simulator.Predict(new PredictionRequest
         {
            BaseState = state,
            HypotheticalChoices = choices
         });

         // На кадре 6 P2 закончил Wait; у P1 номинально осталось 7 кадров AirDash, но он приземлится уже через 6 (на кадре 12)
         Assert.Equal(-6, prediction.FrameAdvantageP1);

         var turn1 = _simulator.ApplyChoicesAndSimulate(state, choices);
         var turn2 = _simulator.ApplyChoicesAndSimulate(turn1.State, new[]
         {
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });

         Assert.Equal(6, turn2.FrameSnapshots.Count);
         Assert.True(turn2.NextDecisionWindow!.RequiresPlayer(PlayerId.Player1));
      }

      [Fact]
      public void Movement_DashJumpAndAirDash_AreDeterministicAndMatchPredict()
      {
         static void AssertMatchesPredict(IGameSimulator sim, GameState s, PlayerChoice[] choices)
         {
            var pred = sim.Predict(new PredictionRequest { BaseState = s, HypotheticalChoices = choices });
            var actual = sim.ApplyChoicesAndSimulate(s, choices);

            Assert.Equal(actual.FrameSnapshots.Count, pred.FrameSnapshots.Count);
            for (int i = 0; i < actual.FrameSnapshots.Count; i++)
            {
               Assert.Equal(actual.FrameSnapshots[i].Player1.Position, pred.FrameSnapshots[i].Player1.Position);
               Assert.Equal(actual.FrameSnapshots[i].Player2.Position, pred.FrameSnapshots[i].Player2.Position);
               Assert.Equal(actual.FrameSnapshots[i].Player1.Velocity, pred.FrameSnapshots[i].Player1.Velocity);
               Assert.Equal(actual.FrameSnapshots[i].Player2.Velocity, pred.FrameSnapshots[i].Player2.Velocity);
               Assert.Equal(actual.FrameSnapshots[i].Player1.AnimationState, pred.FrameSnapshots[i].Player1.AnimationState);
               Assert.Equal(actual.FrameSnapshots[i].Player1.StateFrame, pred.FrameSnapshots[i].Player1.StateFrame);
            }
         }

         var s0 = _simulator.CreateInitialState();
         var dashChoices = new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("dash", MoveDirection.Forward, MoveIntensity.High)),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("dash", MoveDirection.Backward, MoveIntensity.Low))
         };
         AssertMatchesPredict(_simulator, s0, dashChoices);

         var jumpChoices = new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("jump", MoveDirection.Forward, MoveIntensity.High)),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         };
         AssertMatchesPredict(_simulator, s0, jumpChoices);

         var jumpTurn1 = _simulator.ApplyChoicesAndSimulate(s0, jumpChoices);
         var jumpTurn2 = _simulator.ApplyChoicesAndSimulate(jumpTurn1.State, new[]
         {
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });
         var jumpTurn3 = _simulator.ApplyChoicesAndSimulate(jumpTurn2.State, new[]
         {
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });

         var airChoices = new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("air_dash", MoveDirection.Backward))
         };
         AssertMatchesPredict(_simulator, jumpTurn3.State, airChoices);
      }

      [Fact]
      public void AerialCollisions_SymmetricPushboxInMidAir_AndSlideOffGroundedOpponent()
      {
         // 1. Встречный прыжок при перекрытии по высоте симметрично разводит бойцов в воздухе
         var airMeet = _simulator.CreateInitialState();
         airMeet.Player1.Position = new IntVector2(-800, 0);
         airMeet.Player2.Position = new IntVector2(800, 0);

         var airResult = _simulator.ApplyChoicesAndSimulate(airMeet, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("jump", MoveDirection.Forward, MoveIntensity.High)),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("jump", MoveDirection.Forward, MoveIntensity.High))
         });

         Assert.All(airResult.FrameSnapshots, snap =>
         {
            Assert.True(snap.Player1.Position.X < snap.Player2.Position.X);
            Assert.True(snap.Player2.Position.X - snap.Player1.Position.X >= SimulationConstants.FighterPushboxHalfWidth * 2);
         });
         Assert.Equal(-SimulationConstants.FighterPushboxHalfWidth, airResult.State.Player1.Position.X);
         Assert.Equal(SimulationConstants.FighterPushboxHalfWidth, airResult.State.Player2.Position.X);

         // 2. Падающий сверху боец при снижении в зону pushbox сдвигается в сторону и не приземляется внутрь соперника
         var dropState = _simulator.CreateInitialState();
         dropState.Player1.Position = new IntVector2(0, 2100);
         dropState.Player1.Grounded = false;
         dropState.Player1.Velocity = new IntVector2(0, -150);
         dropState.Player2.Position = new IntVector2(100, 0);

         dropState.PendingDecisionWindow = new DecisionWindow(
             dropState.TurnIndex,
             dropState.FrameIndex,
             new[]
             {
                new PlayerDecisionPrompt(
                    PlayerId.Player1,
                    new[] { DecisionReason.Ready },
                    _simulator.GetAvailableChoices(dropState, PlayerId.Player1)),
                dropState.PendingDecisionWindow!.GetPrompt(PlayerId.Player2)!
             });

         var dropResult = _simulator.ApplyChoicesAndSimulate(dropState, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("wait")),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });

         Assert.True(dropResult.State.Player1.Position.X < dropResult.State.Player2.Position.X);
         Assert.True(dropResult.State.Player2.Position.X - dropResult.State.Player1.Position.X >= SimulationConstants.FighterPushboxHalfWidth * 2);
      }
   }
}