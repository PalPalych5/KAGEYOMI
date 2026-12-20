using System.Collections.Generic;
using System.Collections.Immutable;

namespace Kageyomi.Core
{
   public sealed record PredictionRequest
   {
      private readonly GameState _baseState = null!;
      private readonly IReadOnlyList<PlayerChoice> _hypotheticalChoices = ImmutableArray<PlayerChoice>.Empty;

      public required GameState BaseState
      {
         get => _baseState;
         init => _baseState = value.Clone();
      }

      public IReadOnlyList<PlayerChoice> HypotheticalChoices
      {
         get => _hypotheticalChoices;
         init => _hypotheticalChoices = ImmutableHelpers.Freeze(value);
      }

      public int FrameLimit { get; init; } = SimulationConstants.DefaultPredictionFrameLimit;
      /// <summary>
      /// Если true — прогноз останавливается на первом новом окне решений (или конце матча).
      /// Если false — выполняется ровно FrameLimit кадров (либо до конца матча), не останавливаясь на промежуточных окнах.
      /// </summary>
      public bool StopAtNextDecision { get; init; } = true;
   }

   public sealed record ResourceDelta(
       PlayerId PlayerId,
       int HealthDelta,
       int SuperDelta,
       int BurstDelta,
       int FreeCancelChargesDelta);

   public sealed record PredictionResult
   {
      private readonly IReadOnlyList<FrameSnapshot> _frameSnapshots = ImmutableArray<FrameSnapshot>.Empty;
      private readonly IReadOnlyList<CombatEvent> _combatEvents = ImmutableArray<CombatEvent>.Empty;
      private readonly IReadOnlyList<ResourceDelta> _resourceDeltas = ImmutableArray<ResourceDelta>.Empty;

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

      public GameState? FinalState { get; init; }
      public DecisionWindow? EndpointDecisionWindow { get; init; }

      public IReadOnlyList<ResourceDelta> ResourceDeltas
      {
         get => _resourceDeltas;
         init => _resourceDeltas = ImmutableHelpers.Freeze(value);
      }
      /// <summary>
      /// Разница в кадрах до следующей готовности (положительное значение — преимущество Player1).
      /// Учитывает досрочное завершение воздушных приёмов при приземлении без учёта возможных будущих вмешательств соперника.
      /// </summary>
      public int? FrameAdvantageP1 { get; init; }
      /// <summary>
      /// True только при StopAtNextDecision == true, если до достижения FrameLimit не удалось дойти
      /// до нового окна решений или конца матча. При StopAtNextDecision == false всегда false.
      /// </summary>
      public bool Truncated { get; init; }
   }
}