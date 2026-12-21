using System;
using System.Collections.Generic;
using System.Linq;

namespace Kageyomi.Core
{
   public sealed class SimulationEngine : IGameSimulator
   {
      private const bool FreeCancelEnabled = true;

      private static readonly HashSet<string> ImplementedActionIds =
          new(StringComparer.Ordinal)
          {
             "step", "wait", "dash", "jump", "air_dash",
             "dodge", "getup", "tech_roll",
             "quick_strike", "heavy_strike", "sweep", "uppercut", "air_strike", "grab",
             "energy_wave",
             "high_block", "low_block", "air_block"
          };

      private static readonly IReadOnlyList<DIDirection> AllDIDirections =
          Enum.GetValues<DIDirection>();

      private readonly IActionCatalog _catalog;
      private readonly int _maxFramesPerTurn;

      public SimulationEngine(
          IActionCatalog? catalog = null,
          int maxFramesPerTurn = SimulationConstants.DefaultMaxTurnSimulationFrames)
      {
         if (maxFramesPerTurn <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxFramesPerTurn), "Лимит кадров на ход должен быть положительным.");

         _catalog = catalog ?? new DefaultActionCatalog();
         _maxFramesPerTurn = maxFramesPerTurn;
      }

      public GameState CreateInitialState(int timeLimitFrames = SimulationConstants.DefaultMatchTimeLimitFrames)
      {
         if (timeLimitFrames <= 0)
            throw new ArgumentOutOfRangeException(nameof(timeLimitFrames), "Длительность матча должна быть положительной.");

         var state = new GameState
         {
            FrameIndex = 0,
            TurnIndex = 1,
            RemainingMatchFrames = timeLimitFrames,
            MatchStatus = MatchStatus.Planning,
            Arena = ArenaState.Default,
            Player1 = new FighterState
            {
               Id = PlayerId.Player1,
               Position = new IntVector2(-SimulationConstants.DefaultSpawnOffsetX, SimulationConstants.DefaultArenaFloorY),
               Facing = FacingDirection.Right,
               Grounded = true
            },
            Player2 = new FighterState
            {
               Id = PlayerId.Player2,
               Position = new IntVector2(SimulationConstants.DefaultSpawnOffsetX, SimulationConstants.DefaultArenaFloorY),
               Facing = FacingDirection.Left,
               Grounded = true
            }
         };

         state.PendingDecisionWindow = new DecisionWindow(
             state.TurnIndex,
             state.FrameIndex,
             new[]
             {
                    new PlayerDecisionPrompt(
                        PlayerId.Player1,
                        new[] { DecisionReason.Ready },
                        GetAvailableChoices(state, PlayerId.Player1)),
                    new PlayerDecisionPrompt(
                        PlayerId.Player2,
                        new[] { DecisionReason.Ready },
                        GetAvailableChoices(state, PlayerId.Player2))
             });

         return state;
      }

      public FrameSnapshot CreateSnapshot(GameState state, IReadOnlyList<CombatEvent>? events = null) =>
          SnapshotMapper.CreateSnapshot(state, _catalog, events);

      public IReadOnlyList<AvailableChoice> GetAvailableChoices(GameState state, PlayerId playerId)
      {
         ArgumentNullException.ThrowIfNull(state);

         if (state.MatchStatus == MatchStatus.Finished)
            return Array.Empty<AvailableChoice>();

         var fighter = state.GetFighter(playerId);
         var choices = new List<AvailableChoice>();

         if (fighter.CurrentMoveId is not null)
         {
            var currentAction = _catalog.GetById(fighter.CurrentMoveId);
            var existingReasons = state.PendingDecisionWindow?.GetPrompt(playerId)?.Reasons;
            bool isHitCancelWindow =
                fighter.HasPendingHitCancel ||
                (existingReasons?.Contains(DecisionReason.HitCancelOpportunity) == true);
            bool isFreeCancelWindow =
                existingReasons?.Contains(DecisionReason.FreeCancelOpportunity) == true ||
                (currentAction is not null && CanOfferFreeCancelInWindow(state, fighter, currentAction));

            choices.Add(new AvailableChoice
            {
               Kind = ChoiceKind.Continue,
               DisplayName = "Hold (продолжить)",
               Description = "Продолжить выполнение текущего действия.",
               IsAvailable = true
            });

            if (isHitCancelWindow && currentAction is not null)
            {
               AddHitCancelChoices(fighter, currentAction, choices);
            }
            else if (currentAction is not null && currentAction.CancelRules.AllowFreeCancel)
            {
               AddFreeCancelChoices(fighter, isFreeCancelWindow, choices);
            }

            return ImmutableHelpers.Freeze(choices);
         }

         if (fighter.HitstunFrames > 0 || fighter.IsKnockedDown)
         {
            if (fighter.HitstunFrames > 0 || (fighter.IsKnockedDown && fighter.KnockdownFrames > 0))
            {
               choices.Add(new AvailableChoice
               {
                  Kind = ChoiceKind.ReactWithDI,
                  DisplayName = "DI (направление отбрасывания)",
                  Description = "Скорректировать траекторию отбрасывания.",
                  IsAvailable = true,
                  AllowedDIDirections = AllDIDirections
               });
            }

            bool canBurst = fighter.BurstAvailable;
            choices.Add(new AvailableChoice
            {
               Kind = ChoiceKind.Burst,
               DisplayName = "Burst",
               Description = "Потратить полную шкалу Burst для разрыва серии атак.",
               IsAvailable = canBurst,
               UnavailableReason = canBurst ? UnavailableReason.None : UnavailableReason.InsufficientBurst,
               UnavailableMessage = canBurst ? null : "Шкала Burst не заполнена (требуется 100%)."
            });

            if (fighter.IsKnockedDown)
            {
               foreach (var action in _catalog.GetAll().Where(a => a.AllowedStates.HasFlag(AllowedFighterState.Knockdown)))
               {
                  choices.Add(BuildActionChoice(ChoiceKind.StartMove, fighter, action));
               }
            }

            bool isWakeupWindow = fighter.IsReadyForWakeup;
            choices.Add(new AvailableChoice
            {
               Kind = ChoiceKind.Continue,
               DisplayName = "Продолжить",
               Description = "Сохранить текущее направление DI и продолжить восстановление.",
               IsAvailable = !isWakeupWindow,
               UnavailableReason = isWakeupWindow ? UnavailableReason.InKnockdown : UnavailableReason.None,
               UnavailableMessage = isWakeupWindow
                   ? "Во время подъёма необходимо выбрать Getup или Tech Roll."
                   : null
            });

            return ImmutableHelpers.Freeze(choices);
         }

         foreach (var action in _catalog.GetAll())
         {
            if (action.AllowedStates == AllowedFighterState.Knockdown)
               continue;

            choices.Add(BuildActionChoice(ChoiceKind.StartMove, fighter, action));
         }

         return ImmutableHelpers.Freeze(choices);
      }

      public ValidationResult ValidateChoice(GameState state, PlayerId playerId, DecisionChoice choice)
      {
         ArgumentNullException.ThrowIfNull(state);
         ArgumentNullException.ThrowIfNull(choice);

         if (state.MatchStatus == MatchStatus.Finished ||
             state.Player1.Health <= 0 ||
             state.Player2.Health <= 0)
            return ValidationResult.Fail(UnavailableReason.MatchFinished, "Матч уже завершён.");

         if (state.PendingDecisionWindow is null)
            return ValidationResult.Fail(UnavailableReason.NotInDecisionWindow, "Активное окно принятия решений отсутствует.");

         var prompt = state.PendingDecisionWindow.GetPrompt(playerId);
         if (prompt is null)
            return ValidationResult.Fail(UnavailableReason.NotInDecisionWindow, "У игрока нет права выбора в текущем окне.");

         var fighter = state.GetFighter(playerId);
         var available = prompt.AvailableChoices;

         return choice switch
         {
            DecisionChoice.StartMoveChoice start => ValidateActionChoice(
                fighter, available, ChoiceKind.StartMove, start.ActionId, start.Direction, start.Intensity, start.ArmFreeCancel),

            DecisionChoice.FreeCancelChoice cancel => ValidateActionChoice(
                fighter, available, ChoiceKind.FreeCancel, cancel.NextActionId, cancel.Direction, cancel.Intensity, cancel.ArmFreeCancel),

            DecisionChoice.ContinueChoice => ValidateSimpleChoice(
                available, ChoiceKind.Continue, "Продолжение сейчас недоступно."),

            DecisionChoice.ReactWithDIChoice di => ValidateDIChoice(available, di.Direction),

            DecisionChoice.BurstChoice => ValidateSimpleChoice(
                available, ChoiceKind.Burst, "Burst сейчас недоступен."),

            _ => ValidationResult.Fail(UnavailableReason.InvalidParameters, "Неизвестный тип решения.")
         };
      }

      public SimulationResult ApplyChoicesAndSimulate(GameState state, IReadOnlyList<PlayerChoice> choices)
      {
         ArgumentNullException.ThrowIfNull(state);
         ArgumentNullException.ThrowIfNull(choices);

         if (state.MatchStatus == MatchStatus.Finished ||
             state.RemainingMatchFrames <= 0 ||
             state.Player1.Health <= 0 ||
             state.Player2.Health <= 0)
            throw new InvalidOperationException("Матч уже завершён.");

         var window = state.PendingDecisionWindow
             ?? throw new InvalidOperationException("В текущем состоянии отсутствует активное окно принятия решений.");

         var validatedChoices = ValidateSubmittedChoices(state, window, choices);

         var nextState = state.Clone();
         nextState.PendingDecisionWindow = null;
         nextState.MatchStatus = MatchStatus.Simulating;

         var initialEvents = new List<CombatEvent>();
         ApplyChoicesSimultaneously(nextState, validatedChoices, initialEvents);

         return SimulateFrames(
             nextState,
             _maxFramesPerTurn,
             stopAtNextDecision: true,
             openContinuationWindowOnLimit: true,
             initialEvents: initialEvents);
      }

      public PredictionResult Predict(PredictionRequest request)
      {
         ArgumentNullException.ThrowIfNull(request);

         if (request.FrameLimit <= 0)
            throw new ArgumentOutOfRangeException(nameof(request), "Лимит кадров прогноза должен быть положительным.");

         if (request.BaseState.MatchStatus == MatchStatus.Finished ||
             request.BaseState.RemainingMatchFrames <= 0 ||
             request.BaseState.Player1.Health <= 0 ||
             request.BaseState.Player2.Health <= 0)
            throw new InvalidOperationException("Нельзя построить прогноз для завершённого матча.");

         var window = request.BaseState.PendingDecisionWindow
             ?? throw new InvalidOperationException("В базовом состоянии отсутствует активное окно принятия решений.");

         var workingState = request.BaseState.Clone();

         int p1HealthBefore = workingState.Player1.Health;
         int p1SuperBefore = workingState.Player1.SuperMeter;
         int p1BurstBefore = workingState.Player1.BurstMeter;
         int p1ChargesBefore = workingState.Player1.FreeCancelCharges;

         int p2HealthBefore = workingState.Player2.Health;
         int p2SuperBefore = workingState.Player2.SuperMeter;
         int p2BurstBefore = workingState.Player2.BurstMeter;
         int p2ChargesBefore = workingState.Player2.FreeCancelCharges;

         var validatedChoices = ValidateSubmittedChoices(workingState, window, request.HypotheticalChoices);

         workingState.PendingDecisionWindow = null;
         workingState.MatchStatus = MatchStatus.Simulating;

         var initialEvents = new List<CombatEvent>();
         ApplyChoicesSimultaneously(workingState, validatedChoices, initialEvents);

         var simResult = SimulateFrames(
             workingState,
             request.FrameLimit,
             stopAtNextDecision: request.StopAtNextDecision,
             openContinuationWindowOnLimit: false,
             initialEvents: initialEvents);

         var resourceDeltas = new[]
         {
                new ResourceDelta(
                    PlayerId.Player1,
                    simResult.State.Player1.Health - p1HealthBefore,
                    simResult.State.Player1.SuperMeter - p1SuperBefore,
                    simResult.State.Player1.BurstMeter - p1BurstBefore,
                    simResult.State.Player1.FreeCancelCharges - p1ChargesBefore),
                new ResourceDelta(
                    PlayerId.Player2,
                    simResult.State.Player2.Health - p2HealthBefore,
                    simResult.State.Player2.SuperMeter - p2SuperBefore,
                    simResult.State.Player2.BurstMeter - p2BurstBefore,
                    simResult.State.Player2.FreeCancelCharges - p2ChargesBefore)
            };

         bool truncated = request.StopAtNextDecision &&
             simResult.StopReason == SimulationStopReason.FrameLimitReached;

         return new PredictionResult
         {
            FrameSnapshots = simResult.FrameSnapshots,
            CombatEvents = simResult.CombatEvents,
            FinalState = simResult.State,
            EndpointDecisionWindow = simResult.NextDecisionWindow,
            ResourceDeltas = resourceDeltas,
            FrameAdvantageP1 = ComputeFrameAdvantageP1(simResult.State),
            Truncated = truncated
         };
      }

      private Dictionary<PlayerId, DecisionChoice> ValidateSubmittedChoices(
          GameState state,
          DecisionWindow window,
          IReadOnlyList<PlayerChoice> choices)
      {
         var result = new Dictionary<PlayerId, DecisionChoice>();

         foreach (var entry in choices)
         {
            if (entry is null || entry.Choice is null)
               throw new ArgumentException("Обнаружено пустое решение игрока.", nameof(choices));

            if (!window.RequiresPlayer(entry.PlayerId))
               throw new InvalidOperationException($"Игрок {entry.PlayerId} не участвует в текущем окне решений.");

            if (!result.TryAdd(entry.PlayerId, entry.Choice))
               throw new ArgumentException($"Для игрока {entry.PlayerId} передано более одного решения.", nameof(choices));
         }

         foreach (var prompt in window.Prompts)
         {
            if (!result.TryGetValue(prompt.PlayerId, out var choice))
               throw new ArgumentException($"Отсутствует решение игрока {prompt.PlayerId}.", nameof(choices));

            var validation = ValidateChoice(state, prompt.PlayerId, choice);
            if (!validation.IsValid)
               throw new InvalidOperationException($"Недопустимая команда для {prompt.PlayerId}: {validation.ErrorMessage}");
         }

         return result;
      }

      private void ApplyChoicesSimultaneously(
          GameState state,
          IReadOnlyDictionary<PlayerId, DecisionChoice> choicesByPlayer,
          List<CombatEvent> initialEvents)
      {
         if (choicesByPlayer.TryGetValue(PlayerId.Player1, out var p1Choice))
            ApplySingleChoice(state, state.Player1, p1Choice, state.FrameIndex, initialEvents);

         if (choicesByPlayer.TryGetValue(PlayerId.Player2, out var p2Choice))
            ApplySingleChoice(state, state.Player2, p2Choice, state.FrameIndex, initialEvents);
      }

      private SimulationResult SimulateFrames(
          GameState state,
          int maxFrames,
          bool stopAtNextDecision,
          bool openContinuationWindowOnLimit,
          IReadOnlyList<CombatEvent>? initialEvents = null)
      {
         var snapshots = new List<FrameSnapshot>();
         var allEvents = new List<CombatEvent>();

         for (int step = 0; step < maxFrames; step++)
         {
            state.FrameIndex++;
            if (state.RemainingMatchFrames > 0)
               state.RemainingMatchFrames--;

            var frameEvents = new List<CombatEvent>();
            if (step == 0 && initialEvents is { Count: > 0 })
               frameEvents.AddRange(initialEvents);

            // 0. Фиксируем состояние анимации и флаг вынужденного состояния ДО шага физики
            var p1PrevAnim = GetCurrentAnimationState(state.Player1, state.Outcome);
            var p2PrevAnim = GetCurrentAnimationState(state.Player2, state.Outcome);
            bool p1WasForced = IsInForcedState(state.Player1);
            bool p2WasForced = IsInForcedState(state.Player2);

            // 1. Расчёт скоростей текущего кадра и воздушного DI
            UpdateFighterMotionIntent(state.Player1);
            UpdateFighterMotionIntent(state.Player2);
            ApplyAirborneDIPerFrame(state.Player1);
            ApplyAirborneDIPerFrame(state.Player2);

            // 2. Перемещение бойцов и снарядов, спавн новых снарядов на активном кадре Energy Wave
            ArenaPhysics.StepMovementAndCollisions(state);
            MoveProjectiles(state);
            SpawnProjectilesIfReady(state, frameEvents);

            // 3. Одновременное разрешение боевых столкновений бойцов и снарядов
            var combatSummary = CombatResolver.ResolveFrame(state, _catalog, frameEvents);

            // 4. Удаление снарядов, истёкших по времени или вышедших за границы арены (после проверки столкновений)
            ExpireProjectiles(state, frameEvents);

            // 5. Продвижение счётчиков кадров, сброс комбо и обновление Facing
            AdvanceFighterFrame(state.Player1, state.Outcome, p1PrevAnim, combatSummary.Player1StruckThisFrame);
            AdvanceFighterFrame(state.Player2, state.Outcome, p2PrevAnim, combatSummary.Player2StruckThisFrame);
            ArenaPhysics.UpdateFacingDirections(state);

            if (p1WasForced && !IsInForcedState(state.Player1))
               state.Player2.Combo.Reset();
            if (p2WasForced && !IsInForcedState(state.Player2))
               state.Player1.Combo.Reset();

            if (state.FrameIndex % SimulationConstants.BurstPassiveIntervalFrames == 0)
            {
               RestorePassiveBurst(state.Player1);
               RestorePassiveBurst(state.Player2);
            }

            // 6. Проверка нокаута / двойного нокаута (приоритет над таймаутом)
            if (TryResolveKnockoutOrDraw(state, frameEvents))
            {
               allEvents.AddRange(frameEvents);
               snapshots.Add(CreateSnapshot(state, frameEvents));

               return new SimulationResult
               {
                  State = state,
                  FrameSnapshots = snapshots,
                  CombatEvents = allEvents,
                  NextDecisionWindow = null,
                  StopReason = SimulationStopReason.MatchFinished,
                  Outcome = state.Outcome
               };
            }

            // 7. Проверка завершения матча по времени
            if (state.RemainingMatchFrames <= 0)
            {
               ResolveTimeout(state, frameEvents);
               allEvents.AddRange(frameEvents);
               snapshots.Add(CreateSnapshot(state, frameEvents));

               return new SimulationResult
               {
                  State = state,
                  FrameSnapshots = snapshots,
                  CombatEvents = allEvents,
                  NextDecisionWindow = null,
                  StopReason = SimulationStopReason.MatchFinished,
                  Outcome = state.Outcome
               };
            }

            // 8. Проверка открытия нового окна решений
            if (stopAtNextDecision)
            {
               var nextWindow = TryBuildNextDecisionWindow(state);
               if (nextWindow is not null)
               {
                  state.TurnIndex++;
                  nextWindow = nextWindow with { TurnIndex = state.TurnIndex };
                  state.PendingDecisionWindow = nextWindow;
                  state.MatchStatus = MatchStatus.Planning;

                  allEvents.AddRange(frameEvents);
                  snapshots.Add(CreateSnapshot(state, frameEvents));

                  return new SimulationResult
                  {
                     State = state,
                     FrameSnapshots = snapshots,
                     CombatEvents = allEvents,
                     NextDecisionWindow = nextWindow,
                     StopReason = SimulationStopReason.NextDecisionWindow,
                     Outcome = state.Outcome
                  };
               }
            }

            // 9. Достигнут лимит кадров на шаг симуляции
            bool isLastStep = step == maxFrames - 1;
            if (isLastStep)
            {
               if (openContinuationWindowOnLimit)
               {
                  state.TurnIndex++;
                  var continuationWindow = BuildContinuationDecisionWindow(state);
                  state.PendingDecisionWindow = continuationWindow;
                  state.MatchStatus = MatchStatus.Planning;

                  allEvents.AddRange(frameEvents);
                  snapshots.Add(CreateSnapshot(state, frameEvents));

                  return new SimulationResult
                  {
                     State = state,
                     FrameSnapshots = snapshots,
                     CombatEvents = allEvents,
                     NextDecisionWindow = continuationWindow,
                     StopReason = SimulationStopReason.FrameLimitReached,
                     Outcome = state.Outcome
                  };
               }

               if (!stopAtNextDecision)
               {
                  var endWindow = TryBuildNextDecisionWindow(state);
                  if (endWindow is not null)
                  {
                     state.TurnIndex++;
                     endWindow = endWindow with { TurnIndex = state.TurnIndex };
                     state.PendingDecisionWindow = endWindow;
                     state.MatchStatus = MatchStatus.Planning;
                  }
                  else
                  {
                     state.PendingDecisionWindow = null;
                     state.MatchStatus = MatchStatus.Simulating;
                  }

                  allEvents.AddRange(frameEvents);
                  snapshots.Add(CreateSnapshot(state, frameEvents));

                  return new SimulationResult
                  {
                     State = state,
                     FrameSnapshots = snapshots,
                     CombatEvents = allEvents,
                     NextDecisionWindow = endWindow,
                     StopReason = SimulationStopReason.FrameLimitReached,
                     Outcome = state.Outcome
                  };
               }
            }

            // Однокадровые окна реакций и отмен относятся только к кадру, на котором возникли
            if (!stopAtNextDecision)
            {
               state.Player1.HasPendingHitReaction = false;
               state.Player1.HasPendingHitCancel = false;
               state.Player2.HasPendingHitReaction = false;
               state.Player2.HasPendingHitCancel = false;
            }

            allEvents.AddRange(frameEvents);
            snapshots.Add(CreateSnapshot(state, frameEvents));
         }

         state.PendingDecisionWindow = null;
         state.MatchStatus = MatchStatus.Simulating;

         return new SimulationResult
         {
            State = state,
            FrameSnapshots = snapshots,
            CombatEvents = allEvents,
            NextDecisionWindow = null,
            StopReason = SimulationStopReason.FrameLimitReached,
            Outcome = state.Outcome
         };
      }

      private static void MoveProjectiles(GameState state)
      {
         for (int i = 0; i < state.Projectiles.Count; i++)
         {
            var p = state.Projectiles[i];
            p.Position += p.Velocity;
            p.RemainingLifetimeFrames--;
         }
      }

      private static void ExpireProjectiles(GameState state, List<CombatEvent> frameEvents)
      {
         for (int i = state.Projectiles.Count - 1; i >= 0; i--)
         {
            var p = state.Projectiles[i];
            bool outOfBounds = p.Position.X < state.Arena.LeftBound || p.Position.X > state.Arena.RightBound;
            if (outOfBounds || p.RemainingLifetimeFrames <= 0)
            {
               frameEvents.Add(new CombatEvent
               {
                  FrameIndex = state.FrameIndex,
                  Type = CombatEventType.ProjectileExpired,
                  ActorId = p.OwnerId,
                  ActionId = "energy_wave",
                  Position = p.Position,
                  Message = "Снаряд Energy Wave исчез."
               });
               state.Projectiles.RemoveAt(i);
            }
         }
      }

      private void SpawnProjectilesIfReady(GameState state, List<CombatEvent> frameEvents)
      {
         TrySpawnFighterProjectile(state, state.Player1, frameEvents);
         TrySpawnFighterProjectile(state, state.Player2, frameEvents);
      }

      private void TrySpawnFighterProjectile(GameState state, FighterState fighter, List<CombatEvent> frameEvents)
      {
         if (fighter.CurrentMoveId is null)
            return;

         var action = _catalog.GetById(fighter.CurrentMoveId);
         if (action is null || !action.SpawnsProjectile || fighter.MoveFrame != action.StartupFrames)
            return;

         int facingSign = (int)fighter.Facing;
         var spawnPos = new IntVector2(fighter.Position.X + facingSign * 600, fighter.Position.Y + 900);
         var velocity = new IntVector2(facingSign * SimulationConstants.EnergyWaveSpeedPerFrame, 0);

         var projectile = new ProjectileState
         {
            Id = state.NextProjectileId++,
            OwnerId = fighter.Id,
            Position = spawnPos,
            Velocity = velocity,
            Damage = action.Damage,
            HitstunFrames = action.HitstunFrames,
            BlockstunFrames = action.BlockstunFrames,
            Knockback = action.Knockback,
            LocalHitbox = new IntRect(-200, -250, 400, 500),
            HasHit = false,
            RemainingLifetimeFrames = SimulationConstants.EnergyWaveLifetimeFrames
         };

         state.Projectiles.Add(projectile);

         frameEvents.Add(new CombatEvent
         {
            FrameIndex = state.FrameIndex,
            Type = CombatEventType.ProjectileSpawned,
            ActorId = fighter.Id,
            ActionId = action.Id,
            Position = spawnPos,
            Message = "Выпущен снаряд Energy Wave."
         });
      }

      private void ApplySingleChoice(
          GameState state,
          FighterState fighter,
          DecisionChoice choice,
          int currentFrameIndex,
          List<CombatEvent> initialEvents)
      {
         switch (choice)
         {
            case DecisionChoice.StartMoveChoice start:
               bool isHitCancel = fighter.CurrentMoveId is not null;
               StartAction(fighter, start.ActionId, start.Direction, start.Intensity, start.ArmFreeCancel, currentFrameIndex);
               if (isHitCancel)
               {
                  initialEvents.Add(new CombatEvent
                  {
                     FrameIndex = currentFrameIndex + 1,
                     Type = CombatEventType.HitCancel,
                     ActorId = fighter.Id,
                     ActionId = start.ActionId,
                     Position = fighter.Position,
                     Message = $"Hit Cancel в '{start.ActionId}'."
                  });
               }
               break;

            case DecisionChoice.ContinueChoice:
               fighter.HasPendingHitCancel = false;
               fighter.FreeCancelOfferedInCurrentWindow = true;
               break;

            case DecisionChoice.ReactWithDIChoice di:
               ApplyDIChange(fighter, di.Direction);
               break;

            case DecisionChoice.BurstChoice:
               ActivateBurst(state, fighter, initialEvents);
               break;

            case DecisionChoice.FreeCancelChoice cancel:
               if (fighter.FreeCancelCharges <= 0)
                  throw new InvalidOperationException("Нет зарядов Free Cancel.");

               fighter.FreeCancelCharges--;
               StartAction(fighter, cancel.NextActionId, cancel.Direction, cancel.Intensity, cancel.ArmFreeCancel, currentFrameIndex);
               initialEvents.Add(new CombatEvent
               {
                  FrameIndex = currentFrameIndex + 1,
                  Type = CombatEventType.FreeCancel,
                  ActorId = fighter.Id,
                  ActionId = cancel.NextActionId,
                  Position = fighter.Position,
                  Message = $"Free Cancel в '{cancel.NextActionId}'."
               });
               break;

            default:
               throw new NotSupportedException($"Неизвестный тип решения '{choice.Kind}'.");
         }
      }

      private void StartAction(
          FighterState fighter,
          string actionId,
          MoveDirection direction,
          MoveIntensity intensity,
          bool armFreeCancel,
          int currentFrameIndex)
      {
         var action = _catalog.GetById(actionId)
             ?? throw new InvalidOperationException($"Неизвестное действие '{actionId}'.");

         fighter.CurrentMoveId = action.Id;
         fighter.MoveFrame = 0;
         fighter.MovePhase = ResolveMovePhase(action, 0);
         fighter.InvulnerabilityFrames =
             action.StartupFrames == 0 && IsInvulnerableActiveMove(action.Id)
                 ? action.ActiveFrames
                 : 0;
         fighter.BlockStartedFrame = IsBlockAction(action.Id)
             ? currentFrameIndex + 1
             : null;
         fighter.CurrentMoveDirection = direction;
         fighter.CurrentMoveIntensity = intensity;
         fighter.IsFreeCancelArmed = FreeCancelEnabled && armFreeCancel;
         fighter.FreeCancelOfferedInCurrentWindow = false;
         fighter.HasPendingHitReaction = false;
         fighter.HasPendingHitCancel = false;
         fighter.StateFrame = 0;
         fighter.AttackHitRegistry.Clear();

         fighter.SuperMeter = Math.Max(0, fighter.SuperMeter - action.ResourceCost.SuperCost);
         fighter.AirOptionsRemaining = Math.Max(0, fighter.AirOptionsRemaining - action.ResourceCost.AirOptionCost);
      }

      private static void ApplyDIChange(FighterState fighter, DIDirection newDirection)
      {
         var (oldDx, oldDy) = CombatResolver.GetDIVector(fighter.AppliedDIDuringCurrentStun);
         var (newDx, newDy) = CombatResolver.GetDIVector(newDirection);

         int deltaVx = (newDx - oldDx) * SimulationConstants.DIInitialImpulse;
         int deltaVy = !fighter.Grounded
             ? (newDy - oldDy) * SimulationConstants.DIInitialImpulse
             : 0;

         int nextVy = fighter.Velocity.Y + deltaVy;
         if (!fighter.Grounded && fighter.Velocity.Y > 0 && nextVy < 25)
            nextVy = 25;

         fighter.Velocity = new IntVector2(fighter.Velocity.X + deltaVx, nextVy);
         fighter.DISelection = newDirection;
         fighter.AppliedDIDuringCurrentStun = newDirection;
      }

      private void ActivateBurst(GameState state, FighterState fighter, List<CombatEvent> initialEvents)
      {
         if (!fighter.BurstAvailable)
            throw new InvalidOperationException("Недостаточно шкалы Burst.");

         var burst = _catalog.GetById("burst")
             ?? throw new InvalidOperationException("Действие 'burst' отсутствует в каталоге.");

         fighter.BurstMeter = 0;
         fighter.HitstunFrames = 0;
         fighter.BlockstunFrames = 0;
         fighter.IsKnockedDown = false;
         fighter.KnockdownFrames = 0;
         fighter.HasPendingHitReaction = false;
         fighter.HasPendingHitCancel = false;
         fighter.AppliedDIDuringCurrentStun = DIDirection.Neutral;
         fighter.CumulativeDIHorizontalApplied = 0;
         fighter.CurrentMoveId = burst.Id;
         fighter.MoveFrame = 0;
         fighter.MovePhase = MovePhase.Startup;
         fighter.InvulnerabilityFrames = burst.StartupFrames + burst.ActiveFrames;
         fighter.BlockStartedFrame = null;
         fighter.CurrentMoveDirection = MoveDirection.Neutral;
         fighter.CurrentMoveIntensity = MoveIntensity.Medium;
         fighter.IsFreeCancelArmed = false;
         fighter.FreeCancelOfferedInCurrentWindow = false;
         fighter.StateFrame = 0;
         fighter.AttackHitRegistry.Clear();
         if (fighter.Grounded)
            fighter.Velocity = IntVector2.Zero;

         var opponent = state.GetFighter(fighter.Id == PlayerId.Player1 ? PlayerId.Player2 : PlayerId.Player1);
         opponent.Combo.Reset();

         initialEvents.Add(new CombatEvent
         {
            FrameIndex = state.FrameIndex + 1,
            Type = CombatEventType.Burst,
            ActorId = fighter.Id,
            ActionId = burst.Id,
            Position = fighter.Position,
            Message = "Активирован Burst."
         });
      }

      private void UpdateFighterMotionIntent(FighterState fighter)
      {
         if (fighter.CurrentMoveId is null)
         {
            if (fighter.Grounded)
            {
               bool isForcedGroundSlide =
                   fighter.HitstunFrames > 0 ||
                   fighter.BlockstunFrames > 0 ||
                   fighter.IsKnockedDown;

               if (!isForcedGroundSlide)
                  fighter.Velocity = IntVector2.Zero;
            }
            return;
         }

         switch (fighter.CurrentMoveId)
         {
            case "step":
               if (fighter.MovePhase == MovePhase.Active)
               {
                  int speed = fighter.CurrentMoveIntensity switch
                  {
                     MoveIntensity.Low => SimulationConstants.StepLowSpeedPerFrame,
                     MoveIntensity.High => SimulationConstants.StepHighSpeedPerFrame,
                     _ => SimulationConstants.StepMediumSpeedPerFrame
                  };

                  int directionSign = GetHorizontalDirectionSign(fighter.CurrentMoveDirection);
                  fighter.Velocity = new IntVector2((int)fighter.Facing * directionSign * speed, 0);
               }
               else
               {
                  fighter.Velocity = IntVector2.Zero;
               }
               break;

            case "dash":
               if (fighter.MovePhase == MovePhase.Active)
               {
                  int speed = fighter.CurrentMoveIntensity == MoveIntensity.High
                      ? SimulationConstants.DashHighSpeedPerFrame
                      : SimulationConstants.DashLowSpeedPerFrame;

                  int directionSign = GetHorizontalDirectionSign(fighter.CurrentMoveDirection);
                  fighter.Velocity = new IntVector2((int)fighter.Facing * directionSign * speed, 0);
               }
               else
               {
                  fighter.Velocity = IntVector2.Zero;
               }
               break;

            case "dodge":
               if (fighter.MovePhase == MovePhase.Active)
               {
                  int directionSign = GetHorizontalDirectionSign(fighter.CurrentMoveDirection);
                  fighter.Velocity = new IntVector2(
                      (int)fighter.Facing * directionSign * SimulationConstants.DodgeSpeedPerFrame,
                      0);
               }
               else
               {
                  fighter.Velocity = IntVector2.Zero;
               }
               break;

            case "tech_roll":
               if (fighter.MovePhase == MovePhase.Active)
               {
                  int directionSign = GetHorizontalDirectionSign(fighter.CurrentMoveDirection);
                  fighter.Velocity = new IntVector2(
                      (int)fighter.Facing * directionSign * SimulationConstants.TechRollSpeedPerFrame,
                      0);
               }
               else
               {
                  fighter.Velocity = IntVector2.Zero;
               }
               break;

            case "getup":
               fighter.Velocity = IntVector2.Zero;
               break;

            case "jump":
               var jumpDef = _catalog.GetById("jump")!;
               if (fighter.MoveFrame < jumpDef.StartupFrames)
               {
                  fighter.Velocity = IntVector2.Zero;
               }
               else if (fighter.MoveFrame == jumpDef.StartupFrames && fighter.Grounded)
               {
                  fighter.Grounded = false;
                  bool isHigh = fighter.CurrentMoveIntensity == MoveIntensity.High;
                  int vy = isHigh ? SimulationConstants.JumpHighVerticalVelocity : SimulationConstants.JumpLowVerticalVelocity;
                  int horizSpeed = isHigh ? SimulationConstants.JumpHighHorizontalSpeed : SimulationConstants.JumpLowHorizontalSpeed;
                  int directionSign = GetHorizontalDirectionSign(fighter.CurrentMoveDirection);

                  fighter.Velocity = new IntVector2((int)fighter.Facing * directionSign * horizSpeed, vy);
               }
               break;

            case "air_dash":
               if (fighter.MovePhase == MovePhase.Startup)
               {
                  fighter.Velocity = IntVector2.Zero;
               }
               else if (fighter.MovePhase == MovePhase.Active)
               {
                  int directionSign = GetHorizontalDirectionSign(fighter.CurrentMoveDirection);
                  fighter.Velocity = new IntVector2(
                      (int)fighter.Facing * directionSign * SimulationConstants.AirDashSpeedPerFrame,
                      0);
               }
               else
               {
                  fighter.Velocity = new IntVector2(0, fighter.Velocity.Y);
               }
               break;

            case "wait":
               if (fighter.Grounded)
                  fighter.Velocity = IntVector2.Zero;
               break;

            default:
               if (fighter.Grounded)
                  fighter.Velocity = IntVector2.Zero;
               break;
         }
      }

      private static void ApplyAirborneDIPerFrame(FighterState fighter)
      {
         if (fighter.Grounded || fighter.CurrentMoveId is not null)
            return;

         if (fighter.HitstunFrames <= 0 && !fighter.IsKnockedDown)
            return;

         var (diX, diY) = CombatResolver.GetDIVector(fighter.DISelection);
         if (diX == 0 && diY == 0)
            return;

         int deltaX = 0;
         if (diX != 0)
         {
            int nextCumulativeX = Math.Clamp(
                fighter.CumulativeDIHorizontalApplied + diX * SimulationConstants.DIPerFrameHorizontal,
                -SimulationConstants.DIMaxHorizontalCumulative,
                SimulationConstants.DIMaxHorizontalCumulative);
            deltaX = nextCumulativeX - fighter.CumulativeDIHorizontalApplied;
            fighter.CumulativeDIHorizontalApplied = nextCumulativeX;
         }

         int nextVx = fighter.Velocity.X + deltaX;
         int nextVy = Math.Max(
             SimulationConstants.MaxFallSpeedPerFrame,
             fighter.Velocity.Y + diY * SimulationConstants.DIPerFrameVertical);

         fighter.Velocity = new IntVector2(nextVx, nextVy);
      }

      private static void RestorePassiveBurst(FighterState fighter)
      {
         if (!string.Equals(fighter.CurrentMoveId, "burst", StringComparison.Ordinal) &&
             fighter.BurstMeter < SimulationConstants.MaxBurstMeter)
         {
            fighter.BurstMeter = Math.Min(SimulationConstants.MaxBurstMeter, fighter.BurstMeter + 1);
         }
      }

      private static bool IsInForcedState(FighterState fighter) =>
          fighter.HitstunFrames > 0 || fighter.BlockstunFrames > 0 || fighter.IsKnockedDown;

      private static int MoveTowardZero(int value, int delta)
      {
         if (value > 0) return Math.Max(0, value - delta);
         if (value < 0) return Math.Min(0, value + delta);
         return 0;
      }

      private static bool IsInvulnerableActiveMove(string actionId) =>
          actionId is "dodge" or "getup" or "tech_roll";

      private static bool IsBlockAction(string actionId) =>
          actionId is "high_block" or "low_block" or "air_block";

      private static int GetHorizontalDirectionSign(MoveDirection direction) => direction switch
      {
         MoveDirection.Forward => 1,
         MoveDirection.Backward => -1,
         _ => 0
      };

      private FighterAnimationState GetCurrentAnimationState(FighterState fighter, MatchOutcome outcome)
      {
         var action = fighter.CurrentMoveId is not null
             ? _catalog.GetById(fighter.CurrentMoveId)
             : null;

         return SnapshotMapper.ResolveAnimationState(fighter, action, outcome);
      }

      private void AdvanceFighterFrame(
         FighterState fighter,
         MatchOutcome outcome,
         FighterAnimationState previousAnim,
         bool skipStunTick)
      {
         if (fighter.InvulnerabilityFrames > 0)
            fighter.InvulnerabilityFrames--;

         if (fighter.CurrentMoveId is null)
         {
            if (!skipStunTick)
            {
               if (fighter.Grounded && (fighter.HitstunFrames > 0 || fighter.BlockstunFrames > 0 || fighter.IsKnockedDown))
               {
                  fighter.Velocity = new IntVector2(
                      MoveTowardZero(fighter.Velocity.X, SimulationConstants.GroundKnockbackFrictionPerFrame),
                      0);
               }

               if (fighter.HitstunFrames > 0)
               {
                  fighter.HitstunFrames--;
                  if (fighter.HitstunFrames == 0 && fighter.Grounded && !fighter.IsKnockedDown)
                     fighter.Velocity = IntVector2.Zero;
               }
               else if (fighter.BlockstunFrames > 0)
               {
                  fighter.BlockstunFrames--;
                  if (fighter.BlockstunFrames == 0 && fighter.Grounded)
                     fighter.Velocity = IntVector2.Zero;
               }
               else if (fighter.IsKnockedDown && fighter.KnockdownFrames > 0 && fighter.Grounded)
               {
                  fighter.KnockdownFrames--;
               }

               var nextIdleAnim = GetCurrentAnimationState(fighter, outcome);
               fighter.StateFrame = nextIdleAnim == previousAnim ? fighter.StateFrame + 1 : 0;
            }
            return;
         }

         var action = _catalog.GetById(fighter.CurrentMoveId);
         if (action is null)
         {
            ResetCompletedMove(fighter);
            return;
         }

         bool isAirOnlyMove =
             action.AllowedStates.HasFlag(AllowedFighterState.Air) &&
             !action.AllowedStates.HasFlag(AllowedFighterState.Ground);
         bool isAirborneJumpPhase = action.Id == "jump" && fighter.MoveFrame >= action.StartupFrames;
         if (fighter.Grounded && (isAirOnlyMove || isAirborneJumpPhase))
         {
            ResetCompletedMove(fighter);
            return;
         }

         var previousPhase = fighter.MovePhase;
         fighter.MoveFrame++;
         fighter.FreeCancelOfferedInCurrentWindow = false;

         if (fighter.MoveFrame >= action.TotalFrames)
         {
            ResetCompletedMove(fighter, action);
            return;
         }

         fighter.MovePhase = ResolveMovePhase(action, fighter.MoveFrame);

         if (previousPhase == MovePhase.Startup &&
             fighter.MovePhase == MovePhase.Active &&
             IsInvulnerableActiveMove(action.Id))
         {
            fighter.InvulnerabilityFrames = action.ActiveFrames;
         }

         var nextAnim = SnapshotMapper.ResolveAnimationState(fighter, action, outcome);
         fighter.StateFrame = nextAnim == previousAnim ? fighter.StateFrame + 1 : 0;
      }

      private static void ResetCompletedMove(FighterState fighter, ActionDefinition? completedAction = null)
      {
         if (completedAction is not null && completedAction.AllowedStates.HasFlag(AllowedFighterState.Knockdown))
         {
            fighter.IsKnockedDown = false;
            fighter.KnockdownFrames = 0;
         }

         fighter.CurrentMoveId = null;
         fighter.MoveFrame = 0;
         fighter.MovePhase = MovePhase.None;
         fighter.CurrentMoveDirection = MoveDirection.Neutral;
         fighter.CurrentMoveIntensity = MoveIntensity.Medium;
         fighter.IsFreeCancelArmed = false;
         fighter.FreeCancelOfferedInCurrentWindow = false;
         fighter.HasPendingHitCancel = false;
         fighter.InvulnerabilityFrames = 0;
         fighter.BlockStartedFrame = null;
         fighter.AppliedDIDuringCurrentStun = DIDirection.Neutral;
         fighter.CumulativeDIHorizontalApplied = 0;
         if (fighter.Grounded)
            fighter.Velocity = IntVector2.Zero;
         fighter.AttackHitRegistry.Clear();
         fighter.StateFrame = 0;
      }

      private DecisionWindow? TryBuildNextDecisionWindow(GameState state)
      {
         var p1Primary = TryCreatePrimaryPrompt(state, state.Player1);
         var p2Primary = TryCreatePrimaryPrompt(state, state.Player2);

         if (p1Primary is null && p2Primary is null)
            return null;

         var p1Prompt = p1Primary ?? TryCreateFreeCancelPrompt(state, state.Player1);
         var p2Prompt = p2Primary ?? TryCreateFreeCancelPrompt(state, state.Player2);

         var prompts = new List<PlayerDecisionPrompt>(2);
         if (p1Prompt is not null) prompts.Add(p1Prompt);
         if (p2Prompt is not null) prompts.Add(p2Prompt);

         return new DecisionWindow(state.TurnIndex, state.FrameIndex, prompts);
      }

      private PlayerDecisionPrompt? TryCreatePrimaryPrompt(GameState state, FighterState fighter)
      {
         if (fighter.IsReadyForNewMove)
         {
            fighter.HasPendingHitReaction = false;
            fighter.HasPendingHitCancel = false;
            return new PlayerDecisionPrompt(
                fighter.Id,
                new[] { DecisionReason.Ready },
                GetAvailableChoices(state, fighter.Id));
         }

         if (fighter.IsReadyForWakeup)
         {
            fighter.HasPendingHitReaction = false;
            fighter.HasPendingHitCancel = false;
            return new PlayerDecisionPrompt(
                fighter.Id,
                new[] { DecisionReason.Wakeup },
                GetAvailableChoices(state, fighter.Id));
         }

         if (fighter.HasPendingHitCancel && fighter.CurrentMoveId is not null)
         {
            var choices = GetAvailableChoices(state, fighter.Id);
            fighter.HasPendingHitCancel = false;
            return new PlayerDecisionPrompt(
                fighter.Id,
                new[] { DecisionReason.HitCancelOpportunity },
                choices);
         }

         if (fighter.HasPendingHitReaction && (fighter.HitstunFrames > 0 || fighter.IsKnockedDown))
         {
            fighter.HasPendingHitReaction = false;
            var reasons = new List<DecisionReason> { DecisionReason.HitReaction };
            if (fighter.BurstAvailable)
               reasons.Add(DecisionReason.BurstOpportunity);

            return new PlayerDecisionPrompt(
                fighter.Id,
                reasons,
                GetAvailableChoices(state, fighter.Id));
         }

         return null;
      }

      private PlayerDecisionPrompt? TryCreateFreeCancelPrompt(GameState state, FighterState fighter)
      {
         if (fighter.CurrentMoveId is null)
            return null;

         var currentAction = _catalog.GetById(fighter.CurrentMoveId);
         if (currentAction is null || !CanOfferFreeCancel(fighter, currentAction))
            return null;

         var choices = new List<AvailableChoice>
         {
            new()
            {
               Kind = ChoiceKind.Continue,
               DisplayName = "Hold (продолжить)",
               Description = "Продолжить выполнение текущего действия без траты заряда.",
               IsAvailable = true
            }
         };
         AddFreeCancelChoices(fighter, canFreeCancelNow: true, choices);

         fighter.FreeCancelOfferedInCurrentWindow = true;
         return new PlayerDecisionPrompt(
             fighter.Id,
             new[] { DecisionReason.FreeCancelOpportunity },
             ImmutableHelpers.Freeze(choices));
      }

      private DecisionWindow BuildContinuationDecisionWindow(GameState state)
      {
         var prompts = new List<PlayerDecisionPrompt>(2);

         TryAddContinuationPromptIfActionable(state, state.Player1, prompts);
         TryAddContinuationPromptIfActionable(state, state.Player2, prompts);

         if (prompts.Count == 0)
         {
            var continuationOnly = ImmutableHelpers.Freeze(new[]
            {
               new AvailableChoice
               {
                  Kind = ChoiceKind.Continue,
                  DisplayName = "Продолжить симуляцию",
                  Description = "Продолжить расчёт оставшихся кадров вынужденного состояния.",
                  IsAvailable = true
               }
            });

            prompts.Add(new PlayerDecisionPrompt(PlayerId.Player1, new[] { DecisionReason.Continuation }, continuationOnly));
            prompts.Add(new PlayerDecisionPrompt(PlayerId.Player2, new[] { DecisionReason.Continuation }, continuationOnly));
         }

         return new DecisionWindow(state.TurnIndex, state.FrameIndex, prompts);
      }

      private void TryAddContinuationPromptIfActionable(
          GameState state,
          FighterState fighter,
          List<PlayerDecisionPrompt> prompts)
      {
         var primary = TryCreatePrimaryPrompt(state, fighter);
         if (primary is not null)
         {
            prompts.Add(primary);
            return;
         }

         if (fighter.CurrentMoveId is not null)
         {
            prompts.Add(new PlayerDecisionPrompt(
                fighter.Id,
                new[] { DecisionReason.Continuation },
                GetAvailableChoices(state, fighter.Id)));
         }
      }

      private int? ComputeFrameAdvantageP1(GameState state)
      {
         if (state.MatchStatus == MatchStatus.Finished || state.PendingDecisionWindow is null)
            return null;

         int? p1Remaining = GetRemainingBusyFrames(state.Player1, state.Arena);
         int? p2Remaining = GetRemainingBusyFrames(state.Player2, state.Arena);

         if (p1Remaining is null || p2Remaining is null)
            return null;

         return p2Remaining.Value - p1Remaining.Value;
      }

      private int? GetRemainingBusyFrames(FighterState fighter, ArenaState arena)
      {
         if (fighter.IsReadyForNewMove || fighter.IsReadyForWakeup)
            return 0;

         if (fighter.CurrentMoveId is not null)
         {
            var action = _catalog.GetById(fighter.CurrentMoveId);
            return action is null ? null : SimulateFramesUntilMoveEnds(fighter, action, arena);
         }

         if (fighter.IsKnockedDown)
            return SimulateFramesUntilWakeup(fighter, arena);

         return Math.Max(fighter.HitstunFrames, fighter.BlockstunFrames);
      }

      private static int SimulateFramesUntilWakeup(FighterState fighter, ArenaState arena)
      {
         if (fighter.Grounded)
            return Math.Max(0, fighter.KnockdownFrames);

         int y = fighter.Position.Y;
         int vy = fighter.Velocity.Y;
         bool grounded = false;
         int remainingKnockdown = fighter.KnockdownFrames;
         var (_, diY) = CombatResolver.GetDIVector(fighter.DISelection);

         for (int elapsed = 1; elapsed <= SimulationConstants.DefaultMaxTurnSimulationFrames; elapsed++)
         {
            if (!grounded)
            {
               if (diY != 0)
               {
                  vy = Math.Max(
                      SimulationConstants.MaxFallSpeedPerFrame,
                      vy + diY * SimulationConstants.DIPerFrameVertical);
               }

               int nextY = y + vy;
               if (nextY <= arena.FloorY)
               {
                  y = arena.FloorY;
                  vy = 0;
                  grounded = true;
               }
               else
               {
                  y = nextY;
                  vy = Math.Max(
                      SimulationConstants.MaxFallSpeedPerFrame,
                      vy - SimulationConstants.GravityPerFrame);
               }
            }

            if (grounded && remainingKnockdown > 0)
               remainingKnockdown--;

            if (grounded && remainingKnockdown <= 0)
               return elapsed;
         }

         return SimulationConstants.DefaultMaxTurnSimulationFrames;
      }

      private static int SimulateFramesUntilMoveEnds(
          FighterState fighter,
          ActionDefinition action,
          ArenaState arena)
      {
         int nominalRemaining = Math.Max(0, action.TotalFrames - fighter.MoveFrame);
         bool canCancelOnLanding =
             (action.AllowedStates.HasFlag(AllowedFighterState.Air) &&
              !action.AllowedStates.HasFlag(AllowedFighterState.Ground)) ||
             action.Id == "jump";
         if (!canCancelOnLanding || fighter.Grounded)
            return nominalRemaining;

         int y = fighter.Position.Y;
         int vy = fighter.Velocity.Y;
         int moveFrame = fighter.MoveFrame;

         for (int elapsed = 1; elapsed <= nominalRemaining; elapsed++)
         {
            bool isAirDashHover = action.Id == "air_dash" &&
                ResolveMovePhase(action, moveFrame) is MovePhase.Startup or MovePhase.Active;

            int stepVy = isAirDashHover ? 0 : vy;
            int nextY = y + stepVy;
            if (nextY <= arena.FloorY)
               return elapsed;

            y = nextY;
            vy = isAirDashHover
                ? 0
                : Math.Max(SimulationConstants.MaxFallSpeedPerFrame, stepVy - SimulationConstants.GravityPerFrame);

            moveFrame++;
         }

         return nominalRemaining;
      }

      private static bool TryResolveKnockoutOrDraw(GameState state, List<CombatEvent> frameEvents)
      {
         bool p1Down = state.Player1.Health <= 0;
         bool p2Down = state.Player2.Health <= 0;

         if (!p1Down && !p2Down)
            return false;

         state.MatchStatus = MatchStatus.Finished;
         state.PendingDecisionWindow = null;
         state.Player1.Velocity = IntVector2.Zero;
         state.Player2.Velocity = IntVector2.Zero;
         state.Player1.StateFrame = 0;
         state.Player2.StateFrame = 0;

         if (p1Down && p2Down)
         {
            state.Outcome = MatchOutcome.DoubleKnockout();
            frameEvents.Add(new CombatEvent
            {
               FrameIndex = state.FrameIndex,
               Type = CombatEventType.Draw,
               ActorId = PlayerId.Player1,
               TargetId = PlayerId.Player2,
               Message = "Двойной нокаут: ничья."
            });
         }
         else if (p2Down)
         {
            state.Outcome = MatchOutcome.Knockout(PlayerId.Player1);
            frameEvents.Add(new CombatEvent
            {
               FrameIndex = state.FrameIndex,
               Type = CombatEventType.Knockout,
               ActorId = PlayerId.Player1,
               TargetId = PlayerId.Player2,
               Message = "Нокаут: победа Player1."
            });
         }
         else
         {
            state.Outcome = MatchOutcome.Knockout(PlayerId.Player2);
            frameEvents.Add(new CombatEvent
            {
               FrameIndex = state.FrameIndex,
               Type = CombatEventType.Knockout,
               ActorId = PlayerId.Player2,
               TargetId = PlayerId.Player1,
               Message = "Нокаут: победа Player2."
            });
         }

         return true;
      }

      private static void ResolveTimeout(GameState state, List<CombatEvent> frameEvents)
      {
         state.MatchStatus = MatchStatus.Finished;
         state.PendingDecisionWindow = null;
         state.Player1.Velocity = IntVector2.Zero;
         state.Player2.Velocity = IntVector2.Zero;

         if (state.Player1.Health > state.Player2.Health)
         {
            state.Outcome = MatchOutcome.TimeoutWin(PlayerId.Player1);
            state.Player1.StateFrame = 0;
            state.Player2.StateFrame = 0;
            frameEvents.Add(new CombatEvent
            {
               FrameIndex = state.FrameIndex,
               Type = CombatEventType.Timeout,
               ActorId = PlayerId.Player1,
               TargetId = PlayerId.Player2,
               Message = "Время матча истекло: победа Player1 по очкам здоровья."
            });
         }
         else if (state.Player2.Health > state.Player1.Health)
         {
            state.Outcome = MatchOutcome.TimeoutWin(PlayerId.Player2);
            state.Player1.StateFrame = 0;
            state.Player2.StateFrame = 0;
            frameEvents.Add(new CombatEvent
            {
               FrameIndex = state.FrameIndex,
               Type = CombatEventType.Timeout,
               ActorId = PlayerId.Player2,
               TargetId = PlayerId.Player1,
               Message = "Время матча истекло: победа Player2 по очкам здоровья."
            });
         }
         else
         {
            state.Outcome = MatchOutcome.TimeoutDraw();
            frameEvents.Add(new CombatEvent
            {
               FrameIndex = state.FrameIndex,
               Type = CombatEventType.Draw,
               ActorId = PlayerId.Player1,
               TargetId = PlayerId.Player2,
               Message = "Время матча истекло: ничья."
            });
         }
      }

      private static MovePhase ResolveMovePhase(ActionDefinition action, int moveFrame)
      {
         if (moveFrame < action.StartupFrames)
            return MovePhase.Startup;

         if (moveFrame < action.StartupFrames + action.ActiveFrames)
            return MovePhase.Active;

         if (moveFrame < action.TotalFrames)
            return MovePhase.Recovery;

         return MovePhase.None;
      }

      private static bool CanOfferFreeCancel(FighterState fighter, ActionDefinition currentAction) =>
          FreeCancelEnabled &&
          fighter.CurrentMoveId is not null &&
          fighter.IsFreeCancelArmed &&
          fighter.FreeCancelCharges > 0 &&
          !fighter.FreeCancelOfferedInCurrentWindow &&
          currentAction.CancelRules.AllowFreeCancel &&
          fighter.MoveFrame >= currentAction.CancelRules.FreeCancelMinFrame;

      private bool CanOfferFreeCancelInWindow(GameState state, FighterState fighter, ActionDefinition currentAction)
      {
         if (!CanOfferFreeCancel(fighter, currentAction))
            return false;

         var opponent = state.GetFighter(fighter.Id == PlayerId.Player1 ? PlayerId.Player2 : PlayerId.Player1);
         return opponent.IsReadyForNewMove ||
                opponent.IsReadyForWakeup ||
                opponent.HasPendingHitReaction ||
                opponent.HasPendingHitCancel;
      }

      private void AddHitCancelChoices(FighterState fighter, ActionDefinition currentAction, List<AvailableChoice> choices)
      {
         var targetIds = currentAction.CancelRules.HitCancelTargetIds;

         foreach (var action in _catalog.GetAll())
         {
            if (action.AllowedStates.HasFlag(AllowedFighterState.Knockdown))
               continue;

            if (targetIds.Count > 0)
            {
               if (!targetIds.Contains(action.Id, StringComparer.Ordinal))
                  continue;
            }
            else if (action.Category is not (ActionCategory.Attack or ActionCategory.Super or ActionCategory.Movement))
            {
               continue;
            }

            choices.Add(BuildCancelMoveChoice(ChoiceKind.StartMove, fighter, action));
         }
      }

      private void AddFreeCancelChoices(FighterState fighter, bool canFreeCancelNow, List<AvailableChoice> choices)
      {
         foreach (var action in _catalog.GetAll())
         {
            if (action.AllowedStates.HasFlag(AllowedFighterState.Knockdown))
               continue;

            if (canFreeCancelNow)
            {
               choices.Add(BuildCancelMoveChoice(ChoiceKind.FreeCancel, fighter, action));
               continue;
            }

            var (reason, message) = !ImplementedActionIds.Contains(action.Id)
                ? (UnavailableReason.NotImplemented, $"Действие '{action.DisplayName}' пока не реализовано.")
                : fighter.FreeCancelCharges <= 0
                    ? (UnavailableReason.NoFreeCancelCharges, "Недостаточно зарядов Free Cancel.")
                    : (UnavailableReason.MoveNotCancelable, "Окно Free Cancel сейчас недоступно.");

            choices.Add(new AvailableChoice
            {
               Kind = ChoiceKind.FreeCancel,
               Action = action,
               DisplayName = action.DisplayName,
               Description = action.Description,
               IsAvailable = false,
               UnavailableReason = reason,
               UnavailableMessage = message,
               AllowedDirections = action.ParamSchema.AllowedDirections,
               AllowedIntensities = action.ParamSchema.AllowedIntensities,
               CanArmFreeCancel = false
            });
         }
      }

      private static AvailableChoice BuildActionChoice(ChoiceKind kind, FighterState fighter, ActionDefinition action)
      {
         var (reason, message) = CheckActionAvailability(fighter, action);
         return new AvailableChoice
         {
            Kind = kind,
            Action = action,
            DisplayName = action.DisplayName,
            Description = action.Description,
            IsAvailable = reason == UnavailableReason.None,
            UnavailableReason = reason,
            UnavailableMessage = message,
            AllowedDirections = action.ParamSchema.AllowedDirections,
            AllowedIntensities = action.ParamSchema.AllowedIntensities,
            CanArmFreeCancel = FreeCancelEnabled && action.ParamSchema.SupportsFreeCancelArming && fighter.FreeCancelCharges > 0
         };
      }

      private static AvailableChoice BuildCancelMoveChoice(ChoiceKind kind, FighterState fighter, ActionDefinition action)
      {
         var (reason, message) = CheckCancelTargetAvailability(fighter, action);
         int remainingChargesAfterCancel = kind == ChoiceKind.FreeCancel
             ? fighter.FreeCancelCharges - 1
             : fighter.FreeCancelCharges;

         return new AvailableChoice
         {
            Kind = kind,
            Action = action,
            DisplayName = action.DisplayName,
            Description = action.Description,
            IsAvailable = reason == UnavailableReason.None,
            UnavailableReason = reason,
            UnavailableMessage = message,
            AllowedDirections = action.ParamSchema.AllowedDirections,
            AllowedIntensities = action.ParamSchema.AllowedIntensities,
            CanArmFreeCancel = FreeCancelEnabled && action.ParamSchema.SupportsFreeCancelArming && remainingChargesAfterCancel > 0
         };
      }

      private static (UnavailableReason Reason, string? Message) CheckActionAvailability(
          FighterState fighter,
          ActionDefinition action)
      {
         if (!ImplementedActionIds.Contains(action.Id))
            return (UnavailableReason.NotImplemented, $"Действие '{action.DisplayName}' пока не реализовано.");

         if (fighter.CurrentMoveId is not null)
            return (UnavailableReason.MoveInProgress, "Персонаж уже выполняет действие.");

         if (fighter.HitstunFrames > 0)
            return (UnavailableReason.InHitstun, "Недоступно во время оглушения (Hitstun).");

         if (fighter.BlockstunFrames > 0)
            return (UnavailableReason.InBlockstun, "Недоступно во время блокстана.");

         if (fighter.IsKnockedDown)
         {
            if (!action.AllowedStates.HasFlag(AllowedFighterState.Knockdown))
               return (UnavailableReason.InKnockdown, "Недоступно в состоянии падения (Knockdown).");

            if (fighter.KnockdownFrames > 0)
               return (UnavailableReason.InKnockdown, "Персонаж ещё восстанавливается после падения.");
         }

         if (!fighter.IsKnockedDown && action.AllowedStates == AllowedFighterState.Knockdown)
            return (UnavailableReason.WrongGroundState, "Доступно только после падения.");

         bool groundOk = fighter.Grounded && action.AllowedStates.HasFlag(AllowedFighterState.Ground);
         bool airOk = !fighter.Grounded && action.AllowedStates.HasFlag(AllowedFighterState.Air);
         bool kdOk = fighter.IsKnockedDown && action.AllowedStates.HasFlag(AllowedFighterState.Knockdown);

         if (!groundOk && !airOk && !kdOk)
         {
            return fighter.Grounded
                ? (UnavailableReason.WrongGroundState, "Приём можно выполнить только в воздухе.")
                : (UnavailableReason.WrongGroundState, "Приём можно выполнить только на земле.");
         }

         if (fighter.SuperMeter < action.ResourceCost.SuperCost)
            return (UnavailableReason.InsufficientSuper, $"Требуется шкала Super ({action.ResourceCost.SuperCost}).");

         if (fighter.AirOptionsRemaining < action.ResourceCost.AirOptionCost)
            return (UnavailableReason.NoAirOptions, "Воздушный рывок уже использован до приземления.");

         return (UnavailableReason.None, null);
      }

      private static (UnavailableReason Reason, string? Message) CheckCancelTargetAvailability(
          FighterState fighter,
          ActionDefinition action)
      {
         if (!ImplementedActionIds.Contains(action.Id))
            return (UnavailableReason.NotImplemented, $"Действие '{action.DisplayName}' пока не реализовано.");

         bool groundOk = fighter.Grounded && action.AllowedStates.HasFlag(AllowedFighterState.Ground);
         bool airOk = !fighter.Grounded && action.AllowedStates.HasFlag(AllowedFighterState.Air);

         if (!groundOk && !airOk)
         {
            return fighter.Grounded
                ? (UnavailableReason.WrongGroundState, "Приём можно выполнить только в воздухе.")
                : (UnavailableReason.WrongGroundState, "Приём можно выполнить только на земле.");
         }

         if (fighter.SuperMeter < action.ResourceCost.SuperCost)
            return (UnavailableReason.InsufficientSuper, $"Требуется шкала Super ({action.ResourceCost.SuperCost}).");

         if (fighter.AirOptionsRemaining < action.ResourceCost.AirOptionCost)
            return (UnavailableReason.NoAirOptions, "Воздушный рывок уже использован до приземления.");

         return (UnavailableReason.None, null);
      }

      private static ValidationResult ValidateActionChoice(
          FighterState fighter,
          IReadOnlyList<AvailableChoice> available,
          ChoiceKind expectedKind,
          string actionId,
          MoveDirection direction,
          MoveIntensity intensity,
          bool armFreeCancel)
      {
         var entry = available.FirstOrDefault(c =>
             c.Kind == expectedKind &&
             string.Equals(c.Action?.Id, actionId, StringComparison.Ordinal));

         if (entry is null || entry.Action is null)
            return ValidationResult.Fail(UnavailableReason.InvalidParameters, $"Действие '{actionId}' недоступно в текущем контексте.");

         if (!entry.IsAvailable)
            return ValidationResult.Fail(entry.UnavailableReason, entry.UnavailableMessage ?? "Действие недоступно.");

         if (entry.AllowedDirections.Count > 0)
         {
            if (!entry.AllowedDirections.Contains(direction))
               return ValidationResult.Fail(UnavailableReason.InvalidParameters, $"Недопустимое направление '{direction}' для '{actionId}'.");
         }
         else if (direction != MoveDirection.Neutral)
         {
            return ValidationResult.Fail(UnavailableReason.InvalidParameters, $"Действие '{actionId}' не принимает направление (ожидается Neutral).");
         }

         if (entry.AllowedIntensities.Count > 0)
         {
            if (!entry.AllowedIntensities.Contains(intensity))
               return ValidationResult.Fail(UnavailableReason.InvalidParameters, $"Недопустимая интенсивность '{intensity}' для '{actionId}'.");
         }
         else if (intensity != MoveIntensity.Medium)
         {
            return ValidationResult.Fail(UnavailableReason.InvalidParameters, $"Действие '{actionId}' не принимает интенсивность (ожидается Medium).");
         }

         if (armFreeCancel)
         {
            int requiredCharges = expectedKind == ChoiceKind.FreeCancel ? 2 : 1;
            if (!entry.CanArmFreeCancel || fighter.FreeCancelCharges < requiredCharges)
               return ValidationResult.Fail(UnavailableReason.NoFreeCancelCharges, "Нельзя пометить приём для Free Cancel (нет зарядов или приём не отменяется).");
         }

         return ValidationResult.Ok();
      }

      private static ValidationResult ValidateDIChoice(
          IReadOnlyList<AvailableChoice> available,
          DIDirection direction)
      {
         var entry = available.FirstOrDefault(c => c.Kind == ChoiceKind.ReactWithDI);
         if (entry is null)
            return ValidationResult.Fail(UnavailableReason.InvalidParameters, "Выбор DI сейчас недоступен.");

         if (!entry.IsAvailable)
            return ValidationResult.Fail(entry.UnavailableReason, entry.UnavailableMessage ?? "Выбор DI сейчас недоступен.");

         if (entry.AllowedDIDirections.Count > 0 && !entry.AllowedDIDirections.Contains(direction))
            return ValidationResult.Fail(UnavailableReason.InvalidParameters, $"Недопустимое направление DI '{direction}'.");

         return ValidationResult.Ok();
      }

      private static ValidationResult ValidateSimpleChoice(
          IReadOnlyList<AvailableChoice> available,
          ChoiceKind kind,
          string missingMessage)
      {
         var entry = available.FirstOrDefault(c => c.Kind == kind);
         if (entry is null)
            return ValidationResult.Fail(UnavailableReason.InvalidParameters, missingMessage);

         return entry.IsAvailable
             ? ValidationResult.Ok()
             : ValidationResult.Fail(entry.UnavailableReason, entry.UnavailableMessage ?? missingMessage);
      }
   }
}