using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Kageyomi.Core;
using Kageyomi.Core.Multiplayer;
using Xunit;

namespace Kageyomi.Core.Tests
{
   public class LanMultiplayerTests
   {
      private static CancellationToken TestToken => TestContext.Current.CancellationToken;

      private static async Task WaitUntilAsync(Func<bool> condition, int timeoutMs = 5000)
      {
         var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
         while (!condition())
         {
            if (DateTime.UtcNow > deadline)
               throw new TimeoutException("Условие не выполнилось за отведённое время.");

            await Task.Delay(10, TestToken);
         }
      }

      private static async Task<(LanMatchHost Host, LanMatchClient Client)> ConnectLoopbackAsync(
          int timeLimitFrames = SimulationConstants.DefaultMatchTimeLimitFrames)
      {
         var host = new LanMatchHost("HostPlayer", timeLimitFrames: timeLimitFrames);
         var client = new LanMatchClient("ClientPlayer");
         try
         {
            host.StartListening(IPAddress.Loopback, port: 0);
            var acceptTask = host.AcceptClientAsync(cancellationToken: TestToken);
            await client.ConnectAsync("127.0.0.1", host.BoundPort, cancellationToken: TestToken);
            await acceptTask;
            return (host, client);
         }
         catch
         {
            await client.DisposeAsync();
            await host.DisposeAsync();
            throw;
         }
      }

      [Fact]
      public async Task Handshake_RejectsIncompatibleProtocolVersion()
      {
         await using var host = new LanMatchHost("Host");
         await using var client = new LanMatchClient("Client");
         host.StartListening(IPAddress.Loopback, port: 0);

         var acceptTask = host.AcceptClientAsync(cancellationToken: TestToken);
         await Assert.ThrowsAsync<InvalidOperationException>(() =>
             client.ConnectAsync("127.0.0.1", host.BoundPort, protocolVersionOverride: 999, cancellationToken: TestToken));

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

         var hostSubmit = await host.SubmitLocalChoiceAsync(1, 0, DecisionChoice.StartMove("wait"), TestToken);
         Assert.True(hostSubmit.IsValid);
         await WaitUntilAsync(() => client.IsOpponentReady);
         Assert.Equal(0, client.CurrentSnapshot!.FrameIndex);
         Assert.True(client.IsAwaitingLocalChoice);

         var simulator = new SimulationEngine();
         var clientPred = simulator.Predict(new PredictionRequest
         {
            BaseState = client.GetPublicStateCopy()!,
            HypotheticalChoices =
            [
               new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("wait")),
               new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("step", MoveDirection.Forward, MoveIntensity.Medium))
            ]
         });

         var clientResolved = new TaskCompletionSource<ResolvedTurn>(TaskCreationOptions.RunContinuationsAsynchronously);
         client.TurnResolved += t => clientResolved.TrySetResult(t);

         var clientSubmit = await client.SubmitLocalChoiceAsync(1, 0, DecisionChoice.StartMove("step", MoveDirection.Forward, MoveIntensity.Medium), TestToken);
         Assert.True(clientSubmit.IsValid);

         var turn1 = await clientResolved.Task.WaitAsync(TimeSpan.FromSeconds(5), TestToken);
         await WaitUntilAsync(() => host.CurrentSnapshot!.FrameIndex == 6);

         Assert.Equal(clientPred.FrameSnapshots.Count, turn1.FrameSnapshots.Count);
         Assert.Equal(clientPred.FinalState!.Player2.Position, turn1.FinalSnapshot.Player2.Position);

         Assert.True(host.IsAwaitingLocalChoice);
         Assert.False(client.IsAwaitingLocalChoice);

         var turn2Tcs = new TaskCompletionSource<ResolvedTurn>(TaskCreationOptions.RunContinuationsAsynchronously);
         client.TurnResolved += t => turn2Tcs.TrySetResult(t);
         Assert.True((await host.SubmitLocalChoiceAsync(2, 6, DecisionChoice.StartMove("wait"), TestToken)).IsValid);

         var turn2 = await turn2Tcs.Task.WaitAsync(TimeSpan.FromSeconds(5), TestToken);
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

         var acceptTask = host.AcceptClientAsync(cancellationToken: TestToken);
         await client.ConnectAsync("127.0.0.1", host.BoundPort, cancellationToken: TestToken);
         await acceptTask;

         Assert.True((await client.SubmitLocalChoiceAsync(1, 0, DecisionChoice.StartMove("wait"), TestToken)).IsValid);
         await WaitUntilAsync(() => host.IsOpponentReady);

         var hostResult = await host.SubmitLocalChoiceAsync(1, 0, DecisionChoice.StartMove("wait"), TestToken);

         Assert.False(hostResult.IsValid);
         Assert.Contains("Simulated engine failure", hostResult.ErrorMessage);
         Assert.Equal(NetworkSessionStatus.Faulted, host.Status);
         Assert.False(string.IsNullOrWhiteSpace(host.LastError));
      }

      [Fact]
      public async Task Client_DisconnectDuringHandshake_CancelsConnect_AndPreventsParallelOrRepeatConnect()
      {
         using var listener = new TcpListener(IPAddress.Loopback, 0);
         listener.Start(backlog: 1);
         int port = ((IPEndPoint)listener.LocalEndpoint).Port;

         using var serverAcceptCts = CancellationTokenSource.CreateLinkedTokenSource(TestToken);
         serverAcceptCts.CancelAfter(TimeSpan.FromSeconds(5));

         await using var client = new LanMatchClient("Client");
         var connectTask = client.ConnectAsync("127.0.0.1", port, cancellationToken: TestToken);
         using var peer = await listener.AcceptTcpClientAsync(serverAcceptCts.Token);

         await WaitUntilAsync(() => client.Status == NetworkSessionStatus.Handshaking);

         // Параллельное повторное подключение должно отклоняться
         await Assert.ThrowsAsync<InvalidOperationException>(() =>
             client.ConnectAsync("127.0.0.1", port, cancellationToken: TestToken));

         // Отключение во время рукопожатия должно отменить ConnectAsync и оставить статус Disconnected
         await client.DisconnectAsync("Отмена пользователем.");
         await Assert.ThrowsAnyAsync<OperationCanceledException>(() => connectTask.WaitAsync(TimeSpan.FromSeconds(5), TestToken));
         TestToken.ThrowIfCancellationRequested();
         Assert.Equal(NetworkSessionStatus.Disconnected, client.Status);

         // Повторное подключение после отключения также запрещено
         await Assert.ThrowsAsync<InvalidOperationException>(() =>
             client.ConnectAsync("127.0.0.1", port, cancellationToken: TestToken));
      }

      // Контролируем реальный TCP reset и закрытие дескрипторов через internal TransportClient.
      private static TcpClient? Transport(LanMatchClient client) => client.TransportClient;

      private static TcpClient? Transport(LanMatchHost host) => host.TransportClient;

      [Theory]
      [InlineData(true, false, false)]
      [InlineData(false, false, false)]
      [InlineData(true, true, false)]
      [InlineData(false, true, false)]
      [InlineData(true, true, true)]
      [InlineData(false, true, true)]
      public async Task ReadFailure_PreservesFirstOutcomeAndReleasesSocket(
          bool onHost, bool disconnectFirst, bool malformedFrame)
      {
         var (host, client) = await ConnectLoopbackAsync();
         await using var hostLifetime = host;
         await using var clientLifetime = client;
         INetworkMatchSession session = onHost ? host : client;
         var socket = (onHost ? Transport(host) : Transport(client))!.Client;
         var peer = (onHost ? Transport(client) : Transport(host))!;
         var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
         var ended = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
         int notifications = 0;
         session.Disconnected += reason =>
         {
            Interlocked.Increment(ref notifications);
            ended.TrySetResult(reason);
         };

         Task closing = Task.CompletedTask;
         try
         {
            if (disconnectFirst)
            {
               closing = onHost
                   ? host.DisconnectAsync("local", (_, _) => release.Task)
                   : client.DisconnectAsync("local", (_, _) => release.Task);
               Assert.False(closing.IsCompleted);
            }

            if (malformedFrame)
               await peer.GetStream().WriteAsync(new byte[4], TestToken); // нулевая длина пакета
            else
            {
               peer.Client.LingerState = new LingerOption(true, 0);
               peer.Client.Close(0);
            }

            var reason = await ended.Task.WaitAsync(TimeSpan.FromSeconds(5), TestToken);
            if (disconnectFirst && !malformedFrame)
            {
               Assert.Equal(NetworkSessionStatus.Disconnected, session.Status);
               Assert.Equal("local", reason);
               Assert.Null(session.LastError);
            }
            else
            {
               Assert.Equal(NetworkSessionStatus.Faulted, session.Status);
               Assert.Equal(reason, session.LastError);
               if (malformedFrame)
                  Assert.Contains("Недопустимая длина", reason);
            }
         }
         finally
         {
            release.TrySetResult();
         }

         await closing.WaitAsync(TimeSpan.FromSeconds(5), TestToken);
         var outcome = (session.Status, session.LastError);
         await session.DisconnectAsync();
         await session.DisposeAsync();
         Assert.Equal(outcome, (session.Status, session.LastError));
         Assert.Equal(1, notifications);
         Assert.True(socket.SafeHandle.IsClosed);
      }

      [Fact]
      public async Task BothPeers_DisconnectAndDisposeWhileSendsPending_NotifyOnce()
      {
         var (host, client) = await ConnectLoopbackAsync();
         await using var hostLifetime = host;
         await using var clientLifetime = client;
         var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
         var hostSocket = Transport(host)!.Client;
         var clientSocket = Transport(client)!.Client;
         int hostEvents = 0, clientEvents = 0;
         host.Disconnected += _ => Interlocked.Increment(ref hostEvents);
         client.Disconnected += _ => Interlocked.Increment(ref clientEvents);

         var all = Task.WhenAll(
             host.DisconnectAsync(null, (_, _) => release.Task),
             client.DisconnectAsync(null, (_, _) => release.Task),
             host.DisposeAsync().AsTask(), client.DisposeAsync().AsTask());
         release.SetResult();
         await all.WaitAsync(TimeSpan.FromSeconds(5), TestToken);

         Assert.Equal(NetworkSessionStatus.Disconnected, host.Status);
         Assert.Equal(NetworkSessionStatus.Disconnected, client.Status);
         Assert.Equal(1, hostEvents);
         Assert.Equal(1, clientEvents);
         Assert.True(hostSocket.SafeHandle.IsClosed);
         Assert.True(clientSocket.SafeHandle.IsClosed);
      }


      [Fact]
      public async Task OldDisconnectCannotCloseReopenedHost()
      {
         var (host, client) = await ConnectLoopbackAsync();
         await using var hostLifetime = host;
         await using var clientLifetime = client;
         var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
         var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
         host.Disconnected += _ => ended.TrySetResult();
         var oldClose = host.DisconnectAsync(null, (_, _) => release.Task);
         try
         {
            await client.DisconnectAsync();
            await ended.Task.WaitAsync(TimeSpan.FromSeconds(5), TestToken);
            host.StartListening(IPAddress.Loopback, 0);
         }
         finally
         {
            release.TrySetResult();
         }
         await oldClose.WaitAsync(TimeSpan.FromSeconds(5), TestToken);
         Assert.Equal(NetworkSessionStatus.Listening, host.Status);
         await using var next = new LanMatchClient("Next");
         var accept = host.AcceptClientAsync(cancellationToken: TestToken);
         await next.ConnectAsync("127.0.0.1", host.BoundPort, cancellationToken: TestToken);
         await accept;
         Assert.Equal(NetworkSessionStatus.InMatch, host.Status);
      }

      [Fact]
      public async Task BrokenPipeSendingDisconnect_PreservesLocalClose()
      {
         var (host, client) = await ConnectLoopbackAsync();
         await using var hostLifetime = host;
         await using var clientLifetime = client;
         var brokenPipe = new IOException("Broken pipe", new SocketException((int)SocketError.Shutdown));
         await client.DisconnectAsync("local", (_, _) => Task.FromException(brokenPipe));
         Assert.Equal(NetworkSessionStatus.Disconnected, client.Status);
         Assert.Equal(DisconnectKind.SessionClosed, client.DisconnectKind);
         Assert.Null(client.LastError);
      }

      [Fact]
      public async Task NonSocketIoFailureDuringDisconnectIsNotSuppressed()
      {
         var (host, client) = await ConnectLoopbackAsync();
         await using var hostLifetime = host;
         await using var clientLifetime = client;
         await client.DisconnectAsync(null, (_, _) => Task.FromException(new IOException("storage")));
         Assert.Equal(NetworkSessionStatus.Faulted, client.Status);
         Assert.Equal("storage", client.LastError);
      }

      [Fact]
      public async Task ConcurrentDisconnectAndDispose_FinishCleanlyWithoutDeadlockOrObjectDisposed()
      {
         var (host, client) = await ConnectLoopbackAsync();

         Assert.True((await host.SubmitLocalChoiceAsync(1, 0, DecisionChoice.StartMove("wait"), TestToken)).IsValid);
         Assert.True((await client.SubmitLocalChoiceAsync(1, 0, DecisionChoice.StartMove("wait"), TestToken)).IsValid);
         await WaitUntilAsync(() => host.CurrentSnapshot!.FrameIndex == 6 && client.CurrentSnapshot!.FrameIndex == 6);

         await Task.WhenAll(
             host.DisconnectAsync("Закрытие."),
             host.DisposeAsync().AsTask(),
             client.DisconnectAsync("Закрытие."),
             client.DisposeAsync().AsTask()).WaitAsync(TimeSpan.FromSeconds(5), TestToken);

         Assert.Equal(NetworkSessionStatus.Disconnected, host.Status);
         Assert.Equal(NetworkSessionStatus.Disconnected, client.Status);
      }

      [Fact]
      public async Task Rematch_RequiresBothPlayers_AndResetsMatchOnBothSides()
      {
         var (host, client) = await ConnectLoopbackAsync(timeLimitFrames: 6);
         await using var _h = host;
         await using var _c = client;

         await host.SubmitLocalChoiceAsync(1, 0, DecisionChoice.StartMove("wait"), TestToken);
         await client.SubmitLocalChoiceAsync(1, 0, DecisionChoice.StartMove("wait"), TestToken);

         await WaitUntilAsync(() => host.IsFinished && client.IsFinished);
         Assert.Equal(MatchEndReason.TimeExpired, host.CurrentSnapshot!.Outcome.Reason);
         Assert.Equal(MatchEndReason.TimeExpired, client.CurrentSnapshot!.Outcome.Reason);

         // Запрос реванша только от клиента ещё не перезапускает матч
         await client.RequestRematchAsync(TestToken);
         await WaitUntilAsync(() => host.OpponentRematchRequested);
         Assert.True(host.IsFinished);

         // После согласия хоста матч синхронно перезапускается у обоих участников
         await host.RequestRematchAsync(TestToken);
         await WaitUntilAsync(() =>
             host.Status == NetworkSessionStatus.InMatch &&
             client.Status == NetworkSessionStatus.InMatch &&
             host.CurrentSnapshot!.FrameIndex == 0 &&
             client.CurrentSnapshot!.FrameIndex == 0);

         var hostFrame0 = Assert.Single(host.GetMatchRecordCopy()!.FrameSnapshots);
         var clientFrame0 = Assert.Single(client.GetMatchRecordCopy()!.FrameSnapshots);
         Assert.Equal(0, hostFrame0.FrameIndex);
         Assert.Equal(0, clientFrame0.FrameIndex);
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

         string reason = await hostDisconnected.Task.WaitAsync(TimeSpan.FromSeconds(5), TestToken);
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
         var invalid = await client.SubmitLocalChoiceAsync(1, 0, DecisionChoice.StartMove("energy_wave"), TestToken);
         Assert.False(invalid.IsValid);
         Assert.Equal(UnavailableReason.InsufficientSuper, invalid.Reason);
         Assert.True(client.IsAwaitingLocalChoice);

         // После отказа игрок может нормально отправить валидную команду
         var valid = await client.SubmitLocalChoiceAsync(1, 0, DecisionChoice.StartMove("wait"), TestToken);
         Assert.True(valid.IsValid);
      }
      [Fact]
      public async Task Host_AcceptClientAsync_RejectsConcurrentCalls()
      {
         await using var host = new LanMatchHost("Host");
         host.StartListening(IPAddress.Loopback, port: 0);

         using var acceptCts = CancellationTokenSource.CreateLinkedTokenSource(TestToken);
         var firstAcceptTask = host.AcceptClientAsync(cancellationToken: acceptCts.Token);

         // Параллельный вызов AcceptClientAsync должен быть отклонён немедленно
         await Assert.ThrowsAsync<InvalidOperationException>(() => host.AcceptClientAsync(cancellationToken: acceptCts.Token));

         acceptCts.Cancel();
         await Assert.ThrowsAnyAsync<OperationCanceledException>(() => firstAcceptTask);
         TestToken.ThrowIfCancellationRequested();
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
         var dummySnapshot = simulator.CreateSnapshot(initialRecord.InitialState);

         await client.DisconnectAsync("Пользователь вышел из игры.");
         Assert.Equal(NetworkSessionStatus.Disconnected, client.Status);

         // Сообщение TurnResolved, пришедшее после отключения, не должно переводить сессию в Finished
         var dummyTurn = new TurnResolvedPayload(
             initialRecord.InitialState.PendingDecisionWindow!,
             [],
             [dummySnapshot],
             [],
             dummyState,
             SimulationStopReason.MatchFinished,
             MatchOutcome.DoubleKnockout());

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

         var roundTripped = NetworkMapper.ToDomain(NetworkMapper.ToDto(sampleState));
         Assert.Equal(SimulationConstants.DIMaxHorizontalCumulative, roundTripped.Player1.CumulativeDIHorizontalApplied);
         Assert.Equal(-SimulationConstants.DIMaxHorizontalCumulative, roundTripped.Player2.CumulativeDIHorizontalApplied);

         // 2. Проверка синхронизации накопленного DI по TCP в реальном loopback-матче
         var (host, client) = await ConnectLoopbackAsync();
         await using var _h = host;
         await using var _c = client;

         // Сближаем бойцов через Step High (P1 и P2), чтобы Uppercut гарантированно достал
         Assert.True((await host.SubmitLocalChoiceAsync(1, 0, DecisionChoice.StartMove("step", MoveDirection.Forward, MoveIntensity.High), TestToken)).IsValid);
         Assert.True((await client.SubmitLocalChoiceAsync(1, 0, DecisionChoice.StartMove("step", MoveDirection.Forward, MoveIntensity.High), TestToken)).IsValid);
         await WaitUntilAsync(() => host.CurrentSnapshot!.FrameIndex == 10 && client.CurrentSnapshot!.FrameIndex == 10);

         // P1 бьёт Uppercut (активен на кадре 17), P2 ждёт (6 кадров -> кадр 16, затем ещё раз ждёт)
         Assert.True((await host.SubmitLocalChoiceAsync(2, 10, DecisionChoice.StartMove("uppercut"), TestToken)).IsValid);
         Assert.True((await client.SubmitLocalChoiceAsync(2, 10, DecisionChoice.StartMove("wait"), TestToken)).IsValid);
         await WaitUntilAsync(() => host.CurrentSnapshot!.FrameIndex == 16 && client.CurrentSnapshot!.FrameIndex == 16);

         Assert.True((await client.SubmitLocalChoiceAsync(3, 16, DecisionChoice.StartMove("wait"), TestToken)).IsValid);
         await WaitUntilAsync(() => host.CurrentSnapshot!.FrameIndex == 17 && client.CurrentSnapshot!.FrameIndex == 17);

         // На кадре 17 у P2 открыто окно HitReaction -> выбираем DI вправо, после чего P1 доигрывает Recovery до кадра 35
         Assert.True((await client.SubmitLocalChoiceAsync(4, 17, DecisionChoice.ReactWithDI(DIDirection.Right), TestToken)).IsValid);
         await WaitUntilAsync(() => host.CurrentSnapshot!.FrameIndex == 35 && client.CurrentSnapshot!.FrameIndex == 35);

         var hostDI = host.GetPublicStateCopy()!.Player2.CumulativeDIHorizontalApplied;
         var clientDI = client.GetPublicStateCopy()!.Player2.CumulativeDIHorizontalApplied;

         Assert.True(hostDI > 0);
         Assert.Equal(hostDI, clientDI);
      }

      [Fact]
      public async Task Client_DisconnectDuringHandshake_ImmediatelyOnHandshakingState_CancelsReliably()
      {
         for (int i = 0; i < 30; i++)
         {
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start(backlog: 1);
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;

            await using var client = new LanMatchClient("Client");
            int disconnectStarted = 0;
            int disconnectedEvents = 0;
            Task disconnectTask = Task.CompletedTask;
            client.Disconnected += _ => Interlocked.Increment(ref disconnectedEvents);
            client.StateChanged += () =>
            {
               if (client.Status == NetworkSessionStatus.Handshaking &&
                   Interlocked.Exchange(ref disconnectStarted, 1) == 0)
               {
                  disconnectTask = Task.Run(() => client.DisconnectAsync("Отмена при переходе в Handshaking."));
               }
            };

            var connectTask = client.ConnectAsync("127.0.0.1", port, cancellationToken: TestToken);
            using var peer = await listener.AcceptTcpClientAsync(TestToken);

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                connectTask.WaitAsync(TimeSpan.FromSeconds(5), TestToken));
            await disconnectTask.WaitAsync(TimeSpan.FromSeconds(5), TestToken);

            Assert.Equal(NetworkSessionStatus.Disconnected, client.Status);
            Assert.Null(client.LastError);
            Assert.Equal(1, disconnectedEvents);
            Assert.Null(Transport(client));
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                client.ConnectAsync("127.0.0.1", port, cancellationToken: TestToken));
         }
      }

      [Fact]
      public async Task Client_DisconnectAfterServerReadsHello_CancelsConnectAndReleasesSocket()
      {
         using var listener = new TcpListener(IPAddress.Loopback, 0);
         listener.Start(backlog: 1);
         int port = ((IPEndPoint)listener.LocalEndpoint).Port;

         await using var client = new LanMatchClient("Client");
         int disconnectedEvents = 0;
         client.Disconnected += _ => Interlocked.Increment(ref disconnectedEvents);

         var connectTask = client.ConnectAsync("127.0.0.1", port, cancellationToken: TestToken);
         using var peer = await listener.AcceptTcpClientAsync(TestToken);
         var hello = await TcpMessageFramer.ReadMessageAsync(peer.GetStream(), TestToken);
         Assert.NotNull(hello);
         Assert.Equal(NetworkMessageType.Hello, hello!.Type);

         await client.DisconnectAsync("Отмена после отправки Hello.");
         await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
             connectTask.WaitAsync(TimeSpan.FromSeconds(5), TestToken));

         Assert.Equal(NetworkSessionStatus.Disconnected, client.Status);
         Assert.Null(client.LastError);
         Assert.Equal(1, disconnectedEvents);
         Assert.Null(Transport(client));
         await Assert.ThrowsAsync<InvalidOperationException>(() =>
             client.ConnectAsync("127.0.0.1", port, cancellationToken: TestToken));
      }

      [Fact]
      public async Task Client_TransportAbortDuringHandshake_FaultsInsteadOfCanceling()
      {
         using var listener = new TcpListener(IPAddress.Loopback, 0);
         listener.Start(backlog: 1);
         int port = ((IPEndPoint)listener.LocalEndpoint).Port;

         await using var client = new LanMatchClient("Client");
         int disconnectedEvents = 0;
         client.Disconnected += _ => Interlocked.Increment(ref disconnectedEvents);

         var connectTask = client.ConnectAsync("127.0.0.1", port, cancellationToken: TestToken);
         using var peer = await listener.AcceptTcpClientAsync(TestToken);
         var hello = await TcpMessageFramer.ReadMessageAsync(peer.GetStream(), TestToken);
         Assert.NotNull(hello);

         peer.Client.LingerState = new LingerOption(true, 0);
         peer.Close();

         var ex = await Assert.ThrowsAnyAsync<Exception>(() =>
             connectTask.WaitAsync(TimeSpan.FromSeconds(5), TestToken));

         Assert.IsNotType<OperationCanceledException>(ex);
         Assert.Equal(NetworkSessionStatus.Faulted, client.Status);
         Assert.False(string.IsNullOrWhiteSpace(client.LastError));
         Assert.Equal(1, disconnectedEvents);
         Assert.Null(Transport(client));
      }

      [Fact]
      public async Task Client_HandleTurnResolved_RejectsEmptyFrameSnapshots()
      {
         var engine = new SimulationEngine();
         var state = engine.CreateInitialState();
         await using var client = new LanMatchClient("Client", engine);

         var payload = new TurnResolvedPayload(
             state.PendingDecisionWindow!,
             [],
             [],
             [],
             NetworkMapper.ToDto(state),
             SimulationStopReason.NextDecisionWindow,
             MatchOutcome.None);

         Assert.Throws<InvalidDataException>(() => client.HandleTurnResolved(payload));
      }

      [Fact]
      public async Task Client_HandleTurnResolved_RejectsNullAppliedChoicesAndInvalidEnum()
      {
         var engine = new SimulationEngine();
         var state = engine.CreateInitialState();
         var snapshot = engine.CreateSnapshot(state);
         await using var client = new LanMatchClient("Client", engine);

         var nullChoices = new TurnResolvedPayload(
             state.PendingDecisionWindow!,
             null!,
             [snapshot],
             [],
             NetworkMapper.ToDto(state),
             SimulationStopReason.NextDecisionWindow,
             MatchOutcome.None);
         Assert.Throws<InvalidDataException>(() => client.HandleTurnResolved(nullChoices));

         var badStopReason = new TurnResolvedPayload(
             state.PendingDecisionWindow!,
             [],
             [snapshot],
             [],
             NetworkMapper.ToDto(state),
             (SimulationStopReason)999,
             MatchOutcome.None);
         Assert.Throws<InvalidDataException>(() => client.HandleTurnResolved(badStopReason));
      }

      [Fact]
      public void NetworkMapper_AndFramer_RejectNullFieldsUnknownActionExtraFieldsAndInvalidEnums()
      {
         var catalog = new DefaultActionCatalog();
         var options = TcpMessageFramer.CreateOptions(catalog);

         Assert.Throws<InvalidDataException>(() => NetworkMapper.ToDomain((GameStateDto)null!));
         Assert.Throws<InvalidDataException>(() => NetworkMapper.ToDomain((PlayerChoiceDto)null!));
         Assert.Throws<InvalidDataException>(() => NetworkMapper.ToDomain((FighterStateDto)null!));

         // Неопределённый enum в виде числа должен отклоняться (allowIntegerValues: false).
         var numericEnumJson = """{"type":"MatchOutcome","winner":null,"reason":"None"}""";
         Assert.ThrowsAny<System.Text.Json.JsonException>(() =>
             System.Text.Json.JsonSerializer.Deserialize<MatchOutcome>("""{"type":999,"winner":null,"reason":"None"}""", options));
         Assert.ThrowsAny<System.Text.Json.JsonException>(() =>
             System.Text.Json.JsonSerializer.Deserialize<MatchOutcome>(numericEnumJson, options));

         // Неизвестное поле должно отклоняться (UnmappedMemberHandling.Disallow).
         Assert.ThrowsAny<System.Text.Json.JsonException>(() =>
             System.Text.Json.JsonSerializer.Deserialize<ArenaState>("""{"floorY":0,"leftBound":-18000,"rightBound":18000,"extra":1}""", options));

         // Неизвестный ActionId должен отклоняться ActionDefinitionByIdConverter.
         Assert.Throws<InvalidDataException>(() =>
             System.Text.Json.JsonSerializer.Deserialize<AvailableChoice>(
                 """{"kind":"StartMove","actionId":"nonexistent_action_id","displayName":"Name","description":"Desc"}""", options));

         // Элемент null в IReadOnlyList<T> должен отклоняться NonNullReadOnlyListConverterFactory.
         Assert.Throws<InvalidDataException>(() =>
             System.Text.Json.JsonSerializer.Deserialize<IReadOnlyList<string>>("""["ok",null]""", options));
      }

      [Fact]
      public void ProtocolV1_WireFormat_IsBidirectionallyCompatibleWithBaseline()
      {
         var catalog = new DefaultActionCatalog();
         var engine = new SimulationEngine(catalog);
         var options = TcpMessageFramer.CreateOptions(catalog);
         var state = engine.CreateInitialState();
         var snapshot = engine.CreateSnapshot(state);

         var envelope = new NetworkEnvelope
         {
            Type = NetworkMessageType.HelloAccepted,
            HelloAccepted = new HelloAcceptedPayload(
                NetworkProtocolConstants.ProtocolVersion,
                NetworkProtocolConstants.RulesetVersion,
                PlayerId.Player2,
                "Host",
                "Client",
                NetworkMapper.ToDto(state),
                snapshot)
         };

         var json = System.Text.Json.JsonSerializer.Serialize(envelope, options);
         Assert.Contains("\"actionId\":", json);
         Assert.DoesNotContain("\"action\":", json);
         Assert.DoesNotContain("\"right\":", json);
         Assert.DoesNotContain("\"top\":", json);
         Assert.DoesNotContain("\"hasArea\":", json);
         Assert.DoesNotContain("\"center\":", json);

         var roundTripped = System.Text.Json.JsonSerializer.Deserialize<NetworkEnvelope>(json, options);
         Assert.NotNull(roundTripped?.HelloAccepted);
         var rtChoice = roundTripped!.HelloAccepted!.InitialSnapshot.ActiveDecisionWindow!.Prompts[0].AvailableChoices
             .First(c => c.Action?.Id == "step");
         Assert.Equal("step", rtChoice.Action!.Id);

         // Сообщение в точном формате 804c5a8 (с "actionId") должно успешно десериализоваться.
         var baselineJson = """{"kind":"StartMove","actionId":"step","displayName":"Step","description":"Move","isAvailable":true,"unavailableReason":"None","unavailableMessage":null,"allowedDirections":["Forward","Backward"],"allowedIntensities":["Low","Medium","High"],"allowedDIDirections":[],"canArmFreeCancel":false}""";
         var parsed = System.Text.Json.JsonSerializer.Deserialize<AvailableChoice>(baselineJson, options);
         Assert.NotNull(parsed);
         Assert.Equal("step", parsed!.Action?.Id);

         // null в обязательном/non-nullable поле должен отклоняться RespectNullableAnnotations / RespectRequiredConstructorParameters.
         Assert.ThrowsAny<System.Text.Json.JsonException>(() =>
             System.Text.Json.JsonSerializer.Deserialize<AvailableChoice>(
                 """{"kind":"StartMove","actionId":"step","displayName":null,"description":"Move"}""", options));
      }
   }
}
