using System;
using System.Threading;
using Kageyomi.App.Models;
using ReactiveUI;

namespace Kageyomi.App.ViewModels;

/// <summary>
/// ViewModel экрана настроек: управляет параметрами экрана, игры и звука,
/// отложенным сохранением громкости при перетаскивании ползунков и
/// точкой подключения звуковой подсистемы (Issue #45).
/// </summary>
public sealed class SettingsViewModel : ReactiveObject, IDisposable
{
    public const int DefaultSaveDebounceMs = 250;

    private readonly string _settingsPath;
    private readonly TimeSpan _saveDebounce;
    private readonly Action<bool>? _onActionNamesChanged;
    private readonly object _saveSync = new();

    private Timer? _debounceTimer;
    private bool _hasPendingSave;
    private bool _disposed;

    private bool _showActionNames;
    private DisplayMode _displayMode;
    private bool _showArenaGrid;

    private int _masterVolume;
    private int _musicVolume;
    private int _ambienceVolume;
    private int _combatSfxVolume;
    private int _uiSfxVolume;

    private IAudioSettingsObserver? _audioObserver;

    public SettingsViewModel(
        string settingsPath,
        Action<bool>? onActionNamesChanged = null,
        int saveDebounceMs = DefaultSaveDebounceMs)
    {
        _settingsPath = settingsPath;
        _onActionNamesChanged = onActionNamesChanged;
        _saveDebounce = TimeSpan.FromMilliseconds(Math.Max(0, saveDebounceMs));

        var settings = UserSettingsStore.Load(settingsPath);
        _showActionNames = settings.ShowActionNames;
        _displayMode = settings.Mode;
        _showArenaGrid = settings.ShowArenaGrid;

        var audio = settings.Audio.Normalized();
        _masterVolume = audio.MasterVolume;
        _musicVolume = audio.MusicVolume;
        _ambienceVolume = audio.AmbienceVolume;
        _combatSfxVolume = audio.CombatSfxVolume;
        _uiSfxVolume = audio.UiSfxVolume;
    }

    public DisplayMode DisplayMode
    {
        get => _displayMode;
        set
        {
            if (!Enum.IsDefined(value) || _displayMode == value) return;
            this.RaiseAndSetIfChanged(ref _displayMode, value);
            this.RaisePropertyChanged(nameof(DisplayModeLabel));
            SaveImmediately();
        }
    }

    public string DisplayModeLabel => DisplayMode switch
    {
        DisplayMode.Fullscreen => "Полный экран",
        DisplayMode.Windowed => "Окно",
        _ => "Развёрнутое окно"
    };

    public bool ShowArenaGrid
    {
        get => _showArenaGrid;
        set
        {
            if (_showArenaGrid == value) return;
            this.RaiseAndSetIfChanged(ref _showArenaGrid, value);
            this.RaisePropertyChanged(nameof(ArenaGridLabel));
            SaveImmediately();
        }
    }

    public string ArenaGridLabel => ShowArenaGrid ? "Включена" : "Выключена";

    public bool ShowActionNames
    {
        get => _showActionNames;
        set
        {
            if (_showActionNames == value) return;
            this.RaiseAndSetIfChanged(ref _showActionNames, value);
            this.RaisePropertyChanged(nameof(ActionNamesLabel));
            _onActionNamesChanged?.Invoke(value);
            SaveImmediately();
        }
    }

    public string ActionNamesLabel => ShowActionNames ? "Включены" : "Выключены";

    public int MasterVolume
    {
        get => _masterVolume;
        set => SetVolume(ref _masterVolume, value, nameof(MasterVolume), nameof(MasterVolumeLabel));
    }

    public string MasterVolumeLabel => FormatPercent(_masterVolume);

    public int MusicVolume
    {
        get => _musicVolume;
        set => SetVolume(ref _musicVolume, value, nameof(MusicVolume), nameof(MusicVolumeLabel));
    }

    public string MusicVolumeLabel => FormatPercent(_musicVolume);

    public int AmbienceVolume
    {
        get => _ambienceVolume;
        set => SetVolume(ref _ambienceVolume, value, nameof(AmbienceVolume), nameof(AmbienceVolumeLabel));
    }

    public string AmbienceVolumeLabel => FormatPercent(_ambienceVolume);

    public int CombatSfxVolume
    {
        get => _combatSfxVolume;
        set => SetVolume(ref _combatSfxVolume, value, nameof(CombatSfxVolume), nameof(CombatSfxVolumeLabel));
    }

    public string CombatSfxVolumeLabel => FormatPercent(_combatSfxVolume);

    public int UiSfxVolume
    {
        get => _uiSfxVolume;
        set => SetVolume(ref _uiSfxVolume, value, nameof(UiSfxVolume), nameof(UiSfxVolumeLabel));
    }

    public string UiSfxVolumeLabel => FormatPercent(_uiSfxVolume);

    public AudioSettings AudioSettings => new(
        _masterVolume,
        _musicVolume,
        _ambienceVolume,
        _combatSfxVolume,
        _uiSfxVolume);

    public UserSettings Snapshot => new(
        _showActionNames,
        _displayMode,
        _showArenaGrid,
        AudioSettings);

    /// <summary>
    /// Есть ли отложенная запись громкости после перетаскивания ползунка.
    /// Секция «Звук» показывается всегда; звуковая подсистема (Issue #45)
    /// подключается через наблюдателя и получает актуальные значения.
    /// </summary>
    public bool HasPendingSave
    {
        get
        {
            lock (_saveSync)
                return _hasPendingSave;
        }
    }

    /// <summary>Количество фактических записей settings.json (для проверки debounce в тестах).</summary>
    internal int SaveCount { get; private set; }

    public void ToggleArenaGrid() => ShowArenaGrid = !ShowArenaGrid;

    public void ToggleActionNames() => ShowActionNames = !ShowActionNames;

    /// <summary>
    /// Подключает наблюдателя звуковой подсистемы (Issue #45) и немедленно передаёт
    /// ему текущие настройки.
    /// </summary>
    public void AttachAudioObserver(IAudioSettingsObserver observer)
    {
        ArgumentNullException.ThrowIfNull(observer);
        _audioObserver = observer;
        observer.Apply(AudioSettings);
    }

    /// <summary>
    /// Возвращает все параметры экрана, игры и звука к значениям по умолчанию
    /// и немедленно сохраняет их на диск.
    /// </summary>
    public void ResetToDefaults()
    {
        var defaults = UserSettings.Default;
        var audio = defaults.Audio;

        var modeChanged = _displayMode != defaults.Mode;
        var gridChanged = _showArenaGrid != defaults.ShowArenaGrid;
        var namesChanged = _showActionNames != defaults.ShowActionNames;

        var masterChanged = _masterVolume != audio.MasterVolume;
        var musicChanged = _musicVolume != audio.MusicVolume;
        var ambienceChanged = _ambienceVolume != audio.AmbienceVolume;
        var combatChanged = _combatSfxVolume != audio.CombatSfxVolume;
        var uiChanged = _uiSfxVolume != audio.UiSfxVolume;

        _displayMode = defaults.Mode;
        _showArenaGrid = defaults.ShowArenaGrid;
        _showActionNames = defaults.ShowActionNames;

        _masterVolume = audio.MasterVolume;
        _musicVolume = audio.MusicVolume;
        _ambienceVolume = audio.AmbienceVolume;
        _combatSfxVolume = audio.CombatSfxVolume;
        _uiSfxVolume = audio.UiSfxVolume;

        if (modeChanged)
        {
            this.RaisePropertyChanged(nameof(DisplayMode));
            this.RaisePropertyChanged(nameof(DisplayModeLabel));
        }
        if (gridChanged)
        {
            this.RaisePropertyChanged(nameof(ShowArenaGrid));
            this.RaisePropertyChanged(nameof(ArenaGridLabel));
        }
        if (namesChanged)
        {
            this.RaisePropertyChanged(nameof(ShowActionNames));
            this.RaisePropertyChanged(nameof(ActionNamesLabel));
            _onActionNamesChanged?.Invoke(_showActionNames);
        }

        if (masterChanged)
        {
            this.RaisePropertyChanged(nameof(MasterVolume));
            this.RaisePropertyChanged(nameof(MasterVolumeLabel));
        }
        if (musicChanged)
        {
            this.RaisePropertyChanged(nameof(MusicVolume));
            this.RaisePropertyChanged(nameof(MusicVolumeLabel));
        }
        if (ambienceChanged)
        {
            this.RaisePropertyChanged(nameof(AmbienceVolume));
            this.RaisePropertyChanged(nameof(AmbienceVolumeLabel));
        }
        if (combatChanged)
        {
            this.RaisePropertyChanged(nameof(CombatSfxVolume));
            this.RaisePropertyChanged(nameof(CombatSfxVolumeLabel));
        }
        if (uiChanged)
        {
            this.RaisePropertyChanged(nameof(UiSfxVolume));
            this.RaisePropertyChanged(nameof(UiSfxVolumeLabel));
        }

        var anyAudioChanged = masterChanged || musicChanged || ambienceChanged || combatChanged || uiChanged;
        if (anyAudioChanged)
        {
            this.RaisePropertyChanged(nameof(AudioSettings));
            _audioObserver?.Apply(AudioSettings);
        }

        SaveImmediately();
    }

    /// <summary>Немедленно сохраняет отложенные изменения громкости, если они есть.</summary>
    public void FlushPendingSave()
    {
        // Запись выполняется под тем же замком, что и планирование debounce:
        // так отложенная запись не перезапишет более свежие настройки и не
        // столкнётся с другой записью на общем временном файле.
        lock (_saveSync)
        {
            _debounceTimer?.Change(Timeout.Infinite, Timeout.Infinite);
            if (!_hasPendingSave)
                return;

            _hasPendingSave = false;
            UserSettingsStore.Save(_settingsPath, Snapshot);
            SaveCount++;
        }
    }

    private void SetVolume(ref int field, int rawValue, string propertyName, string labelPropertyName)
    {
        var clamped = AudioSettings.ClampVolume(rawValue);
        if (field == clamped) return;

        this.RaiseAndSetIfChanged(ref field, clamped, propertyName);
        this.RaisePropertyChanged(labelPropertyName);
        this.RaisePropertyChanged(nameof(AudioSettings));
        _audioObserver?.Apply(AudioSettings);
        ScheduleDebouncedSave();
    }

    private void ScheduleDebouncedSave()
    {
        if (_saveDebounce == TimeSpan.Zero)
        {
            SaveImmediately();
            return;
        }

        lock (_saveSync)
        {
            if (_disposed) return;
            _hasPendingSave = true;
            _debounceTimer ??= new Timer(_ => FlushPendingSave(), null, Timeout.Infinite, Timeout.Infinite);
            _debounceTimer.Change(_saveDebounce, Timeout.InfiniteTimeSpan);
        }
    }

    private void SaveImmediately()
    {
        lock (_saveSync)
        {
            _debounceTimer?.Change(Timeout.Infinite, Timeout.Infinite);
            _hasPendingSave = false;
            UserSettingsStore.Save(_settingsPath, Snapshot);
            SaveCount++;
        }
    }

    private static string FormatPercent(int value) => $"{AudioSettings.ClampVolume(value)}%";

    public void Dispose()
    {
        Timer? timer;
        lock (_saveSync)
        {
            if (_disposed) return;
            _disposed = true;
            timer = _debounceTimer;
            _debounceTimer = null;
        }

        if (timer is not null)
        {
            timer.Change(Timeout.Infinite, Timeout.Infinite);
            timer.Dispose();
        }

        FlushPendingSave();
    }
}
