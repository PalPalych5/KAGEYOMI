using System.Collections.Generic;

namespace Kageyomi.Core.Simulation
{
   public sealed record ValidationResult(
       bool IsValid,
       UnavailableReason Reason = UnavailableReason.None,
       string? ErrorMessage = null)
   {
      public static ValidationResult Ok() => new(true);
      public static ValidationResult Fail(UnavailableReason reason, string message) =>
          new(false, reason, message);
   }

   public interface IActionCatalog
   {
      ActionDefinition? GetById(string actionId);
      IReadOnlyList<ActionDefinition> GetAll();
   }

   public interface IGameSimulator
   {
      GameState CreateInitialState(int timeLimitFrames = SimulationConstants.DefaultMatchTimeLimitFrames);

      FrameSnapshot CreateSnapshot(GameState state, IReadOnlyList<CombatEvent>? events = null);

      IReadOnlyList<AvailableChoice> GetAvailableChoices(GameState state, PlayerId playerId);

      ValidationResult ValidateChoice(GameState state, PlayerId playerId, DecisionChoice choice);

      SimulationResult ApplyChoicesAndSimulate(GameState state, IReadOnlyList<PlayerChoice> choices);

      PredictionResult Predict(PredictionRequest request);
   }
}