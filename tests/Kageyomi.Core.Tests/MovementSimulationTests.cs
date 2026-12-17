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

         Assert.Equal(12, result.FrameSnapshots.Count);

         // Кадры 1-2: подготовка к прыжку на земле
         Assert.True(result.FrameSnapshots[0].Player1.Grounded);
         Assert.True(result.FrameSnapshots[1].Player1.Grounded);
         Assert.Equal(0, result.FrameSnapshots[1].Player1.Position.Y);

         // Кадр 3: отрыв от земли
         Assert.False(result.FrameSnapshots[2].Player1.Grounded);
         Assert.Equal(SimulationConstants.JumpLowVerticalVelocity, result.FrameSnapshots[2].Player1.Position.Y);
         Assert.Equal(SimulationConstants.JumpHighVerticalVelocity, result.FrameSnapshots[2].Player2.Position.Y);

         // На 12-м кадре оба в воздухе, открывается воздушное окно решений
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

         // 1. P1 прыгает вверх, P2 ждёт
         var jumpTurn = _simulator.ApplyChoicesAndSimulate(state, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("jump", MoveDirection.Neutral, MoveIntensity.High)),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });
         // Проматываем до завершения Jump (кадр 12)
         var waitTurn = _simulator.ApplyChoicesAndSimulate(jumpTurn.State, new[]
         {
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });

         Assert.False(waitTurn.State.Player1.Grounded);
         Assert.Equal(1, waitTurn.State.Player1.AirOptionsRemaining);

         // 2. P1 делает Air Dash вперёд (13 кадров)
         var airDashTurn = _simulator.ApplyChoicesAndSimulate(waitTurn.State, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("air_dash", MoveDirection.Forward)),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });

         // На кадре 18 (через 6 кадров) заканчивает Wait P2, P1 всё ещё в Air Dash с 0 AirOptions
         Assert.Equal(6, airDashTurn.FrameSnapshots.Count);
         Assert.Equal("air_dash", airDashTurn.State.Player1.CurrentMoveId);
         Assert.Equal(0, airDashTurn.State.Player1.AirOptionsRemaining);
         Assert.Equal(FighterAnimationState.AirDash, airDashTurn.FrameSnapshots[1].Player1.AnimationState);

         // Доигрываем оставшиеся 7 кадров Air Dash (P2 ждёт ещё дважды по 6 кадров — хватит на 7 кадров)
         var finishAirDash = _simulator.ApplyChoicesAndSimulate(airDashTurn.State, new[]
         {
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });
         // На кадре 24 заканчивает Wait P2, остался 1 кадр Air Dash у P1
         var afterAirDash = _simulator.ApplyChoicesAndSimulate(finishAirDash.State, new[]
         {
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });

         Assert.True(afterAirDash.NextDecisionWindow!.RequiresPlayer(PlayerId.Player1));
         Assert.False(afterAirDash.State.Player1.Grounded);
         Assert.Equal(0, afterAirDash.State.Player1.AirOptionsRemaining);

         // Повторный Air Dash в воздухе запрещён
         var secondAirDashValidation = _simulator.ValidateChoice(
             afterAirDash.State,
             PlayerId.Player1,
             DecisionChoice.StartMove("air_dash", MoveDirection.Backward));
         Assert.False(secondAirDashValidation.IsValid);
         Assert.Equal(UnavailableReason.NoAirOptions, secondAirDashValidation.Reason);

         // 3. Падение до приземления: в воздухе Wait показывает позу Jump, а при касании пола восстанавливается AirOptions
         var current = afterAirDash.State;
         bool sawAirWaitAsJump = false;
         for (int step = 0; step < 12 && !current.Player1.Grounded; step++)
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
   }
}