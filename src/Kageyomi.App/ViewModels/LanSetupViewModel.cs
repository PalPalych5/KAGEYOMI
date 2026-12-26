using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Kageyomi.App.Models;
using ReactiveUI;

namespace Kageyomi.App.ViewModels;

/// <summary>Этап LAN-экрана: редактирование, ожидание хоста, подключение гостя или ошибка.</summary>
public enum LanSetupPhase
{
    Editing,
    WaitingForOpponent,
    Connecting,
    Failed
}

/// <summary>
/// Состояние экрана LAN: создание матча (Host) или подключение по IPv4 (Join).
/// Сетевой транспорт передаётся через <see cref="ILanMatchConnector"/>; без него
/// основное действие недоступно, и экран ничего не имитирует. Ожидание, подключение,
/// отмена и ошибка являются реальными состояниями ожидания коннектора.
/// </summary>
public class LanSetupViewModel : ReactiveObject
{
    internal const string DefaultFailureDetail = "Соединение не установлено. Попробуйте ещё раз.";

    private readonly ILanMatchConnector? _connector;
    private readonly Func<IReadOnlyList<LanAddressCandidate>>? _localAddressProvider;
    private IReadOnlyList<LanAddressOption>? _cachedAddressOptions;
    private readonly string _defaultPlayerName;
    private readonly string _title;
    private readonly string _actionLabel;
    private readonly string _subtitle;

    private string _playerName;
    private string _portText;
    private string _hostAddress;
    private bool _portTouched;
    private bool _addressTouched;
    private LanSetupPhase _phase = LanSetupPhase.Editing;
    private LanEndpointSettings? _preparedSettings;
    private LanEndpointSettings? _activeSettings;
    private string? _errorDetail;
    private CancellationTokenSource? _connectionRequest;

    public LanSetupViewModel() : this(LanSetupMode.Host)
    {
    }

    /// <param name="mode">Создание матча (Host) или подключение к хосту (Join).</param>
    /// <param name="connector">
    /// Контракт сетевого подключения. Пока он не передан, основное действие
    /// недоступно: ожидание и подключение не изображаются без реального транспорта.
    /// </param>
    /// <param name="localAddressProvider">
    /// Источник IPv4-адресов интерфейсов для режима Host. Вызывается лениво, только
    /// при первом обращении к адресам и только в режиме Host; по умолчанию читаются
    /// интерфейсы ОС без открытия сокетов.
    /// </param>
    public LanSetupViewModel(
        LanSetupMode mode,
        ILanMatchConnector? connector = null,
        Func<IReadOnlyList<LanAddressCandidate>>? localAddressProvider = null)
    {
        if (!Enum.IsDefined(mode))
            throw new ArgumentOutOfRangeException(nameof(mode), mode, "Неизвестный режим LAN-экрана.");

        Mode = mode;
        _connector = connector;
        _defaultPlayerName = LanSetupRules.GetDefaultPlayerName(mode);
        _playerName = _defaultPlayerName;
        _portText = LanSetupRules.DefaultPort.ToString(CultureInfo.InvariantCulture);
        _hostAddress = string.Empty;

        if (mode == LanSetupMode.Host)
        {
            _localAddressProvider = localAddressProvider ?? LanSetupRules.DiscoverLocalAddressCandidates;

            _title = "Создать матч";
            _actionLabel = "Создать матч";
            _subtitle = "Передайте второму игроку адрес и порт.";
        }
        else
        {
            _title = "Подключиться";
            _actionLabel = "Подключиться";
            _subtitle = string.Empty;
        }
    }

    /// <summary>
    /// Коннектор сообщил об успешном создании или установке сессии. Переход к бою
    /// выполняет оркестратор: экран лишь передаёт ему проверенные параметры.
    /// </summary>
    public event EventHandler<LanEndpointSettings>? ConnectionSucceeded;

    public LanSetupMode Mode { get; }

    public bool IsHost => Mode == LanSetupMode.Host;

    public bool IsJoin => Mode == LanSetupMode.Join;

    /// <summary>Заголовок экрана: «Создать матч» для хоста или «Подключиться» для гостя.</summary>
    public string Title => _title;

    /// <summary>Подпись основного действия в состоянии редактирования.</summary>
    public string ActionLabel => _actionLabel;

    /// <summary>Краткое пояснение только для хоста; у гостя заголовок сам задаёт действие.</summary>
    public string Subtitle => _subtitle;

    /// <summary>Имя по умолчанию для текущего режима: «Игрок 1» (Host) или «Игрок 2» (Join).</summary>
    public string DefaultPlayerName => _defaultPlayerName;

    public LanSetupPhase Phase => _phase;

    public bool IsEditing => _phase == LanSetupPhase.Editing;

    public bool IsWaitingForOpponent => _phase == LanSetupPhase.WaitingForOpponent;

    public bool IsConnecting => _phase == LanSetupPhase.Connecting;

    public bool IsFailed => _phase == LanSetupPhase.Failed;

    public bool IsBusy => IsWaitingForOpponent || IsConnecting;

    /// <summary>Поля и основное действие формы видны в редактировании и после ошибки.</summary>
    public bool IsEditingFormVisible => !IsBusy;

    /// <summary>Подпись основной кнопки: действие формы либо «Отменить» во время операции.</summary>
    public string PrimaryActionLabel => IsBusy ? "Отменить" : _actionLabel;

    /// <summary>«Назад» недоступно на время ожидания/подключения — сначала отмена.</summary>
    public bool CanGoBack => !IsBusy;

    /// <summary>Заголовок состояния ожидания/подключения для центральной области.</summary>
    public string StatusTitle => _phase switch
    {
        LanSetupPhase.WaitingForOpponent => "Ожидание соперника",
        LanSetupPhase.Connecting => "Подключение…",
        _ => string.Empty
    };

    /// <summary>Функциональная деталь состояния: порт хоста или адрес и порт подключения.</summary>
    public string StatusDetail => _phase switch
    {
        LanSetupPhase.WaitingForOpponent when _activeSettings is not null =>
            $"Порт {_activeSettings.Port}",
        LanSetupPhase.Connecting when _activeSettings is not null =>
            $"{_activeSettings.Address} · порт {_activeSettings.Port}",
        _ => string.Empty
    };

    /// <summary>Заголовок ошибки соединения; пустая строка вне состояния ошибки.</summary>
    public string ErrorTitle => IsFailed
        ? IsHost ? "Не удалось создать матч" : "Не удалось подключиться"
        : string.Empty;

    /// <summary>Понятная причина ошибки, предоставленная коннектором, либо нейтральный текст.</summary>
    public string ErrorDetail => IsFailed ? _errorDetail ?? DefaultFailureDetail : string.Empty;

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
            _portTouched = true;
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
            _addressTouched = true;
            OnInputChanged();
        }
    }

    /// <summary>
    /// Имя после обрезки внешних пробелов; пустой ввод заменяется именем по умолчанию.
    /// Длина не ограничивается: полное значение сохраняется в модели и контракте сети.
    /// </summary>
    public string EffectivePlayerName => LanSetupRules.NormalizePlayerName(_playerName, _defaultPlayerName);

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

    public bool ShowPortError => HasPortError && _portTouched;

    /// <summary>Проверенный порт или null, пока ввод некорректен.</summary>
    public int? ParsedPort => LanSetupRules.TryParsePort(_portText, out var port, out _) ? port : null;

    /// <summary>
    /// Ошибка адреса хоста для режима Join. В режиме Host адрес не вводится, поэтому всегда null.
    /// Значение вычисляется сразу, но в интерфейсе показывается только после ввода или потери фокуса.
    /// </summary>
    public string? AddressError => IsJoin ? LanSetupRules.ValidateJoinAddress(_hostAddress) : null;

    public bool HasAddressError => AddressError is not null;

    /// <summary>Пустой адрес при открытии не считается показанной пользователю ошибкой.</summary>
    public bool ShowAddressError => HasAddressError && _addressTouched;

    /// <summary>Первая ошибка полей в порядке «порт → адрес»; null, если ввод корректен.</summary>
    public string? ValidationMessage => PortError ?? AddressError;

    public bool HasValidationError => ValidationMessage is not null;

    /// <summary>
    /// Адреса активных физических интерфейсов для показа хосту. Виртуальные адаптеры,
    /// VPN и loopback не отображаются, но остаются доступны для ручного ввода на экране
    /// подключения. В режиме Join список пуст и поставщик не вызывается.
    /// </summary>
    public IReadOnlyList<LanAddressOption> AddressOptions
    {
        get
        {
            if (!IsHost)
                return Array.Empty<LanAddressOption>();

            if (_cachedAddressOptions is null)
                LoadAddressOptions();

            return _cachedAddressOptions!;
        }
    }

    public bool HasLocalAddresses => IsHost && AddressOptions.Count > 0;

    /// <summary>Сообщение, если не найден ни один подходящий физический интерфейс.</summary>
    public string NoSuitableInterfaceMessage =>
        IsHost && !HasLocalAddresses
            ? "Подходящий сетевой интерфейс не найден. Проверьте подключение к Wi‑Fi или Ethernet. Для игры на одном ПК введите 127.0.0.1 на экране подключения."
            : string.Empty;

    /// <summary>Заголовок правого блока адресов с согласованием числа.</summary>
    public string AddressSectionTitle =>
        IsHost && AddressOptions.Count == 1
            ? "Адрес для подключения"
            : "Адреса для подключения";

    /// <summary>Строковое представление адресов для диагностики и совместимости.</summary>
    public IReadOnlyList<string> LocalAddresses => IsHost
        ? AddressOptions.Select(option => option.Address).ToArray()
        : Array.Empty<string>();

    /// <summary>
    /// Перечитывает список физических сетевых интерфейсов (например, после подключения
    /// кабеля или смены Wi‑Fi).
    /// </summary>
    public void RefreshLocalAddresses()
    {
        if (!IsHost)
            return;

        LoadAddressOptions();
        this.RaisePropertyChanged(nameof(AddressOptions));
        this.RaisePropertyChanged(nameof(LocalAddresses));
        this.RaisePropertyChanged(nameof(HasLocalAddresses));
        this.RaisePropertyChanged(nameof(AddressSectionTitle));
        this.RaisePropertyChanged(nameof(NoSuitableInterfaceMessage));
    }

    /// <summary>
    /// Можно ли запустить действие: есть коннектор, поля корректны и экран не занят
    /// ожиданием или подключением. Без коннектора всегда false — успех не имитируется.
    /// </summary>
    public bool CanStart => _connector is not null && !IsBusy && ValidationMessage is null;

    /// <summary>Основная кнопка: запуск/повтор при корректном вводе либо отмена операции.</summary>
    public bool CanUsePrimaryAction => IsBusy || CanStart;

    /// <summary>
    /// Параметры последней запущенной операции. Очищаются при изменении полей и отмене,
    /// чтобы устаревшие данные не попали в сетевую сессию.
    /// </summary>
    public LanEndpointSettings? PreparedSettings
    {
        get => _preparedSettings;
        private set => this.RaiseAndSetIfChanged(ref _preparedSettings, value);
    }

    public void MarkPortTouched()
    {
        if (_portTouched)
            return;

        _portTouched = true;
        this.RaisePropertyChanged(nameof(ShowPortError));
    }

    public void MarkAddressTouched()
    {
        if (_addressTouched)
            return;

        _addressTouched = true;
        this.RaisePropertyChanged(nameof(ShowAddressError));
    }

    /// <summary>Показывает ошибки проверяемых полей, когда пользователь попытался отправить форму.</summary>
    public void MarkAllFieldsTouched()
    {
        var changed = !_portTouched || !_addressTouched;
        _portTouched = true;
        _addressTouched = true;
        if (changed)
        {
            this.RaisePropertyChanged(nameof(ShowPortError));
            this.RaisePropertyChanged(nameof(ShowAddressError));
        }
    }

    /// <summary>
    /// Готовит экран к открытию: отменяет незавершённую операцию и сбрасывает только
    /// временные признаки (ошибки, фокусные подсказки, отметки копирования). Введённые
    /// пользователем значения сохраняются, как и раньше для повторного открытия.
    /// </summary>
    public void PrepareForOpen()
    {
        if (IsBusy)
            CancelConnection();

        _portTouched = false;
        _addressTouched = false;
        _errorDetail = null;
        if (_preparedSettings is not null)
            PreparedSettings = null;
        if (IsHost)
        {
            ClearCopyConfirmation();
            if (_cachedAddressOptions is not null)
                RefreshLocalAddresses();
        }

        if (_phase != LanSetupPhase.Editing)
            SetPhase(LanSetupPhase.Editing);

        RaiseValidationChanged();
    }

    /// <summary>
    /// Копирует выбранный адрес через предоставленную операцию буфера обмена. В UI это
    /// системный буфер Avalonia; тесты передают свой писатель. При ошибке копирования
    /// подтверждающая отметка не появляется. Копируется только адрес, без порта.
    /// </summary>
    public async Task<bool> CopyAddressAsync(string address, Func<string, Task> writeClipboard)
    {
        ArgumentNullException.ThrowIfNull(writeClipboard);
        if (!IsHost)
            return false;

        var option = AddressOptions.FirstOrDefault(item =>
            string.Equals(item.Address, address, StringComparison.Ordinal));
        if (option is null)
            return false;

        try
        {
            var write = writeClipboard(option.Address);
            if (write is not null)
                await write.ConfigureAwait(true);
        }
        catch (Exception error)
        {
            Trace.TraceWarning($"Failed to copy LAN address: {error.Message}");
            return false;
        }

        foreach (var item in AddressOptions)
            item.IsCopied = ReferenceEquals(item, option);
        return true;
    }

    /// <summary>
    /// Снимает подтверждение копирования со всех адресов. Вызывается представлением
    /// после короткого показа галочки, а также при повторном открытии экрана.
    /// </summary>
    public void ClearCopyConfirmation()
    {
        if (_cachedAddressOptions is null)
            return;

        foreach (var option in _cachedAddressOptions)
            option.IsCopied = false;
    }

    private void LoadAddressOptions()
    {
        IReadOnlyList<LanAddressCandidate>? provided;
        try
        {
            provided = _localAddressProvider?.Invoke();
        }
        catch (Exception error)
        {
            // Сбой поставщика адресов — вспомогательной информации — не должен ронять экран.
            Trace.TraceWarning($"Failed to enumerate local LAN addresses: {error.Message}");
            provided = null;
        }

        _cachedAddressOptions = LanSetupRules.NormalizeLocalAddressCandidates(provided)
            .Select(candidate => new LanAddressOption(candidate))
            .ToArray();
    }

    /// <summary>
    /// Запускает операцию через коннектор или отменяет уже идущую. Без коннектора
    /// и при ошибках валидации ничего не запускается. Возвращает true при успешном
    /// завершении коннектора, а также когда вызов отменяет уже идущую операцию;
    /// ошибка, отмена по токену и отказ возвращают false.
    /// </summary>
    public async Task<bool> SubmitPrimaryAsync()
    {
        if (IsBusy)
        {
            CancelConnection();
            return true;
        }

        if (!CanStart)
        {
            MarkAllFieldsTouched();
            return false;
        }

        var parsedPort = ParsedPort;
        if (parsedPort is null)
            return false;

        var settings = new LanEndpointSettings(
            Mode,
            EffectivePlayerName,
            IsHost ? string.Empty : _hostAddress.Trim(),
            parsedPort.Value);

        _errorDetail = null;
        _activeSettings = settings;
        PreparedSettings = settings;
        var request = new CancellationTokenSource();
        _connectionRequest = request;
        SetPhase(IsHost ? LanSetupPhase.WaitingForOpponent : LanSetupPhase.Connecting);

        var established = false;
        try
        {
            await _connector!.ConnectAsync(settings, request.Token).ConfigureAwait(true);
            established = !request.IsCancellationRequested &&
                          ReferenceEquals(_connectionRequest, request);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            established = false;
        }
        catch (Exception error)
        {
            if (error is not LanConnectionException)
                Trace.TraceWarning($"LAN connection failed unexpectedly: {error.Message}");

            if (!request.IsCancellationRequested && ReferenceEquals(_connectionRequest, request))
            {
                var detail = error is LanConnectionException ? error.Message.Trim() : DefaultFailureDetail;
                _errorDetail = string.IsNullOrWhiteSpace(detail) ? DefaultFailureDetail : detail;
                SetPhase(LanSetupPhase.Failed);
            }

            established = false;
        }
        finally
        {
            if (ReferenceEquals(_connectionRequest, request))
                _connectionRequest = null;
            request.Dispose();
        }

        if (established)
        {
            try
            {
                ConnectionSucceeded?.Invoke(this, settings);
            }
            catch (Exception error)
            {
                Trace.TraceError($"LAN connection subscriber failed: {error}");
            }
        }

        return established;
    }

    /// <summary>
    /// Отменяет ожидание или подключение через CancellationToken и возвращает форму
    /// с сохранёнными значениями. Подтверждение успеха никогда не подделывается.
    /// </summary>
    public void CancelConnection()
    {
        if (!IsBusy)
            return;

        var pending = _connectionRequest;
        _connectionRequest = null;
        _activeSettings = null;
        _errorDetail = null;
        if (_preparedSettings is not null)
            PreparedSettings = null;

        try
        {
            pending?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Request already completed and disposed concurrently.
        }
        SetPhase(LanSetupPhase.Editing);
    }

    private void OnInputChanged()
    {
        if (_preparedSettings is not null)
            PreparedSettings = null;

        if (IsFailed)
        {
            _errorDetail = null;
            SetPhase(LanSetupPhase.Editing);
        }

        RaiseValidationChanged();
    }

    private void SetPhase(LanSetupPhase phase)
    {
        if (_phase == phase)
            return;

        _phase = phase;
        this.RaisePropertyChanged(nameof(Phase));
        this.RaisePropertyChanged(nameof(IsEditing));
        this.RaisePropertyChanged(nameof(IsWaitingForOpponent));
        this.RaisePropertyChanged(nameof(IsConnecting));
        this.RaisePropertyChanged(nameof(IsFailed));
        this.RaisePropertyChanged(nameof(IsBusy));
        this.RaisePropertyChanged(nameof(IsEditingFormVisible));
        this.RaisePropertyChanged(nameof(PrimaryActionLabel));
        this.RaisePropertyChanged(nameof(CanGoBack));
        this.RaisePropertyChanged(nameof(StatusTitle));
        this.RaisePropertyChanged(nameof(StatusDetail));
        this.RaisePropertyChanged(nameof(ErrorTitle));
        this.RaisePropertyChanged(nameof(ErrorDetail));
        this.RaisePropertyChanged(nameof(CanStart));
        this.RaisePropertyChanged(nameof(CanUsePrimaryAction));
    }

    private void RaiseValidationChanged()
    {
        this.RaisePropertyChanged(nameof(EffectivePlayerName));
        this.RaisePropertyChanged(nameof(PortError));
        this.RaisePropertyChanged(nameof(HasPortError));
        this.RaisePropertyChanged(nameof(ShowPortError));
        this.RaisePropertyChanged(nameof(ParsedPort));
        this.RaisePropertyChanged(nameof(AddressError));
        this.RaisePropertyChanged(nameof(HasAddressError));
        this.RaisePropertyChanged(nameof(ShowAddressError));
        this.RaisePropertyChanged(nameof(ValidationMessage));
        this.RaisePropertyChanged(nameof(HasValidationError));
        this.RaisePropertyChanged(nameof(CanStart));
        this.RaisePropertyChanged(nameof(CanUsePrimaryAction));
    }
}
