using System;
using System.Collections.Generic;
using System.Linq;

namespace Kageyomi.Core
{
   public sealed class ProjectileState
   {
      public int Id { get; set; }
      public PlayerId OwnerId { get; set; }
      public IntVector2 Position { get; set; } = IntVector2.Zero;
      public IntVector2 Velocity { get; set; } = IntVector2.Zero;
      public int Damage { get; set; }
      public int HitstunFrames { get; set; }
      public int BlockstunFrames { get; set; }
      public IntVector2 Knockback { get; set; } = IntVector2.Zero;
      public IntRect LocalHitbox { get; set; }
      public bool HasHit { get; set; }
      public int RemainingLifetimeFrames { get; set; }

      public ProjectileState Clone() => new()
      {
         Id = Id,
         OwnerId = OwnerId,
         Position = Position,
         Velocity = Velocity,
         Damage = Damage,
         HitstunFrames = HitstunFrames,
         BlockstunFrames = BlockstunFrames,
         Knockback = Knockback,
         LocalHitbox = LocalHitbox,
         HasHit = HasHit,
         RemainingLifetimeFrames = RemainingLifetimeFrames
      };
   }

   /// <summary>
   /// Полное состояние матча в Core, достаточное для продолжения симуляции без обращения к UI.
   /// </summary>
   public sealed class GameState
   {
      public int FrameIndex { get; set; }
      public int TurnIndex { get; set; }
      public int RemainingMatchFrames { get; set; } = SimulationConstants.DefaultMatchTimeLimitFrames;
      public int NextProjectileId { get; set; } = 1;
      public MatchStatus MatchStatus { get; set; } = MatchStatus.Planning;
      public ArenaState Arena { get; set; } = ArenaState.Default;

      public FighterState Player1 { get; set; } = new() { Id = PlayerId.Player1 };
      public FighterState Player2 { get; set; } = new() { Id = PlayerId.Player2 };

      public List<ProjectileState> Projectiles { get; set; } = new();
      public DecisionWindow? PendingDecisionWindow { get; set; }
      public MatchOutcome Outcome { get; set; } = MatchOutcome.None;

      public PlayerId? Winner => Outcome.Winner;
      public bool IsDraw => Outcome.Type == MatchOutcomeType.Draw;

      public FighterState GetFighter(PlayerId id) => id switch
      {
         PlayerId.Player1 => Player1,
         PlayerId.Player2 => Player2,
         _ => throw new ArgumentOutOfRangeException(nameof(id), id, "Неизвестный идентификатор игрока.")
      };

      public GameState Clone() => new()
      {
         FrameIndex = FrameIndex,
         TurnIndex = TurnIndex,
         RemainingMatchFrames = RemainingMatchFrames,
         NextProjectileId = NextProjectileId,
         MatchStatus = MatchStatus,
         Arena = Arena,
         Player1 = Player1.Clone(),
         Player2 = Player2.Clone(),
         Projectiles = Projectiles.Select(p => p.Clone()).ToList(),
         PendingDecisionWindow = PendingDecisionWindow,
         Outcome = Outcome
      };
   }
}