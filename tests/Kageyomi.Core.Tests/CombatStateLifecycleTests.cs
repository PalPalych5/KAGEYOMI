using System;
using System.Linq;
using Xunit;
using Kageyomi.Core;

namespace Kageyomi.Core.Tests
{
   public class CombatStateLifecycleTests
   {
      private readonly DefaultActionCatalog _catalog = new();
      private readonly IGameSimulator _simulator;

      public CombatStateLifecycleTests()
      {
         _simulator = new SimulationEngine(_catalog);
      }

      [Fact]
      public void HitstunAndBlockstun_TickDownWithFriction_AndReturnToReadyWindow()
      {
         // Создаём корректное окно только для свободного игрока не нужно: симулируем через Wait у P2 при оглушении P1
         var hitState = _simulator.CreateInitialState();
         hitState.Player1.HitstunFrames = 4;
         hitState.Player1.Velocity = new IntVector2(-200, 0);
         hitState.PendingDecisionWindow = new DecisionWindow(
             1,
             0,
             new[]
             {
                new PlayerDecisionPrompt(
                    PlayerId.Player2,
                    new[] { DecisionReason.Ready },
                    _simulator.GetAvailableChoices(hitState, PlayerId.Player2))
             });

         var hitResult = _simulator.ApplyChoicesAndSimulate(hitState, new[]
         {
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });

         // Через 4 кадра Hitstun P1 заканчивается (раньше 6-кадрового Wait у P2)
         Assert.Equal(4, hitResult.FrameSnapshots.Count);
         Assert.Equal(0, hitResult.State.Player1.HitstunFrames);
         Assert.Equal(IntVector2.Zero, hitResult.State.Player1.Velocity);
         Assert.True(hitResult.NextDecisionWindow!.RequiresPlayer(PlayerId.Player1));
         Assert.False(hitResult.NextDecisionWindow.RequiresPlayer(PlayerId.Player2));
         Assert.Equal(FighterAnimationState.Hitstun, hitResult.FrameSnapshots[0].Player1.AnimationState);
         Assert.Equal(FighterAnimationState.Idle, hitResult.FrameSnapshots[3].Player1.AnimationState);
         Assert.Equal(0, hitResult.FrameSnapshots[3].Player1.StateFrame);

         // Проверка горизонтального сдвига с трением: -200, -160, -120, -80 => -560
         Assert.Equal(-SimulationConstants.DefaultSpawnOffsetX - 560, hitResult.State.Player1.Position.X);

         // Проверка Blockstun
         var blockState = _simulator.CreateInitialState();
         blockState.Player1.BlockstunFrames = 3;
         blockState.PendingDecisionWindow = new DecisionWindow(
             1,
             0,
             new[]
             {
                new PlayerDecisionPrompt(
                    PlayerId.Player2,
                    new[] { DecisionReason.Ready },
                    _simulator.GetAvailableChoices(blockState, PlayerId.Player2))
             });

         var blockResult = _simulator.ApplyChoicesAndSimulate(blockState, new[]
         {
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });

         Assert.Equal(3, blockResult.FrameSnapshots.Count);
         Assert.Equal(0, blockResult.State.Player1.BlockstunFrames);
         Assert.True(blockResult.NextDecisionWindow!.RequiresPlayer(PlayerId.Player1));
         Assert.Equal(FighterAnimationState.Blockstun, blockResult.FrameSnapshots[0].Player1.AnimationState);
         Assert.Equal(FighterAnimationState.Idle, blockResult.FrameSnapshots[2].Player1.AnimationState);
      }

      [Fact]
      public void Knockdown_TicksDownOnGround_OpensWakeupWindow_AndExecutesTechRollAndGetup()
      {
         var state = _simulator.CreateInitialState();
         state.Player1.IsKnockedDown = true;
         state.Player1.KnockdownFrames = 4;
         state.PendingDecisionWindow = new DecisionWindow(
             1,
             0,
             new[]
             {
                new PlayerDecisionPrompt(
                    PlayerId.Player2,
                    new[] { DecisionReason.Ready },
                    _simulator.GetAvailableChoices(state, PlayerId.Player2))
             });

         // Пока KnockdownFrames > 0, getup/tech_roll недоступны
         var lockedChoices = _simulator.GetAvailableChoices(state, PlayerId.Player1);
         Assert.All(
             lockedChoices.Where(c => c.Kind == ChoiceKind.StartMove),
             c =>
             {
                Assert.False(c.IsAvailable);
                Assert.Equal(UnavailableReason.InKnockdown, c.UnavailableReason);
             });

         // Через 4 кадра открывается окно Wakeup только для P1
         var wakeupTurn = _simulator.ApplyChoicesAndSimulate(state, new[]
         {
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });

         Assert.Equal(4, wakeupTurn.FrameSnapshots.Count);
         Assert.True(wakeupTurn.State.Player1.IsKnockedDown);
         Assert.Equal(0, wakeupTurn.State.Player1.KnockdownFrames);
         Assert.True(wakeupTurn.NextDecisionWindow!.RequiresPlayer(PlayerId.Player1));
         Assert.Contains(DecisionReason.Wakeup, wakeupTurn.NextDecisionWindow.GetPrompt(PlayerId.Player1)!.Reasons);

         var wakeupChoices = wakeupTurn.NextDecisionWindow.GetPrompt(PlayerId.Player1)!.AvailableChoices;
         Assert.True(wakeupChoices.Single(c => c.Action?.Id == "getup").IsAvailable);
         Assert.True(wakeupChoices.Single(c => c.Action?.Id == "tech_roll").IsAvailable);

         // Обычные действия на Wakeup запрещены
         Assert.Throws<InvalidOperationException>(() =>
             _simulator.ApplyChoicesAndSimulate(wakeupTurn.State, new[]
             {
                new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("wait"))
             }));

         // P1 выбирает TechRoll назад (14 кадров: 10 Active с неуязвимостью + 4 Recovery)
         var rollStart = _simulator.ApplyChoicesAndSimulate(wakeupTurn.State, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("tech_roll", MoveDirection.Backward))
         });

         // Через 2 кадра заканчивает Wait P2 (кадр 6), P1 продолжает TechRoll в неуязвимости
         Assert.Equal(2, rollStart.FrameSnapshots.Count);
         Assert.Equal("tech_roll", rollStart.State.Player1.CurrentMoveId);
         Assert.Equal(FighterAnimationState.TechRoll, rollStart.FrameSnapshots[0].Player1.AnimationState);
         Assert.True(rollStart.FrameSnapshots[0].Player1.InvulnerabilityFrames > 0);

         // Завершаем оставшиеся 12 кадров TechRoll
         var current = rollStart.State;
         while (current.Player1.IsKnockedDown)
         {
            var nextChoices = current.PendingDecisionWindow!.Prompts
                .Select(p => new PlayerChoice(p.PlayerId, DecisionChoice.StartMove("wait")))
                .ToArray();
            current = _simulator.ApplyChoicesAndSimulate(current, nextChoices).State;
         }

         Assert.False(current.Player1.IsKnockedDown);
         Assert.Null(current.Player1.CurrentMoveId);
         Assert.Equal(0, current.Player1.InvulnerabilityFrames);
         Assert.Equal(-SimulationConstants.DefaultSpawnOffsetX - 10 * SimulationConstants.TechRollSpeedPerFrame, current.Player1.Position.X);
         Assert.Contains(DecisionReason.Ready, current.PendingDecisionWindow!.GetPrompt(PlayerId.Player1)!.Reasons);
      }

      [Fact]
      public void Dodge_HasVulnerableStartup_InvulnerableActiveMovement_AndRecovery()
      {
         var state = _simulator.CreateInitialState();

         // Dodge Forward (Startup=1, Active=6, Recovery=9 => 16f) vs Wait (6f)
         var turn1 = _simulator.ApplyChoicesAndSimulate(state, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("dodge", MoveDirection.Forward)),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });

         // Кадр 1 (Startup): движения ещё нет, перед кадром 2 включается 6 кадров неуязвимости
         Assert.Equal(0, turn1.FrameSnapshots[0].Player1.FrameDisplacement.X);
         Assert.Equal(6, turn1.FrameSnapshots[0].Player1.InvulnerabilityFrames);
         Assert.Equal(FighterAnimationState.Dodge, turn1.FrameSnapshots[0].Player1.AnimationState);

         // Кадры 2..6 (Active): движение +160/кадр
         Assert.Equal(SimulationConstants.DodgeSpeedPerFrame, turn1.FrameSnapshots[1].Player1.FrameDisplacement.X);
         Assert.Equal(1, turn1.FrameSnapshots[5].Player1.InvulnerabilityFrames);

         var turn2 = _simulator.ApplyChoicesAndSimulate(turn1.State, new[]
         {
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });
         // Кадр 7 — последний активный кадр (после него неуязвимость падает до 0), кадры 8..12 — Recovery
         Assert.Equal(SimulationConstants.DodgeSpeedPerFrame, turn2.FrameSnapshots[0].Player1.FrameDisplacement.X);
         Assert.Equal(0, turn2.FrameSnapshots[0].Player1.InvulnerabilityFrames);
         Assert.Equal(0, turn2.FrameSnapshots[1].Player1.FrameDisplacement.X);

         var turn3 = _simulator.ApplyChoicesAndSimulate(turn2.State, new[]
         {
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });

         Assert.Equal(16, turn3.State.FrameIndex);
         Assert.True(turn3.NextDecisionWindow!.RequiresPlayer(PlayerId.Player1));
         Assert.Equal(-SimulationConstants.DefaultSpawnOffsetX + 6 * SimulationConstants.DodgeSpeedPerFrame, turn3.State.Player1.Position.X);
      }
      [Fact]
      public void Getup_RecoversInPlaceWithInvulnerabilityAndEndsKnockdown()
      {
         var state = _simulator.CreateInitialState();
         state.Player1.IsKnockedDown = true;
         state.Player1.KnockdownFrames = 0;
         state.PendingDecisionWindow = new DecisionWindow(
             1,
             0,
             new[]
             {
                new PlayerDecisionPrompt(PlayerId.Player1, new[] { DecisionReason.Wakeup }, _simulator.GetAvailableChoices(state, PlayerId.Player1)),
                new PlayerDecisionPrompt(PlayerId.Player2, new[] { DecisionReason.Ready }, _simulator.GetAvailableChoices(state, PlayerId.Player2))
             });

         // Getup: Active=8 (неуязвимость), Recovery=2, всего 10 кадров, без смещения по X
         var turn1 = _simulator.ApplyChoicesAndSimulate(state, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("getup")),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });

         Assert.Equal(6, turn1.FrameSnapshots.Count);
         Assert.Equal(FighterAnimationState.Getup, turn1.FrameSnapshots[0].Player1.AnimationState);
         Assert.Equal(0, turn1.FrameSnapshots[0].Player1.FrameDisplacement.X);
         Assert.Equal(7, turn1.FrameSnapshots[0].Player1.InvulnerabilityFrames);

         var turn2 = _simulator.ApplyChoicesAndSimulate(turn1.State, new[]
         {
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });

         // На 10-м кадре Getup завершается и открывает Ready для P1
         Assert.Equal(4, turn2.FrameSnapshots.Count);
         Assert.Equal(10, turn2.State.FrameIndex);
         Assert.False(turn2.State.Player1.IsKnockedDown);
         Assert.Null(turn2.State.Player1.CurrentMoveId);
         Assert.Equal(0, turn2.State.Player1.InvulnerabilityFrames);
         Assert.Equal(-SimulationConstants.DefaultSpawnOffsetX, turn2.State.Player1.Position.X);
         Assert.True(turn2.NextDecisionWindow!.RequiresPlayer(PlayerId.Player1));
         Assert.Contains(DecisionReason.Ready, turn2.NextDecisionWindow.GetPrompt(PlayerId.Player1)!.Reasons);
      }
   }

}