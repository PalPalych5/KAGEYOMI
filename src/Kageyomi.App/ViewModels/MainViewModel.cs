using System;
using System.IO;
using System.Text.Json;
using ReactiveUI;

namespace Kageyomi.App.ViewModels;

public enum DisplayMode { Maximized, Fullscreen, Windowed }

public sealed class MainViewModel : ViewModelBase
{
    private const string SettingsDirectoryName = "Kageyomi";
    private const string LegacySettingsDirectoryName = "YomiLite";
    private const string SettingsFileName = "settings.json";

    private BattleViewModel? _battle;
    private bool _isBattleMenuOpen;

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
        }
    }

    public bool IsMainMenuVisible => !HasBattle && !IsSettingsOpen;

    public bool HasBattle => Battle is not null;

    public bool IsBattleMenuOpen
    {
        get => _isBattleMenuOpen;
        set
        {
            if (_isBattleMenuOpen == value) return;
            this.RaiseAndSetIfChanged(ref _isBattleMenuOpen, value);
            Battle?.SetPlaybackPaused(value);
            this.RaisePropertyChanged(nameof(IsPauseVisible));
        }
    }

    public bool IsPauseVisible => IsBattleMenuOpen && !IsSettingsOpen;

    internal void StartPreparedLocal()
    {
        Battle = new BattleViewModel { ShowActionNames = ShowActionNames };
        IsBattleMenuOpen = false;
        IsSettingsOpen = false;
    }

    public void ReturnToMenu()
    {
        Battle = null;
        IsBattleMenuOpen = false;
        IsSettingsOpen = false;
    }

    internal void StopCurrentMatch() => Battle?.Stop();
}
