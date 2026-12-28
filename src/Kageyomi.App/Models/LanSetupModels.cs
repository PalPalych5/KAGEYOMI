using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Kageyomi.Core.Multiplayer;

namespace Kageyomi.App.Models;

public enum LanSetupMode
{
    Host,
    Join
}

public enum LanAddressKind
{
    LocalNetwork,
    VirtualAdapter,
    Loopback
}

/// <summary>ОС-независимый снимок сетевого интерфейса для детерминированной фильтрации и тестов.</summary>
public sealed record LanNetworkInterfaceInfo(
    string Name,
    string Description,
    NetworkInterfaceType InterfaceType,
    OperationalStatus OperationalStatus,
    IReadOnlyList<string> IPv4Addresses,
    bool HasIPv4Gateway);

public sealed record LanAddressCandidate(
    string Address,
    string InterfaceName,
    LanAddressKind Kind,
    bool HasDefaultGateway = false);

/// <summary>
/// Параметры LAN-матча. Для Host <see cref="Address"/> всегда пустой: хост слушает
/// все интерфейсы, а не только выбранный адрес.
/// </summary>
public sealed record LanEndpointSettings(
    LanSetupMode Mode,
    string PlayerName,
    string Address,
    int Port);

public sealed class LanConnectionException : Exception
{
    public LanConnectionException(string message) : base(message)
    {
    }

    public LanConnectionException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// Контракт запуска/подключения LAN-сессии. Успешное завершение означает, что сессия готова;
/// до этого UI показывает ожидание или подключение и поддерживает отмену через токен.
/// </summary>
public interface ILanMatchConnector
{
    Task ConnectAsync(LanEndpointSettings settings, CancellationToken cancellationToken);
}

/// <summary>Проверка и нормализация ввода LAN-экранов без открытия сокетов.</summary>
public static class LanSetupRules
{
    public const int DefaultPort = NetworkProtocolConstants.DefaultPort;
    public const int MinPort = 1;
    public const int MaxPort = 65535;
    public const string HostPlayerName = "Игрок 1";
    public const string JoinPlayerName = "Игрок 2";
    public const string LoopbackAddress = "127.0.0.1";
    public const string JoinAddressExample = "192.168.1.10";

    public static string GetDefaultPlayerName(LanSetupMode mode) =>
        mode == LanSetupMode.Host ? HostPlayerName : JoinPlayerName;

    /// <summary>Обрезает внешние пробелы без ограничения длины; пустую строку заменяет значением по умолчанию.</summary>
    public static string NormalizePlayerName(string? rawName, string fallbackName)
    {
        var trimmed = (rawName ?? string.Empty).Trim();
        return trimmed.Length == 0 ? fallbackName : trimmed;
    }

    public static bool TryParsePort(string? rawPort, out int port, out string? error)
    {
        port = 0;
        var trimmed = (rawPort ?? string.Empty).Trim();
        if (trimmed.Length == 0)
        {
            error = "Укажите порт.";
            return false;
        }

        if (!int.TryParse(trimmed, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed))
        {
            error = "Порт — целое число от 1 до 65535.";
            return false;
        }

        if (parsed is < MinPort or > MaxPort)
        {
            error = "Порт — от 1 до 65535.";
            return false;
        }

        port = parsed;
        error = null;
        return true;
    }

    /// <summary>
    /// Принимает только каноническую запись IPv4 из 4 октетов: сокращённые («127.1»)
    /// и восьмеричные («010.0.0.1») формы отклоняются сравнением с <c>parsed.ToString()</c>.
    /// </summary>
    public static bool TryParseIPv4(string? rawAddress, out IPAddress? address)
    {
        address = null;
        var trimmed = (rawAddress ?? string.Empty).Trim();
        if (trimmed.Length == 0)
            return false;

        if (!IPAddress.TryParse(trimmed, out var parsed) || parsed.AddressFamily != AddressFamily.InterNetwork)
            return false;

        if (!string.Equals(trimmed, parsed.ToString(), StringComparison.Ordinal))
            return false;

        address = parsed;
        return true;
    }

    public static string? ValidateJoinAddress(string? rawAddress)
    {
        var trimmed = (rawAddress ?? string.Empty).Trim();
        if (trimmed.Length == 0)
            return "Укажите IP-адрес соперника.";

        if (!TryParseIPv4(trimmed, out var parsed))
            return $"Неверный IP-адрес. Пример: {JoinAddressExample}.";

        return IsUsableJoinTarget(parsed!)
            ? null
            : "Укажите адрес компьютера-хоста в локальной сети.";
    }

    /// <summary>Loopback или unicast IPv4 (первый октет 1..223); исключает 0.0.0.0/8, multicast и 224–255.</summary>
    public static bool IsUsableJoinTarget(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (address.AddressFamily != AddressFamily.InterNetwork)
            return false;
        if (IPAddress.IsLoopback(address))
            return true;

        var firstOctet = address.GetAddressBytes()[0];
        return firstOctet is > 0 and < 224;
    }

    public static bool IsPrivateIPv4(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (address.AddressFamily != AddressFamily.InterNetwork)
            return false;

        var bytes = address.GetAddressBytes();
        return bytes[0] == 10 ||
               (bytes[0] == 172 && bytes[1] is >= 16 and <= 31) ||
               (bytes[0] == 192 && bytes[1] == 168);
    }

    public static bool IsApipaIPv4(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (address.AddressFamily != AddressFamily.InterNetwork)
            return false;

        var bytes = address.GetAddressBytes();
        return bytes[0] == 169 && bytes[1] == 254;
    }

    /// <summary>
    /// Оставляет IPv4-адреса активных физических интерфейсов. Виртуальные адаптеры,
    /// VPN и loopback исключаются (но доступны для ручного ввода); CGNAT (100.64.0.0/10)
    /// признаком VPN не считается.
    /// </summary>
    public static IReadOnlyList<LanAddressCandidate> SelectPhysicalLocalAddresses(
        IEnumerable<LanNetworkInterfaceInfo?>? interfaces)
    {
        var discovered = new List<LanAddressCandidate>();
        if (interfaces is not null)
        {
            foreach (var info in interfaces)
            {
                if (info is null ||
                    info.OperationalStatus != OperationalStatus.Up ||
                    info.InterfaceType == NetworkInterfaceType.Loopback ||
                    info.IPv4Addresses is null ||
                    info.IPv4Addresses.Count == 0)
                {
                    continue;
                }

                if (IsVirtualAdapter(info.Name, info.Description, info.InterfaceType))
                    continue;

                foreach (var rawAddress in info.IPv4Addresses)
                {
                    var trimmed = (rawAddress ?? string.Empty).Trim();
                    if (!TryParseIPv4(trimmed, out var parsed) || IPAddress.IsLoopback(parsed!) || !IsUsableJoinTarget(parsed!))
                        continue;

                    discovered.Add(new LanAddressCandidate(
                        trimmed,
                        (info.Name ?? string.Empty).Trim(),
                        LanAddressKind.LocalNetwork,
                        info.HasIPv4Gateway));
                }
            }
        }

        return NormalizeLocalAddressCandidates(discovered);
    }

    /// <summary>Нормализует, дедуплицирует и сортирует адреса физических интерфейсов.</summary>
    public static IReadOnlyList<LanAddressCandidate> NormalizeLocalAddressCandidates(
        IEnumerable<LanAddressCandidate?>? addresses)
    {
        var unique = new List<LanAddressCandidate>();
        var byAddress = new Dictionary<string, int>(StringComparer.Ordinal);
        if (addresses is not null)
        {
            foreach (var candidate in addresses)
            {
                if (candidate is null || candidate.Kind != LanAddressKind.LocalNetwork)
                    continue;

                var trimmed = (candidate.Address ?? string.Empty).Trim();
                if (!TryParseIPv4(trimmed, out var parsed) || IPAddress.IsLoopback(parsed!) || !IsUsableJoinTarget(parsed!))
                    continue;

                var normalized = new LanAddressCandidate(
                    trimmed,
                    (candidate.InterfaceName ?? string.Empty).Trim(),
                    LanAddressKind.LocalNetwork,
                    candidate.HasDefaultGateway);

                if (byAddress.TryGetValue(trimmed, out var existingIndex))
                {
                    if (normalized.HasDefaultGateway && !unique[existingIndex].HasDefaultGateway)
                        unique[existingIndex] = normalized;
                }
                else
                {
                    byAddress.Add(trimmed, unique.Count);
                    unique.Add(normalized);
                }
            }
        }

        unique.Sort(ComparePhysicalCandidates);
        return unique;
    }

    /// <summary>Читает IPv4-адреса активных физических интерфейсов ОС; при ошибке возвращает пустой список.</summary>
    public static IReadOnlyList<LanAddressCandidate> DiscoverLocalAddressCandidates()
    {
        var snapshots = new List<LanNetworkInterfaceInfo>();
        try
        {
            foreach (var networkInterface in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (networkInterface.OperationalStatus != OperationalStatus.Up ||
                    networkInterface.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                {
                    continue;
                }

                IPInterfaceProperties properties;
                try
                {
                    properties = networkInterface.GetIPProperties();
                }
                catch (Exception error) when (error is NetworkInformationException or PlatformNotSupportedException or SocketException)
                {
                    continue;
                }

                var ipv4Addresses = new List<string>();
                foreach (var unicast in properties.UnicastAddresses)
                {
                    var address = unicast.Address;
                    if (address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(address))
                        ipv4Addresses.Add(address.ToString());
                }

                if (ipv4Addresses.Count == 0)
                    continue;

                var hasGateway = properties.GatewayAddresses.Any(gateway =>
                    gateway.Address.AddressFamily == AddressFamily.InterNetwork &&
                    !IPAddress.Any.Equals(gateway.Address) &&
                    !IPAddress.IsLoopback(gateway.Address));

                snapshots.Add(new LanNetworkInterfaceInfo(
                    networkInterface.Name ?? string.Empty,
                    networkInterface.Description ?? string.Empty,
                    networkInterface.NetworkInterfaceType,
                    networkInterface.OperationalStatus,
                    ipv4Addresses,
                    hasGateway));
            }
        }
        catch (Exception error) when (error is NetworkInformationException or PlatformNotSupportedException or SocketException)
        {
            // Список адресов — вспомогательная информация.
        }

        return SelectPhysicalLocalAddresses(snapshots);
    }

    /// <summary>Определяет виртуальный интерфейс (гипервизор, контейнер, VPN); CGNAT не считается признаком VPN.</summary>
    internal static bool IsVirtualAdapter(
        string? name,
        string? description,
        NetworkInterfaceType interfaceType)
    {
        if (interfaceType is NetworkInterfaceType.Tunnel or NetworkInterfaceType.Ppp)
            return true;

        var trimmedName = (name ?? string.Empty).Trim();
        if (trimmedName.StartsWith("br-", StringComparison.OrdinalIgnoreCase))
            return true;

        var identity = $"{name} {description}".ToLowerInvariant();
        foreach (var marker in VirtualAdapterMarkers)
        {
            if (identity.Contains(marker, StringComparison.Ordinal))
                return true;
        }

        foreach (var token in identity.Split([' ', '-', '_', '(', ')', '[', ']', '/', '\\', '.', ',', ':', ';'],
                     StringSplitOptions.RemoveEmptyEntries))
        {
            if (token is "wg" or "tun" or "tap" or "cni" ||
                token.StartsWith("veth", StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    private static int ComparePhysicalCandidates(LanAddressCandidate left, LanAddressCandidate right)
    {
        var leftIp = IPAddress.Parse(left.Address);
        var rightIp = IPAddress.Parse(right.Address);

        var apipaCompare = IsApipaIPv4(leftIp).CompareTo(IsApipaIPv4(rightIp));
        if (apipaCompare != 0)
            return apipaCompare;

        var privateCompare = IsPrivateIPv4(rightIp).CompareTo(IsPrivateIPv4(leftIp));
        if (privateCompare != 0)
            return privateCompare;

        var gatewayCompare = right.HasDefaultGateway.CompareTo(left.HasDefaultGateway);
        if (gatewayCompare != 0)
            return gatewayCompare;

        var nameCompare = StringComparer.OrdinalIgnoreCase.Compare(left.InterfaceName, right.InterfaceName);
        if (nameCompare != 0)
            return nameCompare;

        return StringComparer.Ordinal.Compare(left.Address, right.Address);
    }

    private static readonly string[] VirtualAdapterMarkers =
    [
        "hyper-v", "vethernet", "vmware", "vmnet", "virtualbox", "vbox",
        "docker", "wsl", "podman", "virbr", "flannel",
        "kube", "npcap", "pseudo", "virtual",
        "tailscale", "zerotier", "wireguard", "openvpn", "tap-windows",
        "wintun", "anyconnect", "radmin", "hamachi", "nordlynx",
        "proton", "mullvad", "fortinet", "pulse secure", "pulsesecure", "utun", "vpn", "tunnel"
    ];
}
