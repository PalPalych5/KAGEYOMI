using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using Kageyomi.Core;
using Kageyomi.Core.Multiplayer;
using System.Net.Sockets;

namespace Kageyomi.Core.Tests
{
   public class LanMultiplayerTests
   {
      private static async Task WaitUntilAsync(Func<bool> condition, int timeoutMs = 5000)
      {
         var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
         while (!condition())
         {
            if (DateTime.UtcNow > deadline)
               throw new TimeoutException("Условие не выполнилось за отведённое время.");

            await Task.Delay(10);
         }
      }

      private static async Task<(LanMatchHost Host, LanMatchClient Client)> ConnectLoopbackAsync(
          int timeLimitFrames = SimulationConstants.DefaultMatchTimeLimitFrames)
      {
         var host = new LanMatchHost("HostPlayer", timeLimitFrames: timeLimitFrames);
         var client = new LanMatchClient("ClientPlayer");
         host.StartListening(IPAddress.Loopback, port: 0);

         var acceptTask = host.AcceptClientAsync();
         await client.ConnectAsync("127.0.0.1", host.BoundPort);
         await acceptTask;

         return (host, client);
      }

      [Fact]
      public async Task Handshake_RejectsIncompatibleProtocolVersion()
      {
         await using var host = new LanMatchHost("Host");
         await using var client = new LanMatchClient("Client");
         host.StartListening(IPAddress.Loopback, port: 0);

         var acceptTask = host.AcceptClientAsync();
         await Assert.ThrowsAsync<InvalidOperationException>(() =>
             client.ConnectAsync("127.0.0.1", host.BoundPort, protocolVersionOverride: 999));

         await Assert.ThrowsAsync<InvalidOperationException>(() => acceptTask);
         Assert.Equal(NetworkSessionStatus.Faulted, client.Status);
      }

      private sealed class FaultingSimulator : IGameSimulator
      {
         private readonly SimulationEngine _inner = new();

         public GameState CreateInitialState(int timeLimitFrames = SimulationConstants.DefaultMatchTimeLimitFrames) =>
             _inner.CreateInitialState(timeLimitFrames);

         public FrameSnapshot CreateSnapshot(GameState state, System.Collections.Generic.IReadOnlyList<CombatEvent>? events = null) =>
             _inner.CreateSnapshot(state, events);

         public System.Collections.Generic.IReadOnlyList<AvailableChoice> GetAvailableChoices(GameState state, PlayerId playerId) =>
             _inner.GetAvailableChoices(state, playerId);

         public ValidationResult ValidateChoice(GameState state, PlayerId playerId, DecisionChoice choice) =>
             _inner.ValidateChoice(state, playerId, choice);

         public SimulationResult ApplyChoicesAndSimulate(GameState state, System.Collections.Generic.IReadOnlyList<PlayerChoice> choices) =>
             throw new InvalidOperationException("Simulated engine failure.");

         public PredictionResult Predict(PredictionRequest request) =>
             _inner.Predict(request);
      }

      private static void AssertMatchRecordsEqual(MatchRecord expected, MatchRecord actual)
      {
         Assert.Equal(expected.RulesetVersion, actual.RulesetVersion);
         Assert.Equal(expected.Outcome, actual.Outcome);
         Assert.Equal(expected.InitialState.FrameIndex, actual.InitialState.FrameIndex);
         Assert.Equal(expected.InitialState.TurnIndex, actual.InitialState.TurnIndex);
         Assert.Equal(expected.InitialState.RemainingMatchFrames, actual.InitialState.RemainingMatchFrames);
         Assert.Equal(expected.InitialState.Arena, actual.InitialState.Arena);
         Assert.Equal(expected.InitialState.Player1.Position, actual.InitialState.Player1.Position);
         Assert.Equal(expected.InitialState.Player2.Position, actual.InitialState.Player2.Position);

         Assert.Equal(expected.DecisionLog, actual.DecisionLog);
         Assert.Equal(expected.CombatEvents, actual.CombatEvents);
         Assert.Equal(expected.FrameSnapshots.Count, actual.FrameSnapshots.Count);

         for (int i = 0; i < expected.FrameSnapshots.Count; i++)
         {
            var e = expected.FrameSnapshots[i];
            var a = actual.FrameSnapshots[i];
            Assert.Equal(e.FrameIndex, a.FrameIndex);
            Assert.Equal(e.TurnIndex, a.TurnIndex);
            Assert.Equal(e.RemainingMatchFrames, a.RemainingMatchFrames);
            Assert.Equal(e.MatchStatus, a.MatchStatus);
            Assert.Equal(e.Outcome, a.Outcome);
            AssertFighterSnapshotsEqual(e.Player1, a.Player1);
            AssertFighterSnapshotsEqual(e.Player2, a.Player2);
            Assert.Equal<ProjectileSnapshot>(e.Projectiles, a.Projectiles);
            Assert.Equal<CombatEvent>(e.Events, a.Events);
         }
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
      public async Task LoopbackMatch_HidesChoiceBeforeResolution_SupportsAsymmetricTurns_AndKeepsIdenticalMatchRecord()
      {
         var (host, client) = await ConnectLoopbackAsync(timeLimitFrames: 10);
         await using var _h = host;
         await using var _c = client;

         Assert.Equal(NetworkSessionStatus.InMatch, host.Status);
         Assert.Equal(NetworkSessionStatus.InMatch, client.Status);
         Assert.Equal(PlayerId.Player1, host.LocalPlayerId);
         Assert.Equal(PlayerId.Player2, client.LocalPlayerId);

         var hostSubmit = await host.SubmitLocalChoiceAsync(1, 0, DecisionChoice.StartMove("wait"));
         Assert.True(hostSubmit.IsValid);
         await WaitUntilAsync(() => client.IsOpponentReady);
         Assert.Equal(0, client.CurrentSnapshot!.FrameIndex);
         Assert.True(client.IsAwaitingLocalChoice);

         var simulator = new SimulationEngine();
         var clientPred = simulator.Predict(new PredictionRequest
         {
            BaseState = client.GetPublicStateCopy()!,
            HypotheticalChoices = new[]
            {
               new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("wait")),
               new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("step", MoveDirection.Forward, MoveIntensity.Medium))
            }
         });

         var clientResolved = new TaskCompletionSource<NetworkResolvedTurn>(TaskCreationOptions.RunContinuationsAsynchronously);
         client.TurnResolved += t => clientResolved.TrySetResult(t);

         var clientSubmit = await client.SubmitLocalChoiceAsync(1, 0, DecisionChoice.StartMove("step", MoveDirection.Forward, MoveIntensity.Medium));
         Assert.True(clientSubmit.IsValid);

         var turn1 = await clientResolved.Task.WaitAsync(TimeSpan.FromSeconds(5));
         await WaitUntilAsync(() => host.CurrentSnapshot!.FrameIndex == 6);

         Assert.Equal(clientPred.FrameSnapshots.Count, turn1.FrameSnapshots.Count);
         Assert.Equal(clientPred.FinalState!.Player2.Position, turn1.FinalSnapshot.Player2.Position);

         Assert.True(host.IsAwaitingLocalChoice);
         Assert.False(client.IsAwaitingLocalChoice);

         var turn2Tcs = new TaskCompletionSource<NetworkResolvedTurn>(TaskCreationOptions.RunContinuationsAsynchronously);
         client.TurnResolved += t => turn2Tcs.TrySetResult(t);
         Assert.True((await host.SubmitLocalChoiceAsync(2, 6, DecisionChoice.StartMove("wait"))).IsValid);

         var turn2 = await turn2Tcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
         Assert.Equal(10, turn2.FinalSnapshot.FrameIndex);
         await WaitUntilAsync(() => host.IsFinished && client.IsFinished);

         AssertMatchRecordsEqual(host.GetMatchRecordCopy()!, client.GetMatchRecordCopy()!);
      }

      [Fact]
      public async Task Host_SubmitLocalChoiceAsync_ReturnsFailure_WhenSimulationThrows()
      {
         await using var host = new LanMatchHost("Host", simulator: new FaultingSimulator());
         await using var client = new LanMatchClient("Client");
         host.StartListening(IPAddress.Loopback, port: 0);

         var acceptTask = host.AcceptClientAsync();
         await client.ConnectAsync("127.0.0.1", host.BoundPort);
         await acceptTask;

         Assert.True((await client.SubmitLocalChoiceAsync(1, 0, DecisionChoice.StartMove("wait"))).IsValid);
         await WaitUntilAsync(() => host.IsOpponentReady);

         var hostResult = await host.SubmitLocalChoiceAsync(1, 0, DecisionChoice.StartMove("wait"));

         Assert.False(hostResult.IsValid);
         Assert.Contains("Simulated engine failure", hostResult.ErrorMessage);
         Assert.Equal(NetworkSessionStatus.Faulted, host.Status);
         Assert.False(string.IsNullOrWhiteSpace(host.LastError));
      }

      [Fact]
      public async Task Client_DisconnectDuringHandshake_CancelsConnect_AndPreventsParallelOrRepeatConnect()
      {
         var listener = new TcpListener(IPAddress.Loopback, 0);
         listener.Start(backlog: 1);
         int port = ((IPEndPoint)listener.LocalEndpoint).Port;

         using var serverAcceptCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
         var acceptedTask = listener.AcceptTcpClientAsync(serverAcceptCts.Token);

         await using var client = new LanMatchClient("Client");
         var connectTask = client.ConnectAsync("127.0.0.1", port);

         await WaitUntilAsync(() => client.Status == NetworkSessionStatus.Handshaking);

         // Параллельное повторное подключение должно отклоняться
         await Assert.ThrowsAsync<InvalidOperationException>(() =>
             client.ConnectAsync("127.0.0.1", port));

         // Отключение во время рукопожатия должно отменить ConnectAsync и оставить статус Disconnected
         await client.DisconnectAsync("Отмена пользователем.");
         await Assert.ThrowsAnyAsync<OperationCanceledException>(() => connectTask.WaitAsync(TimeSpan.FromSeconds(5)));
         Assert.Equal(NetworkSessionStatus.Disconnected, client.Status);

         // Повторное подключение после отключения также запрещено
         await Assert.ThrowsAsync<InvalidOperationException>(() =>
             client.ConnectAsync("127.0.0.1", port));

         try
         {
            using var peer = await acceptedTask;
         }
         catch
         {
         }
         listener.Stop();
      }

      [Fact]
      public async Task ConcurrentDisconnectAndDispose_FinishCleanlyWithoutDeadlockOrObjectDisposed()
      {
         var (host, client) = await ConnectLoopbackAsync();

         Assert.True((await host.SubmitLocalChoiceAsync(1, 0, DecisionChoice.StartMove("wait"))).IsValid);
         Assert.True((await client.SubmitLocalChoiceAsync(1, 0, DecisionChoice.StartMove("wait"))).IsValid);
         await WaitUntilAsync(() => host.CurrentSnapshot!.FrameIndex == 6 && client.CurrentSnapshot!.FrameIndex == 6);

         await Task.WhenAll(
             host.DisconnectAsync("Закрытие."),
             host.DisposeAsync().AsTask(),
             client.DisconnectAsync("Закрытие."),
             client.DisposeAsync().AsTask()).WaitAsync(TimeSpan.FromSeconds(5));

         Assert.Equal(NetworkSessionStatus.Disconnected, host.Status);
         Assert.Equal(NetworkSessionStatus.Disconnected, client.Status);
      }

      [Fact]
      public async Task Rematch_RequiresBothPlayers_AndResetsMatchOnBothSides()
      {
         var (host, client) = await ConnectLoopbackAsync(timeLimitFrames: 6);
         await using var _h = host;
         await using var _c = client;

         await host.SubmitLocalChoiceAsync(1, 0, DecisionChoice.StartMove("wait"));
         await client.SubmitLocalChoiceAsync(1, 0, DecisionChoice.StartMove("wait"));

         await WaitUntilAsync(() => host.IsFinished && client.IsFinished);
         Assert.Equal(MatchEndReason.TimeExpired, host.CurrentSnapshot!.Outcome.Reason);
         Assert.Equal(MatchEndReason.TimeExpired, client.CurrentSnapshot!.Outcome.Reason);

         // Запрос реванша только от клиента ещё не перезапускает матч
         await client.RequestRematchAsync();
         await WaitUntilAsync(() => host.OpponentRematchRequested);
         Assert.True(host.IsFinished);

         // После согласия хоста матч синхронно перезапускается у обоих участников
         await host.RequestRematchAsync();
         await WaitUntilAsync(() =>
             host.Status == NetworkSessionStatus.InMatch &&
             client.Status == NetworkSessionStatus.InMatch &&
             host.CurrentSnapshot!.FrameIndex == 0 &&
             client.CurrentSnapshot!.FrameIndex == 0);

         Assert.Empty(host.GetMatchRecordCopy()!.FrameSnapshots);
         Assert.Empty(client.GetMatchRecordCopy()!.FrameSnapshots);
      }

      [Fact]
      public async Task Disconnect_NotifiesPeerWithoutHanging()
      {
         var (host, client) = await ConnectLoopbackAsync();
         await using var _h = host;
         await using var _c = client;

         var hostDisconnected = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
         host.Disconnected += r => hostDisconnected.TrySetResult(r);

         await client.DisconnectAsync("Выход из матча.");

         string reason = await hostDisconnected.Task.WaitAsync(TimeSpan.FromSeconds(5));
         Assert.Equal(NetworkSessionStatus.Disconnected, host.Status);
         Assert.False(string.IsNullOrWhiteSpace(reason));
      }

      [Fact]
      public async Task InvalidChoiceOnClient_IsRejectedWithoutBreakingSession()
      {
         var (host, client) = await ConnectLoopbackAsync();
         await using var _h = host;
         await using var _c = client;

         // Energy Wave при нулевом Super отклоняется
         var invalid = await client.SubmitLocalChoiceAsync(1, 0, DecisionChoice.StartMove("energy_wave"));
         Assert.False(invalid.IsValid);
         Assert.Equal(UnavailableReason.InsufficientSuper, invalid.Reason);
         Assert.True(client.IsAwaitingLocalChoice);

         // После отказа игрок может нормально отправить валидную команду
         var valid = await client.SubmitLocalChoiceAsync(1, 0, DecisionChoice.StartMove("wait"));
         Assert.True(valid.IsValid);
      }
      [Fact]
      public async Task Host_AcceptClientAsync_RejectsConcurrentCalls()
      {
         await using var host = new LanMatchHost("Host");
         host.StartListening(IPAddress.Loopback, port: 0);

         using var acceptCts = new CancellationTokenSource();
         var firstAcceptTask = host.AcceptClientAsync(acceptCts.Token);

         // Параллельный вызов AcceptClientAsync должен быть отклонён немедленно
         await Assert.ThrowsAsync<InvalidOperationException>(() => host.AcceptClientAsync(acceptCts.Token));

         acceptCts.Cancel();
         await Assert.ThrowsAnyAsync<OperationCanceledException>(() => firstAcceptTask);
         Assert.Equal(NetworkSessionStatus.Disconnected, host.Status);
      }

      [Fact]
      public async Task Client_DoesNotResurrectSession_WhenMessagesArriveAfterDisconnect()
      {
         var (host, client) = await ConnectLoopbackAsync();
         await using var _h = host;
         await using var _c = client;

         var simulator = new SimulationEngine();
         var initialRecord = client.GetMatchRecordCopy()!;
         var dummyState = NetworkMapper.ToDto(initialRecord.InitialState);
         var dummySnapshot = NetworkMapper.ToDto(simulator.CreateSnapshot(initialRecord.InitialState));

         await client.DisconnectAsync("Пользователь вышел из игры.");
         Assert.Equal(NetworkSessionStatus.Disconnected, client.Status);

         // Сообщение TurnResolved, пришедшее после отключения, не должно переводить сессию в Finished
         var dummyTurn = new TurnResolvedPayload(
             NetworkMapper.ToDto(initialRecord.InitialState.PendingDecisionWindow!),
             Array.Empty<PlayerChoiceDto>(),
             new[] { dummySnapshot },
             Array.Empty<CombatEventDto>(),
             dummyState,
             SimulationStopReason.MatchFinished,
             new MatchOutcomeDto(MatchOutcomeType.Draw, null, MatchEndReason.DoubleKnockout));

         client.HandleTurnResolved(dummyTurn);
         Assert.Equal(NetworkSessionStatus.Disconnected, client.Status);

         // Сообщение RematchStarted, пришедшее после отключения, не должно переводить сессию в InMatch
         var dummyRematch = new RematchStartedPayload(dummyState, dummySnapshot);
         client.HandleRematchStarted(dummyRematch);
         Assert.Equal(NetworkSessionStatus.Disconnected, client.Status);
      }
      [Fact]
      public async Task NetworkSerialization_PreservesCumulativeDIHorizontalApplied()
      {
         var catalog = new DefaultActionCatalog();
         var simulator = new SimulationEngine(catalog);

         // 1. Проверка маппинга граничных значений ±DIMaxHorizontalCumulative
         var sampleState = simulator.CreateInitialState();
         sampleState.Player1.CumulativeDIHorizontalApplied = SimulationConstants.DIMaxHorizontalCumulative;
         sampleState.Player2.CumulativeDIHorizontalApplied = -SimulationConstants.DIMaxHorizontalCumulative;

         var roundTripped = NetworkMapper.ToDomain(NetworkMapper.ToDto(sampleState), catalog);
         Assert.Equal(SimulationConstants.DIMaxHorizontalCumulative, roundTripped.Player1.CumulativeDIHorizontalApplied);
         Assert.Equal(-SimulationConstants.DIMaxHorizontalCumulative, roundTripped.Player2.CumulativeDIHorizontalApplied);

         // 2. Проверка синхронизации накопленного DI по TCP в реальном loopback-матче
         var (host, client) = await ConnectLoopbackAsync();
         await using var _h = host;
         await using var _c = client;

         // Сближаем бойцов через Step High (P1 и P2), чтобы Uppercut гарантированно достал
         Assert.True((await host.SubmitLocalChoiceAsync(1, 0, DecisionChoice.StartMove("step", MoveDirection.Forward, MoveIntensity.High))).IsValid);
         Assert.True((await client.SubmitLocalChoiceAsync(1, 0, DecisionChoice.StartMove("step", MoveDirection.Forward, MoveIntensity.High))).IsValid);
         await WaitUntilAsync(() => host.CurrentSnapshot!.FrameIndex == 10 && client.CurrentSnapshot!.FrameIndex == 10);

         // P1 бьёт Uppercut (активен на кадре 17), P2 ждёт (6 кадров -> кадр 16, затем ещё раз ждёт)
         Assert.True((await host.SubmitLocalChoiceAsync(2, 10, DecisionChoice.StartMove("uppercut"))).IsValid);
         Assert.True((await client.SubmitLocalChoiceAsync(2, 10, DecisionChoice.StartMove("wait"))).IsValid);
         await WaitUntilAsync(() => host.CurrentSnapshot!.FrameIndex == 16 && client.CurrentSnapshot!.FrameIndex == 16);

         Assert.True((await client.SubmitLocalChoiceAsync(3, 16, DecisionChoice.StartMove("wait"))).IsValid);
         await WaitUntilAsync(() => host.CurrentSnapshot!.FrameIndex == 17 && client.CurrentSnapshot!.FrameIndex == 17);

         // На кадре 17 у P2 открыто окно HitReaction -> выбираем DI вправо, после чего P1 доигрывает Recovery до кадра 35
         Assert.True((await client.SubmitLocalChoiceAsync(4, 17, DecisionChoice.ReactWithDI(DIDirection.Right))).IsValid);
         await WaitUntilAsync(() => host.CurrentSnapshot!.FrameIndex == 35 && client.CurrentSnapshot!.FrameIndex == 35);

         var hostDI = host.GetPublicStateCopy()!.Player2.CumulativeDIHorizontalApplied;
         var clientDI = client.GetPublicStateCopy()!.Player2.CumulativeDIHorizontalApplied;

         Assert.True(hostDI > 0);
         Assert.Equal(hostDI, clientDI);
      }
   }
}