using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using Kageyomi.Core;
using Kageyomi.Core.Multiplayer;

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

      [Fact]
      public async Task LoopbackMatch_HidesChoiceBeforeResolution_SupportsAsymmetricTurns_AndKeepsIdenticalMatchRecord()
      {
         var (host, client) = await ConnectLoopbackAsync();
         await using var _h = host;
         await using var _c = client;

         Assert.Equal(NetworkSessionStatus.InMatch, host.Status);
         Assert.Equal(NetworkSessionStatus.InMatch, client.Status);
         Assert.Equal(PlayerId.Player1, host.LocalPlayerId);
         Assert.Equal(PlayerId.Player2, client.LocalPlayerId);

         // Ход 1: хост подтверждает Wait раньше клиента — клиент видит только IsOpponentReady (без команды хоста)
         var hostSubmit = await host.SubmitLocalChoiceAsync(1, 0, DecisionChoice.StartMove("wait"));
         Assert.True(hostSubmit.IsValid);
         await WaitUntilAsync(() => client.IsOpponentReady);
         Assert.Equal(0, client.CurrentSnapshot!.FrameIndex);
         Assert.True(client.IsAwaitingLocalChoice);

         // Клиент проверяет локальный прогноз через публичную копию состояния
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

         // Прогноз клиента совпадает с авторитетным расчётом хоста
         Assert.Equal(clientPred.FrameSnapshots.Count, turn1.FrameSnapshots.Count);
         Assert.Equal(clientPred.FinalState!.Player2.Position, turn1.FinalSnapshot.Player2.Position);

         // Асимметричное окно на кадре 6: действует только хост (Player1)
         Assert.True(host.IsAwaitingLocalChoice);
         Assert.False(client.IsAwaitingLocalChoice);

         var turn2Tcs = new TaskCompletionSource<NetworkResolvedTurn>(TaskCreationOptions.RunContinuationsAsynchronously);
         client.TurnResolved += t => turn2Tcs.TrySetResult(t);
         Assert.True((await host.SubmitLocalChoiceAsync(2, 6, DecisionChoice.StartMove("wait"))).IsValid);

         var turn2 = await turn2Tcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
         Assert.Equal(10, turn2.FinalSnapshot.FrameIndex);

         var hostRecord = host.GetMatchRecordCopy()!;
         var clientRecord = client.GetMatchRecordCopy()!;
         Assert.Equal(hostRecord.DecisionLog.Count, clientRecord.DecisionLog.Count);
         Assert.Equal(hostRecord.FrameSnapshots.Count, clientRecord.FrameSnapshots.Count);
         Assert.Equal(hostRecord.FrameSnapshots[^1].Player1.Position, clientRecord.FrameSnapshots[^1].Player1.Position);
         Assert.Equal(hostRecord.FrameSnapshots[^1].Player2.Position, clientRecord.FrameSnapshots[^1].Player2.Position);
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
   }
}