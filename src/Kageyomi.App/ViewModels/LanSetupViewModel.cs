using System;
using System.Collections.Generic;
using System.Globalization;
using Kageyomi.App.Models;
using ReactiveUI;

namespace Kageyomi.App.ViewModels;

/// <summary>
/// Состояние единого экрана LAN-матча: создание матча (Host) или подключение по IPv4 (Join).
/// Сетевой протокол ещё не реализован (Issue #35), поэтому при transportAvailable=false
/// экран только проверяет ввод, показывает локальные адреса и честно сообщает о недоступности.
/// </summary>
public sealed class LanSetupViewModel : ViewModelBase
{
    public const string TransportNoticeTitleText = "Сетевой модуль ещё не подключён";
    public const string TransportNoticeBodyText =
        "Создание и подключение к LAN-матчу станут доступны после подключения сетевой подсистемы.";

    private readonly bool _transportAvailable;
    private readonly string _defaultPlayerName;
    private readonly Lazy<IReadOnlyList<string>>? _localAddresses;
    private readonly string _title;
    private readonly string _actionLabel;
    private readonly string _roleLabel;
    private readonly string _roleDescription;
    private readonly string _eyebrow;

    private string _playerName;
    private string _portText;
    private string _hostAddress;
    private LanEndpointSettings? _preparedSettings;

    public LanSetupViewModel() : this(LanSetupMode.Host)
    {
    }

    /// <param name="mode">Создание матча (Host) или подключение к хосту (Join).</param>
    /// <param name="transportAvailable">
    /// Доступна ли сетевая подсистема. В production сейчас всегда false (Issue #35 ещё не готов);
    /// true открывает seam для будущей интеграции и тестов валидации.
    /// </param>
    /// <param name="localAddressesProvider">
    /// Источник локальных IPv4-адресов для режима Host. Вызывается лениво, при первом обращении
    /// к <see cref="LocalAddresses"/>, и только в режиме Host; по умолчанию читаются интерфейсы ОС.
    /// </param>
    public LanSetupViewModel(
        LanSetupMode mode,
        bool transportAvailable = false,
        Func<IReadOnlyList<string>>? localAddressesProvider = null)
    {
        if (!Enum.IsDefined(mode))
            throw new ArgumentOutOfRangeException(nameof(mode), mode, "Неизвестный режим LAN-экрана.");

        Mode = mode;
        _transportAvailable = transportAvailable;
        _defaultPlayerName = LanSetupRules.GetDefaultPlayerName(mode);
        _playerName = _defaultPlayerName;
        _portText = LanSetupRules.DefaultPort.ToString(CultureInfo.InvariantCulture);
        _hostAddress = string.Empty;

        if (mode == LanSetupMode.Host)
        {
            var provider = localAddressesProvider ?? LanSetupRules.DiscoverLocalIPv4Addresses;
            _localAddresses = new Lazy<IReadOnlyList<string>>(() =>
            {
                IReadOnlyList<string>? provided;
                try
                {
                    provided = provider();
                }
                catch (Exception)
                {
                    // Сбой поставщика адресов — вспомогательной информации — не должен ронять экран.
                    provided = null;
                }

                return LanSetupRules.NormalizeLocalAddresses(provided);
            });

            _title = "Создать матч по сети";
            _actionLabel = "Создать матч";
            _roleLabel = "Хост";
            _roleDescription = "Вы — хост. Второй игрок подключится к вам по адресу из списка справа.";
            _eyebrow = "СЕТЕВОЙ МАТЧ · ХОСТ";
        }
        else
        {
            _title = "Подключиться к матчу";
            _actionLabel = "Подключиться";
            _roleLabel = "Гость";
            _roleDescription = "Вы — гость. Введите IPv4-адрес компьютера, на котором создан матч.";
            _eyebrow = "СЕТЕВОЙ МАТЧ · ГОСТЬ";
        }
    }

    /// <summary>Поднято, когда TryStart успешно подготовил параметры и запуск разрешён.</summary>
    public event EventHandler<LanEndpointSettings>? StartRequested;

    public LanSetupMode Mode { get; }

    public bool IsHost => Mode == LanSetupMode.Host;

    public bool IsJoin => Mode == LanSetupMode.Join;

    /// <summary>Доступна ли сетевая подсистема. Сейчас в production — false (Issue #35).</summary>
    public bool IsTransportAvailable => _transportAvailable;

    public bool IsTransportUnavailable => !_transportAvailable;

    public string Eyebrow => _eyebrow;

    /// <summary>Название режима: «Создать матч по сети» или «Подключиться к матчу».</summary>
    public string Title => _title;

    /// <summary>Подпись основной кнопки действия.</summary>
    public string ActionLabel => _actionLabel;

    /// <summary>Роль на экране: «Хост» или «Гость».</summary>
    public string RoleLabel => _roleLabel;

    /// <summary>Пояснение роли и того, что нужно сделать.</summary>
    public string RoleDescription => _roleDescription;

    public string TransportNoticeTitle => TransportNoticeTitleText;

    public string TransportNoticeBody => TransportNoticeBodyText;

    /// <summary>Имя по умолчанию для текущего режима: «Игрок 1» (Host) или «Игрок 2» (Join).</summary>
    public string DefaultPlayerName => _defaultPlayerName;

    /// <summary>Подсказка под полем имени; пустое имя заменяется именем по умолчанию.</summary>
    public string NameHint => $"Пустое имя станет «{_defaultPlayerName}».";

    /// <summary>Введённое имя бойца. Пустая строка допустима и заменяется именем по умолчанию.</summary>
    public string PlayerName
    {
        get => _playerName;
        set
        {
            var normalized = value ?? string.Empty;
            if (_playerName == normalized)
                return;

            this.RaiseAndSetIfChanged(ref _playerName, normalized);
            OnInputChanged();
        }
    }

    /// <summary>Порт в виде строки: проверяется как целое число 1..65535. По умолчанию «7777».</summary>
    public string PortText
    {
        get => _portText;
        set
        {
            var normalized = value ?? string.Empty;
            if (_portText == normalized)
                return;

            this.RaiseAndSetIfChanged(ref _portText, normalized);
            OnInputChanged();
        }
    }

    /// <summary>
    /// IPv4-адрес компьютера-хоста. Используется только в режиме Join; в режиме Host
    /// поле скрыто и не требуется. По умолчанию пусто.
    /// </summary>
    public string HostAddress
    {
        get => _hostAddress;
        set
        {
            var normalized = value ?? string.Empty;
            if (_hostAddress == normalized)
                return;

            this.RaiseAndSetIfChanged(ref _hostAddress, normalized);
            OnInputChanged();
        }
    }

    /// <summary>Ошибка имени или null. Слишком длинное имя отклоняется, пустое — допустимо.</summary>
    public string? NameError
    {
        get
        {
            LanSetupRules.TryNormalizePlayerName(_playerName, _defaultPlayerName, out _, out var error);
            return error;
        }
    }

    public bool HasNameError => NameError is not null;

    /// <summary>Имя после обрезки пробелов; для пустого ввода — имя по умолчанию.</summary>
    public string EffectivePlayerName
    {
        get
        {
            LanSetupRules.TryNormalizePlayerName(_playerName, _defaultPlayerName, out var name, out _);
            return name;
        }
    }

    /// <summary>Ошибка порта или null.</summary>
    public string? PortError
    {
        get
        {
            LanSetupRules.TryParsePort(_portText, out _, out var error);
            return error;
        }
    }

    public bool HasPortError => PortError is not null;

    /// <summary>Проверенный порт или null, пока ввод некорректен.</summary>
    public int? ParsedPort => LanSetupRules.TryParsePort(_portText, out var port, out _) ? port : null;

    /// <summary>
    /// Ошибка адреса хоста для режима Join. В режиме Host адрес не вводится, поэтому всегда null.
    /// </summary>
    public string? AddressError => IsJoin ? LanSetupRules.ValidateJoinAddress(_hostAddress) : null;

    public bool HasAddressError => AddressError is not null;

    /// <summary>Первая ошибка полей в порядке «имя → порт → адрес»; null, если ввод корректен.</summary>
    public string? ValidationMessage => NameError ?? PortError ?? AddressError;

    public bool HasValidationError => ValidationMessage is not null;

    /// <summary>
    /// Локальные IPv4-адреса для показа хосту: адреса активных не-loopback интерфейсов,
    /// затем 127.0.0.1 как вариант для проверки на одном ПК. В режиме Join список пуст
    /// и поставщик адресов не вызывается. Перечисление ленивое: сеть не трогается в конструкторе.
    /// </summary>
    public IReadOnlyList<string> LocalAddresses => _localAddresses?.Value ?? Array.Empty<string>();

    /// <summary>Первый локальный адрес (для Host); пустая строка в режиме Join.</summary>
    public string PrimaryLocalAddress => IsHost && LocalAddresses.Count > 0 ? LocalAddresses[0] : string.Empty;

    /// <summary>
    /// Можно ли запустить действие: транспорт доступен и все поля корректны.
    /// При transportAvailable=false всегда false, даже если поля заполнены верно.
    /// </summary>
    public bool CanStart => _transportAvailable && ValidationMessage is null;

    /// <summary>
    /// Понятная причина, почему кнопка действия недоступна; null, когда запуск разрешён.
    /// Используется как подсказка (ToolTip) у disabled-кнопки.
    /// </summary>
    public string? StartDisabledReason
    {
        get
        {
            if (CanStart)
                return null;

            if (!_transportAvailable)
            {
                return "Сетевой модуль ещё не подключён. Создание и подключение к LAN-матчу станут доступны " +
                       "после подключения сетевой подсистемы.";
            }

            return ValidationMessage is { } error
                ? $"Проверьте поля формы: {error}"
                : "Запуск пока недоступен.";
        }
    }

    /// <summary>
    /// Параметры, подготовленные последним успешным <see cref="TryStart"/>. Сбрасываются при
    /// изменении любого поля, чтобы устаревшие данные не попали в будущую сетевую сессию.
    /// </summary>
    public LanEndpointSettings? PreparedSettings
    {
        get => _preparedSettings;
        private set => this.RaiseAndSetIfChanged(ref _preparedSettings, value);
    }

    /// <summary>
    /// Проверяет ввод и при доступном транспорте поднимает <see cref="StartRequested"/>
    /// с подготовленными параметрами. Пока Issue #35 не подключён (transportAvailable=false),
    /// всегда возвращает false и ничего не запускает: ожидание или успех не имитируются.
    /// </summary>
    public bool TryStart()
    {
        if (!CanStart)
            return false;

        var parsedPort = ParsedPort;
        if (parsedPort is null)
            return false;

        var address = IsHost ? PrimaryLocalAddress : _hostAddress.Trim();
        var settings = new LanEndpointSettings(Mode, EffectivePlayerName, address, parsedPort.Value);
        PreparedSettings = settings;
        StartRequested?.Invoke(this, settings);
        return true;
    }

    private void OnInputChanged()
    {
        if (_preparedSettings is not null)
            PreparedSettings = null;
        RaiseValidationChanged();
    }

    private void RaiseValidationChanged()
    {
        this.RaisePropertyChanged(nameof(NameError));
        this.RaisePropertyChanged(nameof(HasNameError));
        this.RaisePropertyChanged(nameof(EffectivePlayerName));
        this.RaisePropertyChanged(nameof(PortError));
        this.RaisePropertyChanged(nameof(HasPortError));
        this.RaisePropertyChanged(nameof(ParsedPort));
        this.RaisePropertyChanged(nameof(AddressError));
        this.RaisePropertyChanged(nameof(HasAddressError));
        this.RaisePropertyChanged(nameof(ValidationMessage));
        this.RaisePropertyChanged(nameof(HasValidationError));
        this.RaisePropertyChanged(nameof(CanStart));
        this.RaisePropertyChanged(nameof(StartDisabledReason));
    }
}
