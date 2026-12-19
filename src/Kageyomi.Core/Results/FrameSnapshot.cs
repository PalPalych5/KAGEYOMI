using System;
using System.Collections.Generic;
using System.Collections.Immutable;

namespace Kageyomi.Core
{
   public sealed record FighterSnapshot
   {
      private readonly IReadOnlyList<IntRect> _worldHurtboxes = ImmutableArray<IntRect>.Empty;
      private readonly IReadOnlyList<IntRect> _worldHitboxes = ImmutableArray<IntRect>.Empty;

      public PlayerId Id { get; init; }

      /// <summary>
      /// Нижняя центральная точка привязки персонажа в мировых координатах.
      /// На земле Position.Y == Arena.FloorY; в воздухе Position.Y — мировая координата этой же точки.
      /// </summary>
      public IntVector2 Position { get; init; }

      public IntVector2 Velocity { get; init; }

      /// <summary>
      /// Фактическое смещение бойца за последний симулированный кадр (после ограничений арены и pushbox).
      /// </summary>
      public IntVector2 FrameDisplacement { get; init; } = IntVector2.Zero;
      public FacingDirection Facing { get; init; }
      public bool Grounded { get; init; }

      public int Health { get; init; }
      public int MaxHealth { get; init; }
      public int SuperMeter { get; init; }
      public int BurstMeter { get; init; }
      public bool BurstAvailable { get; init; }
      public int FreeCancelCharges { get; init; }
      public int AirOptionsRemaining { get; init; }

      public FighterAnimationState AnimationState { get; init; }
      public int StateFrame { get; init; }
      public string? CurrentActionId { get; init; }

      /// <summary>
      /// Количество уже выполненных кадров текущего приёма (0..TotalFrames-1, затем сбрасывается в 0).
      /// </summary>
      public int MoveFrame { get; init; }

      /// <summary>
      /// Фаза приёма по итогам кадра (фаза, активная для следующего шага), либо None после завершения приёма.
      /// </summary>
      public MovePhase MovePhase { get; init; }

      public int HitstunFrames { get; init; }
      public int BlockstunFrames { get; init; }
      public int KnockdownFrames { get; init; }
      public bool IsKnockedDown { get; init; }
      public int InvulnerabilityFrames { get; init; }

      public DIDirection DISelection { get; init; }
      public int ComboHitCount { get; init; }

      public IReadOnlyList<IntRect> WorldHurtboxes
      {
         get => _worldHurtboxes;
         init => _worldHurtboxes = ImmutableHelpers.Freeze(value);
      }

      public IReadOnlyList<IntRect> WorldHitboxes
      {
         get => _worldHitboxes;
         init => _worldHitboxes = ImmutableHelpers.Freeze(value);
      }
   }

   public sealed record ProjectileSnapshot(
       int Id,
       PlayerId OwnerId,
       IntVector2 Position,
       IntVector2 Velocity,
       IntRect WorldHitbox);

   /// <summary>
   /// Полностью неизменяемый снимок одного кадра для Rendering, прогноза и повтора.
   /// </summary>
   public sealed record FrameSnapshot
   {
      private readonly IReadOnlyList<ProjectileSnapshot> _projectiles = ImmutableArray<ProjectileSnapshot>.Empty;
      private readonly IReadOnlyList<CombatEvent> _events = ImmutableArray<CombatEvent>.Empty;

      public int FrameIndex { get; init; }
      public int TurnIndex { get; init; }
      public int RemainingMatchFrames { get; init; }
      public MatchStatus MatchStatus { get; init; }
      public ArenaState Arena { get; init; } = ArenaState.Default;

      public required FighterSnapshot Player1 { get; init; }
      public required FighterSnapshot Player2 { get; init; }

      public IReadOnlyList<ProjectileSnapshot> Projectiles
      {
         get => _projectiles;
         init => _projectiles = ImmutableHelpers.Freeze(value);
      }

      public IReadOnlyList<CombatEvent> Events
      {
         get => _events;
         init => _events = ImmutableHelpers.Freeze(value);
      }

      public DecisionWindow? ActiveDecisionWindow { get; init; }
      public MatchOutcome Outcome { get; init; } = MatchOutcome.None;
   }

   public static class SnapshotMapper
   {
      public static FrameSnapshot CreateSnapshot(
          GameState state,
          IActionCatalog? catalog = null,
          IReadOnlyList<CombatEvent>? events = null)
      {
         ArgumentNullException.ThrowIfNull(state);

         var projectileSnapshots = new List<ProjectileSnapshot>(state.Projectiles.Count);
         foreach (var p in state.Projectiles)
         {
            var worldBox = ToWorldRect(p.Position, FacingDirection.Right, p.LocalHitbox);
            projectileSnapshots.Add(new ProjectileSnapshot(p.Id, p.OwnerId, p.Position, p.Velocity, worldBox));
         }

         return new FrameSnapshot
         {
            FrameIndex = state.FrameIndex,
            TurnIndex = state.TurnIndex,
            RemainingMatchFrames = state.RemainingMatchFrames,
            MatchStatus = state.MatchStatus,
            Arena = state.Arena,
            Player1 = MapFighter(state.Player1, state.Outcome, catalog),
            Player2 = MapFighter(state.Player2, state.Outcome, catalog),
            Projectiles = projectileSnapshots,
            Events = events ?? Array.Empty<CombatEvent>(),
            ActiveDecisionWindow = state.PendingDecisionWindow,
            Outcome = state.Outcome
         };
      }

      public static FighterAnimationState ResolveAnimationState(
          FighterState fighter,
          ActionDefinition? action,
          MatchOutcome? outcome = null)
      {
         ArgumentNullException.ThrowIfNull(fighter);

         if (fighter.Health <= 0)
            return FighterAnimationState.Defeat;

         if (outcome?.Winner is not null)
            return outcome.Winner == fighter.Id
                ? FighterAnimationState.Victory
                : FighterAnimationState.Defeat;

         if (fighter.IsKnockedDown && action?.AllowedStates.HasFlag(AllowedFighterState.Knockdown) != true)
            return FighterAnimationState.Knockdown;

         if (fighter.HitstunFrames > 0)
            return FighterAnimationState.Hitstun;

         if (fighter.BlockstunFrames > 0)
            return FighterAnimationState.Blockstun;

         if (outcome?.Winner is not null)
            return outcome.Winner == fighter.Id
                ? FighterAnimationState.Victory
                : FighterAnimationState.Defeat;

         if (action is not null)
         {
            if (action.Category is ActionCategory.Attack or ActionCategory.Super)
            {
               return fighter.MovePhase switch
               {
                  MovePhase.Startup => FighterAnimationState.AttackStartup,
                  MovePhase.Active => FighterAnimationState.AttackActive,
                  MovePhase.Recovery => FighterAnimationState.AttackRecovery,
                  _ => action.AnimationState
               };
            }

            if (action.Id == "step" && fighter.CurrentMoveDirection == MoveDirection.Backward)
               return FighterAnimationState.WalkBackward;

            if (action.Id == "wait" && !fighter.Grounded)
               return FighterAnimationState.Jump;

            return action.AnimationState;
         }

         return fighter.Grounded ? FighterAnimationState.Idle : FighterAnimationState.Jump;
      }

      public static IntRect ToWorldRect(IntVector2 origin, FacingDirection facing, IntRect localRect)
      {
         int dir = (int)facing;
         int worldX = dir >= 0
             ? origin.X + localRect.X
             : origin.X - localRect.X - localRect.Width;

         return new IntRect(worldX, origin.Y + localRect.Y, localRect.Width, localRect.Height);
      }

      public static IReadOnlyList<IntRect> GetWorldHurtboxes(FighterState fighter, ActionDefinition? action)
      {
         ArgumentNullException.ThrowIfNull(fighter);

         bool isLyingKnockedDown =
             fighter.IsKnockedDown &&
             action?.AllowedStates.HasFlag(AllowedFighterState.Knockdown) != true;

         if (isLyingKnockedDown)
            return Array.Empty<IntRect>();

         var hurtboxes = new List<IntRect>();
         if (action is not null)
         {
            foreach (var box in action.HurtboxTimeline)
            {
               if (fighter.MoveFrame >= box.StartFrame && fighter.MoveFrame <= box.EndFrame)
                  hurtboxes.Add(ToWorldRect(fighter.Position, fighter.Facing, box.LocalBox));
            }
         }

         if (hurtboxes.Count == 0)
            hurtboxes.Add(ToWorldRect(fighter.Position, fighter.Facing, SimulationConstants.DefaultStandingHurtbox));

         return hurtboxes;
      }

      public static IReadOnlyList<(IntRect Box, HitboxKind Kind)> GetWorldHitboxesWithKind(
          FighterState fighter,
          ActionDefinition? action)
      {
         ArgumentNullException.ThrowIfNull(fighter);

         if (action is null || action.HitboxTimeline.Count == 0)
            return Array.Empty<(IntRect, HitboxKind)>();

         var hitboxes = new List<(IntRect, HitboxKind)>();
         foreach (var box in action.HitboxTimeline)
         {
            if (fighter.MoveFrame >= box.StartFrame && fighter.MoveFrame <= box.EndFrame)
               hitboxes.Add((ToWorldRect(fighter.Position, fighter.Facing, box.LocalBox), box.Kind));
         }

         return hitboxes;
      }

      private static FighterSnapshot MapFighter(FighterState f, MatchOutcome outcome, IActionCatalog? catalog)
      {
         ActionDefinition? action = f.CurrentMoveId is not null
             ? catalog?.GetById(f.CurrentMoveId)
             : null;

         var hurtboxes = GetWorldHurtboxes(f, action);
         var hitboxesWithKind = GetWorldHitboxesWithKind(f, action);
         var hitboxes = new List<IntRect>(hitboxesWithKind.Count);
         foreach (var item in hitboxesWithKind)
            hitboxes.Add(item.Box);

         return new FighterSnapshot
         {
            Id = f.Id,
            Position = f.Position,
            Velocity = f.Velocity,
            Facing = f.Facing,
            Grounded = f.Grounded,
            Health = f.Health,
            MaxHealth = f.MaxHealth,
            SuperMeter = f.SuperMeter,
            BurstMeter = f.BurstMeter,
            BurstAvailable = f.BurstAvailable,
            FreeCancelCharges = f.FreeCancelCharges,
            AirOptionsRemaining = f.AirOptionsRemaining,
            AnimationState = ResolveAnimationState(f, action, outcome),
            StateFrame = f.StateFrame,
            CurrentActionId = f.CurrentMoveId,
            MoveFrame = f.MoveFrame,
            MovePhase = f.MovePhase,
            HitstunFrames = f.HitstunFrames,
            BlockstunFrames = f.BlockstunFrames,
            KnockdownFrames = f.KnockdownFrames,
            IsKnockedDown = f.IsKnockedDown,
            InvulnerabilityFrames = f.InvulnerabilityFrames,
            DISelection = f.DISelection,
            ComboHitCount = f.Combo.HitCount,
            WorldHurtboxes = hurtboxes,
            WorldHitboxes = hitboxes,
            FrameDisplacement = f.FrameDisplacement,
         };
      }
   }
}