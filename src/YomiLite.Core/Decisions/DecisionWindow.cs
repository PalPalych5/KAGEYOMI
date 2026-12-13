using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace YomiLite.Core
{
   public sealed record PlayerDecisionPrompt
   {
      private readonly IReadOnlyList<DecisionReason> _reasons = ImmutableArray<DecisionReason>.Empty;
      private readonly IReadOnlyList<AvailableChoice> _availableChoices = ImmutableArray<AvailableChoice>.Empty;

      public PlayerDecisionPrompt() { }

      public PlayerDecisionPrompt(
          PlayerId playerId,
          IReadOnlyList<DecisionReason> reasons,
          IReadOnlyList<AvailableChoice> availableChoices)
      {
         PlayerId = playerId;
         Reasons = reasons;
         AvailableChoices = availableChoices;
      }

      public PlayerId PlayerId { get; init; }

      public IReadOnlyList<DecisionReason> Reasons
      {
         get => _reasons;
         init => _reasons = ImmutableHelpers.Freeze(value);
      }

      public IReadOnlyList<AvailableChoice> AvailableChoices
      {
         get => _availableChoices;
         init => _availableChoices = ImmutableHelpers.Freeze(value);
      }
   }

   /// <summary>
   /// Неизменяемое окно принятия решения в конкретном кадре.
   /// Содержит записи только для игроков, которым доступно решение в этот момент.
   /// </summary>
   public sealed record DecisionWindow
   {
      private readonly IReadOnlyList<PlayerDecisionPrompt> _prompts = ImmutableArray<PlayerDecisionPrompt>.Empty;

      public DecisionWindow() { }

      public DecisionWindow(int turnIndex, int frameIndex, IReadOnlyList<PlayerDecisionPrompt> prompts)
      {
         TurnIndex = turnIndex;
         FrameIndex = frameIndex;
         Prompts = prompts;
      }

      public int TurnIndex { get; init; }
      public int FrameIndex { get; init; }

      public IReadOnlyList<PlayerDecisionPrompt> Prompts
      {
         get => _prompts;
         init => _prompts = ImmutableHelpers.Freeze(value);
      }

      public bool RequiresPlayer(PlayerId playerId) =>
          Prompts.Any(p => p.PlayerId == playerId);

      public PlayerDecisionPrompt? GetPrompt(PlayerId playerId) =>
          Prompts.FirstOrDefault(p => p.PlayerId == playerId);
   }
}