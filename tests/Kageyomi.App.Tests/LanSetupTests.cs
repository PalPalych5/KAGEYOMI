using System;
using System.Collections.Generic;
using System.Linq;
using Kageyomi.App.Models;
using Kageyomi.App.ViewModels;
using Xunit;

namespace Kageyomi.App.Tests;

public sealed class LanSetupTests
{
    private static readonly string[] SampleAddresses = ["192.168.1.10", "10.0.0.5"];

    private static LanSetupViewModel CreateHost(
        bool transportAvailable = false,
        Func<IReadOnlyList<string>>? localAddressesProvider = null) =>
        new(
            LanSetupMode.Host,
            transportAvailable,
            localAddressesProvider ?? (() => SampleAddresses));

    private static LanSetupViewModel CreateJoin(bool transportAvailable = false) =>
        new(LanSetupMode.Join, transportAvailable);

    // --- Режимы, defaults, честное состояние зависимости ---

    [Fact]
    public void HostDefaults_DescribeHostRoleAndStayUnavailableWithoutTransport()
    {
        var vm = CreateHost();

        Assert.Equal(LanSetupMode.Host, vm.Mode);
        Assert.True(vm.IsHost);
        Assert.False(vm.IsJoin);
        Assert.Equal("СЕТЕВОЙ МАТЧ", vm.Eyebrow);
        Assert.Equal("Создать матч", vm.Title);
        Assert.Equal("Создать матч", vm.ActionLabel);
        Assert.Equal("Хост", vm.RoleLabel);
        Assert.Equal("Вы создаёте матч. Передайте второму игроку адрес и порт.", vm.RoleDescription);
        Assert.Equal("Игрок 1", vm.PlayerName);
        Assert.Equal("Игрок 1", vm.DefaultPlayerName);
        Assert.Equal("7777", vm.PortText);
        Assert.Equal(string.Empty, vm.HostAddress);

        Assert.False(vm.IsTransportAvailable);
        Assert.True(vm.IsTransportUnavailable);
        Assert.False(vm.CanStart);
        Assert.Null(vm.ValidationMessage);
        Assert.Null(vm.PreparedSettings);
    }

    [Fact]
    public void JoinDefaults_UseSecondPlayerAndRequireAHostAddress()
    {
        var vm = CreateJoin();

        Assert.Equal(LanSetupMode.Join, vm.Mode);
        Assert.True(vm.IsJoin);
        Assert.False(vm.IsHost);
        Assert.Equal("СЕТЕВОЙ МАТЧ", vm.Eyebrow);
        Assert.Equal("Подключиться", vm.Title);
        Assert.Equal("Подключиться", vm.ActionLabel);
        Assert.Equal("Гость", vm.RoleLabel);
        Assert.Equal("Введите адрес и порт хоста.", vm.RoleDescription);
        Assert.Equal("Игрок 2", vm.PlayerName);
        Assert.Equal("Игрок 2", vm.DefaultPlayerName);
        Assert.Equal("7777", vm.PortText);
        Assert.Equal(string.Empty, vm.HostAddress);

        Assert.True(vm.HasAddressError);
        Assert.NotNull(vm.AddressError);
        Assert.Equal(vm.AddressError, vm.ValidationMessage);
        Assert.False(vm.CanStart);
        Assert.False(vm.IsTransportAvailable);
        Assert.True(vm.IsTransportUnavailable);
    }

    [Fact]
    public void TransportDependency_IsExplainedHonestlyInNoticeAndDisabledReason()
    {
        var vm = CreateHost();

        Assert.Equal("Сетевой модуль ещё не подключён", vm.TransportNoticeTitle);
        Assert.Equal(
            "Создание и подключение матча по сети появятся после подключения сетевой подсистемы.",
            vm.TransportNoticeBody);
        Assert.Contains("после подключения сетевой подсистемы", vm.TransportNoticeBody);
        Assert.DoesNotContain("Issue", vm.TransportNoticeBody);
        Assert.DoesNotContain("#35", vm.TransportNoticeBody);

        var reason = vm.StartDisabledReason;
        Assert.NotNull(reason);
        Assert.Equal($"{vm.TransportNoticeTitle} {vm.TransportNoticeBody}", reason);
        Assert.Contains("Сетевой модуль ещё не подключён", reason);
        Assert.Contains("после подключения сетевой подсистемы", reason);
        Assert.DoesNotContain("Issue", reason);
        Assert.DoesNotContain("#35", reason);
    }

    [Fact]
    public void UserFacingCopy_DoesNotExposeTaskOrIssueNumbers()
    {
        foreach (var mode in new[] { LanSetupMode.Host, LanSetupMode.Join })
        {
            var vm = new LanSetupViewModel(
                mode,
                transportAvailable: false,
                localAddressesProvider: () => SampleAddresses);

            string?[] copy =
            [
                vm.Eyebrow,
                vm.Title,
                vm.RoleLabel,
                vm.RoleDescription,
                vm.ActionLabel,
                vm.NameHint,
                vm.TransportNoticeTitle,
                vm.TransportNoticeBody,
                vm.StartDisabledReason,
                vm.NameError,
                vm.PortError,
                vm.AddressError
            ];

            foreach (var text in copy)
            {
                if (text is null)
                    continue;

                Assert.DoesNotContain("Issue", text, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("#", text, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void UnknownMode_IsRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new LanSetupViewModel((LanSetupMode)99));
    }

    // --- Доступность транспорта и seam запуска ---

    [Fact]
    public void UnavailableTransport_NeverStartsEvenWithValidHostInput()
    {
        var vm = CreateHost(transportAvailable: false);
        var events = new List<LanEndpointSettings>();
        vm.StartRequested += (_, settings) => events.Add(settings);

        Assert.True(vm.IsHost);
        Assert.Null(vm.ValidationMessage);
        Assert.False(vm.CanStart);
        Assert.Contains("после подключения сетевой подсистемы", vm.StartDisabledReason);
        Assert.DoesNotContain("Issue", vm.StartDisabledReason);

        Assert.False(vm.TryStart());
        Assert.Empty(events);
        Assert.Null(vm.PreparedSettings);
    }

    [Fact]
    public void UnavailableTransport_NeverStartsEvenWithValidJoinInput()
    {
        var vm = CreateJoin(transportAvailable: false);
        vm.HostAddress = "192.168.1.10";
        vm.PlayerName = "Кэн";
        vm.PortText = "8080";

        var events = new List<LanEndpointSettings>();
        vm.StartRequested += (_, settings) => events.Add(settings);

        Assert.Null(vm.AddressError);
        Assert.Null(vm.ValidationMessage);
        Assert.False(vm.CanStart);
        Assert.False(vm.TryStart());
        Assert.Empty(events);
        Assert.Null(vm.PreparedSettings);
    }

    [Fact]
    public void AvailableTransport_HostWithDefaults_StartsAndPublishesPreparedSettings()
    {
        var vm = CreateHost(transportAvailable: true);
        LanEndpointSettings? received = null;
        object? sender = null;
        vm.StartRequested += (source, settings) =>
        {
            sender = source;
            received = settings;
        };

        Assert.True(vm.IsTransportAvailable);
        Assert.False(vm.IsTransportUnavailable);
        Assert.True(vm.CanStart);
        Assert.Null(vm.StartDisabledReason);
        Assert.Null(vm.PreparedSettings);

        Assert.True(vm.TryStart());

        var expected = new LanEndpointSettings(LanSetupMode.Host, "Игрок 1", "192.168.1.10", 7777);
        Assert.Same(vm, sender);
        Assert.Equal(expected, received);
        Assert.Equal(expected, vm.PreparedSettings);
    }

    [Fact]
    public void AvailableTransport_JoinIsBlockedUntilAddressIsValid_ThenStarts()
    {
        var vm = CreateJoin(transportAvailable: true);
        var events = new List<LanEndpointSettings>();
        vm.StartRequested += (_, settings) => events.Add(settings);

        Assert.False(vm.CanStart);
        Assert.NotNull(vm.AddressError);
        Assert.False(vm.TryStart());
        Assert.Empty(events);
        Assert.NotNull(vm.StartDisabledReason);
        Assert.Contains("Проверьте поля формы", vm.StartDisabledReason);

        vm.HostAddress = "192.168.1.10";

        Assert.Null(vm.AddressError);
        Assert.True(vm.CanStart);
        Assert.Null(vm.StartDisabledReason);
        Assert.Null(vm.ValidationMessage);

        Assert.True(vm.TryStart());
        Assert.Single(events);
        Assert.Equal(new LanEndpointSettings(LanSetupMode.Join, "Игрок 2", "192.168.1.10", 7777), events[0]);
    }

    [Fact]
    public void TryStart_RaisesStartRequestedOnlyForValidInput()
    {
        var vm = CreateHost(transportAvailable: true);
        var events = new List<LanEndpointSettings>();
        vm.StartRequested += (_, settings) => events.Add(settings);

        vm.PortText = "0";
        Assert.False(vm.CanStart);
        Assert.False(vm.TryStart());
        Assert.Empty(events);
        Assert.Null(vm.PreparedSettings);

        vm.PortText = "65535";
        Assert.True(vm.CanStart);
        Assert.True(vm.TryStart());
        Assert.Single(events);
        Assert.Equal(65535, events[0].Port);
        Assert.Equal(events[0], vm.PreparedSettings);
    }

    [Fact]
    public void JoinTryStart_TrimsNameAndAddress_AndConvertsPortToInt()
    {
        var vm = CreateJoin(transportAvailable: true);
        LanEndpointSettings? received = null;
        vm.StartRequested += (_, settings) => received = settings;

        vm.PlayerName = "  Самурай  ";
        vm.HostAddress = "  127.0.0.1  ";
        vm.PortText = " 8080 ";

        Assert.True(vm.CanStart);
        Assert.True(vm.TryStart());
        Assert.Equal(
            new LanEndpointSettings(LanSetupMode.Join, "Самурай", "127.0.0.1", 8080),
            received);
        Assert.Equal(received, vm.PreparedSettings);
    }

    [Fact]
    public void EditingInputAfterSuccessfulStart_ClearsStalePreparedSettings()
    {
        var vm = CreateHost(transportAvailable: true);

        Assert.True(vm.TryStart());
        Assert.NotNull(vm.PreparedSettings);

        vm.PortText = "7778";

        Assert.Null(vm.PreparedSettings);
        Assert.True(vm.TryStart());
        Assert.Equal(7778, vm.PreparedSettings!.Port);
    }

    // --- IPv4 ---

    [Theory]
    [InlineData("192.168.1.10")]
    [InlineData("127.0.0.1")]
    [InlineData("10.0.0.5")]
    [InlineData("172.16.0.1")]
    [InlineData("  192.168.1.10  ")]
    public void Join_AcceptsCanonicalIPv4Addresses(string address)
    {
        var vm = CreateJoin(transportAvailable: true);

        vm.HostAddress = address;

        Assert.Null(vm.AddressError);
        Assert.False(vm.HasAddressError);
        Assert.Null(vm.NameError);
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
        var vm = CreateJoin(transportAvailable: true);
        var events = new List<LanEndpointSettings>();
        vm.StartRequested += (_, settings) => events.Add(settings);

        vm.HostAddress = address;

        Assert.True(vm.HasAddressError);
        Assert.Contains("нельзя указать как адрес хоста", vm.AddressError);
        Assert.False(vm.CanStart);
        Assert.False(vm.TryStart());
        Assert.Empty(events);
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
        var vm = CreateJoin(transportAvailable: true);
        var events = new List<LanEndpointSettings>();
        vm.StartRequested += (_, settings) => events.Add(settings);

        vm.HostAddress = address;

        Assert.True(vm.HasAddressError);
        Assert.NotNull(vm.AddressError);
        Assert.Equal(vm.AddressError, vm.ValidationMessage);
        Assert.False(vm.CanStart);
        Assert.False(vm.TryStart());
        Assert.Empty(events);
    }

    [Fact]
    public void Join_EmptyAndMalformedAddresses_HaveDistinctActionableMessages()
    {
        var vm = CreateJoin(transportAvailable: true);

        Assert.Contains("Укажите IPv4-адрес", vm.AddressError);

        vm.HostAddress = "example.com";

        Assert.NotNull(vm.AddressError);
        Assert.Contains("192.168.1.10", vm.AddressError);
        Assert.Contains("IPv4", vm.AddressError);
    }

    // --- Порт ---

    [Theory]
    [InlineData("1", 1)]
    [InlineData("65535", 65535)]
    [InlineData("7777", 7777)]
    [InlineData(" 8080 ", 8080)]
    public void Port_AcceptsBoundariesAndSurroundingWhitespace(string text, int expected)
    {
        var vm = CreateJoin(transportAvailable: true);
        vm.HostAddress = "127.0.0.1";
        vm.PortText = text;

        Assert.Null(vm.PortError);
        Assert.False(vm.HasPortError);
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
        var vm = CreateHost(transportAvailable: true);
        var events = new List<LanEndpointSettings>();
        vm.StartRequested += (_, settings) => events.Add(settings);

        vm.PortText = text;

        Assert.True(vm.HasPortError);
        Assert.NotNull(vm.PortError);
        Assert.Equal(vm.PortError, vm.ValidationMessage);
        Assert.Null(vm.ParsedPort);
        Assert.False(vm.CanStart);
        Assert.False(vm.TryStart());
        Assert.Empty(events);
    }

    [Fact]
    public void PortMessages_ExplainRangeIntegerAndEmptyErrors()
    {
        var vm = CreateHost(transportAvailable: true);

        vm.PortText = "0";
        Assert.Contains("1 до 65535", vm.PortError);

        vm.PortText = "65536";
        Assert.Contains("1 до 65535", vm.PortError);

        vm.PortText = "abc";
        Assert.Contains("целое", vm.PortError);

        vm.PortText = " ";
        Assert.Contains("Укажите порт", vm.PortError);
    }

    // --- Имя ---

    [Fact]
    public void EmptyOrWhitespaceName_FallsBackToModeDefault()
    {
        var host = CreateHost(transportAvailable: true);
        host.PortText = "7777";
        host.PlayerName = "   ";

        Assert.Null(host.NameError);
        Assert.Equal("Игрок 1", host.EffectivePlayerName);
        Assert.True(host.TryStart());
        Assert.Equal("Игрок 1", host.PreparedSettings!.PlayerName);

        var join = CreateJoin(transportAvailable: true);
        join.HostAddress = "127.0.0.1";
        join.PlayerName = "\t ";

        Assert.Null(join.NameError);
        Assert.Equal("Игрок 2", join.EffectivePlayerName);
        Assert.True(join.TryStart());
        Assert.Equal("Игрок 2", join.PreparedSettings!.PlayerName);
    }

    [Fact]
    public void Name_IsTrimmedBeforeValidationAndReporting()
    {
        var join = CreateJoin(transportAvailable: true);
        join.HostAddress = "127.0.0.1";
        join.PlayerName = "  Кэн  ";

        Assert.Null(join.NameError);
        Assert.Equal("Кэн", join.EffectivePlayerName);

        Assert.True(join.TryStart());
        Assert.Equal("Кэн", join.PreparedSettings!.PlayerName);
    }

    [Fact]
    public void Name_AtLimitIsAccepted_OneCharacterOverIsRejected()
    {
        var atLimit = new string('Я', LanSetupRules.MaxPlayerNameLength);
        var vm = CreateJoin(transportAvailable: true);
        vm.HostAddress = "127.0.0.1";

        vm.PlayerName = atLimit;
        Assert.Null(vm.NameError);
        Assert.True(vm.CanStart);
        Assert.True(vm.TryStart());
        Assert.Equal(atLimit, vm.PreparedSettings!.PlayerName);

        vm.PlayerName = atLimit + "!";
        Assert.True(vm.HasNameError);
        Assert.NotNull(vm.NameError);
        Assert.Contains("24", vm.NameError);
        Assert.Equal(vm.NameError, vm.ValidationMessage);
        Assert.False(vm.CanStart);
        Assert.Null(vm.PreparedSettings);
        Assert.False(vm.TryStart());
    }

    [Fact]
    public void Name_SurroundingWhitespaceDoesNotCountTowardLimit()
    {
        var atLimit = new string('А', LanSetupRules.MaxPlayerNameLength);
        var vm = CreateHost(transportAvailable: true);

        vm.PlayerName = $"  {atLimit}  ";

        Assert.Null(vm.NameError);
        Assert.Equal(atLimit, vm.EffectivePlayerName);
        Assert.True(vm.CanStart);
    }

    // --- Адреса Host и Join ---

    [Fact]
    public void Host_ShowsActiveNonLoopbackIPv4Addresses_WithLoopbackLast()
    {
        string[] provided =
        [
            "192.168.1.20",
            "10.0.0.7",
            "127.0.0.1",
            "fe80::1",
            "",
            "192.168.1.20",
            " 172.16.4.2 ",
            "256.1.1.1",
            "127.1"
        ];
        var vm = new LanSetupViewModel(LanSetupMode.Host, localAddressesProvider: () => provided);

        Assert.Equal(
            ["192.168.1.20", "10.0.0.7", "172.16.4.2", "127.0.0.1"],
            vm.LocalAddresses);
        Assert.Equal("192.168.1.20", vm.PrimaryLocalAddress);
    }

    [Fact]
    public void Host_WithNoAdapterAddresses_StillOffersLoopbackForSinglePcCheck()
    {
        var vm = new LanSetupViewModel(
            LanSetupMode.Host,
            transportAvailable: true,
            localAddressesProvider: () => Array.Empty<string>());

        Assert.Equal(["127.0.0.1"], vm.LocalAddresses);
        Assert.Equal("127.0.0.1", vm.PrimaryLocalAddress);
        Assert.True(vm.CanStart);
        Assert.True(vm.TryStart());
        Assert.Equal("127.0.0.1", vm.PreparedSettings!.Address);
    }

    [Fact]
    public void Host_AddressProviderIsLazy_AndJoinNeverCallsIt()
    {
        var hostCalls = 0;
        var host = new LanSetupViewModel(
            LanSetupMode.Host,
            localAddressesProvider: () =>
            {
                hostCalls++;
                return SampleAddresses;
            });

        Assert.Equal(0, hostCalls);
        Assert.Equal(SampleAddresses[0], host.PrimaryLocalAddress);
        Assert.Equal(1, hostCalls);
        Assert.Equal(["192.168.1.10", "10.0.0.5", "127.0.0.1"], host.LocalAddresses);
        Assert.Equal(1, hostCalls);
        Assert.Equal(["192.168.1.10", "10.0.0.5", "127.0.0.1"], host.LocalAddresses);
        Assert.Equal(1, hostCalls);

        var joinCalls = 0;
        var join = new LanSetupViewModel(
            LanSetupMode.Join,
            transportAvailable: true,
            localAddressesProvider: () =>
            {
                joinCalls++;
                return SampleAddresses;
            });

        Assert.Empty(join.LocalAddresses);
        Assert.Equal(string.Empty, join.PrimaryLocalAddress);
        Assert.Equal(0, joinCalls);
    }

    [Fact]
    public void Host_AddressProviderFailure_FallsBackToLoopbackInsteadOfBreakingTheScreen()
    {
        var vm = new LanSetupViewModel(
            LanSetupMode.Host,
            localAddressesProvider: () => throw new InvalidOperationException("interfaces unavailable"));

        Assert.Equal(["127.0.0.1"], vm.LocalAddresses);
        Assert.Equal("127.0.0.1", vm.PrimaryLocalAddress);
    }

    [Fact]
    public void Host_DefaultProvider_ReturnsValidDistinctIPv4WithLoopbackLast()
    {
        var vm = new LanSetupViewModel(LanSetupMode.Host);

        var addresses = vm.LocalAddresses;

        Assert.NotEmpty(addresses);
        Assert.Equal(LanSetupRules.LoopbackAddress, addresses[^1]);
        Assert.All(addresses, address => Assert.True(LanSetupRules.TryParseIPv4(address, out _), address));
        Assert.Equal(addresses.Count, addresses.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void Host_DoesNotRequireOrValidateHostAddress_AndPublishesPrimaryLocalAddress()
    {
        var vm = CreateHost(transportAvailable: true);
        var events = new List<LanEndpointSettings>();
        vm.StartRequested += (_, settings) => events.Add(settings);

        vm.HostAddress = "это не адрес";

        Assert.False(vm.HasAddressError);
        Assert.Null(vm.AddressError);
        Assert.Null(vm.ValidationMessage);
        Assert.True(vm.CanStart);
        Assert.True(vm.TryStart());
        Assert.Single(events);
        Assert.Equal("192.168.1.10", events[0].Address);
        Assert.Equal(LanSetupMode.Host, events[0].Mode);
    }

    // --- Общая валидация и уведомления ---

    [Fact]
    public void ValidationMessage_ReportsFirstErrorInFieldOrder()
    {
        var overlong = new string('И', LanSetupRules.MaxPlayerNameLength + 1);
        var join = CreateJoin(transportAvailable: true);

        join.PlayerName = overlong;
        join.PortText = "0";
        join.HostAddress = "bad";
        Assert.Equal(join.NameError, join.ValidationMessage);

        join.PlayerName = "Игрок 2";
        Assert.Equal(join.PortError, join.ValidationMessage);

        join.PortText = "7777";
        Assert.Equal(join.AddressError, join.ValidationMessage);

        join.HostAddress = "127.0.0.1";
        Assert.Null(join.ValidationMessage);
        Assert.False(join.HasValidationError);
        Assert.True(join.CanStart);
    }

    [Fact]
    public void ChangingFields_RaisesComputedValidationAndCanStartNotifications()
    {
        var vm = CreateJoin(transportAvailable: true);
        var properties = new List<string?>();
        vm.PropertyChanged += (_, change) => properties.Add(change.PropertyName);

        vm.HostAddress = "192.168.1.10";

        Assert.Contains(nameof(LanSetupViewModel.HostAddress), properties);
        Assert.Contains(nameof(LanSetupViewModel.AddressError), properties);
        Assert.Contains(nameof(LanSetupViewModel.HasAddressError), properties);
        Assert.Contains(nameof(LanSetupViewModel.ValidationMessage), properties);
        Assert.Contains(nameof(LanSetupViewModel.HasValidationError), properties);
        Assert.Contains(nameof(LanSetupViewModel.CanStart), properties);
        Assert.Contains(nameof(LanSetupViewModel.StartDisabledReason), properties);

        properties.Clear();
        vm.PortText = "0";

        Assert.Contains(nameof(LanSetupViewModel.PortError), properties);
        Assert.Contains(nameof(LanSetupViewModel.HasPortError), properties);
        Assert.Contains(nameof(LanSetupViewModel.ParsedPort), properties);
        Assert.Contains(nameof(LanSetupViewModel.CanStart), properties);
        Assert.Contains(nameof(LanSetupViewModel.StartDisabledReason), properties);

        properties.Clear();
        vm.PlayerName = "Самурай";

        Assert.Contains(nameof(LanSetupViewModel.EffectivePlayerName), properties);
        Assert.Contains(nameof(LanSetupViewModel.ValidationMessage), properties);
    }

    [Fact]
    public void SettingSameFieldValue_DoesNotRaiseNotifications()
    {
        var vm = CreateJoin(transportAvailable: true);
        var raised = new List<string?>();
        vm.PropertyChanged += (_, change) => raised.Add(change.PropertyName);

        vm.HostAddress = vm.HostAddress;
        vm.PortText = "7777";
        vm.PlayerName = "Игрок 2";

        Assert.Empty(raised);
    }

    [Fact]
    public void StartDisabledReason_ExplainsInvalidFieldsWhenTransportIsAvailable()
    {
        var host = CreateHost(transportAvailable: true);
        host.PortText = "0";

        Assert.False(host.CanStart);
        Assert.NotNull(host.StartDisabledReason);
        Assert.Contains("Проверьте поля формы", host.StartDisabledReason);
        Assert.Contains("1 до 65535", host.StartDisabledReason);

        host.PortText = "7777";
        Assert.Null(host.StartDisabledReason);
    }

    [Fact]
    public void PreparedSettings_ExposeDtoFieldsForFutureNetworkingIntegration()
    {
        var host = CreateHost(transportAvailable: true);
        host.PlayerName = "Асука";
        host.PortText = "9000";

        Assert.Null(host.PreparedSettings);
        Assert.True(host.TryStart());
        var settings = host.PreparedSettings;

        Assert.NotNull(settings);
        Assert.Equal(LanSetupMode.Host, settings.Mode);
        Assert.Equal("Асука", settings.PlayerName);
        Assert.Equal("192.168.1.10", settings.Address);
        Assert.Equal(9000, settings.Port);
    }
}
