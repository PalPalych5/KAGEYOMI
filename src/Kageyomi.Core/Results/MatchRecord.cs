using System.Collections.Generic;
using System.Collections.Immutable;

namespace Kageyomi.Core
{
   public sealed record DecisionLogEntry(
       int TurnIndex,
       int FrameIndex,
       PlayerId PlayerId,
       DecisionChoice Choice);

   public sealed record MatchRecord
   {
      private readonly GameState _initialState = null!;
      private readonly IReadOnlyList<DecisionLogEntry> _decisionLog = ImmutableArray<DecisionLogEntry>.Empty;
      private readonly IReadOnlyList<FrameSnapshot> _frameSnapshots = ImmutableArray<FrameSnapshot>.Empty;
      private readonly IReadOnlyList<CombatEvent> _combatEvents = ImmutableArray<CombatEvent>.Empty;

      public string RulesetVersion { get; init; } = Multiplayer.NetworkProtocolConstants.RulesetVersion;

      public required GameState InitialState
      {
         get => _initialState;
         init => _initialState = value.Clone();
      }

      public IReadOnlyList<DecisionLogEntry> DecisionLog
      {
         get => _decisionLog;
         init => _decisionLog = ImmutableHelpers.Freeze(value);
      }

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

      public MatchOutcome Outcome { get; init; } = MatchOutcome.None;
   }
}