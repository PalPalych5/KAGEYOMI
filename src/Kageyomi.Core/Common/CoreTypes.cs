using System;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
[assembly: InternalsVisibleTo("Kageyomi.Core.Tests")]

namespace Kageyomi.Core.Common
{
   /// <summary>
   /// Согласованные константы симуляции и системы координат.
   /// Мировая система координат: (0, 0) — центр пола арены; +X — вправо, +Y — вверх.
   /// 1 игровая единица = 1000 миллиединиц (целочисленное представление для детерминизма).
   /// </summary>
   public static class SimulationConstants
   {
      public const int FramesPerSecond = 60;
      public const int DefaultMatchTimeLimitFrames = 20 * FramesPerSecond;
      public const int UnitsPerWorldUnit = 1000;

      public const int DefaultArenaFloorY = 0;
      public const int DefaultArenaLeftBound = -18000;
      public const int DefaultArenaRightBound = 18000;
      public const int DefaultSpawnOffsetX = 1500;

      public const int DefaultMaxHealth = 100;
      public const int MaxSuperMeter = 100;
      public const int MaxBurstMeter = 100;
      public const int DefaultMaxFreeCancelCharges = 2;
      public const int DefaultMaxAirOptions = 1;
      public const int DefaultPredictionFrameLimit = 180;
      public static readonly IntRect DefaultStandingHurtbox = new(-350, 0, 700, 2000);
      public const int FighterPushboxHalfWidth = 350;
      public const int FighterPushboxHeight = 2000;
      public const int DefaultMaxTurnSimulationFrames = 600;
      public const int StepLowSpeedPerFrame = 60;
      public const int StepMediumSpeedPerFrame = 100;
      public const int StepHighSpeedPerFrame = 140;
      public const int DashLowSpeedPerFrame = 200;
      public const int DashHighSpeedPerFrame = 300;
      public const int JumpLowVerticalVelocity = 350;
      public const int JumpHighVerticalVelocity = 425;
      public const int JumpLowHorizontalSpeed = 120;
      public const int JumpHighHorizontalSpeed = 120;
      public const int AirDashSpeedPerFrame = 240;
      public const int GravityPerFrame = 25;
      public const int MaxFallSpeedPerFrame = -600;

      public const int ParryWindowFrames = 2;
      public const int DefaultKnockdownFrames = 12;
      public const int DodgeSpeedPerFrame = 160;
      public const int TechRollSpeedPerFrame = 140;
      public const int GroundKnockbackFrictionPerFrame = 40;
      public const int BlockPushbackVelocityX = 180;
      public const int ClashPushbackVelocityX = 240;
      public const int ClashRecoveryFrames = 6;

      public const int MinComboDamageScalingMilli = 250;
      public const int ComboProrationStepMilli = 150;
      public const int ComboHitstunDecayPerHit = 2;
      public const int MinComboHitstunFrames = 4;
      public const int ComboExtraKnockbackXPerHit = 30;

      public const int SuperGainOnHit = 15;
      public const int SuperGainOnBlock = 8;
      public const int SuperGainOnParry = 20;

      public const int BurstPassiveIntervalFrames = 15;
      public const int BurstGainOnHitTaken = 12;
      public const int BurstStartupFrames = 4;
      public const int BurstActiveFrames = 3;
      public const int BurstRecoveryFrames = 14;
      public const int BurstKnockbackX = 180;
      public const int BurstKnockbackY = 120;
      public const int BurstHitstunFrames = 14;
      public const int BurstBlockstunFrames = 8;

      public const int DIInitialImpulse = 40;
      public const int DIPerFrameHorizontal = 2;
      public const int DIPerFrameVertical = 4;
      public const int DIMaxHorizontalCumulative = 60;

      public const int EnergyWaveSpeedPerFrame = 360;
      public const int EnergyWaveLifetimeFrames = 120;
   }

   public readonly record struct IntVector2(int X, int Y)
   {
      public static IntVector2 Zero => new(0, 0);

      public static IntVector2 operator +(IntVector2 a, IntVector2 b) => new(a.X + b.X, a.Y + b.Y);
      public static IntVector2 operator -(IntVector2 a, IntVector2 b) => new(a.X - b.X, a.Y - b.Y);
   }

   /// <summary>
   /// Ось-выровненный прямоугольник: (X, Y) — левый нижний угол, Width и Height > 0 для ненулевой области.
   /// Вырожденные прямоугольники (Width <= 0 или Height <= 0) не пересекаются ни с какими прямоугольниками.
   /// </summary>
   public readonly record struct IntRect(int X, int Y, int Width, int Height)
   {
      [JsonIgnore] public int Right => X + Width;
      [JsonIgnore] public int Top => Y + Height;
      [JsonIgnore] public bool HasArea => Width > 0 && Height > 0;
      [JsonIgnore] public IntVector2 Center => new(X + Width / 2, Y + Height / 2);

      public bool Intersects(IntRect other) =>
          HasArea &&
          other.HasArea &&
          X < other.Right &&
          Right > other.X &&
          Y < other.Top &&
          Top > other.Y;

      public bool TryGetIntersection(IntRect other, out IntRect intersection)
      {
         if (!Intersects(other))
         {
            intersection = default;
            return false;
         }

         int left = Math.Max(X, other.X);
         int bottom = Math.Max(Y, other.Y);
         int right = Math.Min(Right, other.Right);
         int top = Math.Min(Top, other.Top);

         intersection = new IntRect(left, bottom, right - left, top - bottom);
         return true;
      }
   }

   public sealed record ArenaState(int FloorY, int LeftBound, int RightBound)
   {
      public static ArenaState Default => new(
          SimulationConstants.DefaultArenaFloorY,
          SimulationConstants.DefaultArenaLeftBound,
          SimulationConstants.DefaultArenaRightBound);
   }

   public sealed record MatchOutcome(
          MatchOutcomeType Type,
          PlayerId? Winner,
          MatchEndReason Reason = MatchEndReason.None)
   {
      public static MatchOutcome None => new(MatchOutcomeType.None, null, MatchEndReason.None);
      public static MatchOutcome Knockout(PlayerId winner) => new(MatchOutcomeType.Knockout, winner, MatchEndReason.Knockout);
      public static MatchOutcome TimeoutWin(PlayerId winner) => new(MatchOutcomeType.TimeoutWin, winner, MatchEndReason.TimeExpired);
      public static MatchOutcome DoubleKnockout() => new(MatchOutcomeType.Draw, null, MatchEndReason.DoubleKnockout);
      public static MatchOutcome TimeoutDraw() => new(MatchOutcomeType.Draw, null, MatchEndReason.TimeExpired);
      public static MatchOutcome Draw(MatchEndReason reason = MatchEndReason.TimeExpired) =>
          new(MatchOutcomeType.Draw, null, reason);
   }

   public enum MatchOutcomeType
   {
      None,
      Knockout,
      TimeoutWin,
      Draw
   }

   public enum MatchEndReason
   {
      None,
      Knockout,
      DoubleKnockout,
      TimeExpired
   }

   public enum PlayerId
   {
      Player1 = 0,
      Player2 = 1
   }

   public enum FacingDirection
   {
      Left = -1,
      Right = 1
   }

   public enum MatchStatus
   {
      Planning,
      Simulating,
      Finished
   }

   public enum ActionCategory
   {
      Movement,
      Attack,
      Defense,
      Super,
      System
   }

   [Flags]
   public enum AllowedFighterState
   {
      None = 0,
      Ground = 1,
      Air = 2,
      Hitstun = 4,
      Knockdown = 16
   }

   public enum MovePhase
   {
      None,
      Startup,
      Active,
      Recovery
   }

   public enum AttackHeight
   {
      None,
      High,
      Mid,
      Low,
      Throw
   }

   public enum HitboxKind
   {
      Strike,
      Throw,
      Burst
   }

   public enum FighterAnimationState
   {
      Idle,
      WalkForward,
      WalkBackward,
      Dash,
      Jump,
      AirDash,
      AttackStartup,
      AttackActive,
      AttackRecovery,
      HighBlock,
      LowBlock,
      AirBlock,
      Dodge,
      Hitstun,
      Blockstun,
      Knockdown,
      Getup,
      TechRoll,
      Burst,
      Victory,
      Defeat
   }

   public enum DecisionReason
   {
      Ready,
      Continuation,
      FreeCancelOpportunity,
      HitReaction,
      HitCancelOpportunity,
      BurstOpportunity,
      Wakeup
   }

   public enum DIDirection
   {
      Neutral,
      Up,
      UpRight,
      Right,
      DownRight,
      Down,
      DownLeft,
      Left,
      UpLeft
   }

   public enum ChoiceKind
   {
      StartMove,
      Continue,
      FreeCancel,
      ReactWithDI,
      Burst
   }

   public enum MoveDirection
   {
      Neutral,
      Forward,
      Backward
   }

   public enum MoveIntensity
   {
      Low,
      Medium,
      High
   }

   public enum CombatEventType
   {
      Hit,
      Block,
      Parry,
      Clash,
      Trade,
      Burst,
      FreeCancel,
      HitCancel,
      Knockdown,
      Knockout,
      Timeout,
      Draw,
      ProjectileSpawned,
      ProjectileExpired
   }

   public enum SimulationStopReason
   {
      NextDecisionWindow,
      MatchFinished,
      FrameLimitReached
   }

   public enum UnavailableReason
   {
      None,
      NotInDecisionWindow,
      WrongGroundState,
      InHitstun,
      InBlockstun,
      InKnockdown,
      MoveInProgress,
      InsufficientSuper,
      InsufficientBurst,
      NoFreeCancelCharges,
      NoAirOptions,
      MoveNotCancelable,
      InvalidParameters,
      MatchFinished
   }
}