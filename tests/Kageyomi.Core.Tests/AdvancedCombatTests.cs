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

      private sealed class CustomBurstCatalog : IActionCatalog
      {
         private readonly IActionCatalog _inner;
         private readonly ActionDefinition _customBurst;

         public CustomBurstCatalog(IActionCatalog inner, ActionDefinition customBurst)
         {
            _inner = inner;
            _customBurst = customBurst;
         }

         public ActionDefinition? GetById(string actionId) =>
             string.Equals(actionId, "burst", StringComparison.Ordinal)
                 ? _customBurst
                 : _inner.GetById(actionId);

         public IReadOnlyList<ActionDefinition> GetAll() => _inner.GetAll();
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
      public void DI_AltersAirborneAndGroundKnockback_Persists_RespectsCap_AndPreservesDamage()
      {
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

         // Проверка ограничения накопленной горизонтальной добавки DI (±60)
         var capState = _simulator.CreateInitialState();
         capState.Player2.Grounded = false;
         capState.Player2.Position = new IntVector2(450, 5000);
         capState.Player2.HitstunFrames = 60;
         capState.Player2.DISelection = DIDirection.Right;
         capState.Player2.Velocity = new IntVector2(100, 300);
         RefreshPrompts(capState);

         var cur = capState;
         for (int i = 0; i < 6 && cur.Player2.HitstunFrames > 0; i++)
         {
            var res = _simulator.ApplyChoicesAndSimulate(cur, new[]
            {
               new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("wait"))
            });
            Assert.InRange(
                res.State.Player2.CumulativeDIHorizontalApplied,
                -SimulationConstants.DIMaxHorizontalCumulative,
                SimulationConstants.DIMaxHorizontalCumulative);
            cur = res.State;
         }
         Assert.Equal(SimulationConstants.DIMaxHorizontalCumulative, cur.Player2.CumulativeDIHorizontalApplied);
      }

      [Fact]
      public void Burst_BreaksCombo_ConsumesAndRegeneratesMeter_AndAllowsCounterplay()
      {
         var state = CreateCloseRangeState();
         var hitTurn = _simulator.ApplyChoicesAndSimulate(state, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("quick_strike")),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });

         Assert.Contains(DecisionReason.BurstOpportunity, hitTurn.NextDecisionWindow!.GetPrompt(PlayerId.Player2)!.Reasons);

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
      public void Burst_UsesInjectedActionCatalog()
      {
         var customBurst = DefaultActionCatalog.BurstAction with
         {
            StartupFrames = 2,
            ActiveFrames = 2,
            RecoveryFrames = 5,
            HitboxTimeline = new[] { new TimedBox(2, 3, new IntRect(-900, 0, 1800, 1800), HitboxKind.Burst) }
         };
         var customSim = new SimulationEngine(new CustomBurstCatalog(_catalog, customBurst));

         var state = customSim.CreateInitialState();
         state.Player1.Position = new IntVector2(-450, 0);
         state.Player2.Position = new IntVector2(450, 0);
         state.Player2.HitstunFrames = 10;
         state.Player2.HasPendingHitReaction = true;
         state.PendingDecisionWindow = new DecisionWindow(
             1,
             0,
             new[]
             {
                new PlayerDecisionPrompt(PlayerId.Player1, new[] { DecisionReason.Ready }, customSim.GetAvailableChoices(state, PlayerId.Player1)),
                new PlayerDecisionPrompt(PlayerId.Player2, new[] { DecisionReason.HitReaction, DecisionReason.BurstOpportunity }, customSim.GetAvailableChoices(state, PlayerId.Player2))
             });

         var res = customSim.ApplyChoicesAndSimulate(state, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("wait")),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.Burst())
         });

         Assert.Contains(res.CombatEvents, e => e.Type == CombatEventType.Hit && e.ActorId == PlayerId.Player2 && e.FrameIndex == 3);
      }

      [Fact]
      public void FreeCancel_And_Hold_RespectChargesWindowRulesAndRestoreOneChargeOnHit()
      {
         var state = _simulator.CreateInitialState();

         // Heavy Strike: FreeCancelMinFrame = 12, TotalFrames = 25
         var turn1 = _simulator.ApplyChoicesAndSimulate(state, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("heavy_strike", armFreeCancel: true)),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });
         Assert.Equal(2, turn1.State.Player1.FreeCancelCharges);
         Assert.False(turn1.NextDecisionWindow!.RequiresPlayer(PlayerId.Player1)); // Кадр 6 < 12

         var turn2 = _simulator.ApplyChoicesAndSimulate(turn1.State, new[]
         {
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });
         // На кадре 12 (>= FreeCancelMinFrame = 12) открывается FreeCancelOpportunity для P1
         Assert.True(turn2.NextDecisionWindow!.RequiresPlayer(PlayerId.Player1));
         Assert.Contains(DecisionReason.FreeCancelOpportunity, turn2.NextDecisionWindow.GetPrompt(PlayerId.Player1)!.Reasons);

         var windowChoices = turn2.NextDecisionWindow.GetPrompt(PlayerId.Player1)!.AvailableChoices;
         var queriedChoices = _simulator.GetAvailableChoices(turn2.State, PlayerId.Player1);
         Assert.Equal(
             windowChoices.Where(c => c.IsAvailable).Select(c => (c.Kind, c.Action?.Id)).ToArray(),
             queriedChoices.Where(c => c.IsAvailable).Select(c => (c.Kind, c.Action?.Id)).ToArray());

         var holdTurn = _simulator.ApplyChoicesAndSimulate(turn2.State, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.Continue()),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });
         Assert.Equal(2, holdTurn.State.Player1.FreeCancelCharges);
         Assert.Equal(18, holdTurn.State.FrameIndex);
         Assert.Equal("heavy_strike", holdTurn.State.Player1.CurrentMoveId);
         Assert.True(holdTurn.NextDecisionWindow!.RequiresPlayer(PlayerId.Player1));

         var cancelTurn = _simulator.ApplyChoicesAndSimulate(holdTurn.State, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.FreeCancel("step", MoveDirection.Forward, MoveIntensity.Medium)),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });
         Assert.Equal(1, cancelTurn.State.Player1.FreeCancelCharges);
         Assert.Contains(cancelTurn.CombatEvents, e => e.Type == CombatEventType.FreeCancel && e.ActorId == PlayerId.Player1);

         // Успешное попадание восстанавливает ровно 1 заряд Free Cancel (а не оба)
         var restoreState = CreateCloseRangeState();
         restoreState.Player1.FreeCancelCharges = 0;
         var afterHit = _simulator.ApplyChoicesAndSimulate(restoreState, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("quick_strike")),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });
         Assert.Equal(1, afterHit.State.Player1.FreeCancelCharges);
      }

      [Fact]
      public void HitCancel_OpensOnlyOnConfirmedHit_MatchesGetAvailableChoices_AndExtendsCombo()
      {
         var hitState = CreateCloseRangeState();
         var hitTurn = _simulator.ApplyChoicesAndSimulate(hitState, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("quick_strike")),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });

         Assert.True(hitTurn.NextDecisionWindow!.RequiresPlayer(PlayerId.Player1));
         Assert.Contains(DecisionReason.HitCancelOpportunity, hitTurn.NextDecisionWindow.GetPrompt(PlayerId.Player1)!.Reasons);

         var windowChoices = hitTurn.NextDecisionWindow.GetPrompt(PlayerId.Player1)!.AvailableChoices;
         var queriedChoices = _simulator.GetAvailableChoices(hitTurn.State, PlayerId.Player1);
         Assert.Equal(
             windowChoices.Where(c => c.IsAvailable).Select(c => (c.Kind, c.Action?.Id)).ToArray(),
             queriedChoices.Where(c => c.IsAvailable).Select(c => (c.Kind, c.Action?.Id)).ToArray());

         var cancelTurn = _simulator.ApplyChoicesAndSimulate(hitTurn.State, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("sweep")),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.Continue())
         });

         Assert.Equal(2, cancelTurn.State.Player1.FreeCancelCharges);
         Assert.Contains(cancelTurn.CombatEvents, e => e.Type == CombatEventType.HitCancel && e.ActionId == "sweep");
         Assert.True(cancelTurn.State.Player2.IsKnockedDown);
         Assert.Equal(2, cancelTurn.State.Player1.Combo.HitCount);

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

         Assert.False(_simulator.ValidateChoice(state, PlayerId.Player1, DecisionChoice.StartMove("energy_wave")).IsValid);

         var hitRes = _simulator.ApplyChoicesAndSimulate(state, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("quick_strike")),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });
         Assert.Equal(100, hitRes.State.Player1.SuperMeter);

         var resumeTurn = _simulator.ApplyChoicesAndSimulate(hitRes.State, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.Continue()),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.Continue())
         });

         Assert.Equal(14, resumeTurn.State.FrameIndex);
         Assert.True(resumeTurn.NextDecisionWindow!.RequiresPlayer(PlayerId.Player1));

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
         // 1. Попадание по сопернику на дистанции (-1500 vs +1500), урон 14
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
         Assert.Equal(86, current.Player2.Health);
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
      public void Projectile_ChecksCollisionOnFinalLifetimeFrame_BeforeExpiring()
      {
         var state = _simulator.CreateInitialState();
         state.Projectiles.Add(new ProjectileState
         {
            Id = state.NextProjectileId++,
            OwnerId = PlayerId.Player1,
            Position = new IntVector2(state.Player2.Position.X - SimulationConstants.EnergyWaveSpeedPerFrame, 900),
            Velocity = new IntVector2(SimulationConstants.EnergyWaveSpeedPerFrame, 0),
            Damage = 14,
            HitstunFrames = 18,
            BlockstunFrames = 10,
            Knockback = new IntVector2(280, 150),
            LocalHitbox = new IntRect(-200, -250, 400, 500),
            RemainingLifetimeFrames = 1
         });

         var res = _simulator.ApplyChoicesAndSimulate(state, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("wait")),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });

         Assert.Equal(86, res.State.Player2.Health);
         Assert.Contains(res.CombatEvents, e => e.Type == CombatEventType.Hit && e.ActionId == "energy_wave");
         Assert.DoesNotContain(res.CombatEvents, e => e.Type == CombatEventType.ProjectileExpired);
         Assert.Empty(res.State.Projectiles);
      }

      [Fact]
      public void ProjectileClash_ConsumesEachProjectileOnlyOncePerFrame()
      {
         var state = _simulator.CreateInitialState();
         state.Projectiles.Add(new ProjectileState
         {
            Id = state.NextProjectileId++,
            OwnerId = PlayerId.Player1,
            Position = new IntVector2(-SimulationConstants.EnergyWaveSpeedPerFrame, 900),
            Velocity = new IntVector2(SimulationConstants.EnergyWaveSpeedPerFrame, 0),
            LocalHitbox = new IntRect(-200, -250, 400, 500),
            RemainingLifetimeFrames = 20
         });
         state.Projectiles.Add(new ProjectileState
         {
            Id = state.NextProjectileId++,
            OwnerId = PlayerId.Player2,
            Position = new IntVector2(SimulationConstants.EnergyWaveSpeedPerFrame, 900),
            Velocity = new IntVector2(-SimulationConstants.EnergyWaveSpeedPerFrame, 0),
            Damage = 14,
            HitstunFrames = 18,
            BlockstunFrames = 10,
            Knockback = new IntVector2(280, 150),
            LocalHitbox = new IntRect(-200, -250, 400, 500),
            RemainingLifetimeFrames = 20
         });
         state.Projectiles.Add(new ProjectileState
         {
            Id = state.NextProjectileId++,
            OwnerId = PlayerId.Player2,
            Position = new IntVector2(SimulationConstants.EnergyWaveSpeedPerFrame, 900),
            Velocity = new IntVector2(-SimulationConstants.EnergyWaveSpeedPerFrame, 0),
            Damage = 14,
            HitstunFrames = 18,
            BlockstunFrames = 10,
            Knockback = new IntVector2(280, 150),
            LocalHitbox = new IntRect(-200, -250, 400, 500),
            RemainingLifetimeFrames = 20
         });

         var res = _simulator.ApplyChoicesAndSimulate(state, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("wait")),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });

         Assert.Single(res.CombatEvents, e => e.Type == CombatEventType.Clash && e.ActionId == "energy_wave");
         Assert.Single(res.FrameSnapshots[0].Projectiles);
         Assert.Equal(PlayerId.Player2, res.FrameSnapshots[0].Projectiles[0].OwnerId);
         Assert.Contains(res.CombatEvents, e => e.Type == CombatEventType.Hit && e.ActorId == PlayerId.Player2 && e.ActionId == "energy_wave");
      }

      [Fact]
      public void SimultaneousMeleeAndProjectile_DoesNotAllowStaleParryOrOverwriteKnockdown()
      {
         var state = CreateCloseRangeState();
         state.Player2.HitstunFrames = 5;
         RefreshPrompts(state);

         var turn1 = _simulator.ApplyChoicesAndSimulate(state, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("grab"))
         });

         turn1.State.Projectiles.Add(new ProjectileState
         {
            Id = turn1.State.NextProjectileId++,
            OwnerId = PlayerId.Player1,
            Position = new IntVector2(450 - SimulationConstants.EnergyWaveSpeedPerFrame, 900),
            Velocity = new IntVector2(SimulationConstants.EnergyWaveSpeedPerFrame, 0),
            Damage = 14,
            HitstunFrames = 18,
            BlockstunFrames = 10,
            Knockback = new IntVector2(280, 150),
            LocalHitbox = new IntRect(-200, -250, 400, 500),
            RemainingLifetimeFrames = 20
         });

         var turn2 = _simulator.ApplyChoicesAndSimulate(turn1.State, new[]
         {
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("high_block"))
         });

         Assert.DoesNotContain(turn2.CombatEvents, e => e.Type is CombatEventType.Parry or CombatEventType.Block);
         Assert.True(turn2.State.Player2.IsKnockedDown);
         Assert.Equal(78, turn2.State.Player2.Health); // 100 - 10 (Grab) - 12 (Energy Wave с Proration 85%)
         Assert.Equal(2, turn2.State.Player1.Combo.HitCount);
      }

      [Fact]
      public void Predict_WithStopAtNextDecisionFalse_PreservesEndpointDecisionWindow()
      {
         var state = CreateCloseRangeState();
         var choices = new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("quick_strike")),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         };

         var atHitFrame = _simulator.Predict(new PredictionRequest
         {
            BaseState = state,
            HypotheticalChoices = choices,
            FrameLimit = 5,
            StopAtNextDecision = false
         });

         Assert.False(atHitFrame.Truncated);
         Assert.Equal(5, atHitFrame.FrameSnapshots.Count);
         Assert.NotNull(atHitFrame.EndpointDecisionWindow);
         Assert.Contains(DecisionReason.HitCancelOpportunity, atHitFrame.EndpointDecisionWindow!.GetPrompt(PlayerId.Player1)!.Reasons);
         Assert.Contains(DecisionReason.HitReaction, atHitFrame.EndpointDecisionWindow.GetPrompt(PlayerId.Player2)!.Reasons);

         var afterHitFrame = _simulator.Predict(new PredictionRequest
         {
            BaseState = state,
            HypotheticalChoices = choices,
            FrameLimit = 10,
            StopAtNextDecision = false
         });

         Assert.False(afterHitFrame.Truncated);
         Assert.Equal(10, afterHitFrame.FrameSnapshots.Count);
         Assert.Null(afterHitFrame.EndpointDecisionWindow);
         Assert.False(afterHitFrame.FinalState!.Player1.HasPendingHitCancel);
         Assert.False(afterHitFrame.FinalState.Player2.HasPendingHitReaction);
      }

      [Fact]
      public void Predict_FrameAdvantageP1_AccountsForAirborneDIDuringKnockdown()
      {
         static (int? Predicted, int Actual) MeasureAdvantage(IGameSimulator sim, DIDirection di)
         {
            var s = sim.CreateInitialState();
            s.Player1.Position = new IntVector2(-450, 0);
            s.Player2.Position = new IntVector2(450, 0);

            var hitTurn = sim.ApplyChoicesAndSimulate(s, new[]
            {
               new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("grab")),
               new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
            });

            var diChoice = new[] { new PlayerChoice(PlayerId.Player2, DecisionChoice.ReactWithDI(di)) };
            var pred = sim.Predict(new PredictionRequest { BaseState = hitTurn.State, HypotheticalChoices = diChoice });
            var atRecovery = sim.ApplyChoicesAndSimulate(hitTurn.State, diChoice).State;

            var current = atRecovery;
            while (!current.PendingDecisionWindow!.RequiresPlayer(PlayerId.Player2))
            {
               current = sim.ApplyChoicesAndSimulate(current, new[]
               {
                  new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("wait"))
               }).State;
            }

            return (pred.FrameAdvantageP1, current.FrameIndex - atRecovery.FrameIndex);
         }

         var down = MeasureAdvantage(_simulator, DIDirection.Down);
         var up = MeasureAdvantage(_simulator, DIDirection.Up);

         Assert.Equal(down.Actual, down.Predicted);
         Assert.Equal(up.Actual, up.Predicted);
         Assert.True(up.Actual > down.Actual);
      }

      [Fact]
      public void Predict_MatchesRealSimulation_ForEnergyWaveFlightAndHit()
      {
         var state = _simulator.CreateInitialState();
         state.Player1.SuperMeter = SimulationConstants.MaxSuperMeter;
         state.Player2.BurstMeter = 50;
         RefreshPrompts(state);

         var choices = new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("energy_wave")),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         };

         var pred = _simulator.Predict(new PredictionRequest
         {
            BaseState = state,
            HypotheticalChoices = choices,
            FrameLimit = 20,
            StopAtNextDecision = false
         });

         var actualSnaps = new List<FrameSnapshot>();
         var cur = state;
         var nextChoices = choices;
         while (actualSnaps.Count < 20)
         {
            var res = _simulator.ApplyChoicesAndSimulate(cur, nextChoices);
            actualSnaps.AddRange(res.FrameSnapshots);
            cur = res.State;
            if (actualSnaps.Count >= 20) break;

            nextChoices = cur.PendingDecisionWindow!.Prompts.Select(p =>
                p.Reasons.Contains(DecisionReason.Ready)
                    ? new PlayerChoice(p.PlayerId, DecisionChoice.StartMove("wait"))
                    : new PlayerChoice(p.PlayerId, DecisionChoice.Continue()))
                .ToArray();
         }

         Assert.False(pred.Truncated);
         Assert.Equal(20, pred.FrameSnapshots.Count);
         Assert.Contains(pred.CombatEvents, e => e.Type == CombatEventType.ProjectileSpawned);
         Assert.Contains(pred.CombatEvents, e => e.Type == CombatEventType.Hit && e.ActionId == "energy_wave");
         Assert.Equal(-100, pred.ResourceDeltas.Single(d => d.PlayerId == PlayerId.Player1).SuperDelta);
         Assert.Equal(-14, pred.ResourceDeltas.Single(d => d.PlayerId == PlayerId.Player2).HealthDelta);
         Assert.Equal(SimulationConstants.BurstGainOnHitTaken + 1, pred.ResourceDeltas.Single(d => d.PlayerId == PlayerId.Player2).BurstDelta);

         for (int i = 0; i < 20; i++)
         {
            Assert.Equal(actualSnaps[i].Projectiles.Count, pred.FrameSnapshots[i].Projectiles.Count);
            if (actualSnaps[i].Projectiles.Count > 0)
               Assert.Equal(actualSnaps[i].Projectiles[0].Position, pred.FrameSnapshots[i].Projectiles[0].Position);
            Assert.Equal(actualSnaps[i].Player2.Health, pred.FrameSnapshots[i].Player2.Health);
         }
      }

      [Fact]
      public void Predict_MatchesRealSimulation_ForBurstFreeCancelHitCancelAndDI()
      {
         var hitState = CreateCloseRangeState();
         var afterQuickHit = _simulator.ApplyChoicesAndSimulate(hitState, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("quick_strike")),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         }).State;

         var burstChoices = new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("heavy_strike")),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.Burst())
         };
         var burstPred = _simulator.Predict(new PredictionRequest { BaseState = afterQuickHit, HypotheticalChoices = burstChoices });
         var burstActual = _simulator.ApplyChoicesAndSimulate(afterQuickHit, burstChoices);
         Assert.Equal(-100, burstPred.ResourceDeltas.Single(d => d.PlayerId == PlayerId.Player2).BurstDelta);
         Assert.Equal(burstActual.FrameSnapshots.Count, burstPred.FrameSnapshots.Count);
         Assert.Equal(burstActual.State.Player1.Position, burstPred.FinalState!.Player1.Position);
         Assert.Equal(burstActual.CombatEvents.Count, burstPred.CombatEvents.Count);

         var hcDiChoices = new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("sweep")),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.ReactWithDI(DIDirection.UpRight))
         };
         var hcDiPred = _simulator.Predict(new PredictionRequest { BaseState = afterQuickHit, HypotheticalChoices = hcDiChoices });
         var hcDiActual = _simulator.ApplyChoicesAndSimulate(afterQuickHit, hcDiChoices);
         Assert.Equal(hcDiActual.FrameSnapshots.Count, hcDiPred.FrameSnapshots.Count);
         Assert.Equal(hcDiActual.State.Player2.Position, hcDiPred.FinalState!.Player2.Position);
         Assert.Equal(hcDiActual.State.Player2.DISelection, hcDiPred.FinalState.Player2.DISelection);
         Assert.Contains(hcDiPred.CombatEvents, e => e.Type == CombatEventType.HitCancel);

         var fcState = _simulator.CreateInitialState();
         var t1 = _simulator.ApplyChoicesAndSimulate(fcState, new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("heavy_strike", armFreeCancel: true)),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         });
         var t2 = _simulator.ApplyChoicesAndSimulate(t1.State, new[] { new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait")) });

         var fcChoices = new[]
         {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.FreeCancel("step", MoveDirection.Forward, MoveIntensity.Medium)),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
         };
         var fcPred = _simulator.Predict(new PredictionRequest { BaseState = t2.State, HypotheticalChoices = fcChoices });
         var fcActual = _simulator.ApplyChoicesAndSimulate(t2.State, fcChoices);
         Assert.Equal(-1, fcPred.ResourceDeltas.Single(d => d.PlayerId == PlayerId.Player1).FreeCancelChargesDelta);
         Assert.Equal(fcActual.FrameSnapshots.Count, fcPred.FrameSnapshots.Count);
         Assert.Equal(fcActual.State.Player1.Position, fcPred.FinalState!.Player1.Position);
         Assert.Contains(fcPred.CombatEvents, e => e.Type == CombatEventType.FreeCancel);
      }
   }
}