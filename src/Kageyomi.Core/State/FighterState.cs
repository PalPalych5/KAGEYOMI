using System.Collections.Generic;

namespace Kageyomi.Core
{
   public sealed class ComboState
   {
      public int HitCount { get; set; }
      public int DamageScalingMilli { get; set; } = SimulationConstants.UnitsPerWorldUnit;

      public ComboState Clone() => new() // Это для прогнозирования.
      {
         HitCount = HitCount,
         DamageScalingMilli = DamageScalingMilli
      };

      public void Reset()
      {
         HitCount = 0;
         DamageScalingMilli = SimulationConstants.UnitsPerWorldUnit;
      }
   }

   /// <summary>
   /// Внутреннее авторитетное состояние одного бойца в симуляции.
   /// </summary>
   public sealed class FighterState
   {
      public PlayerId Id { get; set; }

      /// <summary>
      /// Нижняя центральная точка привязки персонажа в мировых координатах.
      /// На земле Position.Y равен Arena.FloorY; в воздухе Position.Y — мировая координата этой же точки.
      /// Локальные Hitbox и Hurtbox задаются относительно этой точки.
      /// </summary>
      public IntVector2 Position { get; set; } = IntVector2.Zero;

      public IntVector2 Velocity { get; set; } = IntVector2.Zero;

      /// <summary>
      /// Фактическое смещение бойца за последний симулированный кадр
      /// после учёта границ арены и pushbox-отталкивания.
      /// </summary>
      public IntVector2 FrameDisplacement { get; set; } = IntVector2.Zero;
      public FacingDirection Facing { get; set; } = FacingDirection.Right;
      public bool Grounded { get; set; } = true;

      public int Health { get; set; } = SimulationConstants.DefaultMaxHealth;
      public int MaxHealth { get; set; } = SimulationConstants.DefaultMaxHealth;
      public int SuperMeter { get; set; }
      public int BurstMeter { get; set; } = SimulationConstants.MaxBurstMeter;
      public bool BurstAvailable => BurstMeter >= SimulationConstants.MaxBurstMeter;

      public int FreeCancelCharges { get; set; } = SimulationConstants.DefaultMaxFreeCancelCharges;
      public int MaxFreeCancelCharges { get; set; } = SimulationConstants.DefaultMaxFreeCancelCharges;
      public int AirOptionsRemaining { get; set; } = SimulationConstants.DefaultMaxAirOptions;

      public string? CurrentMoveId { get; set; }

      /// <summary>
      /// Количество уже выполненных кадров текущего приёма (отсчитывается с 0 от начала приёма).
      /// После завершения приёма сбрасывается в 0 вместе с CurrentMoveId = null.
      /// </summary>
      public int MoveFrame { get; set; }

      /// <summary>
      /// Фаза приёма, соответствующая текущему MoveFrame (для следующего кадра симуляции),
      /// либо MovePhase.None, если боец не выполняет приём.
      /// </summary>
      public MovePhase MovePhase { get; set; } = MovePhase.None;
      public MoveDirection CurrentMoveDirection { get; set; } = MoveDirection.Neutral;
      public MoveIntensity CurrentMoveIntensity { get; set; } = MoveIntensity.Medium;
      public bool IsFreeCancelArmed { get; set; }
      public bool FreeCancelOfferedInCurrentWindow { get; set; }

      /// <summary>
      /// Счётчик кадров текущего визуального состояния (AnimationState).
      /// Сбрасывается в 0 при смене AnimationState или перезапуске действия/реакции;
      /// увеличивается на 1 за каждый игровой кадр; не меняется во время паузы.
      /// </summary>
      public int StateFrame { get; set; }

      public int HitstunFrames { get; set; }
      public int BlockstunFrames { get; set; }
      public int KnockdownFrames { get; set; }
      public bool IsKnockedDown { get; set; }
      public int InvulnerabilityFrames { get; set; }
      public int? BlockStartedFrame { get; set; }

      public DIDirection DISelection { get; set; } = DIDirection.Neutral;
      public DIDirection AppliedDIDuringCurrentStun { get; set; } = DIDirection.Neutral;
      public int CumulativeDIHorizontalApplied { get; set; }
      public bool HasPendingHitReaction { get; set; }
      public bool HasPendingHitCancel { get; set; }
      public ComboState Combo { get; set; } = new();
      public HashSet<PlayerId> AttackHitRegistry { get; set; } = new();

      public bool IsReadyForNewMove =>
          CurrentMoveId is null &&
          HitstunFrames <= 0 &&
          BlockstunFrames <= 0 &&
          !IsKnockedDown;
      public bool IsReadyForWakeup =>
          CurrentMoveId is null &&
          HitstunFrames <= 0 &&
          BlockstunFrames <= 0 &&
          IsKnockedDown &&
          KnockdownFrames <= 0;

      public void ClearActiveMove()
      {
         CurrentMoveId = null;
         MoveFrame = 0;
         MovePhase = MovePhase.None;
         CurrentMoveDirection = MoveDirection.Neutral;
         CurrentMoveIntensity = MoveIntensity.Medium;
         IsFreeCancelArmed = false;
         FreeCancelOfferedInCurrentWindow = false;
         HasPendingHitCancel = false;
         InvulnerabilityFrames = 0;
         BlockStartedFrame = null;
         AttackHitRegistry.Clear();
      }

      public FighterState Clone() => new()
      {
         Id = Id,
         Position = Position,
         Velocity = Velocity,
         Facing = Facing,
         Grounded = Grounded,
         Health = Health,
         MaxHealth = MaxHealth,
         SuperMeter = SuperMeter,
         BurstMeter = BurstMeter,
         FreeCancelCharges = FreeCancelCharges,
         MaxFreeCancelCharges = MaxFreeCancelCharges,
         AirOptionsRemaining = AirOptionsRemaining,
         CurrentMoveId = CurrentMoveId,
         MoveFrame = MoveFrame,
         MovePhase = MovePhase,
         CurrentMoveDirection = CurrentMoveDirection,
         CurrentMoveIntensity = CurrentMoveIntensity,
         IsFreeCancelArmed = IsFreeCancelArmed,
         FreeCancelOfferedInCurrentWindow = FreeCancelOfferedInCurrentWindow,
         StateFrame = StateFrame,
         HitstunFrames = HitstunFrames,
         BlockstunFrames = BlockstunFrames,
         KnockdownFrames = KnockdownFrames,
         IsKnockedDown = IsKnockedDown,
         InvulnerabilityFrames = InvulnerabilityFrames,
         BlockStartedFrame = BlockStartedFrame,
         DISelection = DISelection,
         AppliedDIDuringCurrentStun = AppliedDIDuringCurrentStun,
         CumulativeDIHorizontalApplied = CumulativeDIHorizontalApplied,
         HasPendingHitReaction = HasPendingHitReaction,
         HasPendingHitCancel = HasPendingHitCancel,
         Combo = Combo.Clone(),
         AttackHitRegistry = new HashSet<PlayerId>(AttackHitRegistry),
         FrameDisplacement = FrameDisplacement,
      };
   }
}