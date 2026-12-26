using System;
using System.Collections.Generic;
using System.Linq;

namespace Kageyomi.Core.Multiplayer
{
   internal enum NetworkMessageType
   {
      Hello,
      HelloAccepted,
      HelloRejected,
      SubmitChoice,
      ChoiceAccepted,
      ChoiceRejected,
      OpponentReady,
      TurnResolved,
      RematchRequest,
      RematchDeclined,
      RematchStarted,
      Disconnect
   }

   internal sealed record NetworkEnvelope
   {
      public NetworkMessageType Type { get; init; }
      public HelloPayload? Hello { get; init; }
      public HelloAcceptedPayload? HelloAccepted { get; init; }
      public HelloRejectedPayload? HelloRejected { get; init; }
      public SubmitChoicePayload? SubmitChoice { get; init; }
      public ChoiceAcceptedPayload? ChoiceAccepted { get; init; }
      public ChoiceRejectedPayload? ChoiceRejected { get; init; }
      public OpponentReadyPayload? OpponentReady { get; init; }
      public TurnResolvedPayload? TurnResolved { get; init; }
      public RematchStartedPayload? RematchStarted { get; init; }
      public DisconnectPayload? Disconnect { get; init; }
   }

   internal sealed record HelloPayload(int ProtocolVersion, string RulesetVersion, string PlayerName);

   internal sealed record HelloAcceptedPayload(
       int ProtocolVersion,
       string RulesetVersion,
       PlayerId AssignedPlayerId,
       string HostPlayerName,
       string ClientPlayerName,
       GameStateDto InitialState,
       FrameSnapshotDto InitialSnapshot);

   internal sealed record HelloRejectedPayload(string Reason);

   internal sealed record SubmitChoicePayload(
       int TurnIndex,
       int FrameIndex,
       PlayerId PlayerId,
       DecisionChoiceDto Choice);

   internal sealed record ChoiceAcceptedPayload(int TurnIndex, int FrameIndex);

   internal sealed record ChoiceRejectedPayload(
       int TurnIndex,
       int FrameIndex,
       UnavailableReason Reason,
       string ErrorMessage);

   internal sealed record OpponentReadyPayload(int TurnIndex, int FrameIndex, PlayerId PlayerId);

   internal sealed record TurnResolvedPayload(
       DecisionWindowDto ResolvedWindow,
       IReadOnlyList<PlayerChoiceDto> AppliedChoices,
       IReadOnlyList<FrameSnapshotDto> FrameSnapshots,
       IReadOnlyList<CombatEventDto> CombatEvents,
       GameStateDto ResultState,
       SimulationStopReason StopReason,
       MatchOutcomeDto Outcome);

   internal sealed record RematchStartedPayload(
       GameStateDto InitialState,
       FrameSnapshotDto InitialSnapshot);

   internal sealed record DisconnectPayload(string Reason);

   internal sealed record IntVector2Dto(int X, int Y);
   internal sealed record IntRectDto(int X, int Y, int Width, int Height);
   internal sealed record ArenaStateDto(int FloorY, int LeftBound, int RightBound);
   internal sealed record MatchOutcomeDto(MatchOutcomeType Type, PlayerId? Winner, MatchEndReason Reason);
   internal sealed record ComboStateDto(int HitCount, int DamageScalingMilli);

   internal sealed record ProjectileStateDto(
       int Id,
       PlayerId OwnerId,
       IntVector2Dto Position,
       IntVector2Dto Velocity,
       int Damage,
       int HitstunFrames,
       int BlockstunFrames,
       IntVector2Dto Knockback,
       IntRectDto LocalHitbox,
       bool HasHit,
       int RemainingLifetimeFrames);

   internal sealed record FighterStateDto(
       PlayerId Id,
       IntVector2Dto Position,
       IntVector2Dto Velocity,
       IntVector2Dto FrameDisplacement,
       FacingDirection Facing,
       bool Grounded,
       int Health,
       int MaxHealth,
       int SuperMeter,
       int BurstMeter,
       int FreeCancelCharges,
       int MaxFreeCancelCharges,
       int AirOptionsRemaining,
       string? CurrentMoveId,
       int MoveFrame,
       MovePhase MovePhase,
       MoveDirection CurrentMoveDirection,
       MoveIntensity CurrentMoveIntensity,
       bool IsFreeCancelArmed,
       bool FreeCancelOfferedInCurrentWindow,
       int StateFrame,
       int HitstunFrames,
       int BlockstunFrames,
       int KnockdownFrames,
       bool IsKnockedDown,
       int InvulnerabilityFrames,
       int? BlockStartedFrame,
       DIDirection DISelection,
       DIDirection AppliedDIDuringCurrentStun,
       int CumulativeDIHorizontalApplied,
       bool HasPendingHitReaction,
       bool HasPendingHitCancel,
       ComboStateDto Combo,
       IReadOnlyList<PlayerId> AttackHitRegistry);

   internal sealed record GameStateDto(
       int FrameIndex,
       int TurnIndex,
       int RemainingMatchFrames,
       int NextProjectileId,
       MatchStatus MatchStatus,
       ArenaStateDto Arena,
       FighterStateDto Player1,
       FighterStateDto Player2,
       IReadOnlyList<ProjectileStateDto> Projectiles,
       DecisionWindowDto? PendingDecisionWindow,
       MatchOutcomeDto Outcome);

   internal sealed record FighterSnapshotDto(
       PlayerId Id,
       IntVector2Dto Position,
       IntVector2Dto Velocity,
       IntVector2Dto FrameDisplacement,
       FacingDirection Facing,
       bool Grounded,
       int Health,
       int MaxHealth,
       int SuperMeter,
       int BurstMeter,
       bool BurstAvailable,
       int FreeCancelCharges,
       int AirOptionsRemaining,
       FighterAnimationState AnimationState,
       int StateFrame,
       string? CurrentActionId,
       int MoveFrame,
       MovePhase MovePhase,
       int HitstunFrames,
       int BlockstunFrames,
       int KnockdownFrames,
       bool IsKnockedDown,
       int InvulnerabilityFrames,
       DIDirection DISelection,
       int ComboHitCount,
       IReadOnlyList<IntRectDto> WorldHurtboxes,
       IReadOnlyList<IntRectDto> WorldHitboxes);

   internal sealed record ProjectileSnapshotDto(
       int Id,
       PlayerId OwnerId,
       IntVector2Dto Position,
       IntVector2Dto Velocity,
       IntRectDto WorldHitbox);

   internal sealed record CombatEventDto(
       int FrameIndex,
       CombatEventType Type,
       PlayerId ActorId,
       PlayerId? TargetId,
       string? ActionId,
       IntVector2Dto? Position,
       int DamageDealt,
       string? Message);

   internal sealed record AvailableChoiceDto(
       ChoiceKind Kind,
       string? ActionId,
       string DisplayName,
       string Description,
       bool IsAvailable,
       UnavailableReason UnavailableReason,
       string? UnavailableMessage,
       IReadOnlyList<MoveDirection> AllowedDirections,
       IReadOnlyList<MoveIntensity> AllowedIntensities,
       IReadOnlyList<DIDirection> AllowedDIDirections,
       bool CanArmFreeCancel);

   internal sealed record PlayerDecisionPromptDto(
       PlayerId PlayerId,
       IReadOnlyList<DecisionReason> Reasons,
       IReadOnlyList<AvailableChoiceDto> AvailableChoices);

   internal sealed record DecisionWindowDto(
       int TurnIndex,
       int FrameIndex,
       IReadOnlyList<PlayerDecisionPromptDto> Prompts);

   internal sealed record FrameSnapshotDto(
       int FrameIndex,
       int TurnIndex,
       int RemainingMatchFrames,
       MatchStatus MatchStatus,
       ArenaStateDto Arena,
       FighterSnapshotDto Player1,
       FighterSnapshotDto Player2,
       IReadOnlyList<ProjectileSnapshotDto> Projectiles,
       IReadOnlyList<CombatEventDto> Events,
       DecisionWindowDto? ActiveDecisionWindow,
       MatchOutcomeDto Outcome);

   internal sealed record DecisionChoiceDto(
       ChoiceKind Kind,
       string? ActionId = null,
       MoveDirection Direction = MoveDirection.Neutral,
       MoveIntensity Intensity = MoveIntensity.Medium,
       bool ArmFreeCancel = false,
       DIDirection DIDirection = DIDirection.Neutral);

   internal sealed record PlayerChoiceDto(PlayerId PlayerId, DecisionChoiceDto Choice);

   /// <summary>
   /// Двусторонний маппер между доменными типами Core и сетевыми DTO.
   /// <para>
   /// Все методы <c>ToDomain</c> работают на границе доверия: DTO получены через
   /// <c>JsonSerializer.Deserialize</c>, поэтому nullable-аннотации C# здесь ничего не гарантируют —
   /// любое ссылочное поле может оказаться <c>null</c>, а любое перечисление — содержать
   /// неопределённое числовое значение. Каждое нарушение формата превращается в
   /// <see cref="System.IO.InvalidDataException"/>, которую цикл приёма сессии переводит в
   /// состояние <c>Faulted</c>. Некорректные данные не должны доходить до UI и рендеринга,
   /// где неизвестное значение enum может вызвать исключение уже на UI-потоке.
   /// </para>
   /// </summary>
   internal static class NetworkMapper
   {
      internal static T Required<T>(T? value, string field) where T : class =>
         value ?? throw new System.IO.InvalidDataException($"Сетевое сообщение не содержит обязательное поле {field}.");

      internal static TEnum Defined<TEnum>(TEnum value, string field) where TEnum : struct, Enum =>
         Enum.IsDefined(value)
            ? value
            : throw new System.IO.InvalidDataException($"Сетевое сообщение содержит недопустимое значение {field}: {value}.");

      private static TEnum[] DefinedAll<TEnum>(IReadOnlyList<TEnum>? values, string field) where TEnum : struct, Enum
      {
         var source = Required(values, field);
         var result = new TEnum[source.Count];
         for (int i = 0; i < result.Length; i++)
            result[i] = Defined(source[i], field);
         return result;
      }

      private static TResult[] MapAll<TSource, TResult>(IReadOnlyList<TSource>? items, string field, Func<TSource, TResult> map)
         where TSource : class
      {
         var source = Required(items, field);
         var result = new TResult[source.Count];
         for (int i = 0; i < result.Length; i++)
            result[i] = map(Required(source[i], field + "[" + i + "]"));
         return result;
      }

      public static IntVector2Dto ToDto(IntVector2 v) => new(v.X, v.Y);
      public static IntVector2 ToDomain(IntVector2Dto d)
      {
         Required(d, nameof(IntVector2Dto));
         return new(d.X, d.Y);
      }

      public static IntRectDto ToDto(IntRect r) => new(r.X, r.Y, r.Width, r.Height);
      public static IntRect ToDomain(IntRectDto d)
      {
         Required(d, nameof(IntRectDto));
         return new(d.X, d.Y, d.Width, d.Height);
      }

      public static ArenaStateDto ToDto(ArenaState a) => new(a.FloorY, a.LeftBound, a.RightBound);
      public static ArenaState ToDomain(ArenaStateDto d)
      {
         Required(d, nameof(ArenaStateDto));
         return new(d.FloorY, d.LeftBound, d.RightBound);
      }

      public static MatchOutcomeDto ToDto(MatchOutcome o) => new(o.Type, o.Winner, o.Reason);
      public static MatchOutcome ToDomain(MatchOutcomeDto d)
      {
         Required(d, nameof(MatchOutcomeDto));
         return new(
             Defined(d.Type, nameof(MatchOutcomeDto.Type)),
             d.Winner is { } winner ? Defined(winner, nameof(MatchOutcomeDto.Winner)) : null,
             Defined(d.Reason, nameof(MatchOutcomeDto.Reason)));
      }

      public static DecisionChoiceDto ToDto(DecisionChoice choice) => choice switch
      {
         DecisionChoice.StartMoveChoice s => new DecisionChoiceDto(
             ChoiceKind.StartMove, s.ActionId, s.Direction, s.Intensity, s.ArmFreeCancel),
         DecisionChoice.ContinueChoice => new DecisionChoiceDto(ChoiceKind.Continue),
         DecisionChoice.FreeCancelChoice f => new DecisionChoiceDto(
             ChoiceKind.FreeCancel, f.NextActionId, f.Direction, f.Intensity, f.ArmFreeCancel),
         DecisionChoice.ReactWithDIChoice d => new DecisionChoiceDto(
             ChoiceKind.ReactWithDI, DIDirection: d.Direction),
         DecisionChoice.BurstChoice => new DecisionChoiceDto(ChoiceKind.Burst),
         _ => throw new ArgumentOutOfRangeException(nameof(choice), choice, "Неподдерживаемый тип решения.")
      };

      public static bool TryToDomain(DecisionChoiceDto? dto, out DecisionChoice? choice, out string? error)
      {
         choice = null;
         error = null;

         if (dto is null || !Enum.IsDefined(dto.Kind))
         {
            error = "Некорректный тип решения.";
            return false;
         }

         switch (dto.Kind)
         {
            case ChoiceKind.StartMove:
               if (string.IsNullOrWhiteSpace(dto.ActionId) ||
                   !Enum.IsDefined(dto.Direction) ||
                   !Enum.IsDefined(dto.Intensity))
               {
                  error = "Некорректные параметры StartMove.";
                  return false;
               }
               choice = DecisionChoice.StartMove(dto.ActionId, dto.Direction, dto.Intensity, dto.ArmFreeCancel);
               return true;

            case ChoiceKind.Continue:
               choice = DecisionChoice.Continue();
               return true;

            case ChoiceKind.FreeCancel:
               if (string.IsNullOrWhiteSpace(dto.ActionId) ||
                   !Enum.IsDefined(dto.Direction) ||
                   !Enum.IsDefined(dto.Intensity))
               {
                  error = "Некорректные параметры FreeCancel.";
                  return false;
               }
               choice = DecisionChoice.FreeCancel(dto.ActionId, dto.Direction, dto.Intensity, dto.ArmFreeCancel);
               return true;

            case ChoiceKind.ReactWithDI:
               if (!Enum.IsDefined(dto.DIDirection))
               {
                  error = "Некорректное направление DI.";
                  return false;
               }
               choice = DecisionChoice.ReactWithDI(dto.DIDirection);
               return true;

            case ChoiceKind.Burst:
               choice = DecisionChoice.Burst();
               return true;

            default:
               error = "Неизвестный тип решения.";
               return false;
         }
      }

      public static PlayerChoiceDto ToDto(PlayerChoice pc) => new(pc.PlayerId, ToDto(pc.Choice));

      public static PlayerChoice ToDomain(PlayerChoiceDto dto)
      {
         Required(dto, nameof(PlayerChoiceDto));
         if (!TryToDomain(dto.Choice, out var choice, out var error) || choice is null)
            throw new System.IO.InvalidDataException(error ?? "Некорректная сетевая команда.");

         return new PlayerChoice(Defined(dto.PlayerId, nameof(PlayerChoiceDto.PlayerId)), choice);
      }

      public static AvailableChoiceDto ToDto(AvailableChoice c) => new(
          c.Kind,
          c.Action?.Id,
          c.DisplayName,
          c.Description,
          c.IsAvailable,
          c.UnavailableReason,
          c.UnavailableMessage,
          c.AllowedDirections.ToArray(),
          c.AllowedIntensities.ToArray(),
          c.AllowedDIDirections.ToArray(),
          c.CanArmFreeCancel);

      public static AvailableChoice ToDomain(AvailableChoiceDto d, IActionCatalog catalog)
      {
         Required(d, nameof(AvailableChoiceDto));
         // Неизвестный идентификатор нельзя молча превращать в Action = null:
         // UI построил бы карточку приёма без определения действия.
         var action = d.ActionId is null
             ? null
             : catalog.GetById(d.ActionId)
               ?? throw new System.IO.InvalidDataException($"Сетевое сообщение ссылается на неизвестное действие '{d.ActionId}'.");

         return new()
         {
            Kind = Defined(d.Kind, nameof(AvailableChoiceDto.Kind)),
            Action = action,
            DisplayName = Required(d.DisplayName, nameof(AvailableChoiceDto.DisplayName)),
            Description = Required(d.Description, nameof(AvailableChoiceDto.Description)),
            IsAvailable = d.IsAvailable,
            UnavailableReason = Defined(d.UnavailableReason, nameof(AvailableChoiceDto.UnavailableReason)),
            UnavailableMessage = d.UnavailableMessage,
            AllowedDirections = DefinedAll(d.AllowedDirections, nameof(AvailableChoiceDto.AllowedDirections)),
            AllowedIntensities = DefinedAll(d.AllowedIntensities, nameof(AvailableChoiceDto.AllowedIntensities)),
            AllowedDIDirections = DefinedAll(d.AllowedDIDirections, nameof(AvailableChoiceDto.AllowedDIDirections)),
            CanArmFreeCancel = d.CanArmFreeCancel
         };
      }

      public static DecisionWindowDto ToDto(DecisionWindow w) => new(
          w.TurnIndex,
          w.FrameIndex,
          w.Prompts.Select(p => new PlayerDecisionPromptDto(
              p.PlayerId,
              p.Reasons.ToArray(),
              p.AvailableChoices.Select(ToDto).ToArray())).ToArray());

      public static DecisionWindow ToDomain(DecisionWindowDto d, IActionCatalog catalog)
      {
         Required(d, nameof(DecisionWindowDto));
         return new(
             d.TurnIndex,
             d.FrameIndex,
             MapAll(d.Prompts, nameof(DecisionWindowDto.Prompts), p => new PlayerDecisionPrompt(
                 Defined(p.PlayerId, nameof(PlayerDecisionPromptDto.PlayerId)),
                 DefinedAll(p.Reasons, nameof(PlayerDecisionPromptDto.Reasons)),
                 MapAll(p.AvailableChoices, nameof(PlayerDecisionPromptDto.AvailableChoices), c => ToDomain(c, catalog)))));
      }

      public static CombatEventDto ToDto(CombatEvent e) => new(
          e.FrameIndex,
          e.Type,
          e.ActorId,
          e.TargetId,
          e.ActionId,
          e.Position is { } pos ? ToDto(pos) : null,
          e.DamageDealt,
          e.Message);

      public static CombatEvent ToDomain(CombatEventDto d)
      {
         Required(d, nameof(CombatEventDto));
         return new()
         {
            FrameIndex = d.FrameIndex,
            Type = Defined(d.Type, nameof(CombatEventDto.Type)),
            ActorId = Defined(d.ActorId, nameof(CombatEventDto.ActorId)),
            TargetId = d.TargetId is { } target ? Defined(target, nameof(CombatEventDto.TargetId)) : null,
            ActionId = d.ActionId,
            Position = d.Position is { } pos ? ToDomain(pos) : null,
            DamageDealt = d.DamageDealt,
            Message = d.Message
         };
      }

      public static FighterStateDto ToDto(FighterState f) => new(
          f.Id,
          ToDto(f.Position),
          ToDto(f.Velocity),
          ToDto(f.FrameDisplacement),
          f.Facing,
          f.Grounded,
          f.Health,
          f.MaxHealth,
          f.SuperMeter,
          f.BurstMeter,
          f.FreeCancelCharges,
          f.MaxFreeCancelCharges,
          f.AirOptionsRemaining,
          f.CurrentMoveId,
          f.MoveFrame,
          f.MovePhase,
          f.CurrentMoveDirection,
          f.CurrentMoveIntensity,
          f.IsFreeCancelArmed,
          f.FreeCancelOfferedInCurrentWindow,
          f.StateFrame,
          f.HitstunFrames,
          f.BlockstunFrames,
          f.KnockdownFrames,
          f.IsKnockedDown,
          f.InvulnerabilityFrames,
          f.BlockStartedFrame,
          f.DISelection,
          f.AppliedDIDuringCurrentStun,
          f.CumulativeDIHorizontalApplied,
          f.HasPendingHitReaction,
          f.HasPendingHitCancel,
          new ComboStateDto(f.Combo.HitCount, f.Combo.DamageScalingMilli),
          f.AttackHitRegistry.ToArray());

      public static FighterState ToDomain(FighterStateDto d)
      {
         Required(d, nameof(FighterStateDto));
         var combo = Required(d.Combo, nameof(FighterStateDto.Combo));
         return new()
      {
         Id = Defined(d.Id, nameof(FighterStateDto.Id)),
         Position = ToDomain(d.Position),
         Velocity = ToDomain(d.Velocity),
         FrameDisplacement = ToDomain(d.FrameDisplacement),
         Facing = Defined(d.Facing, nameof(FighterStateDto.Facing)),
         Grounded = d.Grounded,
         Health = d.Health,
         MaxHealth = d.MaxHealth,
         SuperMeter = d.SuperMeter,
         BurstMeter = d.BurstMeter,
         FreeCancelCharges = d.FreeCancelCharges,
         MaxFreeCancelCharges = d.MaxFreeCancelCharges,
         AirOptionsRemaining = d.AirOptionsRemaining,
         CurrentMoveId = d.CurrentMoveId,
         MoveFrame = d.MoveFrame,
         MovePhase = Defined(d.MovePhase, nameof(FighterStateDto.MovePhase)),
         CurrentMoveDirection = Defined(d.CurrentMoveDirection, nameof(FighterStateDto.CurrentMoveDirection)),
         CurrentMoveIntensity = Defined(d.CurrentMoveIntensity, nameof(FighterStateDto.CurrentMoveIntensity)),
         IsFreeCancelArmed = d.IsFreeCancelArmed,
         FreeCancelOfferedInCurrentWindow = d.FreeCancelOfferedInCurrentWindow,
         StateFrame = d.StateFrame,
         HitstunFrames = d.HitstunFrames,
         BlockstunFrames = d.BlockstunFrames,
         KnockdownFrames = d.KnockdownFrames,
         IsKnockedDown = d.IsKnockedDown,
         InvulnerabilityFrames = d.InvulnerabilityFrames,
         BlockStartedFrame = d.BlockStartedFrame,
         DISelection = Defined(d.DISelection, nameof(FighterStateDto.DISelection)),
         AppliedDIDuringCurrentStun = Defined(d.AppliedDIDuringCurrentStun, nameof(FighterStateDto.AppliedDIDuringCurrentStun)),
         CumulativeDIHorizontalApplied = d.CumulativeDIHorizontalApplied,
         HasPendingHitReaction = d.HasPendingHitReaction,
         HasPendingHitCancel = d.HasPendingHitCancel,
         Combo = new ComboState { HitCount = combo.HitCount, DamageScalingMilli = combo.DamageScalingMilli },
         AttackHitRegistry = new HashSet<PlayerId>(DefinedAll(d.AttackHitRegistry, nameof(FighterStateDto.AttackHitRegistry)))
      };
      }

      public static GameStateDto ToDto(GameState s) => new(
          s.FrameIndex,
          s.TurnIndex,
          s.RemainingMatchFrames,
          s.NextProjectileId,
          s.MatchStatus,
          ToDto(s.Arena),
          ToDto(s.Player1),
          ToDto(s.Player2),
          s.Projectiles.Select(p => new ProjectileStateDto(
              p.Id,
              p.OwnerId,
              ToDto(p.Position),
              ToDto(p.Velocity),
              p.Damage,
              p.HitstunFrames,
              p.BlockstunFrames,
              ToDto(p.Knockback),
              ToDto(p.LocalHitbox),
              p.HasHit,
              p.RemainingLifetimeFrames)).ToArray(),
          s.PendingDecisionWindow is not null ? ToDto(s.PendingDecisionWindow) : null,
          ToDto(s.Outcome));

      public static GameState ToDomain(GameStateDto d, IActionCatalog catalog)
      {
         Required(d, nameof(GameStateDto));
         return new()
         {
            FrameIndex = d.FrameIndex,
            TurnIndex = d.TurnIndex,
            RemainingMatchFrames = d.RemainingMatchFrames,
            NextProjectileId = d.NextProjectileId,
            MatchStatus = Defined(d.MatchStatus, nameof(GameStateDto.MatchStatus)),
            Arena = ToDomain(d.Arena),
            Player1 = ToDomain(d.Player1),
            Player2 = ToDomain(d.Player2),
            Projectiles = MapAll(d.Projectiles, nameof(GameStateDto.Projectiles), p =>
            {
               return new ProjectileState
               {
                  Id = p.Id,
                  OwnerId = Defined(p.OwnerId, nameof(ProjectileStateDto.OwnerId)),
                  Position = ToDomain(p.Position),
                  Velocity = ToDomain(p.Velocity),
                  Damage = p.Damage,
                  HitstunFrames = p.HitstunFrames,
                  BlockstunFrames = p.BlockstunFrames,
                  Knockback = ToDomain(p.Knockback),
                  LocalHitbox = ToDomain(p.LocalHitbox),
                  HasHit = p.HasHit,
                  RemainingLifetimeFrames = p.RemainingLifetimeFrames
               };
            }).ToList(),
            PendingDecisionWindow = d.PendingDecisionWindow is not null ? ToDomain(d.PendingDecisionWindow, catalog) : null,
            Outcome = ToDomain(d.Outcome)
         };
      }

      public static FighterSnapshotDto ToDto(FighterSnapshot f) => new(
          f.Id,
          ToDto(f.Position),
          ToDto(f.Velocity),
          ToDto(f.FrameDisplacement),
          f.Facing,
          f.Grounded,
          f.Health,
          f.MaxHealth,
          f.SuperMeter,
          f.BurstMeter,
          f.BurstAvailable,
          f.FreeCancelCharges,
          f.AirOptionsRemaining,
          f.AnimationState,
          f.StateFrame,
          f.CurrentActionId,
          f.MoveFrame,
          f.MovePhase,
          f.HitstunFrames,
          f.BlockstunFrames,
          f.KnockdownFrames,
          f.IsKnockedDown,
          f.InvulnerabilityFrames,
          f.DISelection,
          f.ComboHitCount,
          f.WorldHurtboxes.Select(ToDto).ToArray(),
          f.WorldHitboxes.Select(ToDto).ToArray());

      public static FighterSnapshot ToDomain(FighterSnapshotDto d)
      {
         Required(d, nameof(FighterSnapshotDto));
         return new()
         {
            Id = Defined(d.Id, nameof(FighterSnapshotDto.Id)),
            Position = ToDomain(d.Position),
            Velocity = ToDomain(d.Velocity),
            FrameDisplacement = ToDomain(d.FrameDisplacement),
            Facing = Defined(d.Facing, nameof(FighterSnapshotDto.Facing)),
            Grounded = d.Grounded,
            Health = d.Health,
            MaxHealth = d.MaxHealth,
            SuperMeter = d.SuperMeter,
            BurstMeter = d.BurstMeter,
            BurstAvailable = d.BurstAvailable,
            FreeCancelCharges = d.FreeCancelCharges,
            AirOptionsRemaining = d.AirOptionsRemaining,
            AnimationState = Defined(d.AnimationState, nameof(FighterSnapshotDto.AnimationState)),
            StateFrame = d.StateFrame,
            CurrentActionId = d.CurrentActionId,
            MoveFrame = d.MoveFrame,
            MovePhase = Defined(d.MovePhase, nameof(FighterSnapshotDto.MovePhase)),
            HitstunFrames = d.HitstunFrames,
            BlockstunFrames = d.BlockstunFrames,
            KnockdownFrames = d.KnockdownFrames,
            IsKnockedDown = d.IsKnockedDown,
            InvulnerabilityFrames = d.InvulnerabilityFrames,
            DISelection = Defined(d.DISelection, nameof(FighterSnapshotDto.DISelection)),
            ComboHitCount = d.ComboHitCount,
            WorldHurtboxes = MapAll(d.WorldHurtboxes, nameof(FighterSnapshotDto.WorldHurtboxes), ToDomain),
            WorldHitboxes = MapAll(d.WorldHitboxes, nameof(FighterSnapshotDto.WorldHitboxes), ToDomain)
         };
      }

      public static FrameSnapshotDto ToDto(FrameSnapshot s) => new(
          s.FrameIndex,
          s.TurnIndex,
          s.RemainingMatchFrames,
          s.MatchStatus,
          ToDto(s.Arena),
          ToDto(s.Player1),
          ToDto(s.Player2),
          s.Projectiles.Select(p => new ProjectileSnapshotDto(
              p.Id,
              p.OwnerId,
              ToDto(p.Position),
              ToDto(p.Velocity),
              ToDto(p.WorldHitbox))).ToArray(),
          s.Events.Select(ToDto).ToArray(),
          s.ActiveDecisionWindow is not null ? ToDto(s.ActiveDecisionWindow) : null,
          ToDto(s.Outcome));

      public static FrameSnapshot ToDomain(FrameSnapshotDto d, IActionCatalog catalog)
      {
         Required(d, nameof(FrameSnapshotDto));
         return new()
         {
            FrameIndex = d.FrameIndex,
            TurnIndex = d.TurnIndex,
            RemainingMatchFrames = d.RemainingMatchFrames,
            MatchStatus = Defined(d.MatchStatus, nameof(FrameSnapshotDto.MatchStatus)),
            Arena = ToDomain(d.Arena),
            Player1 = ToDomain(d.Player1),
            Player2 = ToDomain(d.Player2),
            Projectiles = MapAll(d.Projectiles, nameof(FrameSnapshotDto.Projectiles), p => new ProjectileSnapshot(
                p.Id,
                Defined(p.OwnerId, nameof(ProjectileSnapshotDto.OwnerId)),
                ToDomain(p.Position),
                ToDomain(p.Velocity),
                ToDomain(p.WorldHitbox))),
            Events = MapAll(d.Events, nameof(FrameSnapshotDto.Events), ToDomain),
            ActiveDecisionWindow = d.ActiveDecisionWindow is not null ? ToDomain(d.ActiveDecisionWindow, catalog) : null,
            Outcome = ToDomain(d.Outcome)
         };
      }
   }
}