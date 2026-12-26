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

   internal static class NetworkMapper
   {
      public static IntVector2Dto ToDto(IntVector2 v) => new(v.X, v.Y);
      public static IntVector2 ToDomain(IntVector2Dto d) => new(d.X, d.Y);

      public static IntRectDto ToDto(IntRect r) => new(r.X, r.Y, r.Width, r.Height);
      public static IntRect ToDomain(IntRectDto d) => new(d.X, d.Y, d.Width, d.Height);

      public static ArenaStateDto ToDto(ArenaState a) => new(a.FloorY, a.LeftBound, a.RightBound);
      public static ArenaState ToDomain(ArenaStateDto d) => new(d.FloorY, d.LeftBound, d.RightBound);

      public static MatchOutcomeDto ToDto(MatchOutcome o) => new(o.Type, o.Winner, o.Reason);
      public static MatchOutcome ToDomain(MatchOutcomeDto d) => new(d.Type, d.Winner, d.Reason);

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
         if (!TryToDomain(dto.Choice, out var choice, out var error) || choice is null)
            throw new InvalidOperationException(error ?? "Некорректная сетевая команда.");

         return new PlayerChoice(dto.PlayerId, choice);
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

      public static AvailableChoice ToDomain(AvailableChoiceDto d, IActionCatalog catalog) => new()
      {
         Kind = d.Kind,
         Action = d.ActionId is not null ? catalog.GetById(d.ActionId) : null,
         DisplayName = d.DisplayName,
         Description = d.Description,
         IsAvailable = d.IsAvailable,
         UnavailableReason = d.UnavailableReason,
         UnavailableMessage = d.UnavailableMessage,
         AllowedDirections = d.AllowedDirections,
         AllowedIntensities = d.AllowedIntensities,
         AllowedDIDirections = d.AllowedDIDirections,
         CanArmFreeCancel = d.CanArmFreeCancel
      };

      public static DecisionWindowDto ToDto(DecisionWindow w) => new(
          w.TurnIndex,
          w.FrameIndex,
          w.Prompts.Select(p => new PlayerDecisionPromptDto(
              p.PlayerId,
              p.Reasons.ToArray(),
              p.AvailableChoices.Select(ToDto).ToArray())).ToArray());

      public static DecisionWindow ToDomain(DecisionWindowDto d, IActionCatalog catalog)
      {
         if (d is null || d.Prompts is null)
            throw new System.IO.InvalidDataException("Получено некорректное окно решений DecisionWindowDto.");

         return new(
             d.TurnIndex,
             d.FrameIndex,
             d.Prompts.Select(p =>
             {
                if (p is null || p.Reasons is null || p.AvailableChoices is null)
                   throw new System.IO.InvalidDataException("Получено некорректное описание игрока в DecisionWindowDto.");
                return new PlayerDecisionPrompt(
                    p.PlayerId,
                    p.Reasons,
                    p.AvailableChoices.Select(c => ToDomain(c, catalog)).ToArray());
             }).ToArray());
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

      public static CombatEvent ToDomain(CombatEventDto d) => new()
      {
         FrameIndex = d.FrameIndex,
         Type = d.Type,
         ActorId = d.ActorId,
         TargetId = d.TargetId,
         ActionId = d.ActionId,
         Position = d.Position is { } pos ? ToDomain(pos) : null,
         DamageDealt = d.DamageDealt,
         Message = d.Message
      };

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

      public static FighterState ToDomain(FighterStateDto d) => new()
      {
         Id = d.Id,
         Position = ToDomain(d.Position),
         Velocity = ToDomain(d.Velocity),
         FrameDisplacement = ToDomain(d.FrameDisplacement),
         Facing = d.Facing,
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
         MovePhase = d.MovePhase,
         CurrentMoveDirection = d.CurrentMoveDirection,
         CurrentMoveIntensity = d.CurrentMoveIntensity,
         IsFreeCancelArmed = d.IsFreeCancelArmed,
         FreeCancelOfferedInCurrentWindow = d.FreeCancelOfferedInCurrentWindow,
         StateFrame = d.StateFrame,
         HitstunFrames = d.HitstunFrames,
         BlockstunFrames = d.BlockstunFrames,
         KnockdownFrames = d.KnockdownFrames,
         IsKnockedDown = d.IsKnockedDown,
         InvulnerabilityFrames = d.InvulnerabilityFrames,
         BlockStartedFrame = d.BlockStartedFrame,
         DISelection = d.DISelection,
         AppliedDIDuringCurrentStun = d.AppliedDIDuringCurrentStun,
         CumulativeDIHorizontalApplied = d.CumulativeDIHorizontalApplied,
         HasPendingHitReaction = d.HasPendingHitReaction,
         HasPendingHitCancel = d.HasPendingHitCancel,
         Combo = new ComboState { HitCount = d.Combo.HitCount, DamageScalingMilli = d.Combo.DamageScalingMilli },
         AttackHitRegistry = new HashSet<PlayerId>(d.AttackHitRegistry)
      };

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
         if (d is null || d.Arena is null || d.Player1 is null || d.Player2 is null || d.Projectiles is null || d.Outcome is null)
            throw new System.IO.InvalidDataException("Получен некорректный GameStateDto с отсутствующими полями.");

         return new()
         {
            FrameIndex = d.FrameIndex,
            TurnIndex = d.TurnIndex,
            RemainingMatchFrames = d.RemainingMatchFrames,
            NextProjectileId = d.NextProjectileId,
            MatchStatus = d.MatchStatus,
            Arena = ToDomain(d.Arena),
            Player1 = ToDomain(d.Player1),
            Player2 = ToDomain(d.Player2),
            Projectiles = d.Projectiles.Select(p =>
            {
               if (p is null || p.Position is null || p.Velocity is null || p.Knockback is null || p.LocalHitbox is null)
                  throw new System.IO.InvalidDataException("Получен некорректный ProjectileStateDto.");
               return new ProjectileState
               {
                  Id = p.Id,
                  OwnerId = p.OwnerId,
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
         if (d is null || d.Position is null || d.Velocity is null || d.FrameDisplacement is null || d.WorldHurtboxes is null || d.WorldHitboxes is null)
            throw new System.IO.InvalidDataException("Получен некорректный FighterSnapshotDto.");

         return new()
         {
            Id = d.Id,
            Position = ToDomain(d.Position),
            Velocity = ToDomain(d.Velocity),
            FrameDisplacement = ToDomain(d.FrameDisplacement),
            Facing = d.Facing,
            Grounded = d.Grounded,
            Health = d.Health,
            MaxHealth = d.MaxHealth,
            SuperMeter = d.SuperMeter,
            BurstMeter = d.BurstMeter,
            BurstAvailable = d.BurstAvailable,
            FreeCancelCharges = d.FreeCancelCharges,
            AirOptionsRemaining = d.AirOptionsRemaining,
            AnimationState = d.AnimationState,
            StateFrame = d.StateFrame,
            CurrentActionId = d.CurrentActionId,
            MoveFrame = d.MoveFrame,
            MovePhase = d.MovePhase,
            HitstunFrames = d.HitstunFrames,
            BlockstunFrames = d.BlockstunFrames,
            KnockdownFrames = d.KnockdownFrames,
            IsKnockedDown = d.IsKnockedDown,
            InvulnerabilityFrames = d.InvulnerabilityFrames,
            DISelection = d.DISelection,
            ComboHitCount = d.ComboHitCount,
            WorldHurtboxes = d.WorldHurtboxes.Select(ToDomain).ToArray(),
            WorldHitboxes = d.WorldHitboxes.Select(ToDomain).ToArray()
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
         if (d is null || d.Arena is null || d.Player1 is null || d.Player2 is null || d.Projectiles is null || d.Events is null || d.Outcome is null)
            throw new System.IO.InvalidDataException("Получен некорректный FrameSnapshotDto.");

         return new()
         {
            FrameIndex = d.FrameIndex,
            TurnIndex = d.TurnIndex,
            RemainingMatchFrames = d.RemainingMatchFrames,
            MatchStatus = d.MatchStatus,
            Arena = ToDomain(d.Arena),
            Player1 = ToDomain(d.Player1),
            Player2 = ToDomain(d.Player2),
            Projectiles = d.Projectiles.Select(p =>
            {
               if (p is null || p.Position is null || p.Velocity is null || p.WorldHitbox is null)
                  throw new System.IO.InvalidDataException("Получен некорректный ProjectileSnapshotDto.");
               return new ProjectileSnapshot(
                   p.Id,
                   p.OwnerId,
                   ToDomain(p.Position),
                   ToDomain(p.Velocity),
                   ToDomain(p.WorldHitbox));
            }).ToArray(),
            Events = d.Events.Select(ToDomain).ToArray(),
            ActiveDecisionWindow = d.ActiveDecisionWindow is not null ? ToDomain(d.ActiveDecisionWindow, catalog) : null,
            Outcome = ToDomain(d.Outcome)
         };
      }
   }
}