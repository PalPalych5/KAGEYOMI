using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Kageyomi.App.Models;
using Kageyomi.App.ViewModels;
using Xunit;

namespace Kageyomi.App.Tests;

/// <summary>
/// Модель экранов LAN: поля и валидация, классификация адресов, копирование,
/// реальные состояния ожидания/подключения/отмены/ошибки через контракт коннектора.
/// Без коннектора экран ничего не имитирует и не показывает технических заглушек.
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

    // --- Исходные состояния и тексты ---

    [Fact]
    public void HostDefaults_ShowCleanFinishedCopyAndDisabledActionWithoutConnector()
    {
        var vm = CreateHost();

        Assert.Equal(LanSetupMode.Host, vm.Mode);
        Assert.True(vm.IsHost);
        Assert.False(vm.IsJoin);
        Assert.Equal("Создать матч", vm.Title);
        Assert.Equal("Создать матч", vm.ActionLabel);
        Assert.Equal("Создать матч", vm.PrimaryActionLabel);
        Assert.Equal("Передайте второму игроку адрес и порт.", vm.Subtitle);
        Assert.Equal("Игрок 1", vm.PlayerName);
        Assert.Equal("Игрок 1", vm.DefaultPlayerName);
        Assert.Equal("7777", vm.PortText);
        Assert.Equal(string.Empty, vm.HostAddress);
        Assert.Equal(LanSetupPhase.Editing, vm.Phase);
        Assert.False(vm.IsBusy);
        Assert.False(vm.CanStart);
        Assert.False(vm.CanUsePrimaryAction);
        Assert.True(vm.CanGoBack);
        Assert.Null(vm.PortError);
        Assert.Null(vm.AddressError);
        Assert.False(vm.ShowPortError);
        Assert.False(vm.ShowAddressError);
        Assert.Null(vm.PreparedSettings);
    }

    [Fact]
    public void JoinDefaults_DoNotExposeEmptyAddressErrorOnOpen()
    {
        var vm = CreateJoin();

        Assert.True(vm.IsJoin);
        Assert.Equal("Подключиться", vm.Title);
        Assert.Equal("Подключиться", vm.ActionLabel);
        Assert.Equal(string.Empty, vm.Subtitle);
        Assert.Equal("Игрок 2", vm.PlayerName);
        Assert.Equal("7777", vm.PortText);
        Assert.Equal(string.Empty, vm.HostAddress);
        Assert.True(vm.HasAddressError);
        Assert.NotNull(vm.AddressError);
        Assert.False(vm.ShowAddressError);
        Assert.False(vm.IsBusy);
        Assert.False(vm.CanStart);
        Assert.False(vm.CanUsePrimaryAction);
    }

    [Fact]
    public void LegacyTechnicalAndDecorativeProperties_AreRemoved()
    {
        var type = typeof(LanSetupViewModel);
        foreach (var removed in new[]
                 {
                     "Eyebrow", "RoleLabel", "RoleDescription", "TransportNoticeTitle",
                     "TransportNoticeBody", "NameHint", "StartDisabledReason",
                     "IsTransportAvailable", "IsTransportUnavailable", "PrimaryLocalAddress",
                     "StartRequested", "NameError", "HasNameError", "ShowNameError",
                     "MarkNameTouched"
                 })
        {
            Assert.Null(type.GetProperty(removed, BindingFlags.Public | BindingFlags.Instance));
            Assert.Null(type.GetEvent(removed, BindingFlags.Public | BindingFlags.Instance));
        }
    }

    [Fact]
    public async Task WithoutConnector_SubmitDoesNotStartOrFakeSuccess()
    {
        var vm = CreateHost();
        var succeeded = 0;
        vm.ConnectionSucceeded += (_, _) => succeeded++;

        Assert.False(await vm.SubmitPrimaryAsync());
        Assert.Equal(LanSetupPhase.Editing, vm.Phase);
        Assert.False(vm.IsBusy);
        Assert.Null(vm.PreparedSettings);
        Assert.Equal(0, succeeded);

        vm.MarkAddressTouched();
        Assert.False(vm.HasAddressError);
    }

    [Fact]
    public void UnknownMode_IsRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new LanSetupViewModel((LanSetupMode)99));
    }

    // --- Состояния ожидания, подключения, отмены, ошибки и успеха ---

    [Fact]
    public async Task Host_StartsWaitingThroughConnector_AndCanBeCancelled()
    {
        var connector = new ControlledConnector();
        var vm = CreateHost(connector);
        Assert.True(vm.CanStart);
        Assert.True(vm.CanUsePrimaryAction);

        var submission = vm.SubmitPrimaryAsync();
        var settings = await connector.Started.Task.WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);

        Assert.Equal(new LanEndpointSettings(LanSetupMode.Host, "Игрок 1", string.Empty, 7777), settings);
        Assert.Equal(settings, vm.PreparedSettings);
        Assert.Equal(LanSetupPhase.WaitingForOpponent, vm.Phase);
        Assert.True(vm.IsWaitingForOpponent);
        Assert.True(vm.IsBusy);
        Assert.False(vm.IsConnecting);
        Assert.False(vm.IsEditingFormVisible);
        Assert.Equal("Отменить", vm.PrimaryActionLabel);
        Assert.False(vm.CanGoBack);
        Assert.True(vm.CanUsePrimaryAction);
        Assert.False(vm.CanStart);
        Assert.Equal("Ожидание соперника", vm.StatusTitle);
        Assert.Equal("Порт 7777", vm.StatusDetail);
        Assert.Equal(string.Empty, vm.ErrorTitle);

        vm.CancelConnection();

        Assert.False(await submission.WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));
        Assert.Equal(LanSetupPhase.Editing, vm.Phase);
        Assert.False(vm.IsBusy);
        Assert.True(vm.IsEditingFormVisible);
        Assert.True(vm.CanGoBack);
        Assert.Equal("Создать матч", vm.PrimaryActionLabel);
        Assert.Equal(string.Empty, vm.StatusTitle);
        Assert.Equal(string.Empty, vm.StatusDetail);
        Assert.Null(vm.PreparedSettings);
        Assert.Equal(1, connector.CallCount);
    }

    [Fact]
    public async Task Join_StartsConnectingWithTrimmedEndpoint_AndCancelRestoresForm()
    {
        var connector = new ControlledConnector();
        var vm = CreateJoin(connector);
        vm.PlayerName = "  Кэн  ";
        vm.HostAddress = " 127.0.0.1 ";
        vm.PortText = " 8080 ";
        Assert.True(vm.CanStart);

        var submission = vm.SubmitPrimaryAsync();
        var settings = await connector.Started.Task.WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);

        Assert.Equal(new LanEndpointSettings(LanSetupMode.Join, "Кэн", "127.0.0.1", 8080), settings);
        Assert.Equal(LanSetupPhase.Connecting, vm.Phase);
        Assert.True(vm.IsConnecting);
        Assert.True(vm.IsBusy);
        Assert.False(vm.IsWaitingForOpponent);
        Assert.Equal("Отменить", vm.PrimaryActionLabel);
        Assert.Equal("Подключение…", vm.StatusTitle);
        Assert.Equal("127.0.0.1 · порт 8080", vm.StatusDetail);
        Assert.False(vm.CanGoBack);

        vm.CancelConnection();

        Assert.False(await submission.WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));
        Assert.Equal(LanSetupPhase.Editing, vm.Phase);
        Assert.Equal("Подключиться", vm.PrimaryActionLabel);
        Assert.Equal("  Кэн  ", vm.PlayerName);
        Assert.Equal(" 127.0.0.1 ", vm.HostAddress);
        Assert.Equal(" 8080 ", vm.PortText);
        Assert.Null(vm.PreparedSettings);
    }

    [Fact]
    public async Task SubmittingAgainWhileBusy_CancelsInsteadOfStartingSecondAttempt()
    {
        var connector = new ControlledConnector();
        var vm = CreateHost(connector);
        var first = vm.SubmitPrimaryAsync();
        await connector.Started.Task.WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);

        Assert.True(await vm.SubmitPrimaryAsync().WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));
        Assert.False(await first.WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));
        Assert.Equal(LanSetupPhase.Editing, vm.Phase);
        Assert.Equal(1, connector.CallCount);
    }

    [Fact]
    public async Task HostFailure_ShowsConnectorReasonAndAllowsRetry()
    {
        var connector = new ControlledConnector();
        var vm = CreateHost(connector);
        var submission = vm.SubmitPrimaryAsync();
        await connector.Started.Task.WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);

        connector.Fail(new LanConnectionException("Не удалось открыть порт 7777."));

        Assert.False(await submission.WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));
        Assert.Equal(LanSetupPhase.Failed, vm.Phase);
        Assert.True(vm.IsFailed);
        Assert.False(vm.IsBusy);
        Assert.True(vm.IsEditingFormVisible);
        Assert.True(vm.CanGoBack);
        Assert.Equal("Создать матч", vm.PrimaryActionLabel);
        Assert.Equal("Не удалось создать матч", vm.ErrorTitle);
        Assert.Equal("Не удалось открыть порт 7777.", vm.ErrorDetail);
        Assert.True(vm.CanStart);
        Assert.True(vm.CanUsePrimaryAction);
        Assert.NotNull(vm.PreparedSettings);

        vm.PortText = "7778";

        Assert.Equal(LanSetupPhase.Editing, vm.Phase);
        Assert.Equal(string.Empty, vm.ErrorTitle);
        Assert.Equal(string.Empty, vm.ErrorDetail);
        Assert.Null(vm.PreparedSettings);
    }

    [Fact]
    public async Task JoinFailure_ShowsConnectionTitleAndConnectorMessage()
    {
        var connector = new ControlledConnector();
        var vm = CreateJoin(connector);
        vm.HostAddress = "192.168.1.10";
        var submission = vm.SubmitPrimaryAsync();
        await connector.Started.Task.WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);

        connector.Fail(new LanConnectionException("Соперник не отвечает."));

        Assert.False(await submission.WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));
        Assert.True(vm.IsFailed);
        Assert.Equal("Не удалось подключиться", vm.ErrorTitle);
        Assert.Equal("Соперник не отвечает.", vm.ErrorDetail);
        Assert.True(vm.CanStart);
        Assert.Equal("Подключиться", vm.PrimaryActionLabel);
        Assert.False(vm.ShowAddressError);
    }

    [Fact]
    public async Task UnexpectedFailure_DoesNotLeakTechnicalExceptionText()
    {
        var connector = new ControlledConnector();
        var vm = CreateJoin(connector);
        vm.HostAddress = "192.168.1.10";
        var submission = vm.SubmitPrimaryAsync();
        await connector.Started.Task.WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);

        connector.Fail(new InvalidOperationException("socket exploded at 0xDEADBEEF"));

        Assert.False(await submission.WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));
        Assert.Equal(LanSetupViewModel.DefaultFailureDetail, vm.ErrorDetail);
        Assert.DoesNotContain("socket", vm.ErrorDetail, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("DEADBEEF", vm.ErrorDetail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SuccessfulConnectorCompletion_RaisesConnectionSucceededWithPreparedSettings()
    {
        var connector = new ControlledConnector();
        var vm = CreateJoin(connector);
        vm.HostAddress = "127.0.0.1";
        var received = new List<LanEndpointSettings>();
        var succeeded = 0;
        vm.ConnectionSucceeded += (_, settings) =>
        {
            succeeded++;
            received.Add(settings);
        };

        var submission = vm.SubmitPrimaryAsync();
        await connector.Started.Task.WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);
        connector.Complete();

        Assert.True(await submission.WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));
        Assert.Equal(1, succeeded);
        Assert.Equal(new LanEndpointSettings(LanSetupMode.Join, "Игрок 2", "127.0.0.1", 7777), received[0]);
        Assert.Equal(received[0], vm.PreparedSettings);
    }

    [Fact]
    public async Task ExternalCancellationWithoutOurRequest_IsReportedAsFailureNotSuccess()
    {
        var external = new CancellationTokenSource();
        var connector = new ExternallyCanceledConnector(external.Token);
        var vm = CreateJoin(connector);
        vm.HostAddress = "127.0.0.1";

        var submission = vm.SubmitPrimaryAsync();
        await connector.Started.Task.WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);
        external.Cancel();

        Assert.False(await submission.WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));
        Assert.True(vm.IsFailed);
        Assert.Equal(LanSetupViewModel.DefaultFailureDetail, vm.ErrorDetail);
        Assert.Equal("Подключиться", vm.PrimaryActionLabel);
    }

    [Fact]
    public void CancelConnection_WhenNotBusy_DoesNotRaiseOrChangeState()
    {
        var vm = CreateHost();
        var changed = new List<string?>();
        vm.PropertyChanged += (_, change) => changed.Add(change.PropertyName);

        vm.CancelConnection();

        Assert.Equal(LanSetupPhase.Editing, vm.Phase);
        Assert.Empty(changed);
    }

    [Fact]
    public async Task PrepareForOpen_CancelsPendingAttemptAndClearsTransientFeedback()
    {
        var connector = new ControlledConnector();
        var vm = CreateJoin(connector);
        vm.HostAddress = "999.1.1.1";
        Assert.True(vm.ShowAddressError);

        var submission = vm.SubmitPrimaryAsync();
        Assert.False(await submission.WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));

        vm.HostAddress = "127.0.0.1";
        var pending = vm.SubmitPrimaryAsync();
        await connector.Started.Task.WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);
        Assert.True(vm.IsBusy);

        vm.PrepareForOpen();

        Assert.False(await pending.WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));
        Assert.Equal(LanSetupPhase.Editing, vm.Phase);
        Assert.False(vm.ShowAddressError);
        Assert.False(vm.ShowPortError);
        Assert.Null(vm.PreparedSettings);
    }

    // --- Поля, ошибки только после взаимодействия ---

    [Fact]
    public async Task InvalidJoinSubmit_RevealsErrorsOnlyWhenUserAttemptsToContinue()
    {
        var vm = CreateJoin(new ImmediateConnector());
        Assert.False(vm.ShowAddressError);

        Assert.False(await vm.SubmitPrimaryAsync());

        Assert.True(vm.ShowAddressError);
        Assert.Equal("Укажите IP-адрес соперника.", vm.AddressError);
        Assert.False(vm.ShowPortError);
    }

    [Fact]
    public void TouchingFields_RevealsOnlyTheirOwnErrors()
    {
        var vm = CreateJoin();

        vm.MarkAddressTouched();
        Assert.True(vm.ShowAddressError);
        Assert.False(vm.ShowPortError);

        vm.PortText = "0";
        Assert.True(vm.ShowPortError);
        Assert.Equal("Порт — от 1 до 65535.", vm.PortError);
    }

    [Fact]
    public void EditingAfterInvalidValue_ClearsErrorForThatFieldWithoutTouchingOthers()
    {
        var vm = CreateJoin();
        vm.HostAddress = "999.1.1.1";
        Assert.True(vm.ShowAddressError);

        vm.HostAddress = "192.168.1.10";

        Assert.Null(vm.AddressError);
        Assert.False(vm.ShowAddressError);
        Assert.Null(vm.ValidationMessage);
    }

    // --- IPv4 ---

    [Theory]
    [InlineData("192.168.1.10")]
    [InlineData("127.0.0.1")]
    [InlineData("10.0.0.5")]
    [InlineData("172.16.0.1")]
    public void Join_AcceptsCanonicalIPv4Addresses(string address)
    {
        var vm = CreateJoin(new ImmediateConnector());
        vm.HostAddress = address;

        Assert.Null(vm.AddressError);
        Assert.False(vm.HasAddressError);
        Assert.Null(vm.PortError);
        Assert.True(vm.CanStart);
        Assert.Null(vm.ValidationMessage);
    }

    [Theory]
    [InlineData("0.0.0.0")]
    [InlineData("0.1.2.3")]
    [InlineData("224.0.0.1")]
    [InlineData("239.255.255.250")]
    [InlineData("240.0.0.1")]
    [InlineData("255.255.255.255")]
    public void Join_RejectsAddressesThatCannotIdentifyAHost(string address)
    {
        var vm = CreateJoin(new ImmediateConnector());
        vm.HostAddress = address;

        Assert.True(vm.HasAddressError);
        Assert.True(vm.ShowAddressError);
        Assert.Equal("Укажите адрес компьютера-хоста в локальной сети.", vm.AddressError);
        Assert.False(vm.CanStart);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not-an-ip")]
    [InlineData("example.com")]
    [InlineData("localhost")]
    [InlineData("256.168.1.10")]
    [InlineData("192.168.1.256")]
    [InlineData("192.168.1")]
    [InlineData("127.1")]
    [InlineData("::1")]
    [InlineData("::ffff:192.168.1.10")]
    [InlineData("192.168.1.10:7777")]
    [InlineData("192.168.1.10/24")]
    [InlineData("http://192.168.1.10")]
    [InlineData("192.168.001.010")]
    [InlineData("1.2.3.4.5")]
    public void Join_RejectsEmptyShorthandHostnameAndNonIPv4Input(string address)
    {
        var vm = CreateJoin(new ImmediateConnector());
        vm.HostAddress = address;
        vm.MarkAddressTouched();

        Assert.True(vm.ShowAddressError);
        Assert.NotNull(vm.AddressError);
        Assert.Equal(vm.AddressError, vm.ValidationMessage);
        Assert.False(vm.CanStart);
    }

    [Fact]
    public void AddressMessages_DistinguishEmptyMalformedAndUnusableTargets()
    {
        var vm = CreateJoin(new ImmediateConnector());

        Assert.Equal("Укажите IP-адрес соперника.", vm.AddressError);

        vm.HostAddress = "example.com";
        Assert.Equal("Неверный IP-адрес. Пример: 192.168.1.10.", vm.AddressError);
        Assert.DoesNotContain("127.0.0.1", vm.AddressError, StringComparison.Ordinal);

        vm.HostAddress = "239.255.255.250";
        Assert.Equal("Укажите адрес компьютера-хоста в локальной сети.", vm.AddressError);
    }

    // --- Порт ---

    [Theory]
    [InlineData("1", 1)]
    [InlineData("65535", 65535)]
    [InlineData("7777", 7777)]
    [InlineData(" 8080 ", 8080)]
    public void Port_AcceptsBoundariesAndSurroundingWhitespace(string text, int expected)
    {
        var vm = CreateJoin(new ImmediateConnector());
        vm.HostAddress = "127.0.0.1";
        vm.PortText = text;

        Assert.Null(vm.PortError);
        Assert.False(vm.ShowPortError);
        Assert.Equal(expected, vm.ParsedPort);
        Assert.True(vm.CanStart);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("65536")]
    [InlineData("-1")]
    [InlineData("abc")]
    [InlineData("7777.5")]
    [InlineData("1 2")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("999999999999999999999")]
    public void Port_RejectsOutOfRangeNonNumericAndEmptyValues(string text)
    {
        var vm = CreateHost(new ImmediateConnector());
        vm.PortText = text;

        Assert.True(vm.ShowPortError);
        Assert.NotNull(vm.PortError);
        Assert.Equal(vm.PortError, vm.ValidationMessage);
        Assert.Null(vm.ParsedPort);
        Assert.False(vm.CanStart);
    }

    [Fact]
    public void PortMessages_AreShortAndActionableOnlyOnError()
    {
        var vm = CreateHost(new ImmediateConnector());

        vm.PortText = "0";
        Assert.Equal("Порт — от 1 до 65535.", vm.PortError);

        vm.PortText = "abc";
        Assert.Equal("Порт — целое число от 1 до 65535.", vm.PortError);

        vm.PortText = " ";
        Assert.Equal("Укажите порт.", vm.PortError);
    }

    // --- Имя ---

    [Fact]
    public void EmptyOrWhitespaceName_FallsBackToModeDefaultWithoutError()
    {
        var host = CreateHost(new ImmediateConnector());
        host.PlayerName = "   ";
        Assert.Equal("   ", host.PlayerName);
        Assert.Equal("Игрок 1", host.EffectivePlayerName);
        Assert.True(host.CanStart);

        var join = CreateJoin(new ImmediateConnector());
        join.HostAddress = "127.0.0.1";
        join.PlayerName = "\t ";
        Assert.Equal("\t ", join.PlayerName);
        Assert.Equal("Игрок 2", join.EffectivePlayerName);
        Assert.True(join.CanStart);
    }

    [Fact]
    public void Name_HasNoArtificialLengthLimitOrValidationErrorInContract()
    {
        var ruleType = typeof(LanSetupRules);
        Assert.Null(ruleType.GetField("MaxPlayerNameLength",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static));
        Assert.Null(typeof(LanSetupViewModel).GetProperty("NameError",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance));
        Assert.Null(typeof(LanSetupViewModel).GetMethod("MarkNameTouched",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance));
        Assert.Null(typeof(LanSetupRules).GetMethod("TryNormalizePlayerName",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static));

        var longName = new string('Я', 101) + " Wide WWWW " + new string('i', 37);
        Assert.Equal(longName.Trim(), LanSetupRules.NormalizePlayerName($"  {longName}  ", "Игрок 1"));
    }

    [Theory]
    [InlineData(25)]
    [InlineData(100)]
    [InlineData(101)]
    [InlineData(240)]
    public void Name_AnyLengthIsKeptWholeInModelAndValidation(int length)
    {
        var wideAndNarrow = new string('Ш', length / 2) + new string('i', length - length / 2);
        var vm = CreateJoin(new ImmediateConnector());
        vm.PlayerName = wideAndNarrow;
        vm.HostAddress = "127.0.0.1";

        Assert.Equal(wideAndNarrow, vm.PlayerName);
        Assert.Equal(wideAndNarrow, vm.EffectivePlayerName);
        Assert.Null(vm.ValidationMessage);
        Assert.True(vm.CanStart);
    }

    [Fact]
    public async Task LongNames_ReachPreparedSettingsCompletelyOnBothScreens()
    {
        var longWide = "  " + new string('Ш', 64) + " " + new string('W', 41) + "  ";
        var longNarrow = new string('и', 73) + " " + new string('l', 63);
        var expectedWide = longWide.Trim();
        var expectedNarrow = longNarrow.Trim();

        var host = CreateHost(new ImmediateConnector());
        host.PlayerName = longWide;
        Assert.True(await host.SubmitPrimaryAsync());
        Assert.Equal(expectedWide, host.PreparedSettings!.PlayerName);
        Assert.Equal(106, host.PreparedSettings.PlayerName.Length);

        var join = CreateJoin(new ImmediateConnector());
        join.PlayerName = longNarrow;
        join.HostAddress = "127.0.0.1";
        Assert.True(await join.SubmitPrimaryAsync());
        Assert.Equal(expectedNarrow, join.PreparedSettings!.PlayerName);
        Assert.Equal(137, join.PreparedSettings.PlayerName.Length);
        Assert.All(join.PreparedSettings.PlayerName, ch => Assert.True(char.IsLetter(ch) || ch == ' '));
    }

    // --- Адреса интерфейсов и копирование ---

    [Fact]
    public void NormalizeCandidates_KeepsOnlyPhysicalAddressesAndDeduplicatesPreferringGateway()
    {
        LanAddressCandidate?[] input =
        [
            new("127.0.0.1", "Loopback Pseudo-Interface", LanAddressKind.Loopback),
            new("172.24.0.1", "vEthernet (WSL)", LanAddressKind.VirtualAdapter),
            new("192.168.1.20", "Wi‑Fi", LanAddressKind.LocalNetwork, HasDefaultGateway: false),
            new("192.168.1.20", "Ethernet", LanAddressKind.LocalNetwork, HasDefaultGateway: true),
            new("fe80::1", "Ethernet", LanAddressKind.LocalNetwork),
            new("256.1.1.1", "bad", LanAddressKind.LocalNetwork),
            new("10.0.0.7", "University LAN", LanAddressKind.LocalNetwork, HasDefaultGateway: true),
            new("127.1", "loopback short", LanAddressKind.LocalNetwork),
            null
        ];

        var result = LanSetupRules.NormalizeLocalAddressCandidates(input);

        Assert.Equal(["192.168.1.20", "10.0.0.7"], result.Select(item => item.Address).ToArray());
        Assert.All(result, item => Assert.Equal(LanAddressKind.LocalNetwork, item.Kind));
        Assert.Equal("Ethernet", result[0].InterfaceName);
        Assert.True(result[0].HasDefaultGateway);
    }

    [Theory]
    [InlineData("10.24.15.8")]
    [InlineData("172.16.4.2")]
    [InlineData("192.168.1.42")]
    public void SelectPhysical_SupportsAllRfc1918Ranges(string address)
    {
        var interfaces = new[]
        {
            new LanNetworkInterfaceInfo("Ethernet", "Realtek PCIe GbE",
                System.Net.NetworkInformation.NetworkInterfaceType.Ethernet,
                System.Net.NetworkInformation.OperationalStatus.Up,
                [address], HasIPv4Gateway: true)
        };

        var result = LanSetupRules.SelectPhysicalLocalAddresses(interfaces);

        var only = Assert.Single(result);
        Assert.Equal(address, only.Address);
        Assert.Equal(LanAddressKind.LocalNetwork, only.Kind);
    }

    [Fact]
    public void SelectPhysical_MultiplePhysicalInterfaces_ShowsCompactList()
    {
        var interfaces = new[]
        {
            new LanNetworkInterfaceInfo("Wi-Fi", "Intel Wi-Fi 6",
                System.Net.NetworkInformation.NetworkInterfaceType.Wireless80211,
                System.Net.NetworkInformation.OperationalStatus.Up,
                ["192.168.1.50"], HasIPv4Gateway: true),
            new LanNetworkInterfaceInfo("Ethernet", "Realtek PCIe GbE",
                System.Net.NetworkInformation.NetworkInterfaceType.Ethernet,
                System.Net.NetworkInformation.OperationalStatus.Up,
                ["10.24.15.8"], HasIPv4Gateway: true)
        };

        var result = LanSetupRules.SelectPhysicalLocalAddresses(interfaces);

        Assert.Equal(["10.24.15.8", "192.168.1.50"], result.Select(x => x.Address).ToArray());
        Assert.All(result, item => Assert.Equal(LanAddressKind.LocalNetwork, item.Kind));
    }

    [Fact]
    public void SelectPhysical_ExcludesVpnDockerWslHyperVAndLoopback()
    {
        var interfaces = new[]
        {
            new LanNetworkInterfaceInfo("Tailscale", "Tailscale Tunnel",
                System.Net.NetworkInformation.NetworkInterfaceType.Tunnel,
                System.Net.NetworkInformation.OperationalStatus.Up,
                ["100.88.12.5"], HasIPv4Gateway: false),
            new LanNetworkInterfaceInfo("vEthernet (WSL)", "Hyper-V Virtual Ethernet Adapter",
                System.Net.NetworkInformation.NetworkInterfaceType.Ethernet,
                System.Net.NetworkInformation.OperationalStatus.Up,
                ["172.24.0.1"], HasIPv4Gateway: false),
            new LanNetworkInterfaceInfo("docker0", "Docker Bridge",
                System.Net.NetworkInformation.NetworkInterfaceType.Ethernet,
                System.Net.NetworkInformation.OperationalStatus.Up,
                ["172.17.0.1"], HasIPv4Gateway: false),
            new LanNetworkInterfaceInfo("Loopback Pseudo-Interface 1", "Loopback",
                System.Net.NetworkInformation.NetworkInterfaceType.Loopback,
                System.Net.NetworkInformation.OperationalStatus.Up,
                ["127.0.0.1"], HasIPv4Gateway: false),
            new LanNetworkInterfaceInfo("Wi-Fi", "Intel Wi-Fi 6",
                System.Net.NetworkInformation.NetworkInterfaceType.Wireless80211,
                System.Net.NetworkInformation.OperationalStatus.Up,
                ["192.168.0.15"], HasIPv4Gateway: true)
        };

        var result = LanSetupRules.SelectPhysicalLocalAddresses(interfaces);

        var only = Assert.Single(result);
        Assert.Equal("192.168.0.15", only.Address);
    }

    [Fact]
    public void SelectPhysical_IncludesDirectEthernetWithoutGateway()
    {
        var interfaces = new[]
        {
            new LanNetworkInterfaceInfo("Ethernet", "Realtek PCIe GbE",
                System.Net.NetworkInformation.NetworkInterfaceType.Ethernet,
                System.Net.NetworkInformation.OperationalStatus.Up,
                ["10.10.0.1"], HasIPv4Gateway: false)
        };

        var result = LanSetupRules.SelectPhysicalLocalAddresses(interfaces);

        var only = Assert.Single(result);
        Assert.Equal("10.10.0.1", only.Address);
        Assert.False(only.HasDefaultGateway);
    }

    [Fact]
    public void SelectPhysical_CgnatOnPhysicalAdapterIsKept_WhileTunnelIsExcluded()
    {
        var interfaces = new[]
        {
            new LanNetworkInterfaceInfo("WWAN", "Mobile Broadband Adapter",
                System.Net.NetworkInformation.NetworkInterfaceType.Ethernet,
                System.Net.NetworkInformation.OperationalStatus.Up,
                ["100.64.10.5"], HasIPv4Gateway: true),
            new LanNetworkInterfaceInfo("Tailscale", "Tailscale Tunnel",
                System.Net.NetworkInformation.NetworkInterfaceType.Tunnel,
                System.Net.NetworkInformation.OperationalStatus.Up,
                ["100.88.12.5"], HasIPv4Gateway: false)
        };

        var result = LanSetupRules.SelectPhysicalLocalAddresses(interfaces);

        var only = Assert.Single(result);
        Assert.Equal("100.64.10.5", only.Address);
    }

    [Fact]
    public void SelectPhysical_ApipaOnPhysicalAdapterIsKeptAfterPrivateLan()
    {
        var result = LanSetupRules.SelectPhysicalLocalAddresses(
        [
            new LanNetworkInterfaceInfo("Ethernet", "Realtek PCIe GbE",
                System.Net.NetworkInformation.NetworkInterfaceType.Ethernet,
                System.Net.NetworkInformation.OperationalStatus.Up,
                ["169.254.12.34"], HasIPv4Gateway: false),
            new LanNetworkInterfaceInfo("Wi-Fi", "Intel Wi-Fi 6",
                System.Net.NetworkInformation.NetworkInterfaceType.Wireless80211,
                System.Net.NetworkInformation.OperationalStatus.Up,
                ["192.168.1.33"], HasIPv4Gateway: true)
        ]);

        Assert.Equal(["192.168.1.33", "169.254.12.34"], result.Select(x => x.Address).ToArray());
        Assert.Contains("APIPA", new LanAddressOption(result[1]).Descriptor);
    }

    [Fact]
    public void SelectPhysical_NoSuitableInterfaces_ReturnsEmptyAndShowsNotice()
    {
        var interfaces = new[]
        {
            new LanNetworkInterfaceInfo("Ethernet", "Realtek PCIe GbE",
                System.Net.NetworkInformation.NetworkInterfaceType.Ethernet,
                System.Net.NetworkInformation.OperationalStatus.Down,
                ["192.168.1.99"], HasIPv4Gateway: true),
            new LanNetworkInterfaceInfo("vEthernet (WSL)", "Hyper-V Virtual Ethernet Adapter",
                System.Net.NetworkInformation.NetworkInterfaceType.Ethernet,
                System.Net.NetworkInformation.OperationalStatus.Up,
                ["172.24.0.1"], HasIPv4Gateway: false),
            new LanNetworkInterfaceInfo("Loopback Pseudo-Interface 1", "Loopback",
                System.Net.NetworkInformation.NetworkInterfaceType.Loopback,
                System.Net.NetworkInformation.OperationalStatus.Up,
                ["127.0.0.1"], HasIPv4Gateway: false)
        };

        var result = LanSetupRules.SelectPhysicalLocalAddresses(interfaces);
        Assert.Empty(result);

        var vm = CreateHost(provider: () => result);
        Assert.False(vm.HasLocalAddresses);
        Assert.Empty(vm.AddressOptions);
        Assert.False(string.IsNullOrWhiteSpace(vm.NoSuitableInterfaceMessage));
    }

    [Fact]
    public void Join_StillAllowsManualVpnAndLoopbackAddresses()
    {
        var vm = CreateJoin(new ImmediateConnector());
        foreach (var address in new[] { "127.0.0.1", "100.88.12.5", "10.8.0.2", "192.168.1.10" })
        {
            vm.HostAddress = address;
            Assert.Null(vm.AddressError);
            Assert.True(vm.CanStart);
        }
    }

    [Fact]
    public void Host_RefreshAndPrepareForOpen_ReflectInterfaceStateChanges()
    {
        var isConnected = false;
        var vm = CreateHost(provider: () =>
            isConnected
                ? LanSetupRules.SelectPhysicalLocalAddresses(
                [
                    new LanNetworkInterfaceInfo("Ethernet", "Realtek PCIe GbE",
                        System.Net.NetworkInformation.NetworkInterfaceType.Ethernet,
                        System.Net.NetworkInformation.OperationalStatus.Up,
                        ["10.24.15.8"], HasIPv4Gateway: true)
                ])
                : Array.Empty<LanAddressCandidate>());

        Assert.False(vm.HasLocalAddresses);
        Assert.Empty(vm.LocalAddresses);

        isConnected = true;
        vm.RefreshLocalAddresses();
        Assert.True(vm.HasLocalAddresses);
        Assert.Equal(["10.24.15.8"], vm.LocalAddresses);

        isConnected = false;
        vm.PrepareForOpen();
        Assert.False(vm.HasLocalAddresses);
        Assert.Empty(vm.LocalAddresses);
    }

    [Fact]
    public void NoCandidates_ReturnsEmptyListForHost()
    {
        var result = LanSetupRules.NormalizeLocalAddressCandidates(Array.Empty<LanAddressCandidate>());
        Assert.Empty(result);
    }

    [Theory]
    [InlineData("vEthernet (Default Switch)", "Hyper-V Virtual Ethernet Adapter")]
    [InlineData("Wi-Fi", "TAP-Windows Adapter V9")]
    [InlineData("Ethernet 2", "Docker Desktop Virtual Ethernet")]
    [InlineData("Ethernet 3", "WSL tunnel")]
    [InlineData("Private", "Tailscale")]
    [InlineData("VPN", "WireGuard Tunnel")]
    [InlineData("Ethernet 4", "OpenVPN Data Channel Offload")]
    [InlineData("Ethernet 5", "AnyConnect Virtual Miniport")]
    public void VirtualAdapters_AreDetectedForFiltering(string name, string description)
    {
        Assert.True(LanSetupRules.IsVirtualAdapter(name, description,
            System.Net.NetworkInformation.NetworkInterfaceType.Ethernet));
    }

    [Theory]
    [InlineData("Wi‑Fi", "Intel(R) Wi-Fi 6 AX201 160MHz")]
    [InlineData("Ethernet", "Realtek PCIe GbE Family Controller")]
    [InlineData("Ethernet 2", "USB GbE Adapter")]
    [InlineData("Ethernet 3", "Technical USB Ethernet")]
    [InlineData("Ethernet 4", "Impulse Gigabit LAN")]
    public void PhysicalAdapters_AreNotMarkedVirtual(string name, string description)
    {
        Assert.False(LanSetupRules.IsVirtualAdapter(name, description,
            System.Net.NetworkInformation.NetworkInterfaceType.Ethernet));
    }

    [Theory]
    [InlineData("docker0", "Docker Bridge")]
    [InlineData("br-a1b2c3", "Linux Bridge")]
    [InlineData("veth1234", "Container veth")]
    [InlineData("cni0", "CNI Interface")]
    [InlineData("VPN", "Pulse Secure Virtual Adapter")]
    public void ContainerAndVpnPrefixMarkers_AreFilteredOut(string name, string description)
    {
        Assert.True(LanSetupRules.IsVirtualAdapter(name, description,
            System.Net.NetworkInformation.NetworkInterfaceType.Ethernet));
    }

    [Fact]
    public void TunnelAndPppInterfaceTypes_AreVirtualWithoutNameHints()
    {
        Assert.True(LanSetupRules.IsVirtualAdapter("Adapter", "Generic",
            System.Net.NetworkInformation.NetworkInterfaceType.Tunnel));
        Assert.True(LanSetupRules.IsVirtualAdapter("Adapter", "Generic",
            System.Net.NetworkInformation.NetworkInterfaceType.Ppp));
    }

    [Fact]
    public void Host_AddressOptionsShowOnlyPhysicalInterfaces()
    {
        var vm = CreateHost(provider: () => SampleCandidates.Reverse().ToArray());

        var options = vm.AddressOptions;

        Assert.Equal(["10.24.15.8", "192.168.1.10"], options.Select(item => item.Address).ToArray());
        Assert.Equal("Ethernet", options[0].Descriptor);
        Assert.Equal("Wi‑Fi", options[1].Descriptor);
        Assert.Equal("Адреса для подключения", vm.AddressSectionTitle);
        Assert.Equal(["10.24.15.8", "192.168.1.10"], vm.LocalAddresses);
        Assert.Null(typeof(LanSetupViewModel).GetProperty("PrimaryLocalAddress"));
    }

    [Fact]
    public void Host_AddressSectionTitle_MatchesAddressCount()
    {
        var single = CreateHost(provider: () =>
            [new LanAddressCandidate("10.24.15.8", "Ethernet", LanAddressKind.LocalNetwork, HasDefaultGateway: true)]);
        Assert.Equal("Адрес для подключения", single.AddressSectionTitle);

        var none = CreateHost(provider: () => Array.Empty<LanAddressCandidate>());
        Assert.Equal("Адреса для подключения", none.AddressSectionTitle);
    }

    [Fact]
    public async Task Host_WithMultipleInterfaces_DoesNotPublishArbitraryFirstAddress()
    {
        var connector = new ControlledConnector();
        var vm = CreateHost(connector);
        var submission = vm.SubmitPrimaryAsync();
        var settings = await connector.Started.Task.WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);

        Assert.Equal(string.Empty, settings.Address);
        Assert.Equal(2, vm.AddressOptions.Count);
        Assert.Contains("10.24.15.8", vm.LocalAddresses);
        Assert.Contains("192.168.1.10", vm.LocalAddresses);
        vm.CancelConnection();
        await submission;
    }

    [Fact]
    public void Host_AddressProviderIsLazy_AndJoinNeverCallsIt()
    {
        var hostCalls = 0;
        var host = new LanSetupViewModel(
            LanSetupMode.Host,
            localAddressProvider: () =>
            {
                hostCalls++;
                return SampleCandidates;
            });

        Assert.Equal(0, hostCalls);
        _ = host.AddressOptions;
        Assert.Equal(1, hostCalls);
        _ = host.AddressOptions;
        _ = host.LocalAddresses;
        Assert.Equal(1, hostCalls);

        var joinCalls = 0;
        var join = new LanSetupViewModel(
            LanSetupMode.Join,
            localAddressProvider: () =>
            {
                joinCalls++;
                return SampleCandidates;
            });

        Assert.Empty(join.AddressOptions);
        Assert.Empty(join.LocalAddresses);
        Assert.Equal(0, joinCalls);
    }

    [Fact]
    public void Host_AddressProviderFailure_ShowsEmptyListInsteadOfBreakingTheScreen()
    {
        var vm = new LanSetupViewModel(
            LanSetupMode.Host,
            localAddressProvider: () => throw new InvalidOperationException("interfaces unavailable"));

        Assert.Empty(vm.AddressOptions);
        Assert.False(vm.HasLocalAddresses);
        Assert.False(string.IsNullOrWhiteSpace(vm.NoSuitableInterfaceMessage));
    }

    [Fact]
    public void Host_DefaultProvider_ReturnsOnlyValidDistinctNonLoopbackIPv4()
    {
        var candidates = LanSetupRules.DiscoverLocalAddressCandidates();

        Assert.All(candidates, item => Assert.True(LanSetupRules.TryParseIPv4(item.Address, out _), item.Address));
        Assert.All(candidates, item => Assert.Equal(LanAddressKind.LocalNetwork, item.Kind));
        Assert.All(candidates, item => Assert.NotEqual(LanSetupRules.LoopbackAddress, item.Address));
        Assert.Equal(candidates.Count, candidates.Select(item => item.Address).Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public async Task CopyAddress_WritesExactAddressToClipboardAndMarksOnlyThatRow()
    {
        var vm = CreateHost();
        string? clipboard = null;
        var writes = 0;
        Task Writer(string value)
        {
            writes++;
            clipboard = value;
            return Task.CompletedTask;
        }

        var first = vm.AddressOptions[0];
        var second = vm.AddressOptions[1];

        Assert.True(await vm.CopyAddressAsync(first.Address, Writer));
        Assert.Equal(first.Address, clipboard);
        Assert.True(first.IsCopied);
        Assert.False(second.IsCopied);

        Assert.True(await vm.CopyAddressAsync(second.Address, Writer));
        Assert.Equal(second.Address, clipboard);
        Assert.Equal(2, writes);
        Assert.False(first.IsCopied);
        Assert.True(second.IsCopied);
        Assert.DoesNotContain(":", clipboard, StringComparison.Ordinal);
        Assert.Equal("Копировать адрес 10.24.15.8", first.CopyAutomationName);
    }

    [Fact]
    public async Task CopyAddress_UnknownAddressOrJoin_DoesNotWriteClipboard()
    {
        var hostWrites = 0;
        var host = CreateHost();
        Assert.False(await host.CopyAddressAsync("203.0.113.9", _ =>
        {
            hostWrites++;
            return Task.CompletedTask;
        }));
        Assert.Equal(0, hostWrites);
        Assert.All(host.AddressOptions, item => Assert.False(item.IsCopied));

        var join = CreateJoin();
        var joinWrites = 0;
        var joinWriter = new Func<string, Task>(_ =>
        {
            joinWrites++;
            return Task.CompletedTask;
        });
        Assert.False(await join.CopyAddressAsync("127.0.0.1", joinWriter));
        Assert.Equal(0, joinWrites);
    }

    [Fact]
    public async Task CopyAddress_ClipboardFailure_DoesNotClaimCopied()
    {
        var vm = CreateHost();
        var copied = await vm.CopyAddressAsync(vm.AddressOptions[0].Address,
            _ => Task.FromException(new InvalidOperationException("clipboard busy")));

        Assert.False(copied);
        Assert.All(vm.AddressOptions, item => Assert.False(item.IsCopied));
    }

    [Fact]
    public async Task PrepareForOpen_ResetsCopiedFeedback()
    {
        var vm = CreateHost();
        await vm.CopyAddressAsync(vm.AddressOptions[0].Address, _ => Task.CompletedTask);
        Assert.True(vm.AddressOptions[0].IsCopied);

        vm.PrepareForOpen();

        Assert.All(vm.AddressOptions, item => Assert.False(item.IsCopied));
    }

    [Fact]
    public async Task ClearCopyConfirmation_RemovesCheckMarkWithoutChangingClipboardPath()
    {
        var vm = CreateHost();
        await vm.CopyAddressAsync(vm.AddressOptions[0].Address, _ => Task.CompletedTask);
        Assert.True(vm.AddressOptions[0].IsCopied);

        vm.ClearCopyConfirmation();

        Assert.All(vm.AddressOptions, item => Assert.False(item.IsCopied));
        Assert.Null(typeof(LanAddressOption).GetProperty("CopyLabel"));
    }

    // --- Уведомления ---

    [Fact]
    public async Task PhaseTransitions_RaiseComputedStateNotifications()
    {
        var connector = new ControlledConnector();
        var vm = CreateHost(connector);
        var properties = new List<string?>();
        vm.PropertyChanged += (_, change) => properties.Add(change.PropertyName);

        var submission = vm.SubmitPrimaryAsync();
        await connector.Started.Task.WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);

        foreach (var property in new[]
                 {
                     nameof(LanSetupViewModel.Phase), nameof(LanSetupViewModel.IsWaitingForOpponent),
                     nameof(LanSetupViewModel.IsBusy), nameof(LanSetupViewModel.IsEditingFormVisible),
                     nameof(LanSetupViewModel.PrimaryActionLabel), nameof(LanSetupViewModel.CanGoBack),
                     nameof(LanSetupViewModel.StatusTitle), nameof(LanSetupViewModel.StatusDetail),
                     nameof(LanSetupViewModel.CanStart), nameof(LanSetupViewModel.CanUsePrimaryAction)
                 })
        {
            Assert.Contains(property, properties);
        }

        properties.Clear();
        vm.CancelConnection();
        await submission;
        Assert.Contains(nameof(LanSetupViewModel.IsEditingFormVisible), properties);
        Assert.Contains(nameof(LanSetupViewModel.IsBusy), properties);
        Assert.Contains(nameof(LanSetupViewModel.PrimaryActionLabel), properties);
        Assert.Contains(nameof(LanSetupViewModel.PreparedSettings), properties);
    }

    [Fact]
    public void ChangingHostPort_RaisesCanStartAndErrorNotifications()
    {
        var vm = CreateHost(new ImmediateConnector());
        var properties = new List<string?>();
        vm.PropertyChanged += (_, change) => properties.Add(change.PropertyName);

        vm.PortText = "0";

        Assert.Contains(nameof(LanSetupViewModel.PortError), properties);
        Assert.Contains(nameof(LanSetupViewModel.ShowPortError), properties);
        Assert.Contains(nameof(LanSetupViewModel.ParsedPort), properties);
        Assert.Contains(nameof(LanSetupViewModel.ValidationMessage), properties);
        Assert.Contains(nameof(LanSetupViewModel.CanStart), properties);
        Assert.Contains(nameof(LanSetupViewModel.CanUsePrimaryAction), properties);

        properties.Clear();
        vm.PortText = "7777";
        Assert.Contains(nameof(LanSetupViewModel.CanStart), properties);
        Assert.True(vm.CanStart);
    }

    private sealed class ControlledConnector : ILanMatchConnector
    {
        public int CallCount { get; private set; }
        public TaskCompletionSource<LanEndpointSettings> Started { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task ConnectAsync(LanEndpointSettings settings, CancellationToken cancellationToken)
        {
            CallCount++;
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

    private sealed class ExternallyCanceledConnector : ILanMatchConnector
    {
        private readonly CancellationToken _externalToken;

        public ExternallyCanceledConnector(CancellationToken externalToken) => _externalToken = externalToken;

        public TaskCompletionSource<LanEndpointSettings> Started { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task ConnectAsync(LanEndpointSettings settings, CancellationToken cancellationToken)
        {
            Started.TrySetResult(settings);
            // Тест имитирует внешний обрыв, не связанный с отменой экрана.
            await Task.Delay(Timeout.Infinite, _externalToken);
        }
    }
}
