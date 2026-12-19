using System;
using System.Linq;
using Xunit;
using Kageyomi.Core;

namespace Kageyomi.Core.Tests
{
   public class SimulationEngineTests
   {
      private readonly DefaultActionCatalog _catalog = new();
      private readonly IGameSimulator _simulator;

      public SimulationEngineTests()
      {
         _simulator = new SimulationEngine(_catalog);
      }

      private static void AssertFighterSnapshotsEqual(FighterSnapshot expected, FighterSnapshot actual)
      {
         Assert.Equal(
             expected with { WorldHurtboxes = actual.WorldHurtboxes, WorldHitboxes = actual.WorldHitboxes },
             actual);
         Assert.Equal<IntRect>(expected.WorldHurtboxes, actual.WorldHurtboxes);
         Assert.Equal<IntRect>(expected.WorldHitboxes, actual.WorldHitboxes);
      }

      [Fact]
      public void Wait_ForBothPlayers_AdvancesSixFramesAndOpensWindowForBoth()
      {
         var initial = _simulator.CreateInitialState();

         var result = _simulator.ApplyChoicesAndSimulate(initial, new[]
         {
                new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("wait")),
                new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
            });

         Assert.Equal(SimulationStopReason.NextDecisionWindow, result.StopReason);
         Assert.Equal(6, result.FrameSnapshots.Count);
         Assert.Equal(6, result.State.FrameIndex);
         Assert.Equal(2, result.State.TurnIndex);
         Assert.Equal(MatchStatus.Planning, result.State.MatchStatus);
         Assert.Equal(
             SimulationConstants.DefaultMatchTimeLimitFrames - 6,
             result.State.RemainingMatchFrames);

         Assert.NotNull(result.NextDecisionWindow);
         Assert.True(result.NextDecisionWindow!.RequiresPlayer(PlayerId.Player1));
         Assert.True(result.NextDecisionWindow.RequiresPlayer(PlayerId.Player2));

         // На промежуточных кадрах окно закрыто, на последнем кадре — открыто
         Assert.All(result.FrameSnapshots.Take(5), snap => Assert.Null(snap.ActiveDecisionWindow));
         Assert.Equal(result.NextDecisionWindow, result.FrameSnapshots[^1].ActiveDecisionWindow);

         // Исходное состояние не изменилось
         Assert.Equal(0, initial.FrameIndex);
         Assert.Equal(1, initial.TurnIndex);
      }

      [Fact]
      public void AsymmetricMoves_WaitVsStep_OpensWindowOnlyForReadyFighter()
      {
         var state = _simulator.CreateInitialState();

         // Ход 1: P1 выбирает Wait (6 кадров), P2 выбирает Step Forward Medium (10 кадров)
         var turn1 = _simulator.ApplyChoicesAndSimulate(state, new[]
         {
                new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("wait")),
                new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("step", MoveDirection.Forward, MoveIntensity.Medium))
            });

         Assert.Equal(6, turn1.FrameSnapshots.Count);
         Assert.Equal(6, turn1.State.FrameIndex);
         Assert.Equal(2, turn1.State.TurnIndex);
         Assert.True(turn1.NextDecisionWindow!.RequiresPlayer(PlayerId.Player1));
         Assert.False(turn1.NextDecisionWindow.RequiresPlayer(PlayerId.Player2));

         Assert.Equal("step", turn1.State.Player2.CurrentMoveId);
         Assert.Equal(6, turn1.State.Player2.MoveFrame);
         Assert.Equal(MovePhase.Active, turn1.State.Player2.MovePhase);
         Assert.Equal(
             SimulationConstants.DefaultSpawnOffsetX - 6 * SimulationConstants.StepMediumSpeedPerFrame,
             turn1.State.Player2.Position.X);

         // Ход 2: выбирает только P1, P2 доигрывает оставшиеся 4 кадра шага (кадры 7..10)
         var turn2 = _simulator.ApplyChoicesAndSimulate(turn1.State, new[]
         {
                new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("wait"))
            });

         Assert.Equal(4, turn2.FrameSnapshots.Count);
         Assert.Equal(10, turn2.State.FrameIndex);
         Assert.Equal(3, turn2.State.TurnIndex);
         Assert.False(turn2.NextDecisionWindow!.RequiresPlayer(PlayerId.Player1));
         Assert.True(turn2.NextDecisionWindow.RequiresPlayer(PlayerId.Player2));
         Assert.Equal(
             SimulationConstants.DefaultSpawnOffsetX - 8 * SimulationConstants.StepMediumSpeedPerFrame,
             turn2.State.Player2.Position.X);

         // Ход 3: выбирает только P2, через 2 кадра завершается Wait у P1
         var turn3 = _simulator.ApplyChoicesAndSimulate(turn2.State, new[]
         {
                new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
            });

         Assert.Equal(2, turn3.FrameSnapshots.Count);
         Assert.Equal(12, turn3.State.FrameIndex);
         Assert.True(turn3.NextDecisionWindow!.RequiresPlayer(PlayerId.Player1));
         Assert.False(turn3.NextDecisionWindow.RequiresPlayer(PlayerId.Player2));
      }

      [Fact]
      public void Step_IntensitiesAndDirections_ProduceExpectedDistancesAndAnimations()
      {
         var state = _simulator.CreateInitialState();

         var result = _simulator.ApplyChoicesAndSimulate(state, new[]
         {
                new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("step", MoveDirection.Forward, MoveIntensity.Low)),
                new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("step", MoveDirection.Backward, MoveIntensity.High))
            });

         Assert.Equal(10, result.FrameSnapshots.Count);
         Assert.Equal(FighterAnimationState.WalkForward, result.FrameSnapshots[0].Player1.AnimationState);
         Assert.Equal(FighterAnimationState.WalkBackward, result.FrameSnapshots[0].Player2.AnimationState);

         int expectedP1X = -SimulationConstants.DefaultSpawnOffsetX + 8 * SimulationConstants.StepLowSpeedPerFrame;
         int expectedP2X = SimulationConstants.DefaultSpawnOffsetX + 8 * SimulationConstants.StepHighSpeedPerFrame;

         Assert.Equal(expectedP1X, result.State.Player1.Position.X);
         Assert.Equal(expectedP2X, result.State.Player2.Position.X);
      }

      [Fact]
      public void ApplyChoicesAndSimulate_DoesNotDependOnChoiceOrder()
      {
         var stateA = _simulator.CreateInitialState();
         var stateB = _simulator.CreateInitialState();

         var resultP1First = _simulator.ApplyChoicesAndSimulate(stateA, new[]
         {
                new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("step", MoveDirection.Forward, MoveIntensity.High)),
                new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("step", MoveDirection.Forward, MoveIntensity.Low))
            });

         var resultP2First = _simulator.ApplyChoicesAndSimulate(stateB, new[]
         {
                new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("step", MoveDirection.Forward, MoveIntensity.Low)),
                new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("step", MoveDirection.Forward, MoveIntensity.High))
            });

         Assert.Equal(resultP1First.FrameSnapshots.Count, resultP2First.FrameSnapshots.Count);
         Assert.Equal(resultP1First.State.Player1.Position, resultP2First.State.Player1.Position);
         Assert.Equal(resultP1First.State.Player2.Position, resultP2First.State.Player2.Position);
         Assert.Equal(resultP1First.State.Player1.Facing, resultP2First.State.Player1.Facing);
         Assert.Equal(resultP1First.State.Player2.Facing, resultP2First.State.Player2.Facing);

         for (int i = 0; i < resultP1First.FrameSnapshots.Count; i++)
         {
            Assert.Equal(resultP1First.FrameSnapshots[i].Player1.Position, resultP2First.FrameSnapshots[i].Player1.Position);
            Assert.Equal(resultP1First.FrameSnapshots[i].Player2.Position, resultP2First.FrameSnapshots[i].Player2.Position);
         }
      }

      [Fact]
      public void MultiTurnSimulation_IsDeterministicAcrossRuns()
      {
         static SimulationResult[] RunSequence(IGameSimulator sim)
         {
            var s0 = sim.CreateInitialState();
            var r1 = sim.ApplyChoicesAndSimulate(s0, new[]
            {
                    new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("step", MoveDirection.Forward, MoveIntensity.High)),
                    new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
                });
            var r2 = sim.ApplyChoicesAndSimulate(r1.State, new[]
            {
                    new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("step", MoveDirection.Backward, MoveIntensity.Medium))
                });
            return new[] { r1, r2 };
         }

         var run1 = RunSequence(_simulator);
         var run2 = RunSequence(_simulator);

         for (int turn = 0; turn < run1.Length; turn++)
         {
            Assert.Equal(run1[turn].State.FrameIndex, run2[turn].State.FrameIndex);
            Assert.Equal(run1[turn].State.TurnIndex, run2[turn].State.TurnIndex);
            Assert.Equal(run1[turn].State.Player1.Position, run2[turn].State.Player1.Position);
            Assert.Equal(run1[turn].State.Player2.Position, run2[turn].State.Player2.Position);
            Assert.Equal(run1[turn].FrameSnapshots.Count, run2[turn].FrameSnapshots.Count);

            for (int i = 0; i < run1[turn].FrameSnapshots.Count; i++)
            {
               AssertFighterSnapshotsEqual(run1[turn].FrameSnapshots[i].Player1, run2[turn].FrameSnapshots[i].Player1);
               AssertFighterSnapshotsEqual(run1[turn].FrameSnapshots[i].Player2, run2[turn].FrameSnapshots[i].Player2);
            }
         }
      }

      [Fact]
      public void ArenaPhysics_EnforcesBoundsAndSymmetricPushbox()
      {
         // 1. Симметричное отталкивание в центре арены
         var centerState = _simulator.CreateInitialState();
         centerState.Player1.Position = new IntVector2(-500, 0);
         centerState.Player2.Position = new IntVector2(500, 0);

         var pushResult = _simulator.ApplyChoicesAndSimulate(centerState, new[]
         {
                new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("step", MoveDirection.Forward, MoveIntensity.High)),
                new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("step", MoveDirection.Forward, MoveIntensity.High))
            });

         Assert.Equal(-SimulationConstants.FighterPushboxHalfWidth, pushResult.State.Player1.Position.X);
         Assert.Equal(SimulationConstants.FighterPushboxHalfWidth, pushResult.State.Player2.Position.X);

         // 2. Упор в левую стену арены с учётом ширины тела и отталкиванием второго бойца из угла
         var cornerState = _simulator.CreateInitialState();
         int minX = cornerState.Arena.LeftBound + SimulationConstants.FighterPushboxHalfWidth;
         cornerState.Player1.Position = new IntVector2(minX, 0);
         cornerState.Player2.Position = new IntVector2(minX + 750, 0);

         var cornerResult = _simulator.ApplyChoicesAndSimulate(cornerState, new[]
         {
                new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("step", MoveDirection.Backward, MoveIntensity.High)),
                new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("step", MoveDirection.Forward, MoveIntensity.High))
            });

         Assert.Equal(minX, cornerResult.State.Player1.Position.X);
         Assert.True(
             cornerResult.State.Player2.Position.X - cornerResult.State.Player1.Position.X >=
             SimulationConstants.FighterPushboxHalfWidth * 2);
      }

      [Fact]
      public void ApplyChoicesAndSimulate_RejectsInvalidInputsWithoutMutatingState()
      {
         var state = _simulator.CreateInitialState();

         // Отсутствует выбор второго игрока
         Assert.Throws<ArgumentException>(() =>
             _simulator.ApplyChoicesAndSimulate(state, new[]
             {
                    new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("wait"))
             }));

         // Дубликат игрока
         Assert.Throws<ArgumentException>(() =>
             _simulator.ApplyChoicesAndSimulate(state, new[]
             {
                    new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("wait")),
                    new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("step", MoveDirection.Forward, MoveIntensity.Low))
             }));

         // Нереализованное действие (Energy Wave) отклоняется
         Assert.Throws<InvalidOperationException>(() =>
             _simulator.ApplyChoicesAndSimulate(state, new[]
             {
                    new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("energy_wave")),
                    new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
             }));

         // Wait без параметров отклоняет не-дефолтное направление
         Assert.Throws<InvalidOperationException>(() =>
             _simulator.ApplyChoicesAndSimulate(state, new[]
             {
                    new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("wait", MoveDirection.Forward)),
                    new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
             }));

         // Wait без параметров отклоняет не-дефолтную интенсивность
         Assert.Throws<InvalidOperationException>(() =>
             _simulator.ApplyChoicesAndSimulate(state, new[]
             {
                    new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("wait", MoveDirection.Neutral, MoveIntensity.High)),
                    new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
             }));

         // Step с пока отключённым ArmFreeCancel отклоняется
         Assert.Throws<InvalidOperationException>(() =>
             _simulator.ApplyChoicesAndSimulate(state, new[]
             {
                    new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("step", MoveDirection.Forward, MoveIntensity.Medium, armFreeCancel: true)),
                    new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
             }));

         // Лишнее решение от игрока, у которого нет окна выбора
         var turn1 = _simulator.ApplyChoicesAndSimulate(state, new[]
         {
                new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("wait")),
                new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("step", MoveDirection.Forward, MoveIntensity.Medium))
            });

         Assert.Throws<InvalidOperationException>(() =>
             _simulator.ApplyChoicesAndSimulate(turn1.State, new[]
             {
                    new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("wait")),
                    new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
             }));

         // Попытка симулировать завершённый матч
         var finishedState = state.Clone();
         finishedState.MatchStatus = MatchStatus.Finished;
         Assert.Throws<InvalidOperationException>(() =>
             _simulator.ApplyChoicesAndSimulate(finishedState, new[]
             {
                    new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("wait")),
                    new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
             }));

         // Исходное состояние не изменилось после всех отклонённых попыток
         Assert.Equal(0, state.FrameIndex);
         Assert.Equal(1, state.TurnIndex);
         Assert.Equal(MatchStatus.Planning, state.MatchStatus);
         Assert.NotNull(state.PendingDecisionWindow);
      }

      [Fact]
      public void Timeout_ResolvesHigherHealthWinnerAndDraw()
      {
         var winState = _simulator.CreateInitialState(timeLimitFrames: 4);
         winState.Player1.Health = 85;
         winState.Player2.Health = 40;

         var winResult = _simulator.ApplyChoicesAndSimulate(winState, new[]
         {
                new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("wait")),
                new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
            });

         Assert.Equal(SimulationStopReason.MatchFinished, winResult.StopReason);
         Assert.Equal(MatchStatus.Finished, winResult.State.MatchStatus);
         Assert.Equal(0, winResult.State.RemainingMatchFrames);
         Assert.Null(winResult.NextDecisionWindow);
         Assert.Equal(MatchOutcome.TimeoutWin(PlayerId.Player1), winResult.Outcome);
         Assert.Equal(MatchEndReason.TimeExpired, winResult.Outcome.Reason);
         Assert.Contains(winResult.CombatEvents, e => e.Type == CombatEventType.Timeout && e.ActorId == PlayerId.Player1);
         Assert.Equal(FighterAnimationState.Victory, winResult.FrameSnapshots[^1].Player1.AnimationState);
         Assert.Equal(FighterAnimationState.Defeat, winResult.FrameSnapshots[^1].Player2.AnimationState);

         var drawState = _simulator.CreateInitialState(timeLimitFrames: 4);
         var drawResult = _simulator.ApplyChoicesAndSimulate(drawState, new[]
         {
                new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("wait")),
                new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
            });

         Assert.Equal(SimulationStopReason.MatchFinished, drawResult.StopReason);
         Assert.Equal(MatchOutcome.TimeoutDraw(), drawResult.Outcome);
         Assert.Equal(MatchOutcomeType.Draw, drawResult.Outcome.Type);
         Assert.Equal(MatchEndReason.TimeExpired, drawResult.Outcome.Reason);
         Assert.True(drawResult.State.IsDraw);
         Assert.Contains(drawResult.CombatEvents, e => e.Type == CombatEventType.Draw);
      }

      [Fact]
      public void FrameLimitGuard_OpensContinuationWindowAndAllowsResuming()
      {
         var limitedSimulator = new SimulationEngine(_catalog, maxFramesPerTurn: 3);
         var state = limitedSimulator.CreateInitialState();

         var limitResult = limitedSimulator.ApplyChoicesAndSimulate(state, new[]
         {
                new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("wait")),
                new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
            });

         Assert.Equal(SimulationStopReason.FrameLimitReached, limitResult.StopReason);
         Assert.Equal(3, limitResult.FrameSnapshots.Count);
         Assert.Equal(MatchStatus.Planning, limitResult.State.MatchStatus);
         Assert.NotNull(limitResult.NextDecisionWindow);
         Assert.Contains(DecisionReason.Continuation, limitResult.NextDecisionWindow!.GetPrompt(PlayerId.Player1)!.Reasons);
         Assert.Equal(limitResult.NextDecisionWindow, limitResult.FrameSnapshots[^1].ActiveDecisionWindow);

         // Приложение может штатно продолжить симуляцию оставшихся 3 кадров через Continue
         var resumed = limitedSimulator.ApplyChoicesAndSimulate(limitResult.State, new[]
         {
                new PlayerChoice(PlayerId.Player1, DecisionChoice.Continue()),
                new PlayerChoice(PlayerId.Player2, DecisionChoice.Continue())
            });

         Assert.Equal(SimulationStopReason.NextDecisionWindow, resumed.StopReason);
         Assert.Equal(3, resumed.FrameSnapshots.Count);
         Assert.Equal(6, resumed.State.FrameIndex);
         Assert.Contains(DecisionReason.Ready, resumed.NextDecisionWindow!.GetPrompt(PlayerId.Player1)!.Reasons);
      }

      [Fact]
      public void Predict_MatchesRealSimulationAndTruncatesOnFrameLimit()
      {
         var state = _simulator.CreateInitialState();
         var choices = new[]
         {
                new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("wait")),
                new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("step", MoveDirection.Forward, MoveIntensity.Medium))
            };

         var prediction = _simulator.Predict(new PredictionRequest
         {
            BaseState = state,
            HypotheticalChoices = choices
         });

         var actual = _simulator.ApplyChoicesAndSimulate(state, choices);

         Assert.False(prediction.Truncated);
         Assert.Equal(4, prediction.FrameAdvantageP1); // Wait (6f) против Step (10f) -> P1 готов на 4 кадра раньше
         Assert.Equal(actual.FrameSnapshots.Count, prediction.FrameSnapshots.Count);
         Assert.Equal(actual.NextDecisionWindow!.TurnIndex, prediction.EndpointDecisionWindow!.TurnIndex);

         for (int i = 0; i < actual.FrameSnapshots.Count; i++)
         {
            Assert.Equal(actual.FrameSnapshots[i].FrameIndex, prediction.FrameSnapshots[i].FrameIndex);
            Assert.Equal(actual.FrameSnapshots[i].Player1.Position, prediction.FrameSnapshots[i].Player1.Position);
            Assert.Equal(actual.FrameSnapshots[i].Player2.Position, prediction.FrameSnapshots[i].Player2.Position);
            Assert.Equal(actual.FrameSnapshots[i].Player2.AnimationState, prediction.FrameSnapshots[i].Player2.AnimationState);
         }

         // Проверка усечения прогноза по FrameLimit
         var truncated = _simulator.Predict(new PredictionRequest
         {
            BaseState = state,
            HypotheticalChoices = choices,
            FrameLimit = 3
         });

         Assert.True(truncated.Truncated);
         Assert.Equal(3, truncated.FrameSnapshots.Count);
         Assert.Null(truncated.EndpointDecisionWindow);
         Assert.Null(truncated.FrameAdvantageP1);
      }
      [Fact]
      public void FrameDisplacement_TracksActualMovementAfterWallClampAndPushbox()
      {
         var state = _simulator.CreateInitialState();
         int minX = state.Arena.LeftBound + SimulationConstants.FighterPushboxHalfWidth;
         state.Player1.Position = new IntVector2(minX, 0);

         var result = _simulator.ApplyChoicesAndSimulate(state, new[]
         {
                new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("step", MoveDirection.Backward, MoveIntensity.High)),
                new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("step", MoveDirection.Forward, MoveIntensity.Medium))
            });

         // P1 упёрся в левую стену: намеченная скорость -140, фактическое смещение 0
         Assert.Equal(-SimulationConstants.StepHighSpeedPerFrame, result.FrameSnapshots[0].Player1.Velocity.X);
         Assert.Equal(0, result.FrameSnapshots[0].Player1.FrameDisplacement.X);

         // P2 свободно движется влево: фактическое смещение совпадает со скоростью -100
         Assert.Equal(-SimulationConstants.StepMediumSpeedPerFrame, result.FrameSnapshots[0].Player2.Velocity.X);
         Assert.Equal(-SimulationConstants.StepMediumSpeedPerFrame, result.FrameSnapshots[0].Player2.FrameDisplacement.X);
      }

      [Fact]
      public void MoveFrame_StateFrame_And_MovePhase_ProgressAcrossDecisionWindows()
      {
         var state = _simulator.CreateInitialState();

         var turn1 = _simulator.ApplyChoicesAndSimulate(state, new[]
         {
                new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("wait")),
                new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("step", MoveDirection.Forward, MoveIntensity.Medium))
            });

         // Кадр 1 (индекс 0): выполнен 1-й кадр Step, фаза для следующего шага остаётся Active
         var p2Frame1 = turn1.FrameSnapshots[0].Player2;
         Assert.Equal(1, p2Frame1.MoveFrame);
         Assert.Equal(1, p2Frame1.StateFrame);
         Assert.Equal(MovePhase.Active, p2Frame1.MovePhase);

         // Кадр 6 (конец хода 1): P1 завершил Wait (сброс в 0/None), P2 на 6-м кадре Step
         var p1Frame6 = turn1.FrameSnapshots[5].Player1;
         var p2Frame6 = turn1.FrameSnapshots[5].Player2;
         Assert.Null(p1Frame6.CurrentActionId);
         Assert.Equal(0, p1Frame6.MoveFrame);
         Assert.Equal(0, p1Frame6.StateFrame);
         Assert.Equal(MovePhase.None, p1Frame6.MovePhase);

         Assert.Equal("step", p2Frame6.CurrentActionId);
         Assert.Equal(6, p2Frame6.MoveFrame);
         Assert.Equal(6, p2Frame6.StateFrame);
         Assert.Equal(MovePhase.Active, p2Frame6.MovePhase);

         // Продолжение хода 2: P2 доигрывает кадры 7..10 Step между окнами решений
         var turn2 = _simulator.ApplyChoicesAndSimulate(turn1.State, new[]
         {
                new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("wait"))
            });

         // Кадр 8 (второй кадр turn2): последний активный шаг выполнен -> переход в Recovery
         var p2Frame8 = turn2.FrameSnapshots[1].Player2;
         Assert.Equal(8, p2Frame8.MoveFrame);
         Assert.Equal(8, p2Frame8.StateFrame);
         Assert.Equal(MovePhase.Recovery, p2Frame8.MovePhase);
         Assert.Equal(-SimulationConstants.StepMediumSpeedPerFrame, p2Frame8.FrameDisplacement.X);

         // Кадр 9: Recovery — смещение уже 0
         var p2Frame9 = turn2.FrameSnapshots[2].Player2;
         Assert.Equal(9, p2Frame9.MoveFrame);
         Assert.Equal(MovePhase.Recovery, p2Frame9.MovePhase);
         Assert.Equal(0, p2Frame9.FrameDisplacement.X);

         // Кадр 10: Step завершён, сброс в готовность
         var p2Frame10 = turn2.FrameSnapshots[3].Player2;
         Assert.Null(p2Frame10.CurrentActionId);
         Assert.Equal(0, p2Frame10.MoveFrame);
         Assert.Equal(0, p2Frame10.StateFrame);
         Assert.Equal(MovePhase.None, p2Frame10.MovePhase);
      }

      [Fact]
      public void ArenaPhysics_PreservesSideOrder_WhenFightersCrossEachOtherHorizontally()
      {
         var state = _simulator.CreateInitialState();
         // P1 слева от P2 (previousDx = +100), при встречном Step High без фиксации порядка dx меняет знак в 1-м кадре
         state.Player1.Position = new IntVector2(-350, 0);
         state.Player2.Position = new IntVector2(-250, 0);

         var result = _simulator.ApplyChoicesAndSimulate(state, new[]
         {
                new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("step", MoveDirection.Forward, MoveIntensity.High)),
                new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("step", MoveDirection.Forward, MoveIntensity.High))
            });

         Assert.True(result.State.Player1.Position.X < result.State.Player2.Position.X);
         Assert.True(
             result.State.Player2.Position.X - result.State.Player1.Position.X >=
             SimulationConstants.FighterPushboxHalfWidth * 2);
         Assert.Equal(FacingDirection.Right, result.State.Player1.Facing);
         Assert.Equal(FacingDirection.Left, result.State.Player2.Facing);
      }

      [Fact]
      public void Predict_WithStopAtNextDecisionFalse_RunsFullFrameLimitWithoutTruncation()
      {
         var state = _simulator.CreateInitialState();
         var prediction = _simulator.Predict(new PredictionRequest
         {
            BaseState = state,
            HypotheticalChoices = new[]
             {
                    new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("wait")),
                    new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("step", MoveDirection.Forward, MoveIntensity.Medium))
                },
            FrameLimit = 10,
            StopAtNextDecision = false
         });

         Assert.False(prediction.Truncated);
         Assert.Equal(10, prediction.FrameSnapshots.Count);
         Assert.NotNull(prediction.EndpointDecisionWindow);
         Assert.True(prediction.EndpointDecisionWindow!.RequiresPlayer(PlayerId.Player1));
         Assert.True(prediction.EndpointDecisionWindow.RequiresPlayer(PlayerId.Player2));
         Assert.Equal(0, prediction.FrameAdvantageP1);
      }
   }
}