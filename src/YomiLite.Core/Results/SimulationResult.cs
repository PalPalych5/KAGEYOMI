using System;
using System.Collections.Generic;
using System.Collections.Immutable;

namespace YomiLite.Core
{
   /// <summary>
   /// Результат расчёта симуляции от текущего окна выбора до следующего окна или конца матча.
   /// </summary>
   public sealed record SimulationResult
   {
      private readonly IReadOnlyList<FrameSnapshot> _frameSnapshots = ImmutableArray<FrameSnapshot>.Empty;
      private readonly IReadOnlyList<CombatEvent> _combatEvents = ImmutableArray<CombatEvent>.Empty;

      public required GameState State { get; init; }

      public IReadOnlyList<FrameSnapshot> FrameSnapshots
      {
         get => _frameSnapshots;
         init => _frameSnapshots = ImmutableHelpers.Freeze(value);
      }

      public IReadOnlyList<CombatEvent> CombatEvents
      {
         get => _combatEvents;
         init => _combatEvents = ImmutableHelpers.Freeze(value);
      }

      public DecisionWindow? NextDecisionWindow { get; init; }
      public SimulationStopReason StopReason { get; init; }
      public MatchOutcome Outcome { get; init; } = MatchOutcome.None;
   }
}