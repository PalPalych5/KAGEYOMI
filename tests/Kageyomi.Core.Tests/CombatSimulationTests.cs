using System;
using System.Linq;
using Xunit;
using Kageyomi.Core;

namespace Kageyomi.Core.Tests
{
   public class CombatSimulationTests
   {
      private readonly DefaultActionCatalog _catalog = new();
      private readonly IGameSimulator _simulator;

      public CombatSimulationTests()
      {
         _simulator = new SimulationEngine(_catalog);
      }

      private GameState CreateCloseRangeState(int p1X = -450, int p2X = 450)
      {
         var state = _simulator.CreateInitialState();
         state.Player1.Position = new IntVector2(p1X, 0);
         state.Player2.Position = new IntVector2(p2X, 0);
         return state;
      }

      private void RefreshPrompts(GameState state)
      {
         var prompts = new System.Collections.Generic.List<PlayerDecisionPrompt>(2);
         if (state.Player1.IsReadyForNewMove)
            prompts.Add(new PlayerDecisionPrompt(PlayerId.Player1, new[] { DecisionReason.Ready }, _simulator.GetAvailableChoices(state, PlayerId.Player1)));
         else if (state.Player1.IsReadyForWakeup)
            prompts.Add(new PlayerDecisionPrompt(PlayerId.Player1, new[] { DecisionReason.Wakeup }, _simulator.GetAvailableChoices(state, PlayerId.Player1)));

         if (state.Player2.IsReadyForNewMove)
            prompts.Add(new PlayerDecisionPrompt(PlayerId.Player2, new[] { DecisionReason.Ready }, _simulator.GetAvailableChoices(state, PlayerId.Player2)));
         else if (state.Player2.IsReadyForWakeup)
            prompts.Add(new PlayerDecisionPrompt(PlayerId.Player2, new[] { DecisionReason.Wakeup }, _simulator.GetAvailableChoices(state, PlayerId.Player2)));

         state.PendingDecisionWindow = prompts.Count > 0
             ? new DecisionWindow(state.TurnIndex, state.FrameIndex, prompts)
             : null;
      }

      private SimulationResult SimulateUntilPlayerReady(GameState initial, PlayerId playerToWaitFor, string? p1OpeningMove = null)
      {
         var current = initial;
         SimulationResult? lastResult = null;

         for (int turn = 0; turn < 12; turn++)
         {
            var prompts = current.PendingDecisionWindow!.Prompts;
            var choices = prompts.Select(p =>
            {
               if (turn == 0 && p.PlayerId == PlayerId.Player1 && p1OpeningMove is not null)
                  return new PlayerChoice(p.PlayerId, DecisionChoice.StartMove(p1OpeningMove));

               return new PlayerChoice(p.PlayerId, DecisionChoice.StartMove("wait"));
            }).ToArray();

            lastResult = _simulator.ApplyChoicesAndSimulate(current, choices);
            current = lastResult.State;

            if (lastResult.StopReason == SimulationStopReason.MatchFinished)
               return lastResult;

            if (lastResult.NextDecisionWindow?.RequiresPlayer(playerToWaitFor) == true)
               return lastResult;
         }

         return lastResult!;
      }

      [Fact]
      public void OutOfRangeAttack_MissesWithoutDamageOrEvents()
      {
         var state = _simulator.CreateInitialState(); // Старт на дистанции 3000 (-1500 и +1500)

         var result = SimulateUntilPlayerReady(state, PlayerId.Player1, "quick_strike");

         Assert.Equal(100, result.State.Player2.Health);
         Assert.Equal(0, result.State.Player2.HitstunFrames);
         Assert.Empty(result.CombatEvents);
      }

      [Fact]
      public void AllGroundAndAirAttacks_Connect_SingleHitOnly_AndApplyExpectedEffects()
      {
         // 1. Quick Strike (6 урона, Hitstun 12)
         var quickState = CreateCloseRangeState();
         var quickRes = SimulateUntilPlayerReady(quickState, PlayerId.Player1, "quick_strike");
         Assert.Equal(94, quickRes.State.Player2.Health);
         Assert.Equal(3, quickRes.State.Player2.HitstunFrames); // 12 кадров Hitstun с кадра 5, P1 готов на 14 -> осталось 3

         // 2. Heavy Strike (14 урона, 3 активных кадра, но урон наносится ровно 1 раз)
         var heavyState = CreateCloseRangeState();
         var heavyRes = _simulator.ApplyChoicesAndSimulate(heavyState, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("heavy_strike")),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });
         // Докручиваем до конца Recovery Heavy Strike (28 кадров)
         var afterHeavy = SimulateUntilPlayerReady(heavyRes.State, PlayerId.Player1);
         Assert.Equal(86, afterHeavy.State.Player2.Health);

         // 3. Uppercut (10 урона, подброс в воздух)
         var upperState = CreateCloseRangeState();
         var upperRes = _simulator.ApplyChoicesAndSimulate(upperState, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("uppercut")),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });
         var afterUpper = _simulator.ApplyChoicesAndSimulate(upperRes.State, new[]
         {
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });
         Assert.Equal(90, afterUpper.State.Player2.Health);
         Assert.False(afterUpper.State.Player2.Grounded);
         Assert.True(afterUpper.State.Player2.Position.Y > 0);
         Assert.True(afterUpper.State.Player2.HitstunFrames > 0);

         // 4. Sweep (8 урона, Knockdown)
         var sweepState = CreateCloseRangeState();
         var sweepTurn1 = _simulator.ApplyChoicesAndSimulate(sweepState, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("sweep")),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });
         var sweepTurn2 = _simulator.ApplyChoicesAndSimulate(sweepTurn1.State, new[]
         {
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });
         Assert.Equal(92, sweepTurn2.State.Player2.Health);
         Assert.True(sweepTurn2.State.Player2.IsKnockedDown);
         Assert.Contains(sweepTurn2.CombatEvents, e => e.Type == CombatEventType.Knockdown);

         // 5. Air Strike (8 урона с воздуха по стоячему сопернику)
         var airState = CreateCloseRangeState();
         airState.Player1.Position = new IntVector2(-450, 1000);
         airState.Player1.Grounded = false;
         RefreshPrompts(airState);

         var airRes = _simulator.ApplyChoicesAndSimulate(airState, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("air_strike")),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });
         Assert.Equal(92, airRes.State.Player2.Health);
         Assert.Contains(airRes.CombatEvents, e => e.Type == CombatEventType.Hit && e.Position is not null);
      }
      [Fact]
      public void BlockHeights_ProtectMatchingAttacks_AndFailOnMismatch()
      {
         // 1. High Block блокирует Mid/High-удар (после 2-кадрового окна Parry)
         var highVsMid = CreateCloseRangeState();
         highVsMid.Player2.HitstunFrames = 2;
         RefreshPrompts(highVsMid);
         var t1 = _simulator.ApplyChoicesAndSimulate(highVsMid, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("quick_strike"))
         });
         var t2 = _simulator.ApplyChoicesAndSimulate(t1.State, new[]
         {
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("high_block"))
         });
         // На кадре 5 (3-й кадр блока) срабатывает Block (Blockstun=6), к кадру 11 блокстан заканчивается (на 3 кадра раньше P1)
         Assert.Equal(100, t2.State.Player2.Health);
         Assert.Contains(t2.CombatEvents, e => e.Type == CombatEventType.Block);
         Assert.Equal(6, t2.FrameSnapshots[2].Player2.BlockstunFrames);
         Assert.Equal(0, t2.State.Player2.BlockstunFrames);
         Assert.True(t2.NextDecisionWindow!.RequiresPlayer(PlayerId.Player2));
         Assert.False(t2.NextDecisionWindow.RequiresPlayer(PlayerId.Player1));

         // 2. High Block НЕ блокирует Sweep (Low)
         var sweepVsHigh = CreateCloseRangeState();
         var sweepHit = _simulator.ApplyChoicesAndSimulate(sweepVsHigh, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("sweep")),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("high_block"))
         });
         Assert.Equal(92, sweepHit.State.Player2.Health);
         Assert.True(sweepHit.State.Player2.IsKnockedDown);
         Assert.Contains(sweepHit.CombatEvents, e => e.Type == CombatEventType.Hit);

         // 3. Low Block блокирует Sweep (Low)
         var sweepVsLow = CreateCloseRangeState();
         var sweepBlock = _simulator.ApplyChoicesAndSimulate(sweepVsLow, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("sweep")),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("low_block"))
         });
         Assert.Equal(100, sweepBlock.State.Player2.Health);
         Assert.Contains(sweepBlock.CombatEvents, e => e.Type == CombatEventType.Block);

         // 4. Low Block НЕ блокирует Heavy Strike (High)
         var heavyVsLow = CreateCloseRangeState();
         var hv1 = _simulator.ApplyChoicesAndSimulate(heavyVsLow, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("heavy_strike")),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });
         var hv2 = _simulator.ApplyChoicesAndSimulate(hv1.State, new[]
         {
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("low_block"))
         });
         Assert.Equal(86, hv2.State.Player2.Health);
         Assert.Contains(hv2.CombatEvents, e => e.Type == CombatEventType.Hit);

         // 5. Air Block в воздухе блокирует наземную Mid-атаку
         var airBlockState = CreateCloseRangeState();
         airBlockState.Player2.Position = new IntVector2(450, 1000);
         airBlockState.Player2.Grounded = false;
         RefreshPrompts(airBlockState);

         var airBlockRes = _simulator.ApplyChoicesAndSimulate(airBlockState, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("quick_strike")),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("air_block"))
         });
         Assert.Equal(100, airBlockRes.State.Player2.Health);
         Assert.Contains(airBlockRes.CombatEvents, e => e.Type == CombatEventType.Block);
      }

      [Theory]
      [InlineData("high_block")]
      [InlineData("low_block")]
      public void Grab_BypassesOrdinaryBlocks(string blockActionId)
      {
         var state = CreateCloseRangeState();

         var result = _simulator.ApplyChoicesAndSimulate(state, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("grab")),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove(blockActionId))
         });

         Assert.Equal(90, result.State.Player2.Health);
         Assert.True(result.State.Player2.IsKnockedDown);
         Assert.Contains(result.CombatEvents, e => e.Type == CombatEventType.Hit);
         Assert.DoesNotContain(result.CombatEvents, e => e.Type is CombatEventType.Block or CombatEventType.Parry);
      }

      [Fact]
      public void Parry_TriggersInsideTwoFrameWindow_AndGrantsCounterAdvantage()
      {
         var state = CreateCloseRangeState();
         // На кадре 3 P2 выйдет из оглушения и поставит high_block (кадр 4 = 1-й кадр блока, кадр 5 = 2-й кадр блока)
         state.Player2.HitstunFrames = 3;
         RefreshPrompts(state);

         var turn1 = _simulator.ApplyChoicesAndSimulate(state, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("quick_strike"))
         });

         Assert.Equal(3, turn1.State.FrameIndex);
         Assert.True(turn1.NextDecisionWindow!.RequiresPlayer(PlayerId.Player2));

         var parryTurn = _simulator.ApplyChoicesAndSimulate(turn1.State, new[]
         {
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("high_block"))
         });

         // На кадре 5 удар попадает во 2-й кадр блока -> Parry!
         Assert.Equal(5, parryTurn.State.FrameIndex);
         Assert.Equal(100, parryTurn.State.Player2.Health);
         Assert.Equal(0, parryTurn.State.Player2.BlockstunFrames);
         Assert.Contains(parryTurn.CombatEvents, e => e.Type == CombatEventType.Parry && e.ActorId == PlayerId.Player2);
         Assert.True(parryTurn.NextDecisionWindow!.RequiresPlayer(PlayerId.Player2));
         Assert.False(parryTurn.NextDecisionWindow.RequiresPlayer(PlayerId.Player1));

         // P2 наказывает P1, пока тот восстанавливается после Quick Strike
         var punish = _simulator.ApplyChoicesAndSimulate(parryTurn.State, new[]
         {
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("quick_strike"))
         });

         Assert.Equal(94, punish.State.Player1.Health);
      }

      [Fact]
      public void Dodge_EvadesStrikeAndGrabDuringActive_AndIsPunishableInRecovery()
      {
         // 1. Dodge уходит от Quick Strike
         var strikeDodge = CreateCloseRangeState();
         var res1 = _simulator.ApplyChoicesAndSimulate(strikeDodge, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("quick_strike")),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("dodge", MoveDirection.Backward))
         });
         Assert.Equal(100, res1.State.Player2.Health);
         Assert.Empty(res1.CombatEvents);

         // 2. Dodge уходит от Grab (неуязвимость работает и против бросков)
         var grabDodge = CreateCloseRangeState();
         var res2 = _simulator.ApplyChoicesAndSimulate(grabDodge, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("grab")),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("dodge", MoveDirection.Forward))
         });
         Assert.Equal(100, res2.State.Player2.Health);
         Assert.False(res2.State.Player2.IsKnockedDown);

         // 3. Heavy Strike (активен на кадре 11) наказывает Dodge вперёд в фазе Recovery (кадры 8..16)
         var punishDodge = CreateCloseRangeState();
         var d1 = _simulator.ApplyChoicesAndSimulate(punishDodge, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("heavy_strike")),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("dodge", MoveDirection.Forward))
         });
         Assert.Equal(86, d1.State.Player2.Health);
         Assert.Contains(d1.CombatEvents, e => e.Type == CombatEventType.Hit);
      }

      [Fact]
      public void Clash_ResolvesSimultaneousCompatibleAttacks_SymmetricallyWithoutDamage()
      {
         // Strike vs Strike
         var strikeClash = CreateCloseRangeState();
         var clashRes = _simulator.ApplyChoicesAndSimulate(strikeClash, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("quick_strike")),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("quick_strike"))
         });

         Assert.Equal(100, clashRes.State.Player1.Health);
         Assert.Equal(100, clashRes.State.Player2.Health);
         Assert.Contains(clashRes.CombatEvents, e => e.Type == CombatEventType.Clash && e.Position is not null);
         Assert.True(clashRes.NextDecisionWindow!.RequiresPlayer(PlayerId.Player1));
         Assert.True(clashRes.NextDecisionWindow.RequiresPlayer(PlayerId.Player2));
         Assert.Equal(-clashRes.State.Player1.Position.X, clashRes.State.Player2.Position.X);

         // Throw vs Throw (встречный захват)
         var grabClash = CreateCloseRangeState();
         var grabRes = _simulator.ApplyChoicesAndSimulate(grabClash, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("grab")),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("grab"))
         });

         Assert.Equal(100, grabRes.State.Player1.Health);
         Assert.Equal(100, grabRes.State.Player2.Health);
         Assert.Contains(grabRes.CombatEvents, e => e.Type == CombatEventType.Clash);
      }

      [Fact]
      public void Trade_AppliesMutualDamage_IndependentOfPlayerOrder()
      {
         // P1 делает Sweep (активен на кадре 8, Y=[0..450]), P2 с задержкой 1 кадр делает Uppercut (активен на кадре 8, Y=[700..2000]).
         // Хитбоксы не пересекаются по Y (нет Clash), но оба бьют корпус соперника на кадре 8 -> Trade!
         var stateA = CreateCloseRangeState();
         stateA.Player2.HitstunFrames = 1;
         RefreshPrompts(stateA);

         var tA1 = _simulator.ApplyChoicesAndSimulate(stateA, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("sweep"))
         });
         var tA2 = _simulator.ApplyChoicesAndSimulate(tA1.State, new[]
         {
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("uppercut"))
         });

         Assert.Equal(90, tA2.State.Player1.Health); // 100 - 10 от Uppercut
         Assert.Equal(92, tA2.State.Player2.Health); // 100 - 8 от Sweep
         Assert.Equal(2, tA2.CombatEvents.Count(e => e.Type == CombatEventType.Trade));

         // Зеркальный запуск (теперь P1 делает Uppercut, P2 — Sweep) даёт симметричный результат
         var stateB = CreateCloseRangeState();
         stateB.Player1.HitstunFrames = 1;
         RefreshPrompts(stateB);

         var tB1 = _simulator.ApplyChoicesAndSimulate(stateB, new[]
         {
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("sweep"))
         });
         var tB2 = _simulator.ApplyChoicesAndSimulate(tB1.State, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("uppercut"))
         });

         Assert.Equal(92, tB2.State.Player1.Health);
         Assert.Equal(90, tB2.State.Player2.Health);
         Assert.Equal(2, tB2.CombatEvents.Count(e => e.Type == CombatEventType.Trade));
      }

      [Fact]
      public void KnockedDownFighter_IsImmuneToNormalAttacks_UntilWakeup()
      {
         var state = CreateCloseRangeState();
         state.Player2.IsKnockedDown = true;
         state.Player2.KnockdownFrames = 14;
         RefreshPrompts(state);

         var res = _simulator.ApplyChoicesAndSimulate(state, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("quick_strike"))
         });

         Assert.Equal(100, res.State.Player2.Health);
         Assert.DoesNotContain(res.CombatEvents, e => e.Type == CombatEventType.Hit);
         Assert.True(res.NextDecisionWindow!.RequiresPlayer(PlayerId.Player2));
         Assert.Contains(DecisionReason.Wakeup, res.NextDecisionWindow.GetPrompt(PlayerId.Player2)!.Reasons);
      }

      [Fact]
      public void Knockout_And_DoubleKnockout_EndMatchImmediately()
      {
         // 1. Одиночный KO
         var koState = CreateCloseRangeState();
         koState.Player2.Health = 6;

         var koResult = _simulator.ApplyChoicesAndSimulate(koState, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("quick_strike")),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });

         Assert.Equal(SimulationStopReason.MatchFinished, koResult.StopReason);
         Assert.Equal(MatchStatus.Finished, koResult.State.MatchStatus);
         Assert.Null(koResult.NextDecisionWindow);
         Assert.Equal(0, koResult.State.Player2.Health);
         Assert.Equal(MatchOutcome.Knockout(PlayerId.Player1), koResult.Outcome);
         Assert.Equal(MatchEndReason.Knockout, koResult.Outcome.Reason);
         Assert.Contains(koResult.CombatEvents, e => e.Type == CombatEventType.Knockout && e.ActorId == PlayerId.Player1);
         Assert.Equal(FighterAnimationState.Victory, koResult.FrameSnapshots[^1].Player1.AnimationState);
         Assert.Equal(FighterAnimationState.Defeat, koResult.FrameSnapshots[^1].Player2.AnimationState);

         // После KO симуляция отклоняет новые команды
         Assert.Throws<InvalidOperationException>(() =>
             _simulator.ApplyChoicesAndSimulate(koResult.State, new[]
             {
                new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("wait"))
             }));

         // 2. Двойной KO (Trade убивает обоих одновременно -> Draw с причиной DoubleKnockout)
         var doubleKoState = CreateCloseRangeState();
         doubleKoState.Player1.Health = 10; // Получит 10 от Uppercut
         doubleKoState.Player2.Health = 8;  // Получит 8 от Sweep
         doubleKoState.Player2.HitstunFrames = 1;
         RefreshPrompts(doubleKoState);

         var t1 = _simulator.ApplyChoicesAndSimulate(doubleKoState, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("sweep"))
         });
         var t2 = _simulator.ApplyChoicesAndSimulate(t1.State, new[]
         {
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("uppercut"))
         });

         Assert.Equal(SimulationStopReason.MatchFinished, t2.StopReason);
         Assert.Equal(MatchStatus.Finished, t2.State.MatchStatus);
         Assert.Equal(0, t2.State.Player1.Health);
         Assert.Equal(0, t2.State.Player2.Health);
         Assert.Equal(MatchOutcome.DoubleKnockout(), t2.Outcome);
         Assert.Equal(MatchOutcomeType.Draw, t2.Outcome.Type);
         Assert.Equal(MatchEndReason.DoubleKnockout, t2.Outcome.Reason);
         Assert.True(t2.State.IsDraw);
         Assert.Contains(t2.CombatEvents, e => e.Type == CombatEventType.Draw);
         Assert.Equal(FighterAnimationState.Defeat, t2.FrameSnapshots[^1].Player1.AnimationState);
         Assert.Equal(FighterAnimationState.Defeat, t2.FrameSnapshots[^1].Player2.AnimationState);
      }

      [Fact]
      public void ForcedStates_RejectDisallowedCommands()
      {
         var state = _simulator.CreateInitialState();

         // В Hitstun команды отклоняются
         var hitstunState = state.Clone();
         hitstunState.Player1.HitstunFrames = 5;
         RefreshPrompts(hitstunState);
         Assert.Throws<InvalidOperationException>(() =>
             _simulator.ApplyChoicesAndSimulate(hitstunState, new[]
             {
                new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("quick_strike")),
                new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
             }));

         // В Blockstun команды отклоняются
         var blockstunState = state.Clone();
         blockstunState.Player1.BlockstunFrames = 4;
         RefreshPrompts(blockstunState);
         Assert.Throws<InvalidOperationException>(() =>
             _simulator.ApplyChoicesAndSimulate(blockstunState, new[]
             {
                new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("high_block")),
                new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
             }));

         // В Knockdown (пока KnockdownFrames > 0) даже Getup отклоняется
         var kdState = state.Clone();
         kdState.Player1.IsKnockedDown = true;
         kdState.Player1.KnockdownFrames = 4;
         RefreshPrompts(kdState);
         Assert.Throws<InvalidOperationException>(() =>
             _simulator.ApplyChoicesAndSimulate(kdState, new[]
             {
                new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("getup")),
                new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
             }));

         // В окне Wakeup (KnockdownFrames == 0) недоступны обычные атаки и блоки
         kdState.Player1.KnockdownFrames = 0;
         RefreshPrompts(kdState);
         Assert.False(_simulator.ValidateChoice(kdState, PlayerId.Player1, DecisionChoice.StartMove("quick_strike")).IsValid);
         Assert.False(_simulator.ValidateChoice(kdState, PlayerId.Player1, DecisionChoice.StartMove("high_block")).IsValid);
         Assert.True(_simulator.ValidateChoice(kdState, PlayerId.Player1, DecisionChoice.StartMove("getup")).IsValid);
      }
      [Fact]
      public void GetupAndTechRoll_AreInvulnerableInActive_AndPunishableInRecovery()
      {
         // 1. Getup: Active кадры 3..10, Recovery кадры 11..12 -> Heavy Strike (активен на кадре 11) попадает в Recovery
         var getupState = CreateCloseRangeState();
         getupState.Player2.IsKnockedDown = true;
         getupState.Player2.KnockdownFrames = 2;
         RefreshPrompts(getupState);

         var gTurn1 = _simulator.ApplyChoicesAndSimulate(getupState, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("heavy_strike"))
         });
         var gTurn2 = _simulator.ApplyChoicesAndSimulate(gTurn1.State, new[]
         {
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("getup"))
         });

         Assert.Equal(86, gTurn2.State.Player2.Health);
         Assert.Contains(gTurn2.CombatEvents, e => e.Type == CombatEventType.Hit);
         Assert.False(gTurn2.State.Player2.IsKnockedDown);
         Assert.Equal(0, gTurn2.State.Player2.KnockdownFrames);

         var gHitSnap = gTurn2.FrameSnapshots[8]; // Кадр 11
         Assert.Equal(11, gHitSnap.FrameIndex);
         Assert.Equal(FighterAnimationState.Hitstun, gHitSnap.Player2.AnimationState);
         Assert.NotEmpty(gHitSnap.Player2.WorldHurtboxes);

         // После окончания Hitstun открывается Ready (а не повторный Wakeup)
         var gAfterHitstun = SimulateUntilPlayerReady(gTurn2.State, PlayerId.Player2);
         Assert.False(gAfterHitstun.State.Player2.IsKnockedDown);
         Assert.Contains(DecisionReason.Ready, gAfterHitstun.NextDecisionWindow!.GetPrompt(PlayerId.Player2)!.Reasons);

         // 2. TechRoll вперёд: Active кадры 3..12 (неуязвим на кадрах 11 и 12), Recovery кадры 13..16 -> 3-й активный кадр Heavy Strike (кадр 13) попадает!
         var rollState = CreateCloseRangeState();
         rollState.Player2.IsKnockedDown = true;
         rollState.Player2.KnockdownFrames = 2;
         RefreshPrompts(rollState);

         var rTurn1 = _simulator.ApplyChoicesAndSimulate(rollState, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("heavy_strike"))
         });
         var rTurn2 = _simulator.ApplyChoicesAndSimulate(rTurn1.State, new[]
         {
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("tech_roll", MoveDirection.Forward))
         });

         Assert.Equal(86, rTurn2.State.Player2.Health);
         Assert.Contains(rTurn2.CombatEvents, e => e.Type == CombatEventType.Hit && e.FrameIndex == 13);
         Assert.False(rTurn2.State.Player2.IsKnockedDown);
         Assert.Equal(0, rTurn2.State.Player2.KnockdownFrames);

         var rHitSnap = rTurn2.FrameSnapshots[10]; // Кадр 13
         Assert.Equal(13, rHitSnap.FrameIndex);
         Assert.Equal(FighterAnimationState.Hitstun, rHitSnap.Player2.AnimationState);
         Assert.NotEmpty(rHitSnap.Player2.WorldHurtboxes);

         var rAfterHitstun = SimulateUntilPlayerReady(rTurn2.State, PlayerId.Player2);
         Assert.False(rAfterHitstun.State.Player2.IsKnockedDown);
         Assert.Contains(DecisionReason.Ready, rAfterHitstun.NextDecisionWindow!.GetPrompt(PlayerId.Player2)!.Reasons);
      }

      [Fact]
      public void FrameLimitReached_DuringForcedStates_AllowsResumingToRecovery()
      {
         var limited = new SimulationEngine(_catalog, maxFramesPerTurn: 3);

         // Сценарий 1: оба после Clash находятся в Blockstun=6 при лимите 3 кадра на ход
         var clashState = CreateCloseRangeState();
         var t1 = limited.ApplyChoicesAndSimulate(clashState, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("quick_strike")),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("quick_strike"))
         });
         Assert.Equal(SimulationStopReason.FrameLimitReached, t1.StopReason);

         // На кадре 5 происходит Clash (Blockstun=6), на кадре 6 срабатывает лимит, когда у обоих ещё Blockstun=5
         var t2 = limited.ApplyChoicesAndSimulate(t1.State, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.Continue()),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.Continue())
         });
         Assert.Equal(SimulationStopReason.FrameLimitReached, t2.StopReason);
         Assert.Equal(5, t2.State.Player1.BlockstunFrames);
         Assert.True(t2.NextDecisionWindow!.RequiresPlayer(PlayerId.Player1));
         Assert.True(t2.NextDecisionWindow.RequiresPlayer(PlayerId.Player2));

         // Сверхкоманды (удары) в этом окне продолжения всё равно отклоняются
         Assert.Throws<InvalidOperationException>(() =>
             limited.ApplyChoicesAndSimulate(t2.State, new[]
             {
                new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("quick_strike")),
                new PlayerChoice(PlayerId.Player2, DecisionChoice.Continue())
             }));

         // Через Continue докручиваем оставшиеся кадры блокстана (кадры 7..9 и 10..11) до нормального Ready
         var t3 = limited.ApplyChoicesAndSimulate(t2.State, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.Continue()),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.Continue())
         });
         var t4 = limited.ApplyChoicesAndSimulate(t3.State, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.Continue()),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.Continue())
         });

         Assert.Equal(SimulationStopReason.NextDecisionWindow, t4.StopReason);
         Assert.Equal(0, t4.State.Player1.BlockstunFrames);
         Assert.Contains(DecisionReason.Ready, t4.NextDecisionWindow!.GetPrompt(PlayerId.Player1)!.Reasons);

         // Сценарий 2: P1 в Hitstun (6f), P2 в Wait (6f) при лимите 3 -> окно продолжения открывается только для P2
         var oneSided = _simulator.CreateInitialState();
         oneSided.Player1.HitstunFrames = 6;
         RefreshPrompts(oneSided);

         var o1 = limited.ApplyChoicesAndSimulate(oneSided, new[]
         {
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });
         Assert.Equal(SimulationStopReason.FrameLimitReached, o1.StopReason);
         Assert.False(o1.NextDecisionWindow!.RequiresPlayer(PlayerId.Player1));
         Assert.True(o1.NextDecisionWindow.RequiresPlayer(PlayerId.Player2));

         var o2 = limited.ApplyChoicesAndSimulate(o1.State, new[]
         {
            new PlayerChoice(PlayerId.Player2, DecisionChoice.Continue())
         });
         Assert.Equal(SimulationStopReason.NextDecisionWindow, o2.StopReason);
         Assert.True(o2.NextDecisionWindow!.RequiresPlayer(PlayerId.Player1));
         Assert.True(o2.NextDecisionWindow.RequiresPlayer(PlayerId.Player2));
      }

      [Fact]
      public void SingleKO_ViaTrade_ShowsVictoryForWinnerDespiteHitstunOrKnockdown()
      {
         // 1. P1 убивает P2 через Sweep, но сам попадает под Uppercut (Hitstun + воздух) -> в финале P1 в Victory
         var hitstunTrade = CreateCloseRangeState();
         hitstunTrade.Player1.Health = 100;
         hitstunTrade.Player2.Health = 8;
         hitstunTrade.Player2.HitstunFrames = 1;
         RefreshPrompts(hitstunTrade);

         var s1 = _simulator.ApplyChoicesAndSimulate(hitstunTrade, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("sweep"))
         });
         var s2 = _simulator.ApplyChoicesAndSimulate(s1.State, new[]
         {
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("uppercut"))
         });

         Assert.Equal(SimulationStopReason.MatchFinished, s2.StopReason);
         Assert.Equal(MatchOutcome.Knockout(PlayerId.Player1), s2.Outcome);
         Assert.Equal(FighterAnimationState.Victory, s2.FrameSnapshots[^1].Player1.AnimationState);
         Assert.Equal(FighterAnimationState.Defeat, s2.FrameSnapshots[^1].Player2.AnimationState);

         // 2. P1 убивает P2 через Uppercut, но сам получает Sweep (Knockdown) -> в финале P1 в Victory
         var kdTrade = CreateCloseRangeState();
         kdTrade.Player1.Health = 100;
         kdTrade.Player2.Health = 10;
         kdTrade.Player1.HitstunFrames = 1;
         RefreshPrompts(kdTrade);

         var k1 = _simulator.ApplyChoicesAndSimulate(kdTrade, new[]
         {
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("sweep"))
         });
         var k2 = _simulator.ApplyChoicesAndSimulate(k1.State, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("uppercut"))
         });

         Assert.Equal(SimulationStopReason.MatchFinished, k2.StopReason);
         Assert.Equal(MatchOutcome.Knockout(PlayerId.Player1), k2.Outcome);
         Assert.Equal(FighterAnimationState.Victory, k2.FrameSnapshots[^1].Player1.AnimationState);
         Assert.Equal(FighterAnimationState.Defeat, k2.FrameSnapshots[^1].Player2.AnimationState);
      }

      [Fact]
      public void AirBlock_ParriesInsideTwoFrameWindow()
      {
         var state = CreateCloseRangeState();
         state.Player2.Position = new IntVector2(450, 1000);
         state.Player2.Grounded = false;
         state.Player2.HitstunFrames = 3;
         RefreshPrompts(state);

         var turn1 = _simulator.ApplyChoicesAndSimulate(state, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("quick_strike"))
         });
         var turn2 = _simulator.ApplyChoicesAndSimulate(turn1.State, new[]
         {
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("air_block"))
         });

         Assert.Equal(100, turn2.State.Player2.Health);
         Assert.Equal(0, turn2.State.Player2.BlockstunFrames);
         Assert.Contains(turn2.CombatEvents, e => e.Type == CombatEventType.Parry && e.ActorId == PlayerId.Player2);
         Assert.True(turn2.NextDecisionWindow!.RequiresPlayer(PlayerId.Player2));
      }
      [Fact]
      public void Predict_FrameAdvantageP1_MatchesExactFramesUntilWakeup_OnAirborneKnockdown()
      {
         // 1. Grab подбрасывает P2: к концу Grab (кадр 20) P2 ещё в воздухе, и Wakeup наступает на кадре 34 (+14)
         var grabState = CreateCloseRangeState();
         var grabChoices = new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("grab")),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         };

         var grabPrediction = _simulator.Predict(new PredictionRequest
         {
            BaseState = grabState,
            HypotheticalChoices = grabChoices
         });
         var grabActual = _simulator.ApplyChoicesAndSimulate(grabState, grabChoices);

         var current = grabActual.State;
         while (!current.PendingDecisionWindow!.RequiresPlayer(PlayerId.Player2))
         {
            current = _simulator.ApplyChoicesAndSimulate(current, new[]
            {
               new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("wait"))
            }).State;
         }

         int actualFramesUntilWakeup = current.FrameIndex - grabActual.State.FrameIndex;
         Assert.Equal(actualFramesUntilWakeup, grabPrediction.FrameAdvantageP1);

         // 2. Боец только что получил вертикальный импульс с уровня пола (Position.Y == 0, Grounded == false, vy = 150)
         var launchState = CreateCloseRangeState();
         launchState.Player2.Grounded = false;
         launchState.Player2.Position = new IntVector2(450, 0);
         launchState.Player2.Velocity = new IntVector2(180, 150);
         launchState.Player2.IsKnockedDown = true;
         launchState.Player2.KnockdownFrames = SimulationConstants.DefaultKnockdownFrames;
         RefreshPrompts(launchState);

         var waitChoice = new[] { new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("wait")) };
         var launchPrediction = _simulator.Predict(new PredictionRequest
         {
            BaseState = launchState,
            HypotheticalChoices = waitChoice
         });

         var actualAfterWait = _simulator.ApplyChoicesAndSimulate(launchState, waitChoice).State;
         int startFrame = actualAfterWait.FrameIndex;
         while (!actualAfterWait.PendingDecisionWindow!.RequiresPlayer(PlayerId.Player2))
         {
            actualAfterWait = _simulator.ApplyChoicesAndSimulate(actualAfterWait, new[]
            {
               new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("wait"))
            }).State;
         }

         Assert.Equal(actualAfterWait.FrameIndex - startFrame, launchPrediction.FrameAdvantageP1);
      }
   }
}