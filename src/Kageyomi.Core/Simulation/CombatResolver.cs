using System;
using System.Collections.Generic;

namespace Kageyomi.Core
{
   internal readonly record struct CombatResolutionSummary(
       bool Player1StruckThisFrame,
       bool Player2StruckThisFrame);

   /// <summary>
   /// Одновременное разрешение боевых столкновений кадра:
   /// ближний бой (Hitbox vs Hurtbox, Clash, Trade), столкновения снарядов, Block, Parry, Burst и Combo/Proration.
   /// </summary>
   internal static class CombatResolver
   {
      private sealed record PendingProjectileImpact(
          ProjectileState Projectile,
          FighterState Owner,
          FighterState Defender,
          ActionDefinition? DefenderAction,
          bool DefenderActivelyBlocking,
          bool DefenderInParryWindow,
          IntVector2 ContactPoint);

      public static CombatResolutionSummary ResolveFrame(
          GameState state,
          IActionCatalog catalog,
          List<CombatEvent> frameEvents)
      {
         var p1 = state.Player1;
         var p2 = state.Player2;

         var p1Action = p1.CurrentMoveId is not null ? catalog.GetById(p1.CurrentMoveId) : null;
         var p2Action = p2.CurrentMoveId is not null ? catalog.GetById(p2.CurrentMoveId) : null;

         var p1Hitboxes = p1Action is not null && !p1.AttackHitRegistry.Contains(p2.Id)
             ? SnapshotMapper.GetWorldHitboxesWithKind(p1, p1Action)
             : Array.Empty<(IntRect Box, HitboxKind Kind)>();

         var p2Hitboxes = p2Action is not null && !p2.AttackHitRegistry.Contains(p1.Id)
             ? SnapshotMapper.GetWorldHitboxesWithKind(p2, p2Action)
             : Array.Empty<(IntRect Box, HitboxKind Kind)>();

         var p1Hurtboxes = SnapshotMapper.GetWorldHurtboxes(p1, p1Action);
         var p2Hurtboxes = SnapshotMapper.GetWorldHurtboxes(p2, p2Action);

         // 1. Встречный Clash снарядов (каждый снаряд участвует не более чем в одном столкновении)
         ResolveProjectileClashes(state, frameEvents);

         // 2. Сбор попаданий оставшихся снарядов по бойцам из неизменённого состояния кадра
         var projectileImpacts = CollectProjectileImpacts(state, p1Action, p1Hurtboxes, p2Action, p2Hurtboxes);

         bool p1Struck = false;
         bool p2Struck = false;
         bool p1HitByMelee = false;
         bool p2HitByMelee = false;
         bool p1BlockedMelee = false;
         bool p2BlockedMelee = false;
         bool p1ParriedMelee = false;
         bool p2ParriedMelee = false;

         // 3. Проверка встречного Clash ближних атак
         bool meleeClashOccurred = false;
         if (p1Hitboxes.Count > 0 &&
             p2Hitboxes.Count > 0 &&
             TryFindClashIntersection(p1Hitboxes, p2Hitboxes, out var clashPoint))
         {
            ApplyClash(state, p1, p1Action!, p2, p2Action!, clashPoint, frameEvents);
            p1Struck = true;
            p2Struck = true;
            meleeClashOccurred = true;
         }

         // 4. Сбор и одновременное применение попаданий ближних атак
         IntVector2? p1OnP2Point = !meleeClashOccurred && p1Action is not null && p1Hitboxes.Count > 0 && p2.InvulnerabilityFrames <= 0
             ? TryFindContactPoint(p1Hitboxes, p2Hurtboxes)
             : null;

         IntVector2? p2OnP1Point = !meleeClashOccurred && p2Action is not null && p2Hitboxes.Count > 0 && p1.InvulnerabilityFrames <= 0
             ? TryFindContactPoint(p2Hitboxes, p1Hurtboxes)
             : null;

         bool p1HitsP2 = p1OnP2Point.HasValue;
         bool p2HitsP1 = p2OnP1Point.HasValue;

         if (p1HitsP2 || p2HitsP1)
         {
            bool isTrade = p1HitsP2 && p2HitsP1;
            var p1FacingBefore = p1.Facing;
            var p2FacingBefore = p2.Facing;

            if (p1HitsP2)
            {
               var outcome = ResolveIncomingAttack(p1, p1Action!, p1FacingBefore, p2, p2Action, p1OnP2Point!.Value, state.FrameIndex, isTrade, isSuperProjectile: false, frameEvents);
               p2Struck = true;
               p2HitByMelee = outcome == AttackResolution.Hit;
               p2BlockedMelee = outcome == AttackResolution.Block;
               p2ParriedMelee = outcome == AttackResolution.Parry;
            }

            if (p2HitsP1)
            {
               var outcome = ResolveIncomingAttack(p2, p2Action!, p2FacingBefore, p1, p1Action, p2OnP1Point!.Value, state.FrameIndex, isTrade, isSuperProjectile: false, frameEvents);
               p1Struck = true;
               p1HitByMelee = outcome == AttackResolution.Hit;
               p1BlockedMelee = outcome == AttackResolution.Block;
               p1ParriedMelee = outcome == AttackResolution.Parry;
            }
         }

         // 5. Применение попаданий снарядов с учётом актуального результата ближнего боя в этом же кадре
         foreach (var impact in projectileImpacts)
         {
            if (impact.Projectile.HasHit)
               continue;

            impact.Projectile.HasHit = true;

            var projectileDef = CreateProjectileAttackDefinition(impact.Projectile);
            var projectileFacing = impact.Projectile.Velocity.X >= 0
                ? FacingDirection.Right
                : FacingDirection.Left;

            bool isP2 = impact.Defender.Id == PlayerId.Player2;
            bool hitByMelee = isP2 ? p2HitByMelee : p1HitByMelee;
            bool blockedMelee = isP2 ? p2BlockedMelee : p1BlockedMelee;
            bool parriedMelee = isP2 ? p2ParriedMelee : p1ParriedMelee;
            bool alreadyStruckThisFrame = isP2 ? p2Struck : p1Struck;

            if (hitByMelee)
            {
               // Блок уже был пробит или отсутствовал в этом кадре — устаревший Parry/Block не применяем
               ApplyHit(
                   impact.Owner,
                   projectileDef,
                   projectileFacing,
                   impact.Defender,
                   impact.ContactPoint,
                   state.FrameIndex,
                   isTrade: false,
                   isSuperProjectile: true,
                   frameEvents,
                   registerAttackerHit: false,
                   preserveExistingStun: true);
            }
            else if (parriedMelee)
            {
               ApplyParry(impact.Owner, projectileDef, impact.Defender, impact.ContactPoint, state.FrameIndex, frameEvents, registerAttackerHit: false);
            }
            else if (blockedMelee)
            {
               ApplyBlock(impact.Owner, projectileDef, projectileFacing, impact.Defender, impact.ContactPoint, state.FrameIndex, frameEvents, registerAttackerHit: false, preserveMaxBlockstun: true);
            }
            else if (impact.DefenderActivelyBlocking && CanBlockAttack(impact.DefenderAction!.Id, projectileDef.AttackHeight))
            {
               if (impact.DefenderInParryWindow)
                  ApplyParry(impact.Owner, projectileDef, impact.Defender, impact.ContactPoint, state.FrameIndex, frameEvents, registerAttackerHit: false);
               else
                  ApplyBlock(impact.Owner, projectileDef, projectileFacing, impact.Defender, impact.ContactPoint, state.FrameIndex, frameEvents, registerAttackerHit: false, preserveMaxBlockstun: alreadyStruckThisFrame);
            }
            else
            {
               ApplyHit(
                   impact.Owner,
                   projectileDef,
                   projectileFacing,
                   impact.Defender,
                   impact.ContactPoint,
                   state.FrameIndex,
                   isTrade: false,
                   isSuperProjectile: true,
                   frameEvents,
                   registerAttackerHit: false,
                   preserveExistingStun: alreadyStruckThisFrame);
            }

            if (isP2)
               p2Struck = true;
            else
               p1Struck = true;
         }

         state.Projectiles.RemoveAll(p => p.HasHit);

         return new CombatResolutionSummary(p1Struck, p2Struck);
      }

      internal static (int Dx, int Dy) GetDIVector(DIDirection direction) => direction switch
      {
         DIDirection.Up => (0, 1),
         DIDirection.UpRight => (1, 1),
         DIDirection.Right => (1, 0),
         DIDirection.DownRight => (1, -1),
         DIDirection.Down => (0, -1),
         DIDirection.DownLeft => (-1, -1),
         DIDirection.Left => (-1, 0),
         DIDirection.UpLeft => (-1, 1),
         _ => (0, 0)
      };

      private enum AttackResolution
      {
         Hit,
         Block,
         Parry
      }

      private static void ResolveProjectileClashes(GameState state, List<CombatEvent> frameEvents)
      {
         for (int i = 0; i < state.Projectiles.Count; i++)
         {
            var a = state.Projectiles[i];
            if (a.HasHit) continue;
            var boxA = SnapshotMapper.ToWorldRect(a.Position, FacingDirection.Right, a.LocalHitbox);

            for (int j = i + 1; j < state.Projectiles.Count; j++)
            {
               var b = state.Projectiles[j];
               if (b.HasHit || a.OwnerId == b.OwnerId) continue;

               var boxB = SnapshotMapper.ToWorldRect(b.Position, FacingDirection.Right, b.LocalHitbox);
               if (boxA.TryGetIntersection(boxB, out var overlap))
               {
                  a.HasHit = true;
                  b.HasHit = true;

                  frameEvents.Add(new CombatEvent
                  {
                     FrameIndex = state.FrameIndex,
                     Type = CombatEventType.Clash,
                     ActorId = a.OwnerId,
                     TargetId = b.OwnerId,
                     ActionId = "energy_wave",
                     Position = overlap.Center,
                     Message = "Столкновение снарядов Energy Wave."
                  });

                  break;
               }
            }
         }
      }

      private static List<PendingProjectileImpact> CollectProjectileImpacts(
          GameState state,
          ActionDefinition? p1Action,
          IReadOnlyList<IntRect> p1Hurtboxes,
          ActionDefinition? p2Action,
          IReadOnlyList<IntRect> p2Hurtboxes)
      {
         var impacts = new List<PendingProjectileImpact>();

         bool p1Blocking = p1Action is not null && IsBlockAction(p1Action.Id) && state.Player1.MovePhase == MovePhase.Active;
         bool p2Blocking = p2Action is not null && IsBlockAction(p2Action.Id) && state.Player2.MovePhase == MovePhase.Active;
         bool p1ParryWindow = p1Blocking && IsInParryWindow(state.Player1, state.FrameIndex);
         bool p2ParryWindow = p2Blocking && IsInParryWindow(state.Player2, state.FrameIndex);

         foreach (var projectile in state.Projectiles)
         {
            if (projectile.HasHit) continue;

            bool targetIsP2 = projectile.OwnerId == PlayerId.Player1;
            var owner = targetIsP2 ? state.Player1 : state.Player2;
            var defender = targetIsP2 ? state.Player2 : state.Player1;
            var defenderAction = targetIsP2 ? p2Action : p1Action;
            var defenderHurtboxes = targetIsP2 ? p2Hurtboxes : p1Hurtboxes;

            if (defender.InvulnerabilityFrames > 0 || defenderHurtboxes.Count == 0)
               continue;

            var worldBox = SnapshotMapper.ToWorldRect(projectile.Position, FacingDirection.Right, projectile.LocalHitbox);
            foreach (var hurt in defenderHurtboxes)
            {
               if (worldBox.TryGetIntersection(hurt, out var overlap))
               {
                  impacts.Add(new PendingProjectileImpact(
                      projectile,
                      owner,
                      defender,
                      defenderAction,
                      targetIsP2 ? p2Blocking : p1Blocking,
                      targetIsP2 ? p2ParryWindow : p1ParryWindow,
                      overlap.Center));
                  break;
               }
            }
         }

         return impacts;
      }

      private static ActionDefinition CreateProjectileAttackDefinition(ProjectileState projectile) => new()
      {
         Id = "energy_wave",
         DisplayName = "Энергетическая волна",
         Category = ActionCategory.Super,
         AllowedStates = AllowedFighterState.Ground,
         Damage = projectile.Damage,
         HitstunFrames = projectile.HitstunFrames,
         BlockstunFrames = projectile.BlockstunFrames,
         Knockback = projectile.Knockback,
         AttackHeight = AttackHeight.Mid
      };

      private static AttackResolution ResolveIncomingAttack(
          FighterState attacker,
          ActionDefinition attack,
          FacingDirection attackerFacing,
          FighterState defender,
          ActionDefinition? defenderAction,
          IntVector2 contactPoint,
          int frameIndex,
          bool isTrade,
          bool isSuperProjectile,
          List<CombatEvent> frameEvents)
      {
         bool isActivelyBlocking =
             defenderAction is not null &&
             IsBlockAction(defenderAction.Id) &&
             defender.MovePhase == MovePhase.Active;

         if (isActivelyBlocking && CanBlockAttack(defenderAction!.Id, attack.AttackHeight))
         {
            if (IsInParryWindow(defender, frameIndex))
            {
               ApplyParry(attacker, attack, defender, contactPoint, frameIndex, frameEvents);
               return AttackResolution.Parry;
            }

            ApplyBlock(attacker, attack, attackerFacing, defender, contactPoint, frameIndex, frameEvents);
            return AttackResolution.Block;
         }

         ApplyHit(attacker, attack, attackerFacing, defender, contactPoint, frameIndex, isTrade, isSuperProjectile, frameEvents);
         return AttackResolution.Hit;
      }

      private static bool IsBlockAction(string actionId) =>
          actionId is "high_block" or "low_block" or "air_block";

      private static bool CanBlockAttack(string blockActionId, AttackHeight attackHeight)
      {
         if (attackHeight is AttackHeight.None or AttackHeight.Throw)
            return false;

         return blockActionId switch
         {
            "high_block" => attackHeight is AttackHeight.High or AttackHeight.Mid,
            "low_block" => attackHeight is AttackHeight.Low or AttackHeight.Mid,
            "air_block" => attackHeight is AttackHeight.High or AttackHeight.Mid or AttackHeight.Low,
            _ => false
         };
      }

      private static bool IsInParryWindow(FighterState defender, int currentFrameIndex) =>
          defender.BlockStartedFrame.HasValue &&
          currentFrameIndex - defender.BlockStartedFrame.Value < SimulationConstants.ParryWindowFrames;

      private static void ApplyParry(
          FighterState attacker,
          ActionDefinition attack,
          FighterState defender,
          IntVector2 contactPoint,
          int frameIndex,
          List<CombatEvent> frameEvents,
          bool registerAttackerHit = true)
      {
         if (registerAttackerHit)
            attacker.AttackHitRegistry.Add(defender.Id);
         attacker.Combo.Reset();

         InterruptActiveMove(defender);
         defender.HitstunFrames = 0;
         defender.BlockstunFrames = 0;
         defender.StateFrame = 0;
         defender.SuperMeter = Math.Min(SimulationConstants.MaxSuperMeter, defender.SuperMeter + SimulationConstants.SuperGainOnParry);
         if (defender.Grounded)
            defender.Velocity = IntVector2.Zero;

         frameEvents.Add(new CombatEvent
         {
            FrameIndex = frameIndex,
            Type = CombatEventType.Parry,
            ActorId = defender.Id,
            TargetId = attacker.Id,
            ActionId = attack.Id,
            Position = contactPoint,
            DamageDealt = 0,
            Message = $"Парирование (Parry) атаки '{attack.DisplayName}'."
         });
      }

      private static void ApplyBlock(
          FighterState attacker,
          ActionDefinition attack,
          FacingDirection attackerFacing,
          FighterState defender,
          IntVector2 contactPoint,
          int frameIndex,
          List<CombatEvent> frameEvents,
          bool registerAttackerHit = true,
          bool preserveMaxBlockstun = false)
      {
         if (registerAttackerHit)
            attacker.AttackHitRegistry.Add(defender.Id);
         attacker.Combo.Reset();

         InterruptActiveMove(defender);
         defender.HitstunFrames = 0;
         defender.BlockstunFrames = preserveMaxBlockstun
             ? Math.Max(defender.BlockstunFrames, attack.BlockstunFrames)
             : attack.BlockstunFrames;
         defender.StateFrame = 0;

         if (!preserveMaxBlockstun)
            defender.SuperMeter = Math.Min(SimulationConstants.MaxSuperMeter, defender.SuperMeter + SimulationConstants.SuperGainOnBlock);

         int pushDir = (int)attackerFacing;
         defender.Velocity = new IntVector2(
             pushDir * SimulationConstants.BlockPushbackVelocityX,
             defender.Grounded ? 0 : defender.Velocity.Y);

         frameEvents.Add(new CombatEvent
         {
            FrameIndex = frameIndex,
            Type = CombatEventType.Block,
            ActorId = defender.Id,
            TargetId = attacker.Id,
            ActionId = attack.Id,
            Position = contactPoint,
            DamageDealt = 0,
            Message = $"Блокирование атаки '{attack.DisplayName}'."
         });
      }

      private static bool TryFindClashIntersection(
          IReadOnlyList<(IntRect Box, HitboxKind Kind)> p1Hitboxes,
          IReadOnlyList<(IntRect Box, HitboxKind Kind)> p2Hitboxes,
          out IntVector2 contactCenter)
      {
         foreach (var hb1 in p1Hitboxes)
         {
            foreach (var hb2 in p2Hitboxes)
            {
               if (!AreCompatibleForClash(hb1.Kind, hb2.Kind))
                  continue;

               if (hb1.Box.TryGetIntersection(hb2.Box, out var overlap))
               {
                  contactCenter = overlap.Center;
                  return true;
               }
            }
         }

         contactCenter = default;
         return false;
      }

      private static bool AreCompatibleForClash(HitboxKind a, HitboxKind b) =>
          (a == HitboxKind.Strike && b == HitboxKind.Strike) ||
          (a == HitboxKind.Throw && b == HitboxKind.Throw);

      private static IntVector2? TryFindContactPoint(
          IReadOnlyList<(IntRect Box, HitboxKind Kind)> hitboxes,
          IReadOnlyList<IntRect> hurtboxes)
      {
         foreach (var hb in hitboxes)
         {
            foreach (var hurt in hurtboxes)
            {
               if (hb.Box.TryGetIntersection(hurt, out var overlap))
                  return overlap.Center;
            }
         }

         return null;
      }

      private static void ApplyClash(
          GameState state,
          FighterState p1,
          ActionDefinition p1Action,
          FighterState p2,
          ActionDefinition p2Action,
          IntVector2 clashPoint,
          List<CombatEvent> frameEvents)
      {
         p1.AttackHitRegistry.Add(p2.Id);
         p2.AttackHitRegistry.Add(p1.Id);

         InterruptActiveMove(p1);
         InterruptActiveMove(p2);

         p1.BlockstunFrames = SimulationConstants.ClashRecoveryFrames;
         p2.BlockstunFrames = SimulationConstants.ClashRecoveryFrames;
         p1.StateFrame = 0;
         p2.StateFrame = 0;

         bool p1IsLeft = p1.Position.X != p2.Position.X
             ? p1.Position.X < p2.Position.X
             : p1.Facing == FacingDirection.Right;

         int p1Dir = p1IsLeft ? -1 : 1;
         int p2Dir = -p1Dir;

         p1.Velocity = new IntVector2(p1Dir * SimulationConstants.ClashPushbackVelocityX, p1.Grounded ? 0 : p1.Velocity.Y);
         p2.Velocity = new IntVector2(p2Dir * SimulationConstants.ClashPushbackVelocityX, p2.Grounded ? 0 : p2.Velocity.Y);

         frameEvents.Add(new CombatEvent
         {
            FrameIndex = state.FrameIndex,
            Type = CombatEventType.Clash,
            ActorId = p1.Id,
            TargetId = p2.Id,
            ActionId = p1Action.Id,
            Position = clashPoint,
            Message = $"Столкновение атак ({p1Action.DisplayName} vs {p2Action.DisplayName})."
         });
      }

      private static void ApplyHit(
          FighterState attacker,
          ActionDefinition attack,
          FacingDirection attackerFacing,
          FighterState defender,
          IntVector2 contactPoint,
          int frameIndex,
          bool isTrade,
          bool isSuperProjectile,
          List<CombatEvent> frameEvents,
          bool registerAttackerHit = true,
          bool preserveExistingStun = false)
      {
         if (registerAttackerHit)
            attacker.AttackHitRegistry.Add(defender.Id);

         bool isBurstAttack = string.Equals(attack.Id, "burst", StringComparison.Ordinal);
         bool defenderWasInComboState = defender.HitstunFrames > 0 || defender.IsKnockedDown;
         int damage = Math.Max(0, attack.Damage);
         int hitstun = attack.HitstunFrames;
         int extraComboKnockbackX = 0;

         if (!isBurstAttack)
         {
            if (defenderWasInComboState)
            {
               attacker.Combo.HitCount++;
               attacker.Combo.DamageScalingMilli = Math.Max(
                   SimulationConstants.MinComboDamageScalingMilli,
                   attacker.Combo.DamageScalingMilli - SimulationConstants.ComboProrationStepMilli);
            }
            else
            {
               attacker.Combo.Reset();
               attacker.Combo.HitCount = 1;
            }

            if (damage > 0 && attacker.Combo.HitCount > 1)
            {
               damage = Math.Max(
                   1,
                   (damage * attacker.Combo.DamageScalingMilli + 500) / SimulationConstants.UnitsPerWorldUnit);
            }

            if (attacker.Combo.HitCount > 1 && hitstun > 0)
            {
               int hitstunDecay = (attacker.Combo.HitCount - 1) * SimulationConstants.ComboHitstunDecayPerHit;
               hitstun = Math.Max(SimulationConstants.MinComboHitstunFrames, hitstun - hitstunDecay);
               extraComboKnockbackX = (attacker.Combo.HitCount - 1) * SimulationConstants.ComboExtraKnockbackXPerHit;
            }

            // Попадание снарядом Energy Wave не начисляет Super его владельцу
            if (!isSuperProjectile)
            {
               attacker.SuperMeter = Math.Min(
                   SimulationConstants.MaxSuperMeter,
                   attacker.SuperMeter + SimulationConstants.SuperGainOnHit);
            }

            attacker.FreeCancelCharges = Math.Min(
                attacker.MaxFreeCancelCharges,
                attacker.FreeCancelCharges + 1);

            if (!string.Equals(defender.CurrentMoveId, "burst", StringComparison.Ordinal))
            {
               defender.BurstMeter = Math.Min(
                   SimulationConstants.MaxBurstMeter,
                   defender.BurstMeter + SimulationConstants.BurstGainOnHitTaken);
            }
         }

         defender.Health = Math.Max(0, defender.Health - damage);

         if (!isBurstAttack &&
             !isSuperProjectile &&
             attack.CancelRules.AllowHitCancel &&
             defender.Health > 0 &&
             attacker.CurrentMoveId == attack.Id &&
             attacker.MoveFrame + 1 < attack.TotalFrames)
         {
            attacker.HasPendingHitCancel = true;
         }

         InterruptActiveMove(defender);
         defender.StateFrame = 0;

         int knockDir = isBurstAttack
             ? (defender.Position.X >= attacker.Position.X ? 1 : -1)
             : (int)attackerFacing;

         var (diX, diY) = GetDIVector(defender.DISelection);
         int knockX = knockDir * (attack.Knockback.X + extraComboKnockbackX) + diX * SimulationConstants.DIInitialImpulse;
         bool willBeAirborne = attack.Knockback.Y > 0 || !defender.Grounded;
         int knockY = attack.Knockback.Y > 0
             ? Math.Max(25, attack.Knockback.Y + diY * SimulationConstants.DIInitialImpulse)
             : (defender.Grounded ? 0 : defender.Velocity.Y + diY * SimulationConstants.DIInitialImpulse);

         if (willBeAirborne && knockY != 0)
            defender.Grounded = false;
         else if (attack.Knockback.Y > 0)
            defender.Grounded = false;

         defender.Velocity = new IntVector2(knockX, knockY);
         defender.AppliedDIDuringCurrentStun = defender.DISelection;
         defender.CumulativeDIHorizontalApplied = 0;

         if (attack.CausesKnockdown)
         {
            int knockdownDuration = string.Equals(attack.Id, "sweep", StringComparison.Ordinal)
                ? Math.Max(SimulationConstants.DefaultKnockdownFrames, attack.HitstunFrames)
                : SimulationConstants.DefaultKnockdownFrames;

            defender.IsKnockedDown = true;
            defender.KnockdownFrames = preserveExistingStun
                ? Math.Max(defender.KnockdownFrames, knockdownDuration)
                : knockdownDuration;
            defender.HitstunFrames = 0;
            defender.BlockstunFrames = 0;
         }
         else if (preserveExistingStun && defender.IsKnockedDown)
         {
            defender.HitstunFrames = 0;
            defender.BlockstunFrames = 0;
         }
         else
         {
            defender.IsKnockedDown = false;
            defender.KnockdownFrames = 0;
            defender.HitstunFrames = preserveExistingStun
                ? Math.Max(defender.HitstunFrames, hitstun)
                : hitstun;
            defender.BlockstunFrames = 0;
         }

         if (defender.Health > 0)
            defender.HasPendingHitReaction = true;

         frameEvents.Add(new CombatEvent
         {
            FrameIndex = frameIndex,
            Type = isTrade ? CombatEventType.Trade : CombatEventType.Hit,
            ActorId = attacker.Id,
            TargetId = defender.Id,
            ActionId = attack.Id,
            Position = contactPoint,
            DamageDealt = damage,
            Message = isTrade
                ? $"Взаимное попадание (Trade): {attack.DisplayName} ({damage} урона)."
                : $"Попадание: {attack.DisplayName} ({damage} урона)."
         });

         if (attack.CausesKnockdown)
         {
            frameEvents.Add(new CombatEvent
            {
               FrameIndex = frameIndex,
               Type = CombatEventType.Knockdown,
               ActorId = attacker.Id,
               TargetId = defender.Id,
               ActionId = attack.Id,
               Position = contactPoint,
               Message = "Цель сбита с ног (Knockdown)."
            });
         }
      }

      private static void InterruptActiveMove(FighterState fighter)
      {
         fighter.CurrentMoveId = null;
         fighter.MoveFrame = 0;
         fighter.MovePhase = MovePhase.None;
         fighter.CurrentMoveDirection = MoveDirection.Neutral;
         fighter.CurrentMoveIntensity = MoveIntensity.Medium;
         fighter.IsFreeCancelArmed = false;
         fighter.FreeCancelOfferedInCurrentWindow = false;
         fighter.HasPendingHitCancel = false;
         fighter.InvulnerabilityFrames = 0;
         fighter.BlockStartedFrame = null;
         fighter.AttackHitRegistry.Clear();
      }
   }
}