using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace Kageyomi.App.Models;

/// <summary>Режим экрана LAN: создание матча или подключение к нему.</summary>
public enum LanSetupMode
{
    Host,
    Join
}

/// <summary>Происхождение адреса, который хост может сообщить второму игроку.</summary>
public enum LanAddressKind
{
    LocalNetwork,
    VirtualAdapter,
    Loopback
}

/// <summary>
/// Один IPv4-адрес локального компьютера вместе с интерфейсом, на котором он
/// настроен. Виртуальные интерфейсы не отбрасываются: пользователь сам выбирает,
/// какой адрес передать, а loopback остаётся отдельным вариантом для одного ПК.
/// </summary>
public sealed record LanAddressCandidate(
    string Address,
    string InterfaceName,
    LanAddressKind Kind);

/// <summary>
/// Подготовленные параметры LAN-матча. Для Join Address — адрес хоста, к которому
/// подключается гость. Для Host Address всегда пустой: хост принимает подключения
/// на всех интерфейсах, а не только на произвольно выбранном первом адресе.
/// </summary>
/// <param name="Mode">Хост или гость.</param>
/// <param name="PlayerName">Имя бойца после нормализации.</param>
/// <param name="Address">Адрес хоста для Join; для Host — пустая строка.</param>
/// <param name="Port">Проверенный порт в диапазоне 1..65535.</param>
public sealed record LanEndpointSettings(
    LanSetupMode Mode,
    string PlayerName,
    string Address,
    int Port);

/// <summary>Пользовательская причина неудачного запуска или подключения.</summary>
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
/// Контракт между готовым экраном LAN и будущей сетевой сессией (Issue #35).
/// Реализация сама создаёт матч или подключается к хосту; UI не открывает сокеты и
/// не подменяет транспорт. Успешное завершение задачи означает, что сессия готова
/// и оркестратор может перейти к бою. До успеха экран показывает ожидание либо
/// подключение и позволяет отменить операцию через переданный CancellationToken.
/// </summary>
public interface ILanMatchConnector
{
    Task ConnectAsync(LanEndpointSettings settings, CancellationToken cancellationToken);
}

/// <summary>
/// Проверка и нормализация пользовательского ввода LAN-экранов. Правила не зависят
/// от UI и не открывают сокетов: для списка адресов читается только таблица интерфейсов ОС.
/// </summary>
public static class LanSetupRules
{
    public const int DefaultPort = 7777;
    public const int MinPort = 1;
    public const int MaxPort = 65535;
    public const int MaxPlayerNameLength = 24;
    public const string HostPlayerName = "Игрок 1";
    public const string JoinPlayerName = "Игрок 2";
    public const string LoopbackAddress = "127.0.0.1";
    public const string JoinAddressExample = "192.168.1.10";

    public static string GetDefaultPlayerName(LanSetupMode mode) =>
        mode == LanSetupMode.Host ? HostPlayerName : JoinPlayerName;

    /// <summary>Пустое или пробельное имя заменяется именем по умолчанию; длинное — отклоняется.</summary>
    public static bool TryNormalizePlayerName(string? rawName, string fallbackName, out string name, out string? error)
    {
        var trimmed = (rawName ?? string.Empty).Trim();
        if (trimmed.Length == 0)
        {
            name = fallbackName;
            error = null;
            return true;
        }

        name = trimmed;
        if (trimmed.Length > MaxPlayerNameLength)
        {
            error = $"Имя — не длиннее {MaxPlayerNameLength} символов.";
            return false;
        }

        error = null;
        return true;
    }

    /// <summary>Порт должен быть целым числом в диапазоне 1..65535.</summary>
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
    /// Принимает только каноническую точечную запись IPv4 (четыре октета). Сокращённые
    /// формы вроде «127.1» и восьмеричные «010.0.0.1», которые также разбирает
    /// IPAddress.TryParse, отклоняются: пользователь должен ввести адрес явно.
    /// </summary>
    public static bool TryParseIPv4(string? rawAddress, out IPAddress? address)
    {
        address = null;
        var trimmed = (rawAddress ?? string.Empty).Trim();
        if (trimmed.Length == 0)
            return false;

        if (!IPAddress.TryParse(trimmed, out var parsed) || parsed.AddressFamily != AddressFamily.InterNetwork)
            return false;

        // TryParse принимает сокращённые формы («127.1» = 127.0.0.1) и ведущие нули как
        // восьмеричные. Сравнение с канонической записью оставляет обычный IPv4 из 4 октетов.
        if (!string.Equals(trimmed, parsed.ToString(), StringComparison.Ordinal))
            return false;

        address = parsed;
        return true;
    }

    /// <summary>Возвращает null для корректного адреса или краткое объяснение ошибки.</summary>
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

    /// <summary>
    /// Для подключения принимается адрес конкретного хоста: loopback (проверка на одном ПК)
    /// или обычный unicast-адрес. Неопределённые адреса (0.0.0.0/8), multicast и
    /// зарезервированная/широковещательная область 224–255 не являются адресом хоста.
    /// Синтаксическая проверка <see cref="TryParseIPv4"/> остаётся отдельной: она нужна
    /// и для разбора адресов интерфейсов.
    /// </summary>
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

    /// <summary>
    /// Нормализует строковый список для совместимости: валидные IPv4 без повторов,
    /// без loopback из интерфейсов и с 127.0.0.1 в конце как отдельным вариантом.
    /// </summary>
    public static IReadOnlyList<string> NormalizeLocalAddresses(IEnumerable<string?>? addresses)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (addresses is not null)
        {
            foreach (var raw in addresses)
            {
                var trimmed = (raw ?? string.Empty).Trim();
                if (!TryParseIPv4(trimmed, out var parsed) || IPAddress.IsLoopback(parsed!))
                    continue;
                if (seen.Add(trimmed))
                    result.Add(trimmed);
            }
        }

        if (seen.Add(LoopbackAddress))
            result.Add(LoopbackAddress);

        return result;
    }

    /// <summary>
    /// Нормализует адреса с классификацией: локальные интерфейсы идут первыми,
    /// виртуальные — следом, loopback всегда последний. При повторе адреса на разных
    /// адаптерах предпочтение получает физический локальный интерфейс.
    /// </summary>
    public static IReadOnlyList<LanAddressCandidate> NormalizeLocalAddressCandidates(
        IEnumerable<LanAddressCandidate?>? addresses)
    {
        var unique = new List<LanAddressCandidate>();
        var byAddress = new Dictionary<string, int>(StringComparer.Ordinal);
        if (addresses is not null)
        {
            foreach (var candidate in addresses)
            {
                if (candidate is null)
                    continue;

                var trimmed = (candidate.Address ?? string.Empty).Trim();
                if (!TryParseIPv4(trimmed, out var parsed) || IPAddress.IsLoopback(parsed!))
                    continue;

                var kind = candidate.Kind == LanAddressKind.VirtualAdapter
                    ? LanAddressKind.VirtualAdapter
                    : LanAddressKind.LocalNetwork;
                var normalized = new LanAddressCandidate(
                    trimmed,
                    (candidate.InterfaceName ?? string.Empty).Trim(),
                    kind);

                if (byAddress.TryGetValue(trimmed, out var existingIndex))
                {
                    if (kind == LanAddressKind.LocalNetwork &&
                        unique[existingIndex].Kind != LanAddressKind.LocalNetwork)
                    {
                        unique[existingIndex] = normalized;
                    }
                }
                else
                {
                    byAddress.Add(trimmed, unique.Count);
                    unique.Add(normalized);
                }
            }
        }

        var ordered = unique.Where(item => item.Kind == LanAddressKind.LocalNetwork)
            .Concat(unique.Where(item => item.Kind == LanAddressKind.VirtualAdapter))
            .ToList();
        ordered.Add(new LanAddressCandidate(LoopbackAddress, string.Empty, LanAddressKind.Loopback));
        return ordered;
    }

    /// <summary>
    /// Перечисляет IPv4-адреса активных интерфейсов, не скрывая виртуальные адаптеры:
    /// Hyper-V, WSL, VPN и другие активные интерфейсы видны пользователю как отдельные
    /// варианты с подписью. Loopback добавляется последним. Никаких подключений:
    /// только чтение сведений об интерфейсах ОС. Ошибки платформы не роняют экран.
    /// </summary>
    public static IReadOnlyList<LanAddressCandidate> DiscoverLocalAddressCandidates()
    {
        var discovered = new List<LanAddressCandidate>();
        try
        {
            foreach (var networkInterface in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (networkInterface.OperationalStatus != OperationalStatus.Up)
                    continue;
                if (networkInterface.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                    continue;

                IPInterfaceProperties properties;
                try
                {
                    properties = networkInterface.GetIPProperties();
                }
                catch (Exception error) when (error is NetworkInformationException or PlatformNotSupportedException or SocketException)
                {
                    continue;
                }

                var kind = IsVirtualAdapter(networkInterface.Name, networkInterface.Description,
                    networkInterface.NetworkInterfaceType)
                    ? LanAddressKind.VirtualAdapter
                    : LanAddressKind.LocalNetwork;

                foreach (var unicast in properties.UnicastAddresses)
                {
                    var address = unicast.Address;
                    if (address.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(address))
                        continue;

                    discovered.Add(new LanAddressCandidate(
                        address.ToString(),
                        networkInterface.Name ?? string.Empty,
                        kind));
                }
            }
        }
        catch (Exception error) when (error is NetworkInformationException or PlatformNotSupportedException or SocketException)
        {
            // Список адресов — вспомогательная информация: при недоступности сетевых
            // сведений экран всё равно покажет loopback.
        }

        return NormalizeLocalAddressCandidates(discovered);
    }

    /// <summary>Строковый вариант Discovery для диагностики и совместимых вызовов.</summary>
    public static IReadOnlyList<string> DiscoverLocalIPv4Addresses() =>
        DiscoverLocalAddressCandidates().Select(candidate => candidate.Address).ToArray();

    /// <summary>
    /// Определяет вероятный виртуальный адаптер по типу интерфейса и его имени/описанию.
    /// Это классификация для подписи в интерфейсе, а не фильтр: все адреса всё равно
    /// показываются пользователю.
    /// </summary>
    internal static bool IsVirtualAdapter(
        string? name,
        string? description,
        NetworkInterfaceType interfaceType)
    {
        if (interfaceType is NetworkInterfaceType.Tunnel or NetworkInterfaceType.Ppp)
            return true;

        var identity = $"{name} {description}".ToLowerInvariant();
        foreach (var marker in VirtualAdapterMarkers)
        {
            if (identity.Contains(marker, StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    private static readonly string[] VirtualAdapterMarkers =
    [
        "virtual", "hyper-v", "vethernet", "vmware", "virtualbox", "vbox",
        "docker", "wsl", "tailscale", "zerotier", "wireguard", "openvpn",
        "tap-windows", "anyconnect", "radmin", "hamachi", "vpn", "tunnel", "pseudo"
    ];
}
