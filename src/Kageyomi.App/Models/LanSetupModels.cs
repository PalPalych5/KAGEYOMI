using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Kageyomi.App.Models;

/// <summary>Режим единого экрана LAN: создание матча или подключение к нему.</summary>
public enum LanSetupMode
{
    Host,
    Join
}

/// <summary>
/// Подготовленные, но ещё не отправленные параметры LAN-матча. DTO передаётся в событии
/// StartRequested и станет входом будущей сетевой сессии (Issue #35).
/// </summary>
/// <param name="Mode">Хост или гость.</param>
/// <param name="PlayerName">Имя бойца после нормализации (пустое заменено именем по умолчанию).</param>
/// <param name="Address">Для Join — введённый IPv4-адрес хоста; для Host — основной локальный адрес.</param>
/// <param name="Port">Проверенный порт в диапазоне 1..65535.</param>
public sealed record LanEndpointSettings(
    LanSetupMode Mode,
    string PlayerName,
    string Address,
    int Port);

/// <summary>
/// Проверка и нормализация пользовательского ввода LAN-экрана. Правила не зависят от UI
/// и не открывают сокетов: для списка адресов читается только таблица интерфейсов ОС.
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
            error = "Укажите порт — от 1 до 65535.";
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

    /// <summary>Возвращает null для корректного адреса или конкретное сообщение об ошибке.</summary>
    public static string? ValidateJoinAddress(string? rawAddress)
    {
        var trimmed = (rawAddress ?? string.Empty).Trim();
        if (trimmed.Length == 0)
            return "Укажите IPv4-адрес компьютера-хоста.";

        if (!TryParseIPv4(trimmed, out var parsed))
            return $"Введите IPv4-адрес вида {JoinAddressExample} — без букв и имени хоста.";

        return IsUsableJoinTarget(parsed!)
            ? null
            : "Этот IPv4-адрес нельзя указать как адрес хоста. Укажите адрес компьютера в локальной сети " +
              "или 127.0.0.1 для проверки на одном ПК.";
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
    /// Нормализует список адресов для показа хосту: только валидные IPv4, без повторов,
    /// без loopback из интерфейсов и с 127.0.0.1 в конце как отдельным вариантом для одного ПК.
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
                if (string.Equals(trimmed, LoopbackAddress, StringComparison.Ordinal))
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
    /// Перечисляет IPv4-адреса активных не-loopback интерфейсов. Никаких подключений:
    /// только чтение сведений о сетевых интерфейсах ОС. Ошибки платформы не должны ронять экран.
    /// </summary>
    public static IReadOnlyList<string> DiscoverLocalIPv4Addresses()
    {
        var discovered = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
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

                foreach (var unicast in properties.UnicastAddresses)
                {
                    var address = unicast.Address;
                    if (address.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(address))
                        continue;

                    var text = address.ToString();
                    if (seen.Add(text))
                        discovered.Add(text);
                }
            }
        }
        catch (Exception error) when (error is NetworkInformationException or PlatformNotSupportedException or SocketException)
        {
            // Список адресов — вспомогательная информация: при недоступности сетевых сведений
            // экран всё равно покажет 127.0.0.1 и честное состояние сетевого модуля.
        }

        return discovered;
    }
}
