using System;
using System.IO;
using System.Text.Json;
using Kageyomi.App.Models;
using Kageyomi.App.Multiplayer;
using Kageyomi.Core;
using ReactiveUI;

namespace Kageyomi.App.ViewModels;

public enum DisplayMode { Maximized, Fullscreen, Windowed }

/// <summary>
/// Логические экраны приложения. Боевой экран и экран результатов используют
/// один и тот же экземпляр боевой сессии, поэтому реванш не пересоздаёт матч заново.
/// </summary>
public enum AppScreen
{
    MainMenu,
    LocalSetup,
    TrainingSetup,
    HowToPlay,
    LanHost,
    LanJoin,
    Battle,
    Results
}

public sealed class MainViewModel : ViewModelBase
{
    private const string SettingsDirectoryName = "Kageyomi";
    private const string LegacySettingsDirectoryName = "YomiLite";
    private const string SettingsFileName = "settings.json";

    private BattleViewModel? _battle;
    private ResultsViewModel? _results;
    private bool _isBattleMenuOpen;
    private bool _isConfirmVisible;
    private AppScreen _currentScreen = AppScreen.MainMenu;
    private readonly MatchSetupViewModel _matchSetup = new();
    private readonly HowToPlayViewModel _howToPlay = new();
    private LanSetupViewModel? _lanHostSetup;
    private LanSetupViewModel? _lanJoinSetup;

    private readonly string _settingsPath;

    private bool _showActionNames;
    private DisplayMode _displayMode;
    private bool _showArenaGrid;

    public MainViewModel() : this(PrepareSettingsPath(
        Environment.GetEnvironmentVariable("LOCALAPPDATA") ??
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)))
    {
    }

    /// <summary>
    /// Возвращает путь к settings.json в каталоге Kageyomi. При первом запуске после
    /// переименования копирует настройки из прежнего каталога YomiLite, не удаляя оригинал.
    /// </summary>
    internal static string PrepareSettingsPath(string localAppData)
    {
        var settingsDirectory = Path.Combine(localAppData, SettingsDirectoryName);
        var settingsPath = Path.Combine(settingsDirectory, SettingsFileName);
        var legacyPath = Path.Combine(localAppData, LegacySettingsDirectoryName, SettingsFileName);

        if (File.Exists(settingsPath) || !File.Exists(legacyPath))
            return settingsPath;

        try
        {
            Directory.CreateDirectory(settingsDirectory);
            File.Copy(legacyPath, settingsPath, overwrite: false);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Если перенос не удался, читаем прежний файл, чтобы не потерять настройки.
            return File.Exists(settingsPath) ? settingsPath : legacyPath;
        }

        return File.Exists(settingsPath) ? settingsPath : legacyPath;
    }

    internal MainViewModel(string settingsPath)
    {
        _settingsPath = settingsPath;
        var settings = LoadSettings();
        _showActionNames = settings.ShowActionNames;
        _displayMode = settings.Mode;
        _showArenaGrid = settings.ShowArenaGrid ?? false;
    }

    public bool ShowArenaGrid
    {
        get => _showArenaGrid;
        set
        {
            if (_showArenaGrid == value) return;
            this.RaiseAndSetIfChanged(ref _showArenaGrid, value);
            this.RaisePropertyChanged(nameof(ArenaGridLabel));
            SaveSettings();
        }
    }

    public string ArenaGridLabel => ShowArenaGrid ? "Включена" : "Выключена";

    public DisplayMode DisplayMode
    {
        get => _displayMode;
        set
        {
            if (_displayMode == value) return;
            this.RaiseAndSetIfChanged(ref _displayMode, value);
            this.RaisePropertyChanged(nameof(DisplayModeLabel));
            SaveSettings();
        }
    }

    public string DisplayModeLabel => DisplayMode switch
    {
        DisplayMode.Fullscreen => "Полный экран",
        DisplayMode.Windowed => "Окно",
        _ => "Развёрнутое окно"
    };

    public string ActionNamesLabel => ShowActionNames ? "Включены" : "Выключены";

    private sealed record DisplaySettings(bool ShowActionNames, DisplayMode Mode, bool? ShowArenaGrid = null);
    private bool _isSettingsOpen;

    public bool IsSettingsOpen
    {
        get => _isSettingsOpen;
        set
        {
            this.RaiseAndSetIfChanged(ref _isSettingsOpen, value);
            this.RaisePropertyChanged(nameof(IsMainMenuVisible));
            this.RaisePropertyChanged(nameof(IsPauseVisible));
            this.RaisePropertyChanged(nameof(IsPauseOverlayVisible));
        }

    }

    public bool ShowActionNames
    {
        get => _showActionNames;
        set
        {
            if (_showActionNames == value) return;
            this.RaiseAndSetIfChanged(ref _showActionNames, value);
            this.RaisePropertyChanged(nameof(ActionNamesLabel));
            if (Battle is not null) Battle.ShowActionNames = value;

            SaveSettings();
        }
    }

    private void SaveSettings()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_settingsPath)!);
            var settings = new DisplaySettings(ShowActionNames, DisplayMode, ShowArenaGrid);
            File.WriteAllText(_settingsPath + ".tmp", JsonSerializer.Serialize(settings));
            File.Move(_settingsPath + ".tmp", _settingsPath, overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Настройки в памяти остаются доступными до конца текущего запуска.
        }
    }

    private DisplaySettings LoadSettings()
    {
        try
        {
            using var json = JsonDocument.Parse(File.ReadAllText(_settingsPath));
            if (json.RootElement.ValueKind is JsonValueKind.True or JsonValueKind.False)
                return new(json.RootElement.GetBoolean(), DisplayMode.Maximized);

            var settings = json.RootElement.Deserialize<DisplaySettings>();
            if (settings is not null && Enum.IsDefined(settings.Mode)) return settings;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
        }

        return new(true, DisplayMode.Maximized);
    }

    public BattleViewModel? Battle
    {
        get => _battle;
        private set
        {
            if (ReferenceEquals(_battle, value)) return;

            // При выходе или замене матча старая операция не должна
            // продолжать публиковать кадры после смены экрана.
            _battle?.Stop();
            value?.SetPlaybackPaused(IsBattleMenuOpen);
            this.RaiseAndSetIfChanged(ref _battle, value);
            this.RaisePropertyChanged(nameof(HasBattle));
            this.RaisePropertyChanged(nameof(IsMainMenuVisible));
            this.RaisePropertyChanged(nameof(IsBattleVisible));
        }
    }

    public AppScreen CurrentScreen => _currentScreen;
    public MatchSetupViewModel MatchSetup => _matchSetup;
    public HowToPlayViewModel HowToPlay => _howToPlay;
    public ResultsViewModel? Results => _results;
    public LanSetupViewModel LanHostSetup => _lanHostSetup ??= new LanSetupViewModel(LanSetupMode.Host);
    public LanSetupViewModel LanJoinSetup => _lanJoinSetup ??= new LanSetupViewModel(LanSetupMode.Join);

    public bool IsMainMenuVisible => CurrentScreen == AppScreen.MainMenu && !IsSettingsOpen;

    public bool HasBattle => Battle is not null;

    public bool IsBattleVisible => CurrentScreen == AppScreen.Battle && HasBattle;

    public bool IsContentScreenVisible => CurrentScreen is
        AppScreen.LocalSetup or AppScreen.TrainingSetup or AppScreen.HowToPlay
        or AppScreen.LanHost or AppScreen.LanJoin or AppScreen.Results;

    public bool IsBattleMenuOpen
    {
        get => _isBattleMenuOpen;
        set
        {
            if (_isBattleMenuOpen == value) return;
            this.RaiseAndSetIfChanged(ref _isBattleMenuOpen, value);
            Battle?.SetPlaybackPaused(value);
            this.RaisePropertyChanged(nameof(IsPauseVisible));
            this.RaisePropertyChanged(nameof(IsPauseOverlayVisible));
        }
    }

    public bool IsPauseVisible => CurrentScreen == AppScreen.Battle && IsBattleMenuOpen && !IsSettingsOpen;
    public bool IsPauseOverlayVisible => IsPauseVisible || IsConfirmVisible;

    /// <summary>
    /// Общий диалог подтверждения. Может открываться как поверх паузы, так и поверх
    /// главного меню, поэтому его видимость не привязана к открытому меню паузы.
    /// </summary>
    public bool IsConfirmVisible
    {
        get => _isConfirmVisible;
        set
        {
            if (_isConfirmVisible == value) return;
            this.RaiseAndSetIfChanged(ref _isConfirmVisible, value);
            this.RaisePropertyChanged(nameof(IsPauseOverlayVisible));
        }
    }

    /// <summary>Открывает подготовку локального матча или тренировки из главного меню.</summary>
    public bool OpenMatchSetup(bool training)
    {
        if (Battle is not null || IsSettingsOpen)
            return false;

        _matchSetup.Mode = training ? MatchMode.Training : MatchMode.Local;
        SetScreen(training ? AppScreen.TrainingSetup : AppScreen.LocalSetup);
        return true;
    }

    /// <summary>Открывает справочник «Как играть» из главного меню.</summary>
    public bool OpenHowToPlay()
    {
        if (Battle is not null || IsSettingsOpen)
            return false;

        SetScreen(AppScreen.HowToPlay);
        return true;
    }

    /// <summary>Открывает экран создания LAN-матча. Сетевой транспорт подключается отдельно (Issue #35).</summary>
    public bool OpenLanHost()
    {
        if (Battle is not null || IsSettingsOpen)
            return false;

        var setup = LanHostSetup;
        setup.PrepareForOpen();
        SetScreen(AppScreen.LanHost);
        return true;
    }

    /// <summary>Открывает экран подключения к LAN-матчу по IPv4-адресу.</summary>
    public bool OpenLanJoin()
    {
        if (Battle is not null || IsSettingsOpen)
            return false;

        var setup = LanJoinSetup;
        setup.PrepareForOpen();
        SetScreen(AppScreen.LanJoin);
        return true;
    }

    /// <summary>
    /// Показывает экран результатов для завершённого матча. Боевой экран остаётся
    /// смонтированным, чтобы реванш мог перезапустить ту же сессию.
    /// </summary>
    public void ShowResults(ResultsViewModel results)
    {
        ArgumentNullException.ThrowIfNull(results);
        if (Battle is null)
            return;

        _results = results;
        this.RaisePropertyChanged(nameof(Results));
        IsConfirmVisible = false;
        IsBattleMenuOpen = false;
        IsSettingsOpen = false;
        SetScreen(AppScreen.Results);
    }

    /// <summary>Скрывает результаты и возвращает боевой экран (используется для реванша).</summary>
    public void DismissResults()
    {
        if (_results is null)
            return;

        _results = null;
        this.RaisePropertyChanged(nameof(Results));
        if (Battle is not null)
            SetScreen(AppScreen.Battle);
    }

    /// <summary>Возврат с экрана подготовки/справки без запуска матча.</summary>
    public void NavigateToMainMenu()
    {
        if (Battle is null)
        {
            _lanHostSetup?.CancelConnection();
            _lanJoinSetup?.CancelConnection();
            SetScreen(AppScreen.MainMenu);
        }
    }

    /// <param name="timeLimitFrames">Диагностический лимит кадров; в обычном запуске не задаётся.</param>
    internal void StartPreparedLocal(MatchConfiguration? configuration = null, int? timeLimitFrames = null)
    {
        var config = configuration ?? MatchConfiguration.LocalDefault;
        _results = null;
        this.RaisePropertyChanged(nameof(Results));
        Battle = new BattleViewModel(
            () => new LocalMatchSession(
                timeLimitFrames: timeLimitFrames ?? SimulationConstants.DefaultMatchTimeLimitFrames,
                trainingMode: config.IsTraining),
            () => new FramePlaybackController(),
            config.PlayerOneName,
            config.PlayerTwoName,
            config.IsTraining)
        {
            ShowActionNames = ShowActionNames
        };
        IsBattleMenuOpen = false;
        IsSettingsOpen = false;
        SetScreen(AppScreen.Battle);
    }

    public void ReturnToMenu()
    {
        IsConfirmVisible = false;
        _results = null;
        this.RaisePropertyChanged(nameof(Results));
        Battle = null;
        IsBattleMenuOpen = false;
        IsSettingsOpen = false;
        SetScreen(AppScreen.MainMenu);
    }

    internal void StopCurrentMatch() => Battle?.Stop();

    private void SetScreen(AppScreen screen)
    {
        if (_currentScreen == screen) return;
        _currentScreen = screen;
        this.RaisePropertyChanged(nameof(CurrentScreen));
        this.RaisePropertyChanged(nameof(IsMainMenuVisible));
        this.RaisePropertyChanged(nameof(IsBattleVisible));
        this.RaisePropertyChanged(nameof(IsContentScreenVisible));
        this.RaisePropertyChanged(nameof(IsPauseVisible));
        this.RaisePropertyChanged(nameof(IsPauseOverlayVisible));
    }
}
