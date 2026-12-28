namespace Kageyomi.Core.Decisions
{
   /// <summary>
   /// Подтверждённое решение игрока, передаваемое из App в Core.
   /// Закрытая иерархия исключает несовместимые комбинации параметров.
   /// </summary>
   public abstract record DecisionChoice
   {
      private DecisionChoice() { }

      public abstract ChoiceKind Kind { get; }

      public static StartMoveChoice StartMove(
          string actionId,
          MoveDirection direction = MoveDirection.Neutral,
          MoveIntensity intensity = MoveIntensity.Medium,
          bool armFreeCancel = false) =>
          new(actionId, direction, intensity, armFreeCancel);

      public static ContinueChoice Continue() => new();

      public static FreeCancelChoice FreeCancel(
          string nextActionId,
          MoveDirection direction = MoveDirection.Neutral,
          MoveIntensity intensity = MoveIntensity.Medium,
          bool armFreeCancel = false) =>
          new(nextActionId, direction, intensity, armFreeCancel);

      public static ReactWithDIChoice ReactWithDI(DIDirection direction) => new(direction);

      public static BurstChoice Burst() => new();

      public sealed record StartMoveChoice(
          string ActionId,
          MoveDirection Direction = MoveDirection.Neutral,
          MoveIntensity Intensity = MoveIntensity.Medium,
          bool ArmFreeCancel = false) : DecisionChoice
      {
         public override ChoiceKind Kind => ChoiceKind.StartMove;
      }

      public sealed record ContinueChoice() : DecisionChoice
      {
         public override ChoiceKind Kind => ChoiceKind.Continue;
      }

      public sealed record FreeCancelChoice(
          string NextActionId,
          MoveDirection Direction = MoveDirection.Neutral,
          MoveIntensity Intensity = MoveIntensity.Medium,
          bool ArmFreeCancel = false) : DecisionChoice
      {
         public override ChoiceKind Kind => ChoiceKind.FreeCancel;
      }

      public sealed record ReactWithDIChoice(DIDirection Direction) : DecisionChoice
      {
         public override ChoiceKind Kind => ChoiceKind.ReactWithDI;
      }

      public sealed record BurstChoice() : DecisionChoice
      {
         public override ChoiceKind Kind => ChoiceKind.Burst;
      }
   }

   public sealed record PlayerChoice(PlayerId PlayerId, DecisionChoice Choice);
}