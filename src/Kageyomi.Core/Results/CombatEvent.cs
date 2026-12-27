namespace Kageyomi.Core.Results
{
   /// <summary>
   /// Неизменяемое событие боя, зафиксированное в конкретном кадре симуляции.
   /// </summary>
   public sealed record CombatEvent
   {
      public int FrameIndex { get; init; }
      public CombatEventType Type { get; init; }
      public PlayerId ActorId { get; init; }
      public PlayerId? TargetId { get; init; }
      public string? ActionId { get; init; }

      /// <summary>
      /// Для событий Hit, Block, Parry, Clash и Trade — мировая координата центра области пересечения
      /// соответствующих Hitbox и Hurtbox либо двух Hitbox (в масштабе 1000 милли-единиц на единицу).
      /// При нескольких областях пересечения используется детерминированный выбор первой по порядку обхода.
      /// </summary>
      public IntVector2? Position { get; init; }

      public int DamageDealt { get; init; }
      public string? Message { get; init; }
   }
}