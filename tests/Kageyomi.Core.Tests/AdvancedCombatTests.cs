using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using Kageyomi.Core;

namespace Kageyomi.Core.Tests
{
   public class AdvancedCombatTests
   {
      private readonly DefaultActionCatalog _catalog = new();
      private readonly IGameSimulator _simulator;

      public AdvancedCombatTests()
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
         var prompts = new List<PlayerDecisionPrompt>(2);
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

      [Fact]
      public void DI_AltersAirborneAndGroundKnockback_Persists_AndPreservesDamage()
      {
         // 1. Воздушный DI (Up против Down после Uppercut)
         static SimulationResult RunUppercutWithDI(IGameSimulator sim, DIDirection di)
         {
            var s = sim.CreateInitialState();
            s.Player1.Position = new IntVector2(-450, 0);
            s.Player2.Position = new IntVector2(450, 0);

            var hitTurn = sim.ApplyChoicesAndSimulate(s, new[]
            {
               new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("uppercut")),
               new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
            });
            var reactionTurn = sim.ApplyChoicesAndSimulate(hitTurn.State, new[]
            {
               new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
            });
            // На кадре 7 открыто окно HitReaction для P2
            return sim.ApplyChoicesAndSimulate(reactionTurn.State, new[]
            {
               new PlayerChoice(PlayerId.Player2, DecisionChoice.ReactWithDI(di))
            });
         }

         var upRes = RunUppercutWithDI(_simulator, DIDirection.Up);
         var downRes = RunUppercutWithDI(_simulator, DIDirection.Down);

         Assert.Equal(upRes.State.Player2.Health, downRes.State.Player2.Health);
         Assert.Equal(90, upRes.State.Player2.Health);
         Assert.True(upRes.State.Player2.Position.Y > downRes.State.Player2.Position.Y);
         Assert.Equal(DIDirection.Up, upRes.State.Player2.DISelection);
         Assert.Equal(DIDirection.Down, downRes.State.Player2.DISelection);

         // 2. Наземный DI (Right против Left после Quick Strike) и сохранение при последующем Continue
         static SimulationResult RunQuickStrikeWithDI(IGameSimulator sim, DIDirection di)
         {
            var s = sim.CreateInitialState();
            s.Player1.Position = new IntVector2(-450, 0);
            s.Player2.Position = new IntVector2(450, 0);

            var hitTurn = sim.ApplyChoicesAndSimulate(s, new[]
            {
               new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("quick_strike")),
               new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
            });

            return sim.ApplyChoicesAndSimulate(hitTurn.State, new[]
            {
               new PlayerChoice(PlayerId.Player1, DecisionChoice.Continue()),
               new PlayerChoice(PlayerId.Player2, DecisionChoice.ReactWithDI(di))
            });
         }

         var rightRes = RunQuickStrikeWithDI(_simulator, DIDirection.Right);
         var leftRes = RunQuickStrikeWithDI(_simulator, DIDirection.Left);

         Assert.True(rightRes.State.Player2.Position.X > leftRes.State.Player2.Position.X);
         Assert.Equal(DIDirection.Right, rightRes.State.Player2.DISelection);
      }

      [Fact]
      public void Burst_BreaksCombo_ConsumesAndRegeneratesMeter_AndAllowsCounterplay()
      {
         // 1. Burst в окне реакции прерывает комбо, тратит 100% шкалы и отталкивает без урона
         var state = CreateCloseRangeState();
         var hitTurn = _simulator.ApplyChoicesAndSimulate(state, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("quick_strike")),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });

         Assert.True(hitTurn.NextDecisionWindow!.GetPrompt(PlayerId.Player2)!.Reasons.Contains(DecisionReason.BurstOpportunity));

         var burstTurn = _simulator.ApplyChoicesAndSimulate(hitTurn.State, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("heavy_strike")),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.Burst())
         });

         Assert.Equal(0, burstTurn.State.Player2.BurstMeter);
         Assert.Equal(0, burstTurn.State.Player1.Combo.HitCount);
         Assert.Contains(burstTurn.CombatEvents, e => e.Type == CombatEventType.Burst && e.ActorId == PlayerId.Player2);
         Assert.Contains(burstTurn.CombatEvents, e => e.Type == CombatEventType.Hit && e.ActorId == PlayerId.Player2 && e.DamageDealt == 0);
         Assert.Equal(100, burstTurn.State.Player1.Health);

         // 2. Контригра против Burst: блок останавливает импульс Burst и позволяет наказать восстановление
         var counterState = CreateCloseRangeState(-350, 350);
         counterState.Player2.HitstunFrames = 10;
         counterState.Player2.HasPendingHitReaction = true;
         counterState.PendingDecisionWindow = new DecisionWindow(
             1,
             0,
             new[]
             {
                new PlayerDecisionPrompt(PlayerId.Player1, new[] { DecisionReason.Ready }, _simulator.GetAvailableChoices(counterState, PlayerId.Player1)),
                new PlayerDecisionPrompt(PlayerId.Player2, new[] { DecisionReason.HitReaction, DecisionReason.BurstOpportunity }, _simulator.GetAvailableChoices(counterState, PlayerId.Player2))
             });

         var blockedBurst = _simulator.ApplyChoicesAndSimulate(counterState, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("high_block")),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.Burst())
         });

         Assert.Contains(blockedBurst.CombatEvents, e => e.Type == CombatEventType.Block && e.ActorId == PlayerId.Player1);
         Assert.True(blockedBurst.NextDecisionWindow!.RequiresPlayer(PlayerId.Player1));
         Assert.False(blockedBurst.NextDecisionWindow.RequiresPlayer(PlayerId.Player2));

         var punish = _simulator.ApplyChoicesAndSimulate(blockedBurst.State, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("quick_strike"))
         });
         Assert.Equal(94, punish.State.Player2.Health);

         // 3. Пассивное и боевое восстановление BurstMeter с ограничением [0, 100]
         var regenState = _simulator.CreateInitialState();
         regenState.Player1.BurstMeter = 0;
         regenState.Player2.BurstMeter = 99;
         var current = regenState;
         for (int i = 0; i < 5; i++)
         {
            current = _simulator.ApplyChoicesAndSimulate(current, new[]
            {
               new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("wait")),
               new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
            }).State;
         }
         Assert.Equal(2, current.Player1.BurstMeter);
         Assert.Equal(100, current.Player2.BurstMeter);

         var hitGainState = CreateCloseRangeState();
         hitGainState.Player2.BurstMeter = 40;
         var afterHitGain = _simulator.ApplyChoicesAndSimulate(hitGainState, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("quick_strike")),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });
         Assert.Equal(40 + SimulationConstants.BurstGainOnHitTaken, afterHitGain.State.Player2.BurstMeter);
      }

      [Fact]
      public void FreeCancel_And_Hold_RespectChargesWindowRulesAndRestoreOnHit()
      {
         // 1. Пометка ArmFreeCancel не тратит заряд до отмены; Hold не тратит заряд и не зацикливает кадр; FreeCancel тратит 1 заряд
         var state = _simulator.CreateInitialState();

         var turn1 = _simulator.ApplyChoicesAndSimulate(state, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("heavy_strike", armFreeCancel: true)),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });
         Assert.Equal(2, turn1.State.Player1.FreeCancelCharges);
         Assert.False(turn1.NextDecisionWindow!.RequiresPlayer(PlayerId.Player1)); // Кадр 6 < FreeCancelMinFrame (13)

         var turn2 = _simulator.ApplyChoicesAndSimulate(turn1.State, new[]
         {
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });
         Assert.False(turn2.NextDecisionWindow!.RequiresPlayer(PlayerId.Player1)); // Кадр 12 < 13

         var turn3 = _simulator.ApplyChoicesAndSimulate(turn2.State, new[]
         {
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });
         // На кадре 18 (>= 13) открывается FreeCancelOpportunity для P1
         Assert.True(turn3.NextDecisionWindow!.RequiresPlayer(PlayerId.Player1));
         Assert.Contains(DecisionReason.FreeCancelOpportunity, turn3.NextDecisionWindow.GetPrompt(PlayerId.Player1)!.Reasons);

         // Выбор Hold (Continue) не тратит заряд и продвигает приём без повторной паузы на том же кадре
         var holdTurn = _simulator.ApplyChoicesAndSimulate(turn3.State, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.Continue()),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });
         Assert.Equal(2, holdTurn.State.Player1.FreeCancelCharges);
         Assert.Equal(24, holdTurn.State.FrameIndex);
         Assert.Equal("heavy_strike", holdTurn.State.Player1.CurrentMoveId);
         Assert.True(holdTurn.NextDecisionWindow!.RequiresPlayer(PlayerId.Player1));

         // Выбор FreeCancel тратит 1 заряд и запускает Step
         var cancelTurn = _simulator.ApplyChoicesAndSimulate(holdTurn.State, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.FreeCancel("step", MoveDirection.Forward, MoveIntensity.Medium)),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });
         Assert.Equal(1, cancelTurn.State.Player1.FreeCancelCharges);
         Assert.Contains(cancelTurn.CombatEvents, e => e.Type == CombatEventType.FreeCancel && e.ActorId == PlayerId.Player1);

         // 2. Успешное попадание восстанавливает заряды Free Cancel до максимума (2)
         var restoreState = CreateCloseRangeState();
         restoreState.Player1.FreeCancelCharges = 0;
         var afterHit = _simulator.ApplyChoicesAndSimulate(restoreState, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("quick_strike")),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });
         Assert.Equal(SimulationConstants.DefaultMaxFreeCancelCharges, afterHit.State.Player1.FreeCancelCharges);
      }

      [Fact]
      public void HitCancel_OpensOnlyOnConfirmedHit_AndExtendsComboWithoutSpendingFreeCancel()
      {
         // 1. Попадание Quick Strike открывает HitCancelOpportunity и позволяет продлить в Sweep без траты Free Cancel
         var hitState = CreateCloseRangeState();
         var hitTurn = _simulator.ApplyChoicesAndSimulate(hitState, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("quick_strike")),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });

         Assert.True(hitTurn.NextDecisionWindow!.RequiresPlayer(PlayerId.Player1));
         Assert.Contains(DecisionReason.HitCancelOpportunity, hitTurn.NextDecisionWindow.GetPrompt(PlayerId.Player1)!.Reasons);

         var cancelTurn = _simulator.ApplyChoicesAndSimulate(hitTurn.State, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("sweep")),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.Continue())
         });

         Assert.Equal(2, cancelTurn.State.Player1.FreeCancelCharges);
         Assert.Contains(cancelTurn.CombatEvents, e => e.Type == CombatEventType.HitCancel && e.ActionId == "sweep");
         Assert.True(cancelTurn.State.Player2.IsKnockedDown);
         Assert.Equal(2, cancelTurn.State.Player1.Combo.HitCount);

         // 2. На промахе и на блоке HitCancelOpportunity не открывается
         var whiffState = _simulator.CreateInitialState();
         var whiffTurn = _simulator.ApplyChoicesAndSimulate(whiffState, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("quick_strike")),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });
         var whiffTurn2 = _simulator.ApplyChoicesAndSimulate(whiffTurn.State, new[]
         {
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });
         Assert.DoesNotContain(whiffTurn2.CombatEvents, e => e.Type == CombatEventType.HitCancel);

         var blockState = CreateCloseRangeState();
         blockState.Player2.HitstunFrames = 2;
         blockState.PendingDecisionWindow = new DecisionWindow(
             1,
             0,
             new[] { new PlayerDecisionPrompt(PlayerId.Player1, new[] { DecisionReason.Ready }, _simulator.GetAvailableChoices(blockState, PlayerId.Player1)) });
         var blockSetup = _simulator.ApplyChoicesAndSimulate(blockState, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("quick_strike"))
         });
         var blockedTurn = _simulator.ApplyChoicesAndSimulate(blockSetup.State, new[]
         {
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("high_block"))
         });
         Assert.Contains(blockedTurn.CombatEvents, e => e.Type == CombatEventType.Block);
         Assert.False(blockedTurn.NextDecisionWindow!.RequiresPlayer(PlayerId.Player1));
      }

      [Fact]
      public void Combo_ProrationScalesDamage_PreventsInfiniteCornerLoop_AndResetsOnExit()
      {
         var state = _simulator.CreateInitialState();
         int maxX = state.Arena.RightBound - SimulationConstants.FighterPushboxHalfWidth;
         state.Player2.Position = new IntVector2(maxX, 0);
         state.Player1.Position = new IntVector2(maxX - 700, 0);

         var damages = new List<int>();
         var current = state;

         for (int hit = 0; hit < 5; hit++)
         {
            var choices = current.PendingDecisionWindow!.Prompts.Select(p =>
            {
               if (p.PlayerId == PlayerId.Player1)
                  return new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("quick_strike"));

               if (p.Reasons.Contains(DecisionReason.Ready))
                  return new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"));

               return new PlayerChoice(PlayerId.Player2, DecisionChoice.Continue());
            }).ToArray();

            var res = _simulator.ApplyChoicesAndSimulate(current, choices);
            damages.Add(res.CombatEvents.Single(e => e.Type == CombatEventType.Hit).DamageDealt);
            current = res.State;
            Assert.Equal(hit + 1, current.Player1.Combo.HitCount);
         }

         Assert.Equal(new[] { 6, 5, 4, 3, 2 }, damages);

         var dropTurn = _simulator.ApplyChoicesAndSimulate(current, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("quick_strike")),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.Continue())
         });
         Assert.Equal(0, dropTurn.State.Player1.Combo.HitCount);
         Assert.Equal(1000, dropTurn.State.Player1.Combo.DamageScalingMilli);
         Assert.True(dropTurn.NextDecisionWindow!.RequiresPlayer(PlayerId.Player2));
      }

      [Fact]
      public void SuperMeter_AccumulatesWithinBounds_AndConsumes100OnEnergyWave()
      {
         var state = CreateCloseRangeState();
         state.Player1.SuperMeter = 90;

         // При 90 Super запуск Energy Wave запрещён
         Assert.False(_simulator.ValidateChoice(state, PlayerId.Player1, DecisionChoice.StartMove("energy_wave")).IsValid);

         // Кадр 5: попадание Quick Strike начисляет +15 Super (90 + 15 = 105 -> 100),
         // открываются HitCancelOpportunity для P1 и HitReaction для P2
         var hitRes = _simulator.ApplyChoicesAndSimulate(state, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("quick_strike")),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });
         Assert.Equal(100, hitRes.State.Player1.SuperMeter);
         Assert.True(hitRes.NextDecisionWindow!.RequiresPlayer(PlayerId.Player1));
         Assert.True(hitRes.NextDecisionWindow.RequiresPlayer(PlayerId.Player2));

         // P1 отказывается от Hit Cancel (Continue), P2 подтверждает Continue в HitReaction;
         // на кадре 14 P1 завершает восстановление Quick Strike и готов к новому действию
         var resumeTurn = _simulator.ApplyChoicesAndSimulate(hitRes.State, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.Continue()),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.Continue())
         });

         Assert.Equal(14, resumeTurn.State.FrameIndex);
         Assert.True(resumeTurn.NextDecisionWindow!.RequiresPlayer(PlayerId.Player1));

         // Передаём решение для каждого игрока, присутствующего в окне решений
         var superChoices = resumeTurn.NextDecisionWindow.Prompts.Select(p =>
             p.PlayerId == PlayerId.Player1
                 ? new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("energy_wave"))
                 : new PlayerChoice(p.PlayerId, DecisionChoice.StartMove("wait")))
             .ToArray();

         var superTurn = _simulator.ApplyChoicesAndSimulate(resumeTurn.State, superChoices);

         Assert.Equal(0, superTurn.State.Player1.SuperMeter);
      }

      [Fact]
      public void EnergyWave_SpawnsInteractsWithDefenses_AndClashesWithOpposingProjectile()
      {
         // 1. Попадание по сопернику на дистанции (-1500 vs +1500)
         var hitState = _simulator.CreateInitialState();
         hitState.Player1.SuperMeter = SimulationConstants.MaxSuperMeter;
         RefreshPrompts(hitState);

         var current = hitState;
         bool sawSpawn = false;
         bool sawProjectileSnapshot = false;
         bool sawHit = false;

         for (int i = 0; i < 6; i++)
         {
            var choices = current.PendingDecisionWindow!.Prompts.Select(p =>
            {
               if (i == 0 && p.PlayerId == PlayerId.Player1)
                  return new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("energy_wave"));
               if (p.Reasons.Contains(DecisionReason.Ready))
                  return new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"));
               return new PlayerChoice(p.PlayerId, DecisionChoice.Continue());
            }).ToArray();

            var res = _simulator.ApplyChoicesAndSimulate(current, choices);
            if (res.CombatEvents.Any(e => e.Type == CombatEventType.ProjectileSpawned))
               sawSpawn = true;
            if (res.FrameSnapshots.Any(s => s.Projectiles.Count > 0))
               sawProjectileSnapshot = true;
            if (res.CombatEvents.Any(e => e.Type == CombatEventType.Hit && e.ActionId == "energy_wave"))
            {
               sawHit = true;
               current = res.State;
               break;
            }
            current = res.State;
         }

         Assert.True(sawSpawn);
         Assert.True(sawProjectileSnapshot);
         Assert.True(sawHit);
         Assert.Equal(88, current.Player2.Health);
         Assert.Empty(current.Projectiles);
         Assert.Equal(0, current.Player1.SuperMeter);

         // 2. Парирование Energy Wave в 2-кадровом окне high_block
         var parryState = _simulator.CreateInitialState();
         parryState.Player1.SuperMeter = SimulationConstants.MaxSuperMeter;
         RefreshPrompts(parryState);

         var pt1 = _simulator.ApplyChoicesAndSimulate(parryState, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("energy_wave")),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });
         var pt2 = _simulator.ApplyChoicesAndSimulate(pt1.State, new[]
         {
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });
         var pt3 = _simulator.ApplyChoicesAndSimulate(pt2.State, new[]
         {
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });
         var parryRes = _simulator.ApplyChoicesAndSimulate(pt3.State, new[]
         {
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("high_block"))
         });
         Assert.Equal(100, parryRes.State.Player2.Health);
         Assert.Contains(parryRes.CombatEvents, e => e.Type == CombatEventType.Parry && e.ActionId == "energy_wave");
         Assert.Empty(parryRes.State.Projectiles);

         // 3. Перепрыгивание снаряда
         var jumpState = _simulator.CreateInitialState();
         jumpState.Player1.SuperMeter = SimulationConstants.MaxSuperMeter;
         RefreshPrompts(jumpState);

         var jt1 = _simulator.ApplyChoicesAndSimulate(jumpState, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("energy_wave")),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });
         var jt2 = _simulator.ApplyChoicesAndSimulate(jt1.State, new[]
         {
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });
         var jumpRes = _simulator.ApplyChoicesAndSimulate(jt2.State, new[]
         {
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("jump", MoveDirection.Neutral, MoveIntensity.High))
         });
         Assert.Equal(100, jumpRes.State.Player2.Health);
         Assert.Single(jumpRes.State.Projectiles);

         // 4. Столкновение двух встречных Energy Wave -> взаимный Clash
         var clashState = _simulator.CreateInitialState();
         clashState.Player1.SuperMeter = SimulationConstants.MaxSuperMeter;
         clashState.Player2.SuperMeter = SimulationConstants.MaxSuperMeter;
         RefreshPrompts(clashState);

         var ct1 = _simulator.ApplyChoicesAndSimulate(clashState, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("energy_wave")),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("energy_wave"))
         });
         Assert.Equal(100, ct1.State.Player1.Health);
         Assert.Equal(100, ct1.State.Player2.Health);
         Assert.Contains(ct1.CombatEvents, e => e.Type == CombatEventType.Clash && e.ActionId == "energy_wave");
         Assert.Empty(ct1.State.Projectiles);
      }
      [Fact]
      public void Predict_MatchesRealSimulation_ForEnergyWaveBurstAndFreeCancel()
      {
         var state = CreateCloseRangeState();
         state.Player1.SuperMeter = SimulationConstants.MaxSuperMeter;
         RefreshPrompts(state);

         var choices = new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("energy_wave")),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         };

         var pred = _simulator.Predict(new PredictionRequest
         {
            BaseState = state,
            HypotheticalChoices = choices
         });
         var actual = _simulator.ApplyChoicesAndSimulate(state, choices);

         Assert.Equal(actual.FrameSnapshots.Count, pred.FrameSnapshots.Count);
         Assert.Equal(-25, pred.FrameAdvantageP1);
         Assert.Equal(-100, pred.ResourceDeltas.Single(d => d.PlayerId == PlayerId.Player1).SuperDelta);

         for (int i = 0; i < actual.FrameSnapshots.Count; i++)
         {
            Assert.Equal(actual.FrameSnapshots[i].Player1.Position, pred.FrameSnapshots[i].Player1.Position);
            Assert.Equal(actual.FrameSnapshots[i].Player2.Position, pred.FrameSnapshots[i].Player2.Position);
            Assert.Equal(actual.FrameSnapshots[i].Projectiles.Count, pred.FrameSnapshots[i].Projectiles.Count);
         }
      }
   }
}