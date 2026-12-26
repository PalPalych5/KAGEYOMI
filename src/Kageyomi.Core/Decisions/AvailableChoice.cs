using System.Collections.Generic;
using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Kageyomi.Core
{
   /// <summary>
   /// Описание одного допустимого или заблокированного решения для UI в текущем окне выбора.
   /// </summary>
   public sealed record AvailableChoice
   {
      private readonly IReadOnlyList<MoveDirection> _allowedDirections = ImmutableArray<MoveDirection>.Empty;
      private readonly IReadOnlyList<MoveIntensity> _allowedIntensities = ImmutableArray<MoveIntensity>.Empty;
      private readonly IReadOnlyList<DIDirection> _allowedDIDirections = ImmutableArray<DIDirection>.Empty;

      public required ChoiceKind Kind { get; init; }
      [JsonPropertyName("actionId")]
      public ActionDefinition? Action { get; init; }
      public required string DisplayName { get; init; }
      public string Description { get; init; } = string.Empty;

      public bool IsAvailable { get; init; } = true;
      public UnavailableReason UnavailableReason { get; init; } = UnavailableReason.None;
      public string? UnavailableMessage { get; init; }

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

      public IReadOnlyList<DIDirection> AllowedDIDirections
      {
         get => _allowedDIDirections;
         init => _allowedDIDirections = ImmutableHelpers.Freeze(value);
      }

      public bool CanArmFreeCancel { get; init; }
   }
}