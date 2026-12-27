using System;
using System.ComponentModel;
using System.IO;
using Avalonia.Threading;
using Kageyomi.App.Audio;
using Kageyomi.App.Models;
using Kageyomi.App.Multiplayer;
using Kageyomi.Core;
using Kageyomi.Core.Multiplayer;
using ReactiveUI;
using ReactiveUI.Binding;
using ReactiveUI.Primitives;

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
    Results,
    Replay
}

public class MainViewModel : ReactiveObject, IDisposable
{
    private const string SettingsDirectoryName = "Kageyomi";
    private const string LegacySettingsDirectoryName = "YomiLite";
    private const string SettingsFileName = "settings.json";

    private BattleViewModel? _battle;
    private ResultsViewModel? _results;
    private MatchRecord? _replayRecord;
    private ReplayViewModel? _replay;
    private bool _isBattleMenuOpen;
    private bool _isConfirmVisible;
    private AppScreen _currentScreen = AppScreen.MainMenu;
    private readonly MatchSetupViewModel _matchSetup = new();
    private readonly HowToPlayViewModel _howToPlay = new();
    private readonly ILanMatchConnector _lanConnector;
    private LanSetupViewModel? _lanHostSetup;
    private LanSetupViewModel? _lanJoinSetup;
    private readonly ObservableAsPropertyHelper<bool> _isMainMenuVisible;
    private readonly ObservableAsPropertyHelper<bool> _isPauseVisible;
    private readonly ObservableAsPropertyHelper<bool> _isPauseOverlayVisible;

    private readonly SettingsViewModel _settings;
    private IGameAudio? _audio;
    private AudioCoordinator? _audioCoordinator;
    private bool _isSettingsOpen;

    internal event Action<AppScreen, AppScreen>? ScreenChanged;
    internal event Action<BattleViewModel?>? BattleChanged;
    internal event Action<bool>? BattlePauseChanged;
    internal event Action<ReplayViewModel?>? ReplayChanged;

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

    internal MainViewModel(
        string settingsPath,
        int settingsSaveDebounceMs = SettingsViewModel.DefaultSaveDebounceMs,
        ILanMatchConnector? lanConnector = null)
    {
        _lanConnector = lanConnector ?? new LanMatchConnector();
        _settings = new SettingsViewModel(
            settingsPath,
            onActionNamesChanged: value =>
            {
                if (Battle is not null) Battle.ShowActionNames = value;
            },
            saveDebounceMs: settingsSaveDebounceMs);
        _settings.PropertyChanged += OnSettingsPropertyChanged;

        _isMainMenuVisible = this.WhenAnyValue(x => x.CurrentScreen, x => x.IsSettingsOpen,
                (screen, settingsOpen) => screen == AppScreen.MainMenu && !settingsOpen)
            .ToProperty(this, x => x.IsMainMenuVisible);
        _isPauseVisible = this.WhenAnyValue(x => x.CurrentScreen, x => x.IsBattleMenuOpen, x => x.IsSettingsOpen,
                (screen, menuOpen, settingsOpen) => screen == AppScreen.Battle && menuOpen && !settingsOpen)
            .ToProperty(this, x => x.IsPauseVisible);
        _isPauseOverlayVisible = this.WhenAnyValue(x => x.IsPauseVisible, x => x.IsConfirmVisible,
                (pauseVisible, confirmVisible) => pauseVisible || confirmVisible)
            .ToProperty(this, x => x.IsPauseOverlayVisible);
    }

    private void OnSettingsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(SettingsViewModel.ShowArenaGrid):
            case nameof(SettingsViewModel.ArenaGridLabel):
            case nameof(SettingsViewModel.DisplayMode):
            case nameof(SettingsViewModel.DisplayModeLabel):
            case nameof(SettingsViewModel.ShowActionNames):
            case nameof(SettingsViewModel.ActionNamesLabel):
                this.RaisePropertyChanged(e.PropertyName);
                break;
        }
    }

    public SettingsViewModel Settings => _settings;

    public bool ShowArenaGrid
    {
        get => _settings.ShowArenaGrid;
        set => _settings.ShowArenaGrid = value;
    }

    public string ArenaGridLabel => _settings.ArenaGridLabel;

    public DisplayMode DisplayMode
    {
        get => _settings.DisplayMode;
        set => _settings.DisplayMode = value;
    }

    public string DisplayModeLabel => _settings.DisplayModeLabel;

    public string ActionNamesLabel => _settings.ActionNamesLabel;

    public bool IsSettingsOpen
    {
        get => _isSettingsOpen;
        set
        {
            if (_isSettingsOpen == value) return;
            this.RaiseAndSetIfChanged(ref _isSettingsOpen, value);
            if (!value)
                _settings.FlushPendingSave();
        }
    }

    public bool ShowActionNames
    {
        get => _settings.ShowActionNames;
        set => _settings.ShowActionNames = value;
    }

    /// <summary>
    /// Подключает наблюдателя звуковой подсистемы.
    /// Наблюдатель сразу получает актуальные значения; секция «Звук» видна всегда.
    /// </summary>
    public void AttachAudioSettingsObserver(IAudioSettingsObserver observer) =>
        _settings.AttachAudioObserver(observer);

    /// <summary>
    /// Подключает полноценную звуковую подсистему: настройки громкости и обработку
    /// событий навигации/матча/паузы. Владелец подсистемы передаётся MainViewModel.
    /// </summary>
    internal void AttachGameAudio(IGameAudio audio)
    {
        ArgumentNullException.ThrowIfNull(audio);
        _audioCoordinator?.Dispose();
        _audioCoordinator = null;
        var previous = _audio;
        _audio = audio;
        if (previous is not null && !ReferenceEquals(previous, audio))
            previous.Dispose();
        _settings.AttachAudioObserver(audio);
        _audioCoordinator = new AudioCoordinator(this, audio);
    }

    internal IGameAudio? Audio => _audio;

    public void ResetSettingsToDefaults() => _settings.ResetToDefaults();

    public void FlushPendingSettingsSave() => _settings.FlushPendingSave();

    public void Dispose()
    {
        _settings.PropertyChanged -= OnSettingsPropertyChanged;
        _isMainMenuVisible.Dispose();
        _isPauseVisible.Dispose();
        _isPauseOverlayVisible.Dispose();
        _lanHostSetup?.CancelConnection();
        _lanJoinSetup?.CancelConnection();
        if (_lanConnector is LanMatchConnector connector)
            _ = connector.DiscardPendingSessionAsync();
        ClearReplay();
        if (_battle is not null)
        {
            _battle.MatchReset -= OnBattleMatchReset;
            _battle.NetworkStateChanged -= SyncResultsNetworkState;
            _battle.Disconnected -= OnBattleDisconnected;
            _battle.Stop();
        }
        _audioCoordinator?.Dispose();
        _audioCoordinator = null;
        var audio = _audio;
        _audio = null;
        audio?.Dispose();
        _settings.Dispose();
        GC.SuppressFinalize(this);
    }

    public BattleViewModel? Battle
    {
        get => _battle;
        private set
        {
            if (ReferenceEquals(_battle, value)) return;

            // При выходе или замене матча старая операция не должна
            // продолжать публиковать кадры после смены экрана.
            if (_battle is not null)
            {
                _battle.MatchReset -= OnBattleMatchReset;
                _battle.NetworkStateChanged -= SyncResultsNetworkState;
                _battle.Disconnected -= OnBattleDisconnected;
                _battle.Stop();
            }
            if (value is not null)
            {
                value.MatchReset += OnBattleMatchReset;
                value.NetworkStateChanged += SyncResultsNetworkState;
                value.Disconnected += OnBattleDisconnected;
                value.SetPlaybackPaused(IsBattleMenuOpen);
            }
            this.RaiseAndSetIfChanged(ref _battle, value);
            this.RaisePropertyChanged(nameof(HasBattle));
            this.RaisePropertyChanged(nameof(CanRestartCurrentMatch));
            this.RaisePropertyChanged(nameof(IsBattleVisible));
            BattleChanged?.Invoke(value);
        }
    }

    public AppScreen CurrentScreen => _currentScreen;
    public MatchSetupViewModel MatchSetup => _matchSetup;
    public HowToPlayViewModel HowToPlay => _howToPlay;
    public ResultsViewModel? Results => _results;
    public ReplayViewModel? Replay => _replay;
    public LanSetupViewModel LanHostSetup => _lanHostSetup ??= new LanSetupViewModel(LanSetupMode.Host, _lanConnector);
    public LanSetupViewModel LanJoinSetup => _lanJoinSetup ??= new LanSetupViewModel(LanSetupMode.Join, _lanConnector);

    public bool IsMainMenuVisible => _isMainMenuVisible.Value;

    public bool HasBattle => Battle is not null;

    public bool CanRestartCurrentMatch => Battle?.CanRestartInMatch ?? false;

    public bool IsBattleVisible => CurrentScreen == AppScreen.Battle && HasBattle;

    public bool IsContentScreenVisible => CurrentScreen is
        AppScreen.LocalSetup or AppScreen.TrainingSetup or AppScreen.HowToPlay
        or AppScreen.LanHost or AppScreen.LanJoin or AppScreen.Results or AppScreen.Replay;

    public bool IsBattleMenuOpen
    {
        get => _isBattleMenuOpen;
        set
        {
            if (_isBattleMenuOpen == value) return;
            this.RaiseAndSetIfChanged(ref _isBattleMenuOpen, value);
            Battle?.SetPlaybackPaused(value);
            BattlePauseChanged?.Invoke(value);
        }
    }

    public bool IsPauseVisible => _isPauseVisible.Value;
    public bool IsPauseOverlayVisible => _isPauseOverlayVisible.Value;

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

    /// <summary>Открывает экран создания LAN-матча.</summary>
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
    public void ShowResults(ResultsViewModel results) => ShowResults(results, null);

    private void ShowResults(ResultsViewModel results, MatchRecord? record)
    {
        ArgumentNullException.ThrowIfNull(results);
        if (Battle is null)
            return;

        ClearReplay();
        _replayRecord = record;
        _results = results;
        this.RaisePropertyChanged(nameof(Results));
        IsConfirmVisible = false;
        IsBattleMenuOpen = false;
        IsSettingsOpen = false;
        SetScreen(AppScreen.Results);
    }

    /// <summary>Формирует результаты и сохраняет запись именно завершённого матча.</summary>
    internal bool TryShowFinishedMatchResults()
    {
        if (CurrentScreen != AppScreen.Battle || Results is not null ||
            Battle is not { IsMatchFinished: true } battle || battle.TurnError is not null ||
            battle.Snapshot.MatchStatus != MatchStatus.Finished ||
            battle.Snapshot.Outcome.Type == MatchOutcomeType.None)
            return false;

        var record = battle.GetMatchRecordCopy();
        if (!IsCompleteRecord(record, battle.Snapshot))
            record = null;

        var results = new ResultsViewModel(battle.Snapshot, battle.PlayerOneName,
            battle.PlayerTwoName, battle.IsTraining, canReplay: record is not null,
            isNetworked: battle.IsNetworked);
        if (battle.IsNetworked)
        {
            results.UpdateNetworkRematchState(battle.LocalRematchRequested,
                battle.OpponentRematchRequested, battle.IsDisconnected,
                battle.NetworkDisconnectReason ?? battle.TurnError);
        }
        ShowResults(results, record);
        return true;
    }

    private static bool IsCompleteRecord(MatchRecord? record, FrameSnapshot final)
    {
        if (record is null || record.InitialState.FrameIndex != 0 ||
            record.FrameSnapshots.Count == 0 ||
            record.FrameSnapshots[^1].FrameIndex != final.FrameIndex ||
            record.FrameSnapshots[^1].MatchStatus != MatchStatus.Finished ||
            record.FrameSnapshots[^1].Outcome != final.Outcome ||
            record.Outcome != final.Outcome)
            return false;

        for (int i = 0; i < record.FrameSnapshots.Count; i++)
        {
            if (record.FrameSnapshots[i].FrameIndex != i)
                return false;
        }
        return true;
    }

    internal bool TryOpenReplay()
    {
        if (CurrentScreen != AppScreen.Results || Results is not { CanReplay: true } results ||
            _replayRecord is not { } record)
            return false;

        _replay = new ReplayViewModel(record, results.PlayerOneName, results.PlayerTwoName);
        this.RaisePropertyChanged(nameof(Replay));
        ReplayChanged?.Invoke(_replay);
        SetScreen(AppScreen.Replay);
        return true;
    }

    internal bool CloseReplay()
    {
        if (CurrentScreen != AppScreen.Replay || Results is null)
            return false;

        ReleaseReplayViewModel();
        SetScreen(AppScreen.Results);
        return true;
    }

    private void ReleaseReplayViewModel()
    {
        if (_replay is null) return;
        _replay.Pause();
        _replay = null;
        this.RaisePropertyChanged(nameof(Replay));
        ReplayChanged?.Invoke(null);
    }

    private void ClearReplay()
    {
        ReleaseReplayViewModel();
        _replayRecord = null;
    }

    private void OnBattleMatchReset()
    {
        // Если соперник принял ранее запрошенный реванш во время просмотра,
        // возвращаемся к новому авторитетному матчу, а не к устаревшим результатам.
        if (CurrentScreen is AppScreen.Results or AppScreen.Replay)
            DismissResults();
    }

    private void OnBattleDisconnected(string reason) => SyncResultsNetworkState();

    internal void SyncResultsNetworkState()
    {
        if (Results is { IsNetworked: true } results && Battle is { IsNetworked: true } battle)
        {
            results.UpdateNetworkRematchState(
                battle.LocalRematchRequested,
                battle.OpponentRematchRequested,
                battle.IsDisconnected,
                battle.NetworkDisconnectReason ?? battle.TurnError);
        }
    }

    /// <summary>Скрывает результаты и возвращает боевой экран (используется для реванша).</summary>
    public void DismissResults()
    {
        if (_results is null)
            return;

        ClearReplay();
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
        ClearReplay();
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

    internal bool TryTakeEstablishedLanSession(out INetworkMatchSession? session)
    {
        if (_lanConnector is LanMatchConnector connector)
            return connector.TryTakeEstablishedSession(out session);

        session = null;
        return false;
    }

    internal void StartPreparedLan(INetworkMatchSession session, Action<Action>? dispatch = null)
    {
        ArgumentNullException.ThrowIfNull(session);

        var uiDispatch = dispatch ?? (action => Dispatcher.UIThread.Post(action));
        var adapter = new NetworkBattleSessionAdapter(session, uiDispatch);
        ClearReplay();
        _results = null;
        this.RaisePropertyChanged(nameof(Results));
        Battle = new BattleViewModel(
            adapter,
            () => new FramePlaybackController(),
            session.HostPlayerName,
            session.ClientPlayerName)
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
        ClearReplay();
        _results = null;
        this.RaisePropertyChanged(nameof(Results));
        if (_lanConnector is LanMatchConnector connector)
            _ = connector.DiscardPendingSessionAsync();
        Battle = null;
        IsBattleMenuOpen = false;
        IsSettingsOpen = false;
        SetScreen(AppScreen.MainMenu);
    }

    internal void StopCurrentMatch() => Battle?.Stop();

    private void SetScreen(AppScreen screen)
    {
        if (_currentScreen == screen) return;
        var previous = _currentScreen;
        _currentScreen = screen;
        this.RaisePropertyChanged(nameof(CurrentScreen));
        this.RaisePropertyChanged(nameof(IsBattleVisible));
        this.RaisePropertyChanged(nameof(IsContentScreenVisible));
        ScreenChanged?.Invoke(previous, screen);
    }
}
