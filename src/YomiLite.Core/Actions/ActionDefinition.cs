using System.Collections.Generic;
using System.Collections.Immutable;

namespace YomiLite.Core
{
   public sealed record TimedBox(
       int StartFrame,
       int EndFrame,
       IntRect LocalBox,
       HitboxKind Kind = HitboxKind.Strike);

   public sealed record ActionResourceCost(
       int SuperCost = 0,
       int BurstCost = 0,
       int FreeCancelCost = 0,
       int AirOptionCost = 0);

   public sealed record ActionCancelRules
   {
      private readonly IReadOnlyList<string> _hitCancelTargetIds = ImmutableArray<string>.Empty;

      public bool AllowFreeCancel { get; init; }
      public int FreeCancelMinFrame { get; init; }
      public bool AllowHitCancel { get; init; }

      public IReadOnlyList<string> HitCancelTargetIds
      {
         get => _hitCancelTargetIds;
         init => _hitCancelTargetIds = ImmutableHelpers.Freeze(value);
      }
   }

   public sealed record ActionParamSchema
   {
      private readonly IReadOnlyList<MoveDirection> _allowedDirections = ImmutableArray<MoveDirection>.Empty;
      private readonly IReadOnlyList<MoveIntensity> _allowedIntensities = ImmutableArray<MoveIntensity>.Empty;

      public IReadOnlyList<MoveDirection> AllowedDirections
      {
         get => _allowedDirections;
         init => _allowedDirections = ImmutableHelpers.Freeze(value);
      }

      public IReadOnlyList<MoveIntensity> AllowedIntensities
      {
         get => _allowedIntensities;
         init => _allowedIntensities = ImmutableHelpers.Freeze(value);
      }

      public bool SupportsFreeCancelArming { get; init; }
   }

   /// <summary>
   /// Неизменяемое описание игрового действия (атаки, перемещения, защиты).
   /// </summary>
   public sealed record ActionDefinition
   {
      private readonly IReadOnlyList<TimedBox> _hitboxTimeline = ImmutableArray<TimedBox>.Empty;
      private readonly IReadOnlyList<TimedBox> _hurtboxTimeline = ImmutableArray<TimedBox>.Empty;

      public required string Id { get; init; }
      public required string DisplayName { get; init; }
      public string Description { get; init; } = string.Empty;
      public ActionCategory Category { get; init; }
      public AllowedFighterState AllowedStates { get; init; }

      public int StartupFrames { get; init; }
      public int ActiveFrames { get; init; }
      public int RecoveryFrames { get; init; }
      public int TotalFrames => StartupFrames + ActiveFrames + RecoveryFrames;

      public int Damage { get; init; }
      public int HitstunFrames { get; init; }
      public int BlockstunFrames { get; init; }
      public IntVector2 Knockback { get; init; } = IntVector2.Zero;
      public bool CausesKnockdown { get; init; }
      public AttackHeight AttackHeight { get; init; } = AttackHeight.None;

      public IReadOnlyList<TimedBox> HitboxTimeline
      {
         get => _hitboxTimeline;
         init => _hitboxTimeline = ImmutableHelpers.Freeze(value);
      }

      public IReadOnlyList<TimedBox> HurtboxTimeline
      {
         get => _hurtboxTimeline;
         init => _hurtboxTimeline = ImmutableHelpers.Freeze(value);
      }

      public ActionResourceCost ResourceCost { get; init; } = new();
      public ActionCancelRules CancelRules { get; init; } = new();
      public ActionParamSchema ParamSchema { get; init; } = new();

      public FighterAnimationState AnimationState { get; init; } = FighterAnimationState.Idle;
      public bool SpawnsProjectile { get; init; }
   }
}