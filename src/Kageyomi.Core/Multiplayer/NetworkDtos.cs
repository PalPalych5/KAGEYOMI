using System;
using System.Collections.Generic;
using System.IO;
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
       FrameSnapshot InitialSnapshot);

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
       DecisionWindow ResolvedWindow,
       IReadOnlyList<PlayerChoiceDto> AppliedChoices,
       IReadOnlyList<FrameSnapshot> FrameSnapshots,
       IReadOnlyList<CombatEvent> CombatEvents,
       GameStateDto ResultState,
       SimulationStopReason StopReason,
       MatchOutcome Outcome);

   internal sealed record RematchStartedPayload(
       GameStateDto InitialState,
       FrameSnapshot InitialSnapshot);

   internal sealed record DisconnectPayload(string Reason);

   // Явная wire-граница для изменяемых внутренних классов симуляции (GameState, FighterState, ProjectileState, ComboState)
   // и команд выбора (DecisionChoiceDto / PlayerChoiceDto).
   // Неизменяемые value-records и публичные снимки (IntVector2, IntRect, ArenaState, MatchOutcome,
   // FighterSnapshot, ProjectileSnapshot, CombatEvent, AvailableChoice, PlayerDecisionPrompt,
   // DecisionWindow, FrameSnapshot) сериализуются напрямую со строгими настройками TcpMessageFramer.
   internal sealed record ComboStateDto(int HitCount, int DamageScalingMilli);

   internal sealed record ProjectileStateDto(
       int Id,
       PlayerId OwnerId,
       IntVector2 Position,
       IntVector2 Velocity,
       int Damage,
       int HitstunFrames,
       int BlockstunFrames,
       IntVector2 Knockback,
       IntRect LocalHitbox,
       bool HasHit,
       int RemainingLifetimeFrames);

   internal sealed record FighterStateDto(
       PlayerId Id,
       IntVector2 Position,
       IntVector2 Velocity,
       IntVector2 FrameDisplacement,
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
       ArenaState Arena,
       FighterStateDto Player1,
       FighterStateDto Player2,
       IReadOnlyList<ProjectileStateDto> Projectiles,
       DecisionWindow? PendingDecisionWindow,
       MatchOutcome Outcome);

   internal sealed record DecisionChoiceDto(
       ChoiceKind Kind,
       string? ActionId = null,
       MoveDirection Direction = MoveDirection.Neutral,
       MoveIntensity Intensity = MoveIntensity.Medium,
       bool ArmFreeCancel = false,
       DIDirection DIDirection = DIDirection.Neutral);

   internal sealed record PlayerChoiceDto(PlayerId PlayerId, DecisionChoiceDto Choice);

   /// <summary>
   /// Маппер границы доверия для изменяемых моделей симуляции и команд выбора.
   /// Неизменяемые снимки и окна решений проверяются напрямую при десериализации в <see cref="TcpMessageFramer"/>.
   /// </summary>
   internal static class NetworkMapper
   {
      internal static T Required<T>(T? value, string field) where T : class =>
         value ?? throw new InvalidDataException($"Сетевое сообщение не содержит обязательное поле {field}.");

      internal static TEnum Defined<TEnum>(TEnum value, string field) where TEnum : struct, Enum =>
         Enum.IsDefined(value)
            ? value
            : throw new InvalidDataException($"Сетевое сообщение содержит недопустимое значение {field}: {value}.");

      private static TEnum[] DefinedAll<TEnum>(IReadOnlyList<TEnum>? values, string field) where TEnum : struct, Enum
      {
         var source = Required(values, field);
         var result = new TEnum[source.Count];
         for (int i = 0; i < result.Length; i++)
            result[i] = Defined(source[i], field);
         return result;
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
            throw new InvalidDataException(error ?? "Некорректная сетевая команда.");

         return new PlayerChoice(Defined(dto.PlayerId, nameof(PlayerChoiceDto.PlayerId)), choice);
      }

      public static FighterStateDto ToDto(FighterState f) => new(
          f.Id,
          f.Position,
          f.Velocity,
          f.FrameDisplacement,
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
            Position = d.Position,
            Velocity = d.Velocity,
            FrameDisplacement = d.FrameDisplacement,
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
          s.Arena,
          ToDto(s.Player1),
          ToDto(s.Player2),
          s.Projectiles.Select(p => new ProjectileStateDto(
              p.Id,
              p.OwnerId,
              p.Position,
              p.Velocity,
              p.Damage,
              p.HitstunFrames,
              p.BlockstunFrames,
              p.Knockback,
              p.LocalHitbox,
              p.HasHit,
              p.RemainingLifetimeFrames)).ToArray(),
          s.PendingDecisionWindow,
          s.Outcome);

      public static GameState ToDomain(GameStateDto d)
      {
         Required(d, nameof(GameStateDto));
         var projectiles = Required(d.Projectiles, nameof(GameStateDto.Projectiles));
         var mappedProjectiles = new List<ProjectileState>(projectiles.Count);
         for (int i = 0; i < projectiles.Count; i++)
         {
            var p = Required(projectiles[i], $"{nameof(GameStateDto.Projectiles)}[{i}]");
            mappedProjectiles.Add(new ProjectileState
            {
               Id = p.Id,
               OwnerId = Defined(p.OwnerId, nameof(ProjectileStateDto.OwnerId)),
               Position = p.Position,
               Velocity = p.Velocity,
               Damage = p.Damage,
               HitstunFrames = p.HitstunFrames,
               BlockstunFrames = p.BlockstunFrames,
               Knockback = p.Knockback,
               LocalHitbox = p.LocalHitbox,
               HasHit = p.HasHit,
               RemainingLifetimeFrames = p.RemainingLifetimeFrames
            });
         }

         return new()
         {
            FrameIndex = d.FrameIndex,
            TurnIndex = d.TurnIndex,
            RemainingMatchFrames = d.RemainingMatchFrames,
            NextProjectileId = d.NextProjectileId,
            MatchStatus = Defined(d.MatchStatus, nameof(GameStateDto.MatchStatus)),
            Arena = Required(d.Arena, nameof(GameStateDto.Arena)),
            Player1 = ToDomain(d.Player1),
            Player2 = ToDomain(d.Player2),
            Projectiles = mappedProjectiles,
            PendingDecisionWindow = d.PendingDecisionWindow,
            Outcome = Required(d.Outcome, nameof(GameStateDto.Outcome))
         };
      }
   }
}
