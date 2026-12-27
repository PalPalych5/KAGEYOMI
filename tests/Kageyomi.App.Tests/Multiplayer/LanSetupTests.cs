using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;
using Kageyomi.App.Models;
using Kageyomi.App.Multiplayer;
using Kageyomi.App.ViewModels;
using Xunit;

namespace Kageyomi.App.Tests.Multiplayer;

/// <summary>
/// Компактные проверки контрактов LAN-экранов по классам эквивалентности:
/// валидация IPv4/порта/имени, фильтрация физических интерфейсов, состояния ожидания/отмены/ошибки.
/// </summary>
public sealed class LanSetupTests
{
    private static readonly LanAddressCandidate[] SampleCandidates =
    [
        new("10.24.15.8", "Ethernet", LanAddressKind.LocalNetwork, HasDefaultGateway: true),
        new("192.168.1.10", "Wi‑Fi", LanAddressKind.LocalNetwork, HasDefaultGateway: true)
    ];

    private static LanSetupViewModel CreateHost(
        ILanMatchConnector? connector = null,
        Func<IReadOnlyList<LanAddressCandidate>>? provider = null) =>
        new(LanSetupMode.Host, connector, provider ?? (() => SampleCandidates));

    private static LanSetupViewModel CreateJoin(ILanMatchConnector? connector = null) =>
        new(LanSetupMode.Join, connector);

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("192.168.1.10")]
    public void Join_AcceptsValidIPv4(string address)
    {
        var vm = CreateJoin(new ImmediateConnector());
        vm.HostAddress = address;
        Assert.Null(vm.AddressError);
        Assert.True(vm.CanStart);
    }

    [Theory]
    [InlineData("0.0.0.0")]
    [InlineData("239.255.255.250")]
    [InlineData("255.255.255.255")]
    public void Join_RejectsUnusableHostTargets(string address)
    {
        var vm = CreateJoin(new ImmediateConnector());
        vm.HostAddress = address;
        Assert.True(vm.HasAddressError);
        Assert.Equal("Укажите адрес компьютера-хоста в локальной сети.", vm.AddressError);
        Assert.False(vm.CanStart);
    }

    [Theory]
    [InlineData("")]
    [InlineData("example.com")]
    [InlineData("256.168.1.10")]
    [InlineData("192.168.1.256")]
    [InlineData("1.2.3.4.5")]
    [InlineData("::1")]
    public void Join_RejectsMalformedAndNonIPv4(string address)
    {
        var vm = CreateJoin(new ImmediateConnector());
        vm.HostAddress = address;
        vm.MarkAddressTouched();
        Assert.True(vm.ShowAddressError);
        Assert.NotNull(vm.AddressError);
        Assert.False(vm.CanStart);
    }

    [Theory]
    [InlineData("1", 1)]
    [InlineData("65535", 65535)]
    [InlineData(" 7777 ", 7777)]
    public void Port_AcceptsValidBoundaries(string text, int expected)
    {
        var vm = CreateJoin(new ImmediateConnector());
        vm.HostAddress = "127.0.0.1";
        vm.PortText = text;
        Assert.Null(vm.PortError);
        Assert.Equal(expected, vm.ParsedPort);
        Assert.True(vm.CanStart);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("65536")]
    [InlineData("abc")]
    [InlineData("")]
    public void Port_RejectsInvalidValues(string text)
    {
        var vm = CreateHost(new ImmediateConnector());
        vm.PortText = text;
        Assert.True(vm.ShowPortError);
        Assert.Null(vm.ParsedPort);
        Assert.False(vm.CanStart);
    }

    [Fact]
    public void Name_EmptyFallsBackAndLongIsPreserved()
    {
        var host = CreateHost(new ImmediateConnector());
        host.PlayerName = "   ";
        Assert.Equal(host.DefaultPlayerName, host.EffectivePlayerName);

        var longName = new string('А', 80);
        host.PlayerName = longName;
        Assert.Equal(longName, host.EffectivePlayerName);
    }

    [Fact]
    public async Task Host_WaitCancelAndFailureAllowRetry()
    {
        var connector = new ControlledConnector();
        var vm = CreateHost(connector);

        var task = vm.SubmitPrimaryAsync();
        await connector.Started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.True(vm.IsBusy);

        vm.CancelConnection();
        await task;
        Assert.False(vm.IsBusy);

        var failing = new ControlledConnector();
        var vm2 = CreateHost(failing);
        var failTask = vm2.SubmitPrimaryAsync();
        await failing.Started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        failing.Fail(new LanConnectionException("Порт занят."));
        await failTask;
        Assert.False(vm2.IsBusy);
        Assert.Contains("Порт занят", vm2.ErrorDetail);
    }

    [Fact]
    public async Task Join_TrimmedEndpointAndSuccessEvent()
    {
        var connector = new ControlledConnector();
        var vm = CreateJoin(connector);
        LanEndpointSettings? received = null;
        vm.ConnectionSucceeded += (_, s) => received = s;

        vm.HostAddress = " 192.168.1.10 ";
        vm.PortText = " 7777 ";
        var task = vm.SubmitPrimaryAsync();
        var started = await connector.Started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal("192.168.1.10", started.Address);
        Assert.Equal(7777, started.Port);

        connector.Complete();
        await task;
        Assert.NotNull(received);
        Assert.Equal(LanSetupMode.Join, received!.Mode);
    }

    [Fact]
    public async Task WithoutConnector_DoesNotFakeSuccess()
    {
        var vm = CreateHost(connector: null);
        Assert.False(vm.CanStart);
        await vm.SubmitPrimaryAsync();
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public void NormalizeAndFilterPhysicalInterfaces_ExcludesLoopbackAndVirtual()
    {
        LanAddressCandidate?[] input =
        [
            new("127.0.0.1", "Loopback", LanAddressKind.Loopback),
            new("172.24.0.1", "vEthernet (WSL)", LanAddressKind.VirtualAdapter),
            new("192.168.1.20", "Wi‑Fi", LanAddressKind.LocalNetwork, HasDefaultGateway: false),
            new("192.168.1.20", "Ethernet", LanAddressKind.LocalNetwork, HasDefaultGateway: true),
            new("10.0.0.7", "LAN", LanAddressKind.LocalNetwork, HasDefaultGateway: true),
            null
        ];

        var normalized = LanSetupRules.NormalizeLocalAddressCandidates(input);
        Assert.Equal(["192.168.1.20", "10.0.0.7"], [.. normalized.Select(x => x.Address)]);
        Assert.Equal("Ethernet", normalized[0].InterfaceName);

        var filtered = LanSetupRules.SelectPhysicalLocalAddresses(
        [
            new LanNetworkInterfaceInfo("Ethernet", "Realtek PCIe", NetworkInterfaceType.Ethernet,
                OperationalStatus.Up, ["192.168.1.42"], HasIPv4Gateway: true),
            new LanNetworkInterfaceInfo("Tailscale", "Tailscale Tunnel", NetworkInterfaceType.Tunnel,
                OperationalStatus.Up, ["100.64.0.1"], HasIPv4Gateway: false),
        ]);
        Assert.Equal(["192.168.1.42"], [.. filtered.Select(x => x.Address)]);
    }

    [Fact]
    public async Task LanMatchConnector_DisposeAsyncIsIdempotentAndBlocksConnectAsync()
    {
        var connector = new LanMatchConnector();
        await connector.DisposeAsync();
        await connector.DisposeAsync();

        var settings = new LanEndpointSettings(LanSetupMode.Join, "Tester", "127.0.0.1", 7777);
        await Assert.ThrowsAsync<ObjectDisposedException>(() =>
            connector.ConnectAsync(settings, TestContext.Current.CancellationToken));
    }

    private sealed class ControlledConnector : ILanMatchConnector
    {
        public TaskCompletionSource<LanEndpointSettings> Started { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task ConnectAsync(LanEndpointSettings settings, CancellationToken cancellationToken)
        {
            Started.TrySetResult(settings);
            await Completion.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        public void Complete() => Completion.TrySetResult();
        public void Fail(Exception error) => Completion.TrySetException(error);
    }

    private sealed class ImmediateConnector : ILanMatchConnector
    {
        public Task ConnectAsync(LanEndpointSettings settings, CancellationToken cancellationToken) =>
            Task.CompletedTask;
    }
}
