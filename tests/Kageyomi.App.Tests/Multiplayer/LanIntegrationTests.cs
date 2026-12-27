using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Kageyomi.App.Models;
using Kageyomi.App.Models.Replay;
using Kageyomi.App.Multiplayer;
using Kageyomi.App.ViewModels;
using Kageyomi.Core;
using Kageyomi.Core.Multiplayer;
using Xunit;

namespace Kageyomi.App.Tests;

public sealed class LanIntegrationTests
{
    private static int GetFreeTcpPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static async Task ObserveTaskAsync(Task? task)
    {
        if (task is null)
            return;

        try
        {
            await task;
        }
        catch
        {
            // Гарантируем завершение отменённой или сбойной задачи до DisposeAsync коннектора.
        }
    }

    private static async Task<int> AwaitListeningOrFaultAsync(
        Task<int> listeningTask,
        Task connectTask,
        CancellationToken cancellationToken)
    {
        var completed = await Task.WhenAny(listeningTask, connectTask)
            .WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
        if (completed == connectTask)
            await connectTask;

        return await listeningTask;
    }

    private static async Task WaitUntilAsync(Func<bool> condition, int timeoutMs = 4000, string? message = null)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
                return;
            await Task.Delay(15, TestContext.Current.CancellationToken);
        }

        Assert.True(condition(), message ?? "Условие не выполнено до истечения таймаута.");
    }

    private static async Task<(LanMatchHost host, LanMatchClient client)> ConnectLoopbackPairAsync(
        string hostName = "Хост",
        string clientName = "Гость",
        int timeLimitFrames = SimulationConstants.DefaultMatchTimeLimitFrames)
    {
        var host = new LanMatchHost(hostName, timeLimitFrames: timeLimitFrames);
        host.StartListening(IPAddress.Loopback, 0);
        var port = host.BoundPort;

        var client = new LanMatchClient(clientName);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            await Task.WhenAll(
                host.AcceptClientAsync(cts.Token),
                client.ConnectAsync("127.0.0.1", port, cts.Token));
            return (host, client);
        }
        catch
        {
            await using var releaseHost = host;
            await using var releaseClient = client;
            throw;
        }
    }

    private static DecisionChoice WaitChoice() => DecisionChoice.StartMove("wait");

    private static DecisionChoice StepForwardChoice() =>
        DecisionChoice.StartMove("step", MoveDirection.Forward, MoveIntensity.Medium);

    [Fact]
    public void DefaultPort_IsAlignedBetweenCoreAndUi()
    {
        Assert.Equal(NetworkProtocolConstants.DefaultPort, LanSetupRules.DefaultPort);
        Assert.Equal(7777, NetworkProtocolConstants.DefaultPort);
    }

    [Fact]
    public async Task LanMatchConnector_ConnectsLoopbackAndTransfersOwnership()
    {
        await using var hostConnector = new LanMatchConnector();
        await using var clientConnector = new LanMatchConnector();
        var listeningPort = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        hostConnector.HostListening += port => listeningPort.TrySetResult(port);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(5));
        Task? hostTask = null;
        Task? clientTask = null;
        INetworkMatchSession? hostSession = null;
        INetworkMatchSession? clientSession = null;

        try
        {
            hostTask = hostConnector.ConnectAsync(
                new LanEndpointSettings(LanSetupMode.Host, "Алиса", string.Empty, 0),
                cts.Token);
            var port = await AwaitListeningOrFaultAsync(listeningPort.Task, hostTask, cts.Token);
            clientTask = clientConnector.ConnectAsync(
                new LanEndpointSettings(LanSetupMode.Join, "Боб", "127.0.0.1", port),
                cts.Token);

            await Task.WhenAll(hostTask, clientTask);

            Assert.True(hostConnector.TryTakeEstablishedSession(out hostSession));
            Assert.True(clientConnector.TryTakeEstablishedSession(out clientSession));
            Assert.NotNull(hostSession);
            Assert.NotNull(clientSession);
            Assert.False(hostConnector.TryTakeEstablishedSession(out _));

            Assert.Equal(NetworkSessionStatus.InMatch, hostSession!.Status);
            Assert.Equal(NetworkSessionStatus.InMatch, clientSession!.Status);
            Assert.Equal("Алиса", hostSession.HostPlayerName);
            Assert.Equal("Боб", hostSession.ClientPlayerName);
            Assert.Equal("Алиса", clientSession.HostPlayerName);
            Assert.Equal("Боб", clientSession.ClientPlayerName);
        }
        finally
        {
            cts.Cancel();
            await ObserveTaskAsync(hostTask);
            await ObserveTaskAsync(clientTask);
            if (hostSession is not null)
                await hostSession.DisposeAsync();
            if (clientSession is not null)
                await clientSession.DisposeAsync();
        }
    }

    [Fact]
    public async Task LanMatchConnector_CancellationReleasesPort()
    {
        await using var hostConnector = new LanMatchConnector();
        var listeningPort = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        hostConnector.HostListening += port => listeningPort.TrySetResult(port);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        Task? connectTask = null;
        int port;

        try
        {
            connectTask = hostConnector.ConnectAsync(
                new LanEndpointSettings(LanSetupMode.Host, "Хост", string.Empty, 0),
                cts.Token);

            port = await AwaitListeningOrFaultAsync(listeningPort.Task, connectTask, TestContext.Current.CancellationToken);
            cts.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => connectTask);
            Assert.False(hostConnector.TryTakeEstablishedSession(out _));
        }
        finally
        {
            cts.Cancel();
            await ObserveTaskAsync(connectTask);
        }

        // Порт должен быть освобождён сразу после отмены.
        using var probe = new TcpListener(IPAddress.Loopback, port);
        probe.Start();
        probe.Stop();
    }

    [Fact]
    public async Task LanMatchConnector_MapsErrorsToLanConnectionException()
    {
        var closedPort = GetFreeTcpPort();
        await using var joinConnector = new LanMatchConnector();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(5));

        var ex = await Assert.ThrowsAsync<LanConnectionException>(() =>
            joinConnector.ConnectAsync(
                new LanEndpointSettings(LanSetupMode.Join, "Гость", "127.0.0.1", closedPort),
                cts.Token));

        Assert.False(string.IsNullOrWhiteSpace(ex.Message));

        var mappedMismatch = LanMatchConnector.MapConnectionError(
            LanSetupMode.Join,
            7777,
            new InvalidOperationException("Несовместимая версия протокола."));
        Assert.Contains("протокола", mappedMismatch);

        var mappedBusy = LanMatchConnector.MapConnectionError(
            LanSetupMode.Host,
            7777,
            new SocketException((int)SocketError.AddressAlreadyInUse));
        Assert.Contains("7777", mappedBusy);
        Assert.Contains("занят", mappedBusy);

        var mappedRefused = LanMatchConnector.MapConnectionError(
            LanSetupMode.Join,
            7777,
            new SocketException((int)SocketError.ConnectionRefused));
        Assert.Contains("7777", mappedRefused);

        var mappedAccessHost = LanMatchConnector.MapConnectionError(
            LanSetupMode.Host,
            7777,
            new SocketException((int)SocketError.AccessDenied));
        Assert.Contains("7777", mappedAccessHost);
        Assert.Contains("безопасности", mappedAccessHost, StringComparison.OrdinalIgnoreCase);

        var mappedAccessJoin = LanMatchConnector.MapConnectionError(
            LanSetupMode.Join,
            7777,
            new SocketException((int)SocketError.AccessDenied));
        Assert.Contains("7777", mappedAccessJoin);
        Assert.Contains("безопасности", mappedAccessJoin, StringComparison.OrdinalIgnoreCase);

        var mappedUnreachable = LanMatchConnector.MapConnectionError(
            LanSetupMode.Join,
            7777,
            new SocketException((int)SocketError.HostUnreachable));
        Assert.Contains("одной сети", mappedUnreachable, StringComparison.OrdinalIgnoreCase);

        var mappedDown = LanMatchConnector.MapConnectionError(
            LanSetupMode.Join,
            7777,
            new IOException("iface down", new SocketException((int)SocketError.NetworkDown)));
        Assert.Contains("интерфейс", mappedDown, StringComparison.OrdinalIgnoreCase);

        var mappedTimeout = LanMatchConnector.MapConnectionError(
            LanSetupMode.Join,
            7777,
            new TimeoutException());
        Assert.Contains("время ожидания", mappedTimeout, StringComparison.OrdinalIgnoreCase);

        var mappedBadPort = LanMatchConnector.MapConnectionError(
            LanSetupMode.Join,
            0,
            new ArgumentOutOfRangeException("port"));
        Assert.Contains("порт", mappedBadPort, StringComparison.OrdinalIgnoreCase);

        var mappedBadIp = LanMatchConnector.MapConnectionError(
            LanSetupMode.Join,
            7777,
            new ArgumentException("bad ip"));
        Assert.Contains("IP-адрес", mappedBadIp, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task LanMatchConnector_ConnectsViaDiscoveredLocalAddressOrLoopback()
    {
        var candidates = LanSetupRules.DiscoverLocalAddressCandidates();
        var target = candidates.Count > 0 ? candidates[0].Address : LanSetupRules.LoopbackAddress;

        await using var hostConnector = new LanMatchConnector();
        await using var clientConnector = new LanMatchConnector();
        var listeningPort = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        hostConnector.HostListening += port => listeningPort.TrySetResult(port);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(5));
        Task? hostTask = null;
        Task? clientTask = null;
        INetworkMatchSession? hostSession = null;
        INetworkMatchSession? clientSession = null;

        try
        {
            hostTask = hostConnector.ConnectAsync(
                new LanEndpointSettings(LanSetupMode.Host, "Хост", string.Empty, 0),
                cts.Token);
            var port = await AwaitListeningOrFaultAsync(listeningPort.Task, hostTask, cts.Token);
            clientTask = clientConnector.ConnectAsync(
                new LanEndpointSettings(LanSetupMode.Join, "Гость", target, port),
                cts.Token);

            await Task.WhenAll(hostTask, clientTask);

            Assert.True(hostConnector.TryTakeEstablishedSession(out hostSession));
            Assert.True(clientConnector.TryTakeEstablishedSession(out clientSession));
            Assert.Equal(NetworkSessionStatus.InMatch, hostSession!.Status);
            Assert.Equal(NetworkSessionStatus.InMatch, clientSession!.Status);
        }
        finally
        {
            cts.Cancel();
            await ObserveTaskAsync(hostTask);
            await ObserveTaskAsync(clientTask);
            if (hostSession is not null)
                await hostSession.DisposeAsync();
            if (clientSession is not null)
                await clientSession.DisposeAsync();
        }
    }

    [Fact]
    public async Task LanMatchConnector_CanReopenSamePortAfterCancelAndAcceptClient()
    {
        await using var hostConnector = new LanMatchConnector();
        await using var clientConnector = new LanMatchConnector();
        var firstListening = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondListening = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempt = 0;
        hostConnector.HostListening += boundPort =>
        {
            if (Interlocked.Increment(ref attempt) == 1)
                firstListening.TrySetResult(boundPort);
            else
                secondListening.TrySetResult(boundPort);
        };

        using var firstCts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        using var secondCts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        secondCts.CancelAfter(TimeSpan.FromSeconds(5));
        Task? firstWait = null;
        Task? reopenTask = null;
        Task? joinTask = null;
        INetworkMatchSession? hostSession = null;
        INetworkMatchSession? clientSession = null;

        try
        {
            firstWait = hostConnector.ConnectAsync(
                new LanEndpointSettings(LanSetupMode.Host, "Хост", string.Empty, 0),
                firstCts.Token);
            var port = await AwaitListeningOrFaultAsync(firstListening.Task, firstWait, TestContext.Current.CancellationToken);
            firstCts.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => firstWait);

            reopenTask = hostConnector.ConnectAsync(
                new LanEndpointSettings(LanSetupMode.Host, "Хост", string.Empty, port),
                secondCts.Token);
            var reopenedPort = await AwaitListeningOrFaultAsync(secondListening.Task, reopenTask, secondCts.Token);
            Assert.Equal(port, reopenedPort);

            joinTask = clientConnector.ConnectAsync(
                new LanEndpointSettings(LanSetupMode.Join, "Гость", LanSetupRules.LoopbackAddress, port),
                secondCts.Token);

            await Task.WhenAll(reopenTask, joinTask);

            Assert.True(hostConnector.TryTakeEstablishedSession(out hostSession));
            Assert.True(clientConnector.TryTakeEstablishedSession(out clientSession));
            Assert.Equal(NetworkSessionStatus.InMatch, hostSession!.Status);
            Assert.Equal(NetworkSessionStatus.InMatch, clientSession!.Status);
        }
        finally
        {
            firstCts.Cancel();
            secondCts.Cancel();
            await ObserveTaskAsync(firstWait);
            await ObserveTaskAsync(reopenTask);
            await ObserveTaskAsync(joinTask);
            if (hostSession is not null)
                await hostSession.DisposeAsync();
            if (clientSession is not null)
                await clientSession.DisposeAsync();
        }
    }

    [Fact]
    public async Task BattleViewModel_LanSession_PreservesSecrecySupportsAsymmetricWindowAndMatchesRecord()
    {
        var (host, client) = await ConnectLoopbackPairAsync();
        var hostAdapter = new NetworkBattleSessionAdapter(host, a => a());
        var clientAdapter = new NetworkBattleSessionAdapter(client, a => a());
        var hostVm = new BattleViewModel(hostAdapter, () => new FramePlaybackController(), host.HostPlayerName, host.ClientPlayerName);
        var clientVm = new BattleViewModel(clientAdapter, () => new FramePlaybackController(), client.HostPlayerName, client.ClientPlayerName);

        try
        {
            Assert.True(hostVm.IsNetworked);
            Assert.True(clientVm.IsNetworked);
            Assert.False(hostVm.CanRestartInMatch);
            Assert.False(clientVm.CanRestartInMatch);
            Assert.Equal(PlayerId.Player1, hostVm.LocalPlayerId);
            Assert.Equal(PlayerId.Player2, clientVm.LocalPlayerId);

            // Точка расширения для прогнозирования (Issue #40): копия публичного состояния изолирована.
            var publicCopy = clientVm.GetPublicStateCopy();
            Assert.NotNull(publicCopy);
            Assert.NotSame(clientVm.GetPublicStateCopy(), publicCopy);

            // Хост отправляет Wait; клиент ещё не готов.
            var window = hostVm.Snapshot.ActiveDecisionWindow!;
            var hostSubmit = await hostAdapter.SubmitChoiceAsync(window.TurnIndex, window.FrameIndex, PlayerId.Player1, WaitChoice(), TestContext.Current.CancellationToken);
            Assert.True(hostSubmit.IsValid);

            await WaitUntilAsync(() => clientVm.IsOpponentReady, message: "Клиент должен увидеть готовность соперника.");
            Assert.True(hostVm.IsWaitingForOpponent);
            Assert.False(hostVm.CanEdit);
            Assert.Contains("Ожидание соперника", hostVm.ResolutionStatusText);
            Assert.True(clientVm.CanEdit);

            // Клиент отправляет Step -> возникает асимметричное окно (только у одного бойца).
            var clientSubmit = await clientAdapter.SubmitChoiceAsync(window.TurnIndex, window.FrameIndex, PlayerId.Player2, StepForwardChoice(), TestContext.Current.CancellationToken);
            Assert.True(clientSubmit.IsValid);

            await WaitUntilAsync(
                () => hostVm.Snapshot.TurnIndex > window.TurnIndex && clientVm.Snapshot.TurnIndex > window.TurnIndex,
                message: "Оба участника должны получить разрешённый ход.");
            await WaitUntilAsync(() => !hostVm.IsTurnRunning && !clientVm.IsTurnRunning);

            Assert.Equal(hostVm.Snapshot.FrameIndex, clientVm.Snapshot.FrameIndex);
            Assert.Equal(hostVm.Snapshot.Player1.Health, clientVm.Snapshot.Player1.Health);
            Assert.Equal(hostVm.Snapshot.Player2.Health, clientVm.Snapshot.Player2.Health);

            // Точка расширения для повторов (Issue #41): MatchRecord идентичен на обеих сторонах.
            var hostRecord = hostVm.GetMatchRecordCopy();
            var clientRecord = clientVm.GetMatchRecordCopy();
            Assert.NotNull(hostRecord);
            Assert.NotNull(clientRecord);
            Assert.Equal(hostRecord!.DecisionLog.Count, clientRecord!.DecisionLog.Count);
            Assert.Equal(hostRecord.FrameSnapshots.Count, clientRecord.FrameSnapshots.Count);

            // Если окно асимметричное, ровно один игрок может редактировать, другой ждёт.
            if (hostVm.Snapshot.ActiveDecisionWindow is { Prompts.Count: 1 } nextWindow)
            {
                var activeIsHost = nextWindow.Prompts[0].PlayerId == PlayerId.Player1;
                Assert.Equal(activeIsHost, hostVm.CanEdit);
                Assert.Equal(!activeIsHost, hostVm.IsWaitingForOpponent);
                Assert.Equal(!activeIsHost, clientVm.CanEdit);
                Assert.Equal(activeIsHost, clientVm.IsWaitingForOpponent);
            }
        }
        finally
        {
            await hostVm.DisposeSessionAsync();
            await clientVm.DisposeSessionAsync();
        }
    }

    [Fact]
    public async Task LanAdaptersReplayActualMatchFromHandshakeAndKeepItAcrossRematch()
    {
        var (host, client) = await ConnectLoopbackPairAsync(timeLimitFrames: 10);
        await using var hostAdapter = new NetworkBattleSessionAdapter(host, a => a());
        await using var clientAdapter = new NetworkBattleSessionAdapter(client, a => a());
        var hostInitial = hostAdapter.Snapshot;
        var clientInitial = clientAdapter.Snapshot;
        Assert.Equal(0, hostInitial.FrameIndex);
        Assert.Equal(0, clientInitial.FrameIndex);

        // Реальное LAN-рукопожатие и несимметричное окно после Wait/Step.
        var window = hostAdapter.CurrentWindow!;
        var validations = await Task.WhenAll(
            hostAdapter.SubmitChoiceAsync(window.TurnIndex, window.FrameIndex, PlayerId.Player1, WaitChoice(), TestContext.Current.CancellationToken),
            clientAdapter.SubmitChoiceAsync(window.TurnIndex, window.FrameIndex, PlayerId.Player2, StepForwardChoice(), TestContext.Current.CancellationToken));
        Assert.All(validations, validation => Assert.True(validation.IsValid));
        await WaitUntilAsync(() => hostAdapter.Snapshot.FrameIndex == 6 &&
            clientAdapter.Snapshot.FrameIndex == 6);
        Assert.True(hostAdapter.CanSubmit);
        Assert.False(clientAdapter.CanSubmit);

        window = hostAdapter.CurrentWindow!;
        Assert.True((await hostAdapter.SubmitChoiceAsync(window.TurnIndex, window.FrameIndex,
            PlayerId.Player1, WaitChoice(), TestContext.Current.CancellationToken)).IsValid);
        await WaitUntilAsync(() => hostAdapter.Snapshot.MatchStatus == MatchStatus.Finished &&
            clientAdapter.Snapshot.MatchStatus == MatchStatus.Finished);

        var hostRecord = Assert.IsType<MatchRecord>(hostAdapter.GetMatchRecordCopy());
        var clientRecord = Assert.IsType<MatchRecord>(clientAdapter.GetMatchRecordCopy());
        Assert.Same(hostInitial, hostRecord.FrameSnapshots[0]);
        Assert.Same(clientInitial, clientRecord.FrameSnapshots[0]);
        Assert.Equal(Enumerable.Range(0, 11), hostRecord.FrameSnapshots.Select(f => f.FrameIndex));
        Assert.Equal(Enumerable.Range(0, 11), clientRecord.FrameSnapshots.Select(f => f.FrameIndex));
        Assert.Equal(hostRecord.DecisionLog.ToArray(), clientRecord.DecisionLog.ToArray());
        Assert.Equal(hostRecord.CombatEvents.ToArray(), clientRecord.CombatEvents.ToArray());
        Assert.Equal(hostRecord.Outcome, clientRecord.Outcome);

        var hostReplay = new ReplayController(hostRecord, SimulationConstants.FramesPerSecond);
        var clientReplay = new ReplayController(clientRecord, SimulationConstants.FramesPerSecond);
        foreach (var replay in new[] { hostReplay, clientReplay })
        {
            replay.SetSpeed(2);
            replay.Play();
            Assert.Equal(10, replay.Advance(TimeSpan.FromSeconds(1)).Count);
            Assert.True(replay.IsAtEnd);
            Assert.False(replay.IsPlaying);
            Assert.Equal(MatchStatus.Finished, replay.CurrentFrame.MatchStatus);
        }
        Assert.Same(hostAdapter.Snapshot, hostReplay.CurrentFrame);
        Assert.Same(clientAdapter.Snapshot, clientReplay.CurrentFrame);

        await hostAdapter.RequestRematchAsync(TestContext.Current.CancellationToken);
        await WaitUntilAsync(() => clientAdapter.OpponentRematchRequested);
        await clientAdapter.RequestRematchAsync(TestContext.Current.CancellationToken);
        await WaitUntilAsync(() => hostAdapter.Snapshot.FrameIndex == 0 &&
            clientAdapter.Snapshot.FrameIndex == 0);
        foreach (var adapter in new[] { hostAdapter, clientAdapter })
        {
            var next = Assert.IsType<MatchRecord>(adapter.GetMatchRecordCopy());
            Assert.Same(adapter.Snapshot, Assert.Single(next.FrameSnapshots));
            Assert.Empty(next.DecisionLog);
            Assert.Empty(next.CombatEvents);
        }

        // Ранее открытый повтор не зависит от очистки сетевой истории.
        hostReplay.Restart();
        clientReplay.Restart();
        Assert.Same(hostInitial, hostReplay.CurrentFrame);
        Assert.Same(clientInitial, clientReplay.CurrentFrame);
        Assert.Equal(11, hostReplay.FrameCount);
        Assert.Equal(11, clientReplay.FrameCount);
    }

    [Fact]
    public async Task LanResultsOpenReplayAndAcceptedRematchClosesItOnBothSides()
    {
        var (host, client) = await ConnectLoopbackPairAsync(timeLimitFrames: 4);
        var directory = Path.Combine(Path.GetTempPath(), $"kageyomi-replay-lan-{Guid.NewGuid():N}");
        using var hostModel = new MainViewModel(Path.Combine(directory, "host.json"));
        using var clientModel = new MainViewModel(Path.Combine(directory, "client.json"));
        hostModel.StartPreparedLan(host, action => action());
        clientModel.StartPreparedLan(client, action => action());
        var hostBattle = Assert.IsType<BattleViewModel>(hostModel.Battle);
        var clientBattle = Assert.IsType<BattleViewModel>(clientModel.Battle);

        try
        {
            foreach (var battle in new[] { hostBattle, clientBattle })
            {
                battle.SelectAction(battle.ActionGroups.SelectMany(group => group.Options)
                    .Single(option => option.Key == "wait"));
                Assert.True(battle.CanLockIn);
            }

            await Task.WhenAll(hostBattle.LockInAsync(), clientBattle.LockInAsync());
            await WaitUntilAsync(() => hostBattle.IsMatchFinished && clientBattle.IsMatchFinished);

            Assert.True(hostModel.TryShowFinishedMatchResults());
            Assert.True(clientModel.TryShowFinishedMatchResults());
            Assert.True(hostModel.Results!.CanReplay);
            Assert.True(clientModel.Results!.CanReplay);

            await hostBattle.RequestRematchAsync(TestContext.Current.CancellationToken);
            await WaitUntilAsync(() => clientBattle.OpponentRematchRequested);
            Assert.True(hostModel.TryOpenReplay());
            Assert.True(clientModel.TryOpenReplay());
            var hostReplay = Assert.IsType<ReplayViewModel>(hostModel.Replay);
            var clientReplay = Assert.IsType<ReplayViewModel>(clientModel.Replay);
            Assert.Equal(5, hostReplay.FrameCount);
            Assert.Equal(5, clientReplay.FrameCount);
            Assert.Equal(hostReplay.VisualFrame, clientReplay.VisualFrame);
            Assert.Equal(host.HostPlayerName, clientReplay.BlueFighter.Name);
            hostReplay.TogglePlayback();
            clientReplay.TogglePlayback();

            await clientBattle.RequestRematchAsync(TestContext.Current.CancellationToken);
            await WaitUntilAsync(() => hostModel.CurrentScreen == AppScreen.Battle &&
                clientModel.CurrentScreen == AppScreen.Battle);
            Assert.False(hostReplay.IsPlaying);
            Assert.False(clientReplay.IsPlaying);
            Assert.Null(hostModel.Replay);
            Assert.Null(clientModel.Replay);
            Assert.Null(hostModel.Results);
            Assert.Null(clientModel.Results);
            Assert.Equal(0, hostBattle.Frame);
            Assert.Equal(0, clientBattle.Frame);
        }
        finally
        {
            await hostBattle.DisposeSessionAsync();
            await clientBattle.DisposeSessionAsync();
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task BattleViewModel_LanSession_FinishRematchAndDisconnectFlow()
    {
        var (host, client) = await ConnectLoopbackPairAsync(timeLimitFrames: 1);
        var hostAdapter = new NetworkBattleSessionAdapter(host, a => a());
        var clientAdapter = new NetworkBattleSessionAdapter(client, a => a());
        var hostVm = new BattleViewModel(hostAdapter, () => new FramePlaybackController(), host.HostPlayerName, host.ClientPlayerName);
        var clientVm = new BattleViewModel(clientAdapter, () => new FramePlaybackController(), client.HostPlayerName, client.ClientPlayerName);

        var hostResetCount = 0;
        var clientResetCount = 0;
        hostVm.MatchReset += () => hostResetCount++;
        clientVm.MatchReset += () => clientResetCount++;

        try
        {
            var window = hostVm.Snapshot.ActiveDecisionWindow!;
            await Task.WhenAll(
                hostAdapter.SubmitChoiceAsync(window.TurnIndex, window.FrameIndex, PlayerId.Player1, WaitChoice(), TestContext.Current.CancellationToken),
                clientAdapter.SubmitChoiceAsync(window.TurnIndex, window.FrameIndex, PlayerId.Player2, WaitChoice(), TestContext.Current.CancellationToken));

            await WaitUntilAsync(
                () => hostVm.IsMatchFinished && clientVm.IsMatchFinished,
                message: "Оба участника должны завершить матч.");

            var hostResults = new ResultsViewModel(hostVm.Snapshot, hostVm.PlayerOneName, hostVm.PlayerTwoName, isNetworked: true);
            var clientResults = new ResultsViewModel(clientVm.Snapshot, clientVm.PlayerOneName, clientVm.PlayerTwoName, isNetworked: true);
            Assert.Equal("Сетевой матч", hostResults.Eyebrow);
            Assert.True(hostResults.CanRequestRematch);

            // Хост запрашивает реванш -> ждёт клиента.
            await hostVm.RequestRematchAsync(TestContext.Current.CancellationToken);
            hostResults.UpdateNetworkRematchState(hostVm.LocalRematchRequested, hostVm.OpponentRematchRequested, hostVm.IsDisconnected, hostVm.TurnError);
            await WaitUntilAsync(() => clientVm.OpponentRematchRequested);
            clientResults.UpdateNetworkRematchState(clientVm.LocalRematchRequested, clientVm.OpponentRematchRequested, clientVm.IsDisconnected, clientVm.TurnError);

            Assert.False(hostResults.CanRequestRematch);
            Assert.Equal("Ожидание…", hostResults.RematchButtonLabel);
            Assert.Equal("Принять реванш", clientResults.RematchButtonLabel);

            // Клиент принимает реванш -> MatchReset у обоих.
            await clientVm.RequestRematchAsync(TestContext.Current.CancellationToken);
            await WaitUntilAsync(() => hostResetCount == 1 && clientResetCount == 1);
            Assert.False(hostVm.IsMatchFinished);
            Assert.False(clientVm.IsMatchFinished);
            Assert.Equal(0, hostVm.Snapshot.FrameIndex);
            Assert.Equal(0, clientVm.Snapshot.FrameIndex);

            // Отключение клиента во время матча -> терминальный статус у хоста без зависания.
            await clientAdapter.DisconnectAsync("Выход клиента.");
            await WaitUntilAsync(() => hostVm.IsDisconnected && hostVm.ShowTerminalStatus);
            Assert.False(hostVm.CanEdit);
            Assert.NotNull(hostVm.TurnError);

            // Если экран результатов открыт при отключении, кнопка реванша блокируется.
            clientResults.UpdateNetworkRematchState(false, false, isDisconnected: true, "Соперник отключился.");
            Assert.False(clientResults.CanRequestRematch);
            Assert.True(clientResults.HasRematchStatus);
        }
        finally
        {
            await hostVm.DisposeSessionAsync();
            await clientVm.DisposeSessionAsync();
        }
    }

    [Fact]
    public async Task MainViewModel_ProvidesConnectorToLanSetupScreensAndDisposesCleanly()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"kageyomi-lan-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var settingsPath = Path.Combine(tempDir, "settings.json");
            using var model = new MainViewModel(settingsPath);
            Assert.True(model.OpenLanHost());
            Assert.True(model.LanHostSetup.CanStart);
            Assert.True(model.CurrentScreen == AppScreen.LanHost);
            Assert.False(model.CanRestartCurrentMatch);

            var localBattle = new BattleViewModel();
            Assert.False(localBattle.IsNetworked);
            Assert.True(localBattle.CanRestartInMatch);
            Assert.Equal("Выборы собраны.", localBattle.ResolutionStatusText);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void DisconnectStatusFormatter_ReplacesTechnicalMessagesWithFriendlyCopy()
    {
        var (closedTitle, closedDetail) = NetworkBattleSessionAdapter.FormatDisconnectStatus(DisconnectKind.SessionClosed);
        Assert.Equal("Соперник покинул матч", closedTitle);
        Assert.DoesNotContain("Сессия закрыта", closedTitle);
        Assert.DoesNotContain("Сессия закрыта", closedDetail);

        var (clientLeftTitle, _) = NetworkBattleSessionAdapter.FormatDisconnectStatus(DisconnectKind.PeerLeft);
        Assert.Equal("Соперник покинул матч", clientLeftTitle);

        var (cancelTitle, cancelDetail) = NetworkBattleSessionAdapter.FormatDisconnectStatus(DisconnectKind.CancelledBeforeStart);
        Assert.Equal("Матч отменён", cancelTitle);
        Assert.False(string.IsNullOrWhiteSpace(cancelDetail));

        var (netTitle, netDetail) = NetworkBattleSessionAdapter.FormatDisconnectStatus(DisconnectKind.TransportError);
        Assert.Equal("Соединение потеряно", netTitle);
        Assert.False(string.IsNullOrWhiteSpace(netDetail));

        var (protoTitle, protoDetail) = NetworkBattleSessionAdapter.FormatDisconnectStatus(DisconnectKind.ProtocolError, "Bad payload.");
        Assert.Equal("Ошибка протокола", protoTitle);
        Assert.Equal("Bad payload.", protoDetail);
    }

    [Fact]
    public async Task LanMatchConnector_RapidCancelThenRehostOnSamePort_Succeeds()
    {
        await using var hostConnector = new LanMatchConnector();
        var firstListening = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondListening = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempt = 0;
        hostConnector.HostListening += boundPort =>
        {
            if (Interlocked.Increment(ref attempt) == 1)
                firstListening.TrySetResult(boundPort);
            else
                secondListening.TrySetResult(boundPort);
        };

        using var cts1 = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        using var cts2 = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        Task? first = null;
        Task? second = null;

        try
        {
            first = hostConnector.ConnectAsync(
                new LanEndpointSettings(LanSetupMode.Host, "Хост", string.Empty, 0),
                cts1.Token);
            var port = await AwaitListeningOrFaultAsync(firstListening.Task, first, TestContext.Current.CancellationToken);
            cts1.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);

            // Повторное создание матча на том же порту сразу после отмены не должно падать с AddressAlreadyInUse.
            second = hostConnector.ConnectAsync(
                new LanEndpointSettings(LanSetupMode.Host, "Хост", string.Empty, port),
                cts2.Token);
            var reopenedPort = await AwaitListeningOrFaultAsync(secondListening.Task, second, TestContext.Current.CancellationToken);
            Assert.Equal(port, reopenedPort);
            cts2.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second);
        }
        finally
        {
            cts1.Cancel();
            cts2.Cancel();
            await ObserveTaskAsync(first);
            await ObserveTaskAsync(second);
        }
    }

    [Fact]
    public async Task BattleViewModel_DisconnectAfterFinished_KeepsTurnErrorNullAndExposesDisconnectReason()
    {
        var (host, client) = await ConnectLoopbackPairAsync(timeLimitFrames: 1);
        var hostAdapter = new NetworkBattleSessionAdapter(host, a => a());
        var clientAdapter = new NetworkBattleSessionAdapter(client, a => a());
        var hostVm = new BattleViewModel(hostAdapter, () => new FramePlaybackController(), host.HostPlayerName, host.ClientPlayerName);
        var clientVm = new BattleViewModel(clientAdapter, () => new FramePlaybackController(), client.HostPlayerName, client.ClientPlayerName);

        try
        {
            var window = hostVm.Snapshot.ActiveDecisionWindow!;
            await Task.WhenAll(
                hostAdapter.SubmitChoiceAsync(window.TurnIndex, window.FrameIndex, PlayerId.Player1, WaitChoice(), TestContext.Current.CancellationToken),
                clientAdapter.SubmitChoiceAsync(window.TurnIndex, window.FrameIndex, PlayerId.Player2, WaitChoice(), TestContext.Current.CancellationToken));

            await WaitUntilAsync(() => hostVm.IsMatchFinished && clientVm.IsMatchFinished);

            await clientAdapter.DisconnectAsync("Сессия закрыта.");
            await WaitUntilAsync(() => hostVm.IsDisconnected);

            Assert.Null(hostVm.TurnError);
            Assert.NotNull(hostVm.NetworkDisconnectReason);
            Assert.DoesNotContain("Сессия закрыта", hostVm.NetworkDisconnectReason);
        }
        finally
        {
            await hostVm.DisposeSessionAsync();
            await clientVm.DisposeSessionAsync();
        }
    }

    [Fact]
    public async Task BattleViewModel_DisconnectDuringBattle_EnablesTerminalReturnToMenu()
    {
        var (host, client) = await ConnectLoopbackPairAsync();
        var hostAdapter = new NetworkBattleSessionAdapter(host, a => a());
        var clientAdapter = new NetworkBattleSessionAdapter(client, a => a());
        var hostVm = new BattleViewModel(hostAdapter, () => new FramePlaybackController(), host.HostPlayerName, host.ClientPlayerName);

        try
        {
            Assert.False(hostVm.CanReturnToMenuFromTerminal);
            await clientAdapter.DisconnectAsync("Сессия закрыта.");
            await WaitUntilAsync(() => hostVm.IsDisconnected && hostVm.ShowTerminalStatus);

            Assert.True(hostVm.CanReturnToMenuFromTerminal);
            Assert.Equal("Соперник покинул матч", hostVm.TerminalStatusTitle);
            Assert.Equal("Сетевое соединение завершено.", hostVm.TerminalStatusDetail);
        }
        finally
        {
            await hostVm.DisposeSessionAsync();
            await clientAdapter.DisposeAsync();
        }
    }

    [Fact]
    public async Task LanMatchConnector_SecondConnectBeforeFirstCleanupFinishes_WaitsForFirstAndSucceeds()
    {
        var firstEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowFirstExit = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondSession = new StubNetworkMatchSession();
        var attempt = 0;

        await using var connector = new LanMatchConnector(async (_, ct) =>
        {
            var current = Interlocked.Increment(ref attempt);
            if (current == 1)
            {
                firstEntered.SetResult();
                await allowFirstExit.Task.ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                throw new InvalidOperationException("Первая попытка должна быть отменена.");
            }

            secondEntered.SetResult();
            return secondSession;
        });

        using var cts1 = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        using var cts2 = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var settings = new LanEndpointSettings(LanSetupMode.Host, "Хост", string.Empty, 7777);
        Task? first = null;
        Task? second = null;

        try
        {
            first = connector.ConnectAsync(settings, cts1.Token);
            await firstEntered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

            cts1.Cancel();
            // Запускаем вторую операцию немедленно, НЕ дожидаясь завершения первой.
            second = connector.ConnectAsync(settings, cts2.Token);

            // Пока первая операция ещё не завершила очистку/выход, вторая не должна стартовать.
            Assert.False(secondEntered.Task.IsCompleted);

            allowFirstExit.SetResult();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
            await second.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

            Assert.True(secondEntered.Task.IsCompletedSuccessfully);
            Assert.True(connector.TryTakeEstablishedSession(out var taken));
            Assert.Same(secondSession, taken);
        }
        finally
        {
            allowFirstExit.TrySetResult();
            cts1.Cancel();
            cts2.Cancel();
            await ObserveTaskAsync(first);
            await ObserveTaskAsync(second);
        }
    }

    [Fact]
    public async Task LanMatchConnector_CancelThenImmediateRehostWithoutAwaitingFirst_Succeeds()
    {
        await using var hostConnector = new LanMatchConnector();
        var firstListening = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondListening = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempt = 0;
        hostConnector.HostListening += boundPort =>
        {
            if (Interlocked.Increment(ref attempt) == 1)
                firstListening.TrySetResult(boundPort);
            else
                secondListening.TrySetResult(boundPort);
        };

        using var cts1 = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        using var cts2 = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        Task? first = null;
        Task? second = null;
        int port;

        try
        {
            first = hostConnector.ConnectAsync(
                new LanEndpointSettings(LanSetupMode.Host, "Хост", string.Empty, 0),
                cts1.Token);
            port = await AwaitListeningOrFaultAsync(firstListening.Task, first, TestContext.Current.CancellationToken);

            cts1.Cancel();
            // Повторное создание на том же порту запускается сразу, до завершения first.
            second = hostConnector.ConnectAsync(
                new LanEndpointSettings(LanSetupMode.Host, "Хост", string.Empty, port),
                cts2.Token);

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
            var reopenedPort = await AwaitListeningOrFaultAsync(secondListening.Task, second, TestContext.Current.CancellationToken);
            Assert.Equal(port, reopenedPort);

            cts2.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second);
        }
        finally
        {
            cts1.Cancel();
            cts2.Cancel();
            await ObserveTaskAsync(first);
            await ObserveTaskAsync(second);
        }

        using var probe = new TcpListener(IPAddress.Loopback, port);
        probe.Start();
        probe.Stop();
    }

    [Fact]
    public async Task BattleViewModel_DisconnectDuringFinalTurnPlayback_PreservesFinishedResultAndDisablesRematch()
    {
        var initialLocal = new LocalMatchSession(timeLimitFrames: 1);
        var initialSnapshot = initialLocal.Snapshot;
        var window = initialSnapshot.ActiveDecisionWindow!;
        Assert.True(initialLocal.SubmitChoice(window.TurnIndex, window.FrameIndex, PlayerId.Player1, WaitChoice()).IsValid);
        Assert.True(initialLocal.AcceptHandoff());
        Assert.True(initialLocal.SubmitChoice(window.TurnIndex, window.FrameIndex, PlayerId.Player2, WaitChoice()).IsValid);
        var resolved = await initialLocal.ResolveAsync(TestContext.Current.CancellationToken);
        Assert.Equal(MatchStatus.Finished, resolved.FinalSnapshot.MatchStatus);
        Assert.NotEqual(MatchOutcomeType.None, resolved.FinalSnapshot.Outcome.Type);

        // Многокадровый финальный ход: промежуточный кадр ещё не завершён, финальный — Finished.
        var midFrame = initialSnapshot with { FrameIndex = initialSnapshot.FrameIndex + 1 };
        var frames = new[] { midFrame, resolved.FinalSnapshot };
        var fakeTurn = new ResolvedTurn(
            resolved.ResolvedWindow,
            resolved.AppliedChoices,
            frames,
            resolved.CombatEvents,
            resolved.StopReason,
            resolved.Outcome);

        var session = new FakeBattleSession(initialSnapshot);
        var playback = new FramePlaybackController();
        // Ставим воспроизведение на паузу, чтобы анимация гарантированно остановилась на промежуточном кадре.
        playback.SetPaused(true);
        var vm = new BattleViewModel(session, () => playback, "Хост", "Гость");

        try
        {
            // Сессия авторитетно перешла к финальному снимку, но UI ещё не доиграл кадры.
            session.Snapshot = resolved.FinalSnapshot;
            session.IsFinished = true;
            session.CanSubmit = false;
            session.RaiseTurnResolved(fakeTurn);

            Assert.True(vm.IsTurnRunning);
            Assert.NotEqual(MatchStatus.Finished, vm.Snapshot.MatchStatus);

            // Соперник отключается прямо во время анимации последнего хода.
            session.IsDisconnected = true;
            session.DisconnectReason = "Сессия закрыта.";
            session.RaiseDisconnected("Сессия закрыта.");

            Assert.True(vm.IsMatchFinished);
            Assert.Null(vm.TurnError);
            Assert.Equal(MatchStatus.Finished, vm.Snapshot.MatchStatus);
            Assert.Equal(resolved.FinalSnapshot.Outcome, vm.Snapshot.Outcome);
            Assert.True(vm.IsDisconnected);
            Assert.NotNull(vm.NetworkDisconnectReason);

            var results = new ResultsViewModel(vm.Snapshot, vm.PlayerOneName, vm.PlayerTwoName, isNetworked: true);
            results.UpdateNetworkRematchState(vm.LocalRematchRequested, vm.OpponentRematchRequested, vm.IsDisconnected, vm.NetworkDisconnectReason);
            Assert.False(results.CanRequestRematch);
            Assert.True(results.HasRematchStatus);
        }
        finally
        {
            await vm.DisposeSessionAsync();
        }
    }

    [Fact]
    public async Task BattleViewModel_SyncChoiceRejection_RestoresControlsAndPreservesErrorUntilNextEdit()
    {
        var initialSnapshot = new LocalMatchSession().Snapshot;
        var session = new FakeBattleSession(initialSnapshot)
        {
            SubmitHandler = (_, _, _, _) => Task.FromResult(
                ValidationResult.Fail(UnavailableReason.NotInDecisionWindow, "Недопустимый ход."))
        };
        var vm = new BattleViewModel(session, () => new FramePlaybackController(), "Хост", "Гость");
        try
        {
            var waitOption = vm.ActionGroups
                .SelectMany(g => g.Options)
                .First(o => o.Key == "wait");
            vm.SelectAction(waitOption);
            Assert.True(vm.CanLockIn);

            var changed = new System.Collections.Generic.List<string?>();
            vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

            await vm.LockInAsync();

            Assert.True(vm.CanEdit);
            Assert.True(vm.CanLockIn);
            Assert.Contains(nameof(BattleViewModel.CanEdit), changed);
            Assert.Contains(nameof(BattleViewModel.CanLockIn), changed);
            Assert.Equal("Недопустимый ход.", vm.ConfirmationHelp);

            // Следующее действие пользователя очищает сообщение об ошибке.
            vm.SelectAction(null);
            Assert.NotEqual("Недопустимый ход.", vm.ConfirmationHelp);
        }
        finally
        {
            await vm.DisposeSessionAsync();
        }
    }

    [Fact]
    public async Task BattleViewModel_AsyncChoiceRejected_RestoresControlsAndPreservesErrorUntilNextEdit()
    {
        var initialSnapshot = new LocalMatchSession().Snapshot;
        var session = new FakeBattleSession(initialSnapshot);
        session.SubmitHandler = (_, _, _, _) =>
        {
            session.CanSubmit = false;
            session.IsWaitingForOpponent = true;
            return Task.FromResult(ValidationResult.Ok());
        };
        var vm = new BattleViewModel(session, () => new FramePlaybackController(), "Хост", "Гость");
        try
        {
            var waitOption = vm.ActionGroups
                .SelectMany(g => g.Options)
                .First(o => o.Key == "wait");
            vm.SelectAction(waitOption);
            await vm.LockInAsync();
            Assert.False(vm.CanEdit);

            // Хост асинхронно отклоняет команду и возвращает окно решений.
            session.CanSubmit = true;
            session.IsWaitingForOpponent = false;
            session.RaiseChoiceRejected("Команда устарела.");

            Assert.True(vm.CanEdit);
            Assert.Equal("Команда устарела.", vm.ConfirmationHelp);

            // Выбор нового действия очищает ошибку.
            var newWaitOption = vm.ActionGroups
                .SelectMany(g => g.Options)
                .First(o => o.Key == "wait");
            vm.SelectAction(newWaitOption);
            Assert.NotEqual("Команда устарела.", vm.ConfirmationHelp);
        }
        finally
        {
            await vm.DisposeSessionAsync();
        }
    }

    [Fact]
    public async Task BattleViewModel_StateChangedWhenOpponentConfirms_PreservesSelectedActionAndVisualHighlight()
    {
        var initialSnapshot = new LocalMatchSession().Snapshot;
        var session = new FakeBattleSession(initialSnapshot);
        var vm = new BattleViewModel(session, () => new FramePlaybackController(), "Хост", "Гость");
        try
        {
            var stepOption = vm.ActionGroups
                .SelectMany(g => g.Options)
                .First(o => o.Key == "step");
            vm.SelectAction(stepOption);
            var forwardMedium = vm.MovementPositions.First(p => !p.IsNeutral);
            vm.SelectedPosition = forwardMedium;

            Assert.True(stepOption.IsSelected);
            Assert.Same(stepOption, vm.InspectedAction);
            Assert.Equal(forwardMedium, vm.SelectedPosition);

            // Соперник подтверждает своё решение -> приходит StateChanged, окно игрока не меняется.
            session.IsOpponentReady = true;
            session.RaiseStateChanged();

            Assert.NotNull(vm.InspectedAction);
            Assert.Equal("step", vm.InspectedAction!.Key);
            Assert.True(vm.InspectedAction.IsSelected);
            Assert.Contains(vm.InspectedAction, vm.ActionGroups.SelectMany(g => g.Options));
            Assert.False(stepOption.IsSelected);
            Assert.Equal(forwardMedium, vm.SelectedPosition);
        }
        finally
        {
            await vm.DisposeSessionAsync();
        }
    }

    [Fact]
    public async Task BattleViewModel_StateChangedWhenActionBecomesUnavailable_ClearsSelection()
    {
        var initialSnapshot = new LocalMatchSession().Snapshot;
        var session = new FakeBattleSession(initialSnapshot);
        var vm = new BattleViewModel(session, () => new FramePlaybackController(), "Хост", "Гость");
        try
        {
            var waitOption = vm.ActionGroups
                .SelectMany(g => g.Options)
                .First(o => o.Key == "wait");
            vm.SelectAction(waitOption);
            Assert.True(vm.HasSelectedAction);
            Assert.True(waitOption.IsSelected);

            // Окно решений исчезает (действие больше не доступно).
            session.CanSubmit = false;
            session.IsWaitingForOpponent = true;
            session.RaiseStateChanged();

            Assert.Null(vm.InspectedAction);
            Assert.False(vm.HasSelectedAction);
            Assert.False(waitOption.IsSelected);
        }
        finally
        {
            await vm.DisposeSessionAsync();
        }
    }

    [Fact]
    public async Task BattleViewModel_ChoiceRejectedBeforeSubmitCompletes_PreservesErrorAndRestoresControls()
    {
        var initialSnapshot = new LocalMatchSession().Snapshot;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var completion = new TaskCompletionSource<ValidationResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        int submitCalls = 0;
        var session = new FakeBattleSession(initialSnapshot)
        {
            SubmitHandler = (_, _, _, _) =>
            {
                Interlocked.Increment(ref submitCalls);
                started.TrySetResult();
                return completion.Task;
            }
        };
        var vm = new BattleViewModel(session, () => new FramePlaybackController(), "Хост", "Гость");
        try
        {
            var waitOption = vm.ActionGroups
                .SelectMany(g => g.Options)
                .First(o => o.Key == "wait");
            vm.SelectAction(waitOption);
            Assert.True(vm.CanLockIn);

            var changed = new List<string?>();
            vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

            var lockInTask = vm.LockInAsync();
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.False(lockInTask.IsCompleted);
            Assert.False(vm.CanEdit);
            Assert.False(vm.CanLockIn);

            // Хост отклоняет команду до завершения транспортной отправки.
            session.RaiseChoiceRejected("Команда отклонена хостом.");
            Assert.Equal("Команда отклонена хостом.", vm.ConfirmationHelp);
            Assert.False(vm.CanEdit);
            Assert.False(vm.CanLockIn);

            changed.Clear();
            completion.SetResult(ValidationResult.Ok());
            await lockInTask.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

            Assert.Equal("Команда отклонена хостом.", vm.ConfirmationHelp);
            Assert.True(vm.CanEdit);
            Assert.True(vm.CanLockIn);
            Assert.Contains(nameof(BattleViewModel.CanEdit), changed);
            Assert.Contains(nameof(BattleViewModel.CanLockIn), changed);
            Assert.Equal(1, submitCalls);

            // Повторная отправка — осмысленное действие, очищающее старую ошибку.
            session.SubmitHandler = (_, _, _, _) =>
            {
                Interlocked.Increment(ref submitCalls);
                return Task.FromResult(ValidationResult.Ok());
            };
            await vm.LockInAsync().WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.Equal(2, submitCalls);
            Assert.NotEqual("Команда отклонена хостом.", vm.ConfirmationHelp);
            Assert.True(vm.CanEdit);
        }
        finally
        {
            await vm.DisposeSessionAsync();
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task NetworkBattleSessionAdapter_DeliversDisconnectOnceRegardlessOfQueuedEventOrder(int order)
    {
        var initialSnapshot = new LocalMatchSession().Snapshot;
        var session = new ControllableNetworkMatchSession(initialSnapshot);
        var dispatcher = new QueuedDispatcher();
        await using var adapter = new NetworkBattleSessionAdapter(session, dispatcher.Dispatch);

        int disconnectedCount = 0;
        string? deliveredReason = null;
        int stateChangedCount = 0;
        adapter.Disconnected += reason =>
        {
            disconnectedCount++;
            deliveredReason = reason;
        };
        adapter.StateChanged += () => stateChangedCount++;

        switch (order)
        {
            case 0:
                // Ранее поставленный в очередь StateChanged выполнится уже после разрыва.
                session.RaiseStateChanged();
                session.Status = NetworkSessionStatus.Disconnected;
                session.LastError = null;
                session.RaiseDisconnected("Сессия закрыта.");
                session.RaiseStateChanged();
                break;
            case 1:
                // Состояние уже Disconnected, StateChanged поставлен раньше Disconnected.
                session.Status = NetworkSessionStatus.Disconnected;
                session.LastError = null;
                session.RaiseStateChanged();
                session.RaiseDisconnected("Сессия закрыта.");
                break;
            default:
                // Штатный порядок: Disconnected поставлен раньше StateChanged.
                session.Status = NetworkSessionStatus.Disconnected;
                session.LastError = null;
                session.RaiseDisconnected("Сессия закрыта.");
                session.RaiseStateChanged();
                break;
        }

        dispatcher.Drain();

        var (title, detail) = NetworkBattleSessionAdapter.FormatDisconnectStatus(DisconnectKind.SessionClosed);
        var expectedReason = $"{title}. {detail}";
        Assert.Equal(1, disconnectedCount);
        Assert.True(adapter.IsDisconnected);
        Assert.Equal(expectedReason, deliveredReason);
        Assert.Equal(expectedReason, adapter.DisconnectReason);
        Assert.True(stateChangedCount >= 1);

        // Повторные уведомления не доставляют событие повторно и не меняют причину.
        session.RaiseStateChanged();
        session.RaiseDisconnected("Повторное уведомление.");
        session.RaiseStateChanged();
        dispatcher.Drain();
        Assert.Equal(1, disconnectedCount);
        Assert.Equal(expectedReason, deliveredReason);
        Assert.Equal(expectedReason, adapter.DisconnectReason);
    }

    [Fact]
    public async Task NetworkBattleSessionAdapter_QueuedEventsAfterDisposeAreNotDelivered()
    {
        var initialSnapshot = new LocalMatchSession().Snapshot;
        var turn = new ResolvedTurn(
            initialSnapshot.ActiveDecisionWindow!,
            Array.Empty<PlayerChoice>(),
            new[] { initialSnapshot },
            Array.Empty<CombatEvent>(),
            SimulationStopReason.NextDecisionWindow,
            MatchOutcome.None);
        var session = new ControllableNetworkMatchSession(initialSnapshot);
        var dispatcher = new QueuedDispatcher();
        var adapter = new NetworkBattleSessionAdapter(session, dispatcher.Dispatch);

        int delivered = 0;
        adapter.StateChanged += () => delivered++;
        adapter.TurnResolved += _ => delivered++;
        adapter.ChoiceRejected += _ => delivered++;
        adapter.MatchReset += () => delivered++;
        adapter.Disconnected += _ => delivered++;

        session.RaiseStateChanged();
        session.RaiseTurnResolved(turn);
        session.RaiseChoiceRejected("Отклонено.");
        session.RaiseMatchReset();
        session.RaiseDisconnected("Сессия закрыта.");
        Assert.True(dispatcher.PendingCount >= 5);

        await adapter.DisposeAsync();
        dispatcher.Drain();

        Assert.Equal(0, delivered);
        Assert.Equal(1, session.DisposeCalls);

        // После отписки новые события сессии не должны ставиться в диспетчер.
        session.RaiseStateChanged();
        session.RaiseDisconnected("Сессия закрыта.");
        Assert.Equal(0, dispatcher.PendingCount);
        Assert.Equal(0, delivered);

        await adapter.DisposeAsync();
        Assert.Equal(1, session.DisposeCalls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NetworkBattleSessionAdapter_DisconnectDuringFinalTurnPlayback_PreservesFinishedResultAndDisablesRematch(
        bool stateChangedQueuedFirst)
    {
        var initialLocal = new LocalMatchSession(timeLimitFrames: 1);
        var initialSnapshot = initialLocal.Snapshot;
        var window = initialSnapshot.ActiveDecisionWindow!;
        Assert.True(initialLocal.SubmitChoice(window.TurnIndex, window.FrameIndex, PlayerId.Player1, WaitChoice()).IsValid);
        Assert.True(initialLocal.AcceptHandoff());
        Assert.True(initialLocal.SubmitChoice(window.TurnIndex, window.FrameIndex, PlayerId.Player2, WaitChoice()).IsValid);
        var resolved = await initialLocal.ResolveAsync(TestContext.Current.CancellationToken);
        Assert.Equal(MatchStatus.Finished, resolved.FinalSnapshot.MatchStatus);

        var midFrame = initialSnapshot with { FrameIndex = initialSnapshot.FrameIndex + 1 };
        var frames = new[] { midFrame, resolved.FinalSnapshot };
        var networkTurn = new ResolvedTurn(
            resolved.ResolvedWindow,
            resolved.AppliedChoices,
            frames,
            resolved.CombatEvents,
            resolved.StopReason,
            resolved.Outcome);

        var session = new ControllableNetworkMatchSession(initialSnapshot);
        var dispatcher = new QueuedDispatcher();
        var adapter = new NetworkBattleSessionAdapter(session, dispatcher.Dispatch);
        var playback = new FramePlaybackController();
        playback.SetPaused(true);
        var vm = new BattleViewModel(adapter, () => playback, "Хост", "Гость");

        try
        {
            session.CurrentSnapshot = resolved.FinalSnapshot;
            session.IsFinished = true;
            session.IsAwaitingLocalChoice = false;
            session.Status = NetworkSessionStatus.Finished;
            session.RaiseTurnResolved(networkTurn);
            dispatcher.Drain();

            Assert.True(vm.IsTurnRunning);
            Assert.True(playback.IsPlaying);
            Assert.NotEqual(MatchStatus.Finished, vm.Snapshot.MatchStatus);

            if (stateChangedQueuedFirst)
            {
                // Очередной StateChanged был поставлен ещё до разрыва и выполнится первым.
                session.RaiseStateChanged();
                session.Status = NetworkSessionStatus.Disconnected;
                session.LastError = null;
                session.RaiseDisconnected("Сессия закрыта.");
                session.RaiseStateChanged();
            }
            else
            {
                session.Status = NetworkSessionStatus.Disconnected;
                session.LastError = null;
                session.RaiseDisconnected("Сессия закрыта.");
                session.RaiseStateChanged();
            }

            dispatcher.Drain();

            Assert.True(vm.IsMatchFinished);
            Assert.Null(vm.TurnError);
            Assert.Equal(MatchStatus.Finished, vm.Snapshot.MatchStatus);
            Assert.Equal(resolved.FinalSnapshot.Outcome, vm.Snapshot.Outcome);
            Assert.True(vm.IsDisconnected);
            Assert.NotNull(vm.NetworkDisconnectReason);
            Assert.DoesNotContain("Сессия закрыта", vm.NetworkDisconnectReason);

            var results = new ResultsViewModel(vm.Snapshot, vm.PlayerOneName, vm.PlayerTwoName, isNetworked: true);
            results.UpdateNetworkRematchState(vm.LocalRematchRequested, vm.OpponentRematchRequested, vm.IsDisconnected, vm.NetworkDisconnectReason);
            Assert.False(results.CanRequestRematch);
            Assert.True(results.HasRematchStatus);
        }
        finally
        {
            await vm.DisposeSessionAsync();
        }
    }

    [Fact]
    public async Task NetworkBattleSessionAdapter_StateChangedBeforeFinalTurnAndDisconnect_ClearsStaleErrorAndAllowsResults()
    {
        var initialLocal = new LocalMatchSession(timeLimitFrames: 1);
        var initialSnapshot = initialLocal.Snapshot;
        var window = initialSnapshot.ActiveDecisionWindow!;
        Assert.True(initialLocal.SubmitChoice(window.TurnIndex, window.FrameIndex, PlayerId.Player1, WaitChoice()).IsValid);
        Assert.True(initialLocal.AcceptHandoff());
        Assert.True(initialLocal.SubmitChoice(window.TurnIndex, window.FrameIndex, PlayerId.Player2, WaitChoice()).IsValid);
        var resolved = await initialLocal.ResolveAsync(TestContext.Current.CancellationToken);
        Assert.Equal(MatchStatus.Finished, resolved.FinalSnapshot.MatchStatus);

        var midFrame = initialSnapshot with { FrameIndex = initialSnapshot.FrameIndex + 1 };
        var frames = new[] { midFrame, resolved.FinalSnapshot };
        var hitEvent = new CombatEvent
        {
            FrameIndex = midFrame.FrameIndex,
            Type = CombatEventType.Hit,
            ActorId = PlayerId.Player1,
            ActionId = "quick-strike",
            DamageDealt = 7
        };
        var combatEvents = resolved.CombatEvents.Concat(new[] { hitEvent }).ToArray();
        var networkTurn = new ResolvedTurn(
            resolved.ResolvedWindow,
            resolved.AppliedChoices,
            frames,
            combatEvents,
            resolved.StopReason,
            resolved.Outcome);

        var session = new ControllableNetworkMatchSession(initialSnapshot);
        var dispatcher = new QueuedDispatcher();
        var adapter = new NetworkBattleSessionAdapter(session, dispatcher.Dispatch);
        var playback = new FramePlaybackController();
        playback.SetPaused(true);
        var vm = new BattleViewModel(adapter, () => playback, "Хост", "Гость");

        try
        {
            session.CurrentSnapshot = resolved.FinalSnapshot;
            session.Status = NetworkSessionStatus.Disconnected;
            session.LastError = null;
            session.IsFinished = false;
            session.IsAwaitingLocalChoice = false;

            var changed = new List<string?>();
            bool finishedNotifiedWithClearState = false;
            vm.PropertyChanged += (_, e) =>
            {
                changed.Add(e.PropertyName);
                if (e.PropertyName == nameof(BattleViewModel.IsMatchFinished) &&
                    vm.IsMatchFinished &&
                    vm.TurnError is null)
                {
                    finishedNotifiedWithClearState = true;
                }
            };

            // Первый StateChanged обработается, когда адаптер ещё не увидел финальный ход.
            session.RaiseStateChanged();
            session.RaiseTurnResolved(networkTurn);
            session.RaiseDisconnected("Сессия закрыта.");
            Assert.Equal(3, dispatcher.PendingCount);

            dispatcher.Drain();

            Assert.True(vm.IsMatchFinished);
            Assert.Equal(MatchStatus.Finished, vm.Snapshot.MatchStatus);
            Assert.Equal(resolved.FinalSnapshot.Outcome, vm.Snapshot.Outcome);
            Assert.True(vm.HasBattleHistory);
            Assert.Contains(vm.BattleHistory, entry => entry.Damage == 7);
            Assert.Null(vm.TurnError);
            Assert.True(vm.IsDisconnected);
            Assert.NotNull(vm.NetworkDisconnectReason);
            Assert.DoesNotContain("Сессия закрыта", vm.NetworkDisconnectReason);
            Assert.True(vm.ShowTerminalStatus);
            Assert.True(vm.CanReturnToMenuFromTerminal);
            Assert.Contains(nameof(BattleViewModel.TurnError), changed);
            Assert.Contains(nameof(BattleViewModel.IsMatchFinished), changed);
            Assert.True(finishedNotifiedWithClearState);

            // Условия ShowResultsForFinishedMatch() выполнены.
            Assert.NotNull(vm.Snapshot.Outcome);
            Assert.NotEqual(MatchOutcomeType.None, vm.Snapshot.Outcome.Type);
            Assert.True(vm.IsMatchFinished && vm.TurnError is null &&
                vm.Snapshot.MatchStatus == MatchStatus.Finished);

            var results = new ResultsViewModel(vm.Snapshot, vm.PlayerOneName, vm.PlayerTwoName, isNetworked: true);
            results.UpdateNetworkRematchState(vm.LocalRematchRequested, vm.OpponentRematchRequested, vm.IsDisconnected, vm.NetworkDisconnectReason);
            Assert.False(results.CanRequestRematch);
            Assert.True(results.HasRematchStatus);
            Assert.True(results.IsDisconnected);
        }
        finally
        {
            await vm.DisposeSessionAsync();
        }
    }

    [Fact]
    public async Task NetworkBattleSessionAdapter_DisconnectDuringUnfinishedMatch_StillReportsConnectionError()
    {
        var initialSnapshot = new LocalMatchSession().Snapshot;
        var session = new ControllableNetworkMatchSession(initialSnapshot);
        var dispatcher = new QueuedDispatcher();
        var adapter = new NetworkBattleSessionAdapter(session, dispatcher.Dispatch);
        var vm = new BattleViewModel(adapter, () => new FramePlaybackController(), "Хост", "Гость");

        try
        {
            session.Status = NetworkSessionStatus.Disconnected;
            session.LastError = null;
            session.IsAwaitingLocalChoice = false;
            session.RaiseStateChanged();
            session.RaiseDisconnected("Сессия закрыта.");

            dispatcher.Drain();

            Assert.False(vm.IsMatchFinished);
            Assert.True(vm.IsDisconnected);
            Assert.NotNull(vm.TurnError);
            Assert.Equal(vm.NetworkDisconnectReason, vm.TurnError);
            Assert.DoesNotContain("Сессия закрыта", vm.TurnError);
            Assert.True(vm.ShowTerminalStatus);
            Assert.True(vm.CanReturnToMenuFromTerminal);
        }
        finally
        {
            await vm.DisposeSessionAsync();
        }
    }

    [Fact]
    public async Task BattleViewModel_DisconnectAfterFinishedMatch_DoesNotClearIndependentPlaybackError()
    {
        var initialSnapshot = new LocalMatchSession().Snapshot;
        var finishedSnapshot = initialSnapshot with
        {
            FrameIndex = initialSnapshot.FrameIndex + 5,
            MatchStatus = MatchStatus.Finished,
            Outcome = MatchOutcome.DoubleKnockout()
        };
        var turn = new ResolvedTurn(
            initialSnapshot.ActiveDecisionWindow!,
            Array.Empty<PlayerChoice>(),
            new[] { finishedSnapshot },
            Array.Empty<CombatEvent>(),
            SimulationStopReason.MatchFinished,
            finishedSnapshot.Outcome);
        var session = new FakeBattleSession(initialSnapshot) { IsNetworked = true };
        var playback = new FramePlaybackController((_, _) =>
            Task.FromException(new InvalidOperationException("playback failure")));
        var vm = new BattleViewModel(session, () => playback, "Хост", "Гость");

        try
        {
            session.Snapshot = finishedSnapshot;
            session.IsFinished = true;
            session.CanSubmit = false;
            session.RaiseTurnResolved(turn);
            Assert.Equal("Ошибка воспроизведения хода.", vm.TurnError);

            session.IsDisconnected = true;
            session.RaiseDisconnected("Сессия закрыта.");

            Assert.Equal("Ошибка воспроизведения хода.", vm.TurnError);
            Assert.Equal(MatchStatus.Finished, vm.Snapshot.MatchStatus);
            Assert.True(vm.IsMatchFinished);
            Assert.True(vm.IsDisconnected);
        }
        finally
        {
            await vm.DisposeSessionAsync();
        }
    }

    [Fact]
    public async Task BattleViewModel_DisposeSessionAsync_AwaitsAdapterDisposalStartedByStop()
    {
        var initialSnapshot = new LocalMatchSession().Snapshot;
        var disposeStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowDispose = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var session = new ControllableNetworkMatchSession(initialSnapshot)
        {
            DisposeHandler = async () =>
            {
                disposeStarted.TrySetResult();
                await allowDispose.Task.ConfigureAwait(false);
            }
        };
        var dispatcher = new QueuedDispatcher();
        var adapter = new NetworkBattleSessionAdapter(session, dispatcher.Dispatch);
        var vm = new BattleViewModel(adapter, () => new FramePlaybackController(), "Хост", "Гость");

        try
        {
            var disposeTask = vm.DisposeSessionAsync();
            await disposeStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.False(disposeTask.IsCompleted);

            allowDispose.TrySetResult();
            await disposeTask.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.Equal(1, session.DisposeCalls);
        }
        finally
        {
            allowDispose.TrySetResult();
        }
    }

    [Fact]
    public async Task BattleViewModel_CanceledNetworkTurnContinuation_DoesNotRecordOldEventsOrFramesAfterReset()
    {
        var initialSnapshot = new LocalMatchSession().Snapshot;
        var session = new FakeBattleSession(initialSnapshot) { IsNetworked = true };
        var delay = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var playback = new FramePlaybackController((_, _) => delay.Task);
        var vm = new BattleViewModel(session, () => playback, "Хост", "Гость");
        var previousContext = SynchronizationContext.Current;
        var context = new ManualSynchronizationContext();
        SynchronizationContext.SetSynchronizationContext(context);
        try
        {
            var oldFrame = initialSnapshot with { FrameIndex = initialSnapshot.FrameIndex + 1 };
            var oldEvent = new CombatEvent
            {
                FrameIndex = oldFrame.FrameIndex,
                Type = CombatEventType.Hit,
                ActorId = PlayerId.Player2,
                ActionId = "quick-strike",
                DamageDealt = 7
            };
            var turn = new ResolvedTurn(
                initialSnapshot.ActiveDecisionWindow!,
                Array.Empty<PlayerChoice>(),
                new[] { oldFrame },
                new[] { oldEvent },
                SimulationStopReason.NextDecisionWindow,
                MatchOutcome.None);

            session.RaiseTurnResolved(turn);
            Assert.True(vm.IsTurnRunning);
            delay.SetResult();
            Assert.True(context.RunNext());
            Assert.True(context.PendingCount > 0);

            // Сброс матча происходит до продолжения старого воспроизведения.
            session.Snapshot = initialSnapshot;
            session.RaiseMatchReset();
            Assert.False(vm.IsTurnRunning);
            Assert.Empty(vm.BattleHistory);
            var snapshotAfterReset = vm.Snapshot;

            while (context.RunNext())
            {
            }

            Assert.Equal(snapshotAfterReset.FrameIndex, vm.Snapshot.FrameIndex);
            Assert.Empty(vm.BattleHistory);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previousContext);
            await vm.DisposeSessionAsync();
        }
    }

    [Fact]
    public async Task BattleViewModel_CanceledPlaybackFinally_DoesNotClobberNewActiveTurnOnDisconnect()
    {
        var initialSnapshot = new LocalMatchSession().Snapshot;
        var session = new FakeBattleSession(initialSnapshot) { IsNetworked = true };
        var firstDelay = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondDelay = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int playbacks = 0;
        FramePlaybackController CreatePlayback() =>
            ++playbacks == 1
                ? new FramePlaybackController((_, _) => firstDelay.Task)
                : new FramePlaybackController((_, _) => secondDelay.Task);
        var vm = new BattleViewModel(session, CreatePlayback, "Хост", "Гость");
        var previousContext = SynchronizationContext.Current;
        var context = new ManualSynchronizationContext();
        SynchronizationContext.SetSynchronizationContext(context);
        try
        {
            var oldFrame = initialSnapshot with { FrameIndex = initialSnapshot.FrameIndex + 1 };
            var oldTurn = new ResolvedTurn(
                initialSnapshot.ActiveDecisionWindow!,
                Array.Empty<PlayerChoice>(),
                new[] { oldFrame },
                Array.Empty<CombatEvent>(),
                SimulationStopReason.NextDecisionWindow,
                MatchOutcome.None);
            session.RaiseTurnResolved(oldTurn);
            firstDelay.SetResult();
            Assert.True(context.RunNext());
            Assert.True(context.PendingCount > 0);

            // Реванш отменяет старый ход, но продолжение его finally ещё в очереди.
            session.Snapshot = initialSnapshot;
            session.RaiseMatchReset();

            var finishedSnapshot = initialSnapshot with
            {
                FrameIndex = initialSnapshot.FrameIndex + 5,
                MatchStatus = MatchStatus.Finished,
                Outcome = MatchOutcome.DoubleKnockout()
            };
            var finalTurn = new ResolvedTurn(
                initialSnapshot.ActiveDecisionWindow!,
                Array.Empty<PlayerChoice>(),
                new[] { finishedSnapshot },
                Array.Empty<CombatEvent>(),
                SimulationStopReason.MatchFinished,
                finishedSnapshot.Outcome);
            session.RaiseTurnResolved(finalTurn);
            Assert.True(vm.IsTurnRunning);

            // Старый finally не должен сбрасывать активный ход нового матча.
            Assert.True(context.RunNext());

            session.IsDisconnected = true;
            session.RaiseDisconnected("Сессия закрыта.");

            Assert.True(vm.IsMatchFinished);
            Assert.Null(vm.TurnError);
            Assert.Equal(MatchStatus.Finished, vm.Snapshot.MatchStatus);
            Assert.Equal(finishedSnapshot.Outcome, vm.Snapshot.Outcome);
        }
        finally
        {
            secondDelay.TrySetResult();
            SynchronizationContext.SetSynchronizationContext(previousContext);
            await vm.DisposeSessionAsync();
        }
    }

    private sealed class FakeBattleSession : IBattleSession
    {
        public FakeBattleSession(FrameSnapshot snapshot)
        {
            Snapshot = snapshot;
        }

        public FrameSnapshot Snapshot { get; set; }
        public DecisionWindow? CurrentWindow => Snapshot.ActiveDecisionWindow;
        public bool IsFinished { get; set; }
        public bool IsNetworked { get; set; } = true;
        public bool IsTraining => false;
        public bool IsResolving => false;
        public bool IsHandoff => false;
        public bool CanRestartInMatch => false;
        public PlayerId? LocalPlayerId { get; set; } = PlayerId.Player1;
        public PlayerId? NextPlayer => null;
        public bool CanSubmit { get; set; } = true;
        public bool CanResolve => false;
        public PlayerId? ActivePlayer => CanSubmit ? LocalPlayerId : null;
        public bool IsWaitingForOpponent { get; set; }
        public bool HasSubmittedLocalChoice { get; set; }
        public bool IsOpponentReady { get; set; }
        public bool LocalRematchRequested { get; set; }
        public bool OpponentRematchRequested { get; set; }
        public bool IsDisconnected { get; set; }
        public string? DisconnectReason { get; set; }
        public DisconnectKind DisconnectKind { get; set; }

        public Func<int, int, PlayerId, DecisionChoice, Task<ValidationResult>>? SubmitHandler { get; set; }

        public event Action? StateChanged;
        public event Action<ResolvedTurn>? TurnResolved;
        public event Action<string>? ChoiceRejected;
        public event Action? MatchReset;
        public event Action<string>? Disconnected;

        public void RaiseStateChanged() => StateChanged?.Invoke();
        public void RaiseTurnResolved(ResolvedTurn turn) => TurnResolved?.Invoke(turn);
        public void RaiseChoiceRejected(string reason) => ChoiceRejected?.Invoke(reason);
        public void RaiseMatchReset() => MatchReset?.Invoke();
        public void RaiseDisconnected(string reason) => Disconnected?.Invoke(reason);

        public Task<ValidationResult> SubmitChoiceAsync(
            int turnIndex,
            int frameIndex,
            PlayerId player,
            DecisionChoice choice,
            CancellationToken cancellationToken = default) =>
            SubmitHandler is not null
                ? SubmitHandler(turnIndex, frameIndex, player, choice)
                : Task.FromResult(ValidationResult.Ok());

        public bool AcceptHandoff() => false;
        public Task<ResolvedTurn> ResolveAsync(CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task RequestRematchAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task DeclineRematchAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task DisconnectAsync(string? reason = null) => Task.CompletedTask;
        public GameState? GetPublicStateCopy() => null;
        public MatchRecord? GetMatchRecordCopy() => null;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class StubNetworkMatchSession : INetworkMatchSession
    {
        public NetworkSessionRole Role => NetworkSessionRole.Host;
        public PlayerId LocalPlayerId => PlayerId.Player1;
        public string HostPlayerName => "Хост";
        public string ClientPlayerName => "Гость";
        public NetworkSessionStatus Status => NetworkSessionStatus.InMatch;
        public FrameSnapshot? CurrentSnapshot => null;
        public DecisionWindow? CurrentWindow => null;
        public bool IsFinished => false;
        public bool IsAwaitingLocalChoice => false;
        public bool HasSubmittedLocalChoice => false;
        public bool IsOpponentReady => false;
        public bool LocalRematchRequested => false;
        public bool OpponentRematchRequested => false;
        public string? LastError => null;
        public DisconnectKind DisconnectKind => DisconnectKind.None;

        public event Action? StateChanged { add { } remove { } }
        public event Action<ResolvedTurn>? TurnResolved { add { } remove { } }
        public event Action<string>? ChoiceRejected { add { } remove { } }
        public event Action? MatchReset { add { } remove { } }
        public event Action<string>? Disconnected { add { } remove { } }

        public GameState? GetPublicStateCopy() => null;
        public MatchRecord? GetMatchRecordCopy() => null;
        public Task<ValidationResult> SubmitLocalChoiceAsync(int turnIndex, int frameIndex, DecisionChoice choice, CancellationToken cancellationToken = default) =>
            Task.FromResult(ValidationResult.Ok());
        public Task RequestRematchAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task DeclineRematchAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task DisconnectAsync(string? reason = null) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class QueuedDispatcher
    {
        private readonly Queue<Action> _pending = new();

        public int PendingCount => _pending.Count;

        public void Dispatch(Action action) => _pending.Enqueue(action);

        public void Drain()
        {
            while (_pending.Count > 0)
                _pending.Dequeue()();
        }
    }

    private sealed class ManualSynchronizationContext : SynchronizationContext
    {
        private readonly Queue<(SendOrPostCallback Callback, object? State)> _pending = new();

        public int PendingCount => _pending.Count;

        public override void Post(SendOrPostCallback d, object? state) =>
            _pending.Enqueue((d, state));

        public override void Send(SendOrPostCallback d, object? state) => d(state);

        public bool RunNext()
        {
            if (_pending.Count == 0)
                return false;

            var (callback, state) = _pending.Dequeue();
            var previous = Current;
            SetSynchronizationContext(null);
            try
            {
                callback(state);
            }
            finally
            {
                SetSynchronizationContext(previous);
            }
            return true;
        }
    }

    private sealed class ControllableNetworkMatchSession : INetworkMatchSession
    {
        public ControllableNetworkMatchSession(FrameSnapshot initialSnapshot)
        {
            CurrentSnapshot = initialSnapshot;
            IsAwaitingLocalChoice = initialSnapshot.ActiveDecisionWindow?.RequiresPlayer(LocalPlayerId) == true;
        }

        public NetworkSessionRole Role => NetworkSessionRole.Host;
        public PlayerId LocalPlayerId => PlayerId.Player1;
        public string HostPlayerName => "Хост";
        public string ClientPlayerName => "Гость";
        public NetworkSessionStatus Status { get; set; } = NetworkSessionStatus.InMatch;
        public FrameSnapshot? CurrentSnapshot { get; set; }
        public DecisionWindow? CurrentWindow => CurrentSnapshot?.ActiveDecisionWindow;
        public bool IsFinished { get; set; }
        public bool IsAwaitingLocalChoice { get; set; }
        public bool HasSubmittedLocalChoice { get; set; }
        public bool IsOpponentReady { get; set; }
        public bool LocalRematchRequested { get; set; }
        public bool OpponentRematchRequested { get; set; }
        public string? LastError { get; set; }
        public DisconnectKind DisconnectKind { get; set; }

        public int DisconnectCalls { get; private set; }
        public int DisposeCalls { get; private set; }
        public Func<ValueTask>? DisposeHandler { get; set; }

        public event Action? StateChanged;
        public event Action<ResolvedTurn>? TurnResolved;
        public event Action<string>? ChoiceRejected;
        public event Action? MatchReset;
        public event Action<string>? Disconnected;

        public void RaiseStateChanged() => StateChanged?.Invoke();
        public void RaiseTurnResolved(ResolvedTurn turn) => TurnResolved?.Invoke(turn);
        public void RaiseChoiceRejected(string reason) => ChoiceRejected?.Invoke(reason);
        public void RaiseMatchReset() => MatchReset?.Invoke();
        public void RaiseDisconnected(string reason) => Disconnected?.Invoke(reason);

        public GameState? GetPublicStateCopy() => null;
        public MatchRecord? GetMatchRecordCopy() => null;

        public Task<ValidationResult> SubmitLocalChoiceAsync(
            int turnIndex,
            int frameIndex,
            DecisionChoice choice,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(ValidationResult.Ok());

        public Task RequestRematchAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task DeclineRematchAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task DisconnectAsync(string? reason = null)
        {
            DisconnectCalls++;
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync()
        {
            DisposeCalls++;
            return DisposeHandler is { } handler ? handler() : ValueTask.CompletedTask;
        }
    }
}
