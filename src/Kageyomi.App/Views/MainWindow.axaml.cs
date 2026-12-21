using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Kageyomi.App.Audio;
using Kageyomi.App.Models;
using Kageyomi.App.ViewModels;
using Kageyomi.App.Views.Screens;
using Kageyomi.App.Views.Ui;
using Kageyomi.Core;
using Kageyomi.Core.Multiplayer;

namespace Kageyomi.App.Views;

public partial class MainWindow : Window
{
    private enum MenuFocusTarget { Local, Host, Join, HowToPlay, Settings, Exit }

    private static readonly DisplayMode[] DisplayModes = [DisplayMode.Fullscreen, DisplayMode.Maximized, DisplayMode.Windowed];
    private readonly Button[] _pauseMenuButtons;
    private readonly Button[] _confirmButtons;
    private readonly ExclusiveHighlightGroup _pauseHighlight;
    private readonly ExclusiveHighlightGroup _confirmHighlight;
    private readonly WashiSheetAnimator _pauseAnimator;
    private readonly WashiSheetAnimator _confirmAnimator;
    private readonly WashiSheetAnimator _settingsAnimator;
    private readonly UiMotion.TransitionTokenSource _loadingPulseTokens = new();
    private CancellationTokenSource? _idlePrewarmCts;
    private Task? _idlePrewarmTask;
    private AppScreen _lastRenderedScreen = AppScreen.MainMenu;
    private bool _hasRenderedScreen;
    private Action? _pendingNavigation;
    private Control? _resumeFocus;
    private MainViewModel? _model;
    private BattleView? _battleView;
    private BattleViewModel? _observedBattle;
    private LanSetupViewModel? _observedLanHost;
    private LanSetupViewModel? _observedLanJoin;
    private bool _overlayBackdropLoaded;
    private bool _pauseAssetsLoaded;
    private bool _confirmAssetsLoaded;
    private bool _confirmReturnsToPause;
    private bool _confirmReturnsToSettings;
    private MenuFocusTarget _contentMenuFocus = MenuFocusTarget.Local;
    private CancellationTokenSource? _preparation;
    private bool _isClosed;

    public MainWindow()
    {
        InitializeComponent();
        AddHandler(Button.ClickEvent, OnGlobalUiButtonClick, RoutingStrategies.Bubble);
        AddHandler(UiAudio.RequestedEvent, OnUiAudioRequested, RoutingStrategies.Bubble);
        BattleLoadingOverlay.PointerPressed += (_, e) =>
        {
            if (_preparation is null)
                HidePreparation();
            e.Handled = true;
        };
        _pauseMenuButtons =
        [
            ContinueBattle,
            PauseSettingsButton,
            PauseRestartButton,
            PauseMenuButton,
            PauseExitButton
        ];
        _confirmButtons =
        [
            CancelNavigation,
            AcceptNavigation
        ];

        // Пропорциональные размеры мазка под каждым пунктом паузы с компенсацией правого хвоста кисти
        // и небольшим смещением вниз для полного покрытия нижних выносных элементов.
        foreach (var btn in _pauseMenuButtons)
        {
            WashiStroke.AttachToButton(
                btn,
                height: 54.0,
                widthFactor: 1.50,
                minHorizontalPadding: 74.0,
                maxHorizontalPadding: 116.0,
                rightShiftFraction: 0.045,
                verticalOffset: 4.0);
        }

        // Единая упрощённая модель выделения (разделение режимов мыши и клавиатуры):
        // при открытии экранов ни один элемент визуально не выделен.
        _pauseHighlight = new ExclusiveHighlightGroup(PauseItems, _pauseMenuButtons);
        _confirmHighlight = new ExclusiveHighlightGroup(ConfirmNavigation, _confirmButtons);

        // Общие аниматоры раскрытия и закрытия бумаги васи для паузы, подтверждений и настроек.
        _pauseAnimator = new WashiSheetAnimator(PauseItems, PauseScrim, WashiUnfurlDirection.Vertical, "Pause");
        _confirmAnimator = new WashiSheetAnimator(ConfirmNavigation, PauseScrim, WashiUnfurlDirection.Horizontal, "Confirm");
        _settingsAnimator = new WashiSheetAnimator(SettingsScreen, SettingsBackdropLayer, WashiUnfurlDirection.Horizontal, "Settings");

        SettingsScreen.DisplayModeStepRequested += ChangeDisplayMode;
        DataContextChanged += (_, _) => AttachModel();
        Opened += (_, _) =>
        {
            PropertyChanged += (_, change) =>
            {
                if (change.Property != WindowStateProperty ||
                    WindowState == WindowState.Minimized ||
                    DataContext is not MainViewModel model) return;

                model.DisplayMode = WindowState switch
                {
                    WindowState.FullScreen => DisplayMode.Fullscreen,
                    WindowState.Normal => DisplayMode.Windowed,
                    _ => DisplayMode.Maximized
                };
            };

            Dispatcher.UIThread.Post(FocusCurrentScreen, DispatcherPriority.Loaded);
            ScheduleIdlePrewarm();
        };
        Closed += (_, _) =>
        {
            _isClosed = true;
            var prewarmCts = _idlePrewarmCts;
            var prewarmTask = _idlePrewarmTask;
            _idlePrewarmCts = null;
            _idlePrewarmTask = null;
            prewarmCts?.Cancel();
            if (prewarmTask is not null)
            {
                try
                {
                    prewarmTask.Wait(TimeSpan.FromMilliseconds(500));
                }
                catch (AggregateException)
                {
                }
            }
            prewarmCts?.Dispose();
            _loadingPulseTokens.Dispose();
            ScreenTransition.Dispose();
            _pauseAnimator.Dispose();
            _confirmAnimator.Dispose();
            _settingsAnimator.Dispose();
            var model = _model;
            model?.FlushPendingSettingsSave();
            DetachModel();
            model?.Dispose();

            if (_battleView is not null)
            {
                _battleView.MenuRequested -= OnBattleMenu;
                _battleView.ReturnToMenuRequested -= OnBattleTerminalReturnToMenu;
                _battleView.ReleaseArenaLayers();
                _battleView = null;
            }

            MainMenu.SceneControl.DisposeResources();
            SakuraArena.DisposeLoaded();
            InkMeter.DisposeImages();
            MatchSetupAssets.Dispose();
            ResultsAssets.Dispose();
        };
    }

    internal BattleView? BattleScreen => BattleHost.Content as BattleView;

    private void PlayUi(AudioUiCue cue) => _model?.Audio?.PlayUi(cue);

    private void OnGlobalUiButtonClick(object? sender, RoutedEventArgs e)
    {
        if (e.Source is Button button)
            PlayUi(UiAudioCueResolver.Resolve(button.Name));
    }

    private void OnUiAudioRequested(object? sender, UiAudioRequestedEventArgs e) => PlayUi(e.Cue);

    private void ScheduleIdlePrewarm()
    {
        if (UiMotion.InstantMode ||
            Diagnostics.SetupMemoryBenchmark.IsActive ||
            Diagnostics.GameScreensCapture.IsActive ||
            Diagnostics.SettingsCapture.IsActive ||
            Diagnostics.SetupLiveDiagnostics.IsActive ||
            Diagnostics.LanScreensCapture.IsActive)
            return;

        _idlePrewarmCts?.Cancel();
        _idlePrewarmCts?.Dispose();
        var cts = new CancellationTokenSource();
        _idlePrewarmCts = cts;
        var token = cts.Token;
        _idlePrewarmTask = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(450, token).ConfigureAwait(false);
                WashiUiAssets.Preload(token);
                MatchSetupAssets.Preload(token);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception error)
            {
                System.Diagnostics.Trace.TraceWarning($"Idle asset prewarm skipped: {error.Message}");
            }
        }, token);
    }

    private void DetachModel()
    {
        CancelPreparation();
        ClearContentScreen();
        if (_model is not null)
        {
            UnsubscribeLanSetup();
            _model.StopCurrentMatch();
            _model.PropertyChanged -= OnModelPropertyChanged;
            _model = null;
        }

        SyncBattleContent();
    }

    private void AttachModel()
    {
        DetachModel();
        if (_isClosed || DataContext is not MainViewModel model)
            return;

        _model = model;
        _lastRenderedScreen = model.CurrentScreen;
        _hasRenderedScreen = true;
        model.PropertyChanged += OnModelPropertyChanged;
        ApplyDisplayMode(model.DisplayMode);
        SyncBattleContent();
        SyncContentScreen();
    }

    private void OnModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.Battle))
        {
            SyncBattleContent();
            UpdateWindowTitle();
        }
        else if (e.PropertyName == nameof(MainViewModel.CurrentScreen))
        {
            var nextScreen = _model?.CurrentScreen ?? AppScreen.MainMenu;
            var previousScreen = _hasRenderedScreen ? _lastRenderedScreen : nextScreen;
            _lastRenderedScreen = nextScreen;
            _hasRenderedScreen = true;

            SyncContentScreen();
            UpdateWindowTitle();
            TriggerScreenTransition(previousScreen, nextScreen);
            Dispatcher.UIThread.Post(FocusCurrentScreen, DispatcherPriority.Loaded);
        }
        else if (e.PropertyName == nameof(MainViewModel.Results))
        {
            SyncContentScreen();
        }
        else if (e.PropertyName == nameof(MainViewModel.IsSettingsOpen) && _model is not null)
        {
            if (!_model.IsSettingsOpen && SettingsOverlay.IsVisible && SettingsOverlay.IsHitTestVisible)
                HideSettingsAnimated();
        }
        else if (e.PropertyName == nameof(MainViewModel.IsPauseOverlayVisible) && _model is not null)
        {
            if (!_model.IsPauseOverlayVisible && PauseOverlay.IsVisible && PauseOverlay.IsHitTestVisible)
                HidePauseOverlayAnimated();
        }
    }

    private void HideSettingsAnimated()
    {
        MainMenu.SceneControl.SetSuspended(false);
        SettingsOverlay.IsHitTestVisible = false;
        _ = _settingsAnimator.PlayCloseAsync(animateScrim: true, onCompleted: () =>
        {
            if (_model is { IsSettingsOpen: false })
                SettingsOverlay.IsVisible = false;
        });
    }

    private void HidePauseOverlayAnimated()
    {
        PauseOverlay.IsHitTestVisible = false;
        var closeTarget = ConfirmNavigation.IsVisible ? _confirmAnimator : _pauseAnimator;
        _ = closeTarget.PlayCloseAsync(animateScrim: true, onCompleted: () =>
        {
            if (_model is { IsPauseOverlayVisible: false })
            {
                PauseOverlay.IsVisible = false;
                PauseItems.IsVisible = false;
                ConfirmNavigation.IsVisible = false;
            }
        });
    }

    private void TriggerScreenTransition(AppScreen from, AppScreen to)
    {
        if (_isClosed)
            return;

        var kind = UiMotion.ResolveScreenTransition(from, to);
        if (kind == ScreenTransitionKind.None)
            return;

        Control? incoming = to switch
        {
            AppScreen.MainMenu => MainMenu,
            AppScreen.Battle => BattleScreen,
            _ => ScreenHost
        };
        _ = ScreenTransition.PlayAsync(kind, incoming);
    }

    private void SyncBattleContent()
    {
        var battle = _model?.Battle;
        if (!ReferenceEquals(_observedBattle, battle))
        {
            if (_observedBattle is not null)
            {
                _observedBattle.PropertyChanged -= OnBattlePropertyChanged;
                _observedBattle.MatchReset -= OnBattleMatchReset;
                _observedBattle.Disconnected -= OnBattleDisconnected;
                _observedBattle.NetworkStateChanged -= OnBattleNetworkStateChanged;
            }
            _observedBattle = battle;
            if (_observedBattle is not null)
            {
                _observedBattle.PropertyChanged += OnBattlePropertyChanged;
                _observedBattle.MatchReset += OnBattleMatchReset;
                _observedBattle.Disconnected += OnBattleDisconnected;
                _observedBattle.NetworkStateChanged += OnBattleNetworkStateChanged;
            }
        }

        if (battle is null)
        {
            if (_battleView is not null)
                _battleView.DataContext = null;
            BattleHost.Content = null;
            return;
        }

        if (_battleView is null)
            throw new InvalidOperationException("Battle started before scene preparation.");

        _battleView.DataContext = battle;
        if (!ReferenceEquals(BattleHost.Content, _battleView))
            BattleHost.Content = _battleView;
    }

    private void OnBattlePropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(BattleViewModel.IsMatchFinished) ||
            _observedBattle is not { IsMatchFinished: true })
            return;

        // Публикуем результат после завершения текущего обработчика свойства:
        // экран результатов строится из уже согласованного финального снимка.
        Dispatcher.UIThread.Post(ShowResultsForFinishedMatch, DispatcherPriority.Loaded);
    }

    private void ShowResultsForFinishedMatch()
    {
        if (_model is not { CurrentScreen: AppScreen.Battle, Battle: { IsMatchFinished: true } battle } model ||
            model.Results is not null ||
            battle.TurnError is not null ||
            battle.Snapshot.MatchStatus != MatchStatus.Finished ||
            battle.Snapshot.Outcome.Type == MatchOutcomeType.None)
            return;

        var results = new ResultsViewModel(
            battle.Snapshot,
            battle.PlayerOneName,
            battle.PlayerTwoName,
            battle.IsTraining,
            canReplay: CanReplayFromResults(),
            isNetworked: battle.IsNetworked);
        if (battle.IsNetworked)
        {
            results.UpdateNetworkRematchState(
                battle.LocalRematchRequested,
                battle.OpponentRematchRequested,
                battle.IsDisconnected,
                battle.NetworkDisconnectReason ?? battle.TurnError);
        }
        model.ShowResults(results);
    }

    private void OnBattleNetworkStateChanged() => SyncResultsNetworkState();

    private void OnBattleDisconnected(string reason) => SyncResultsNetworkState();

    private void SyncResultsNetworkState()
    {
        if (_model is { Results: { IsNetworked: true } results, Battle: { IsNetworked: true } battle })
        {
            results.UpdateNetworkRematchState(
                battle.LocalRematchRequested,
                battle.OpponentRematchRequested,
                battle.IsDisconnected,
                battle.NetworkDisconnectReason ?? battle.TurnError);
        }
    }

    private void OnBattleMatchReset()
    {
        if (_model is not { CurrentScreen: AppScreen.Results, Battle: not null } model)
            return;

        model.DismissResults();
        Dispatcher.UIThread.Post(() => BattleScreen?.Focus(), DispatcherPriority.Loaded);
    }

    /// <summary>
    /// Повтор подключается вместе с записью матча. До этого он с экрана результатов
    /// недоступен и кнопка не показывается.
    /// </summary>
    private bool CanReplayFromResults() => false;

    private void OnResultsReplay(object? sender, RoutedEventArgs e)
    {
        // Кнопка видна только при CanReplay=true; навигация подключается вместе с повтором.
    }

    private void SyncContentScreen()
    {
        if (_model is null)
        {
            ClearContentScreen();
            return;
        }

        if (_model.CurrentScreen is AppScreen.LocalSetup or AppScreen.TrainingSetup)
        {
            if (ScreenHost.Content is MatchSetupView existing)
            {
                existing.DataContext = _model.MatchSetup;
                return;
            }

            ClearContentScreen();
            var view = new MatchSetupView { DataContext = _model.MatchSetup };
            view.StartRequested += OnMatchSetupStart;
            view.BackRequested += OnContentBack;
            ScreenHost.Content = view;
            return;
        }

        if (_model.CurrentScreen == AppScreen.HowToPlay)
        {
            ClearContentScreen();
            var view = new HowToPlayView { DataContext = _model.HowToPlay };
            view.BackRequested += OnContentBack;
            ScreenHost.Content = view;
            return;
        }

        if (_model.CurrentScreen is AppScreen.LanHost or AppScreen.LanJoin)
        {
            var setup = _model.CurrentScreen == AppScreen.LanHost
                ? _model.LanHostSetup
                : _model.LanJoinSetup;
            SubscribeLanSetup(setup);
            if (ScreenHost.Content is LanSetupView existing)
            {
                existing.DataContext = setup;
                return;
            }

            ClearContentScreen();
            var view = new LanSetupView { DataContext = setup };
            view.BackRequested += OnContentBack;
            ScreenHost.Content = view;
            return;
        }

        if (_model.CurrentScreen == AppScreen.Results)
        {
            ClearContentScreen();
            if (_model.Results is not { } results)
                return;

            var view = new ResultsView { DataContext = results };
            view.RematchRequested += OnResultsRematch;
            view.MainMenuRequested += OnResultsMainMenu;
            view.ReplayRequested += OnResultsReplay;
            ScreenHost.Content = view;
            return;
        }

        ClearContentScreen();
    }

    private void ClearContentScreen()
    {
        if (ScreenHost.Content is MatchSetupView setupView)
        {
            setupView.StartRequested -= OnMatchSetupStart;
            setupView.BackRequested -= OnContentBack;
        }
        else if (ScreenHost.Content is HowToPlayView howToPlayView)
        {
            howToPlayView.BackRequested -= OnContentBack;
            howToPlayView.DataContext = null;
        }
        else if (ScreenHost.Content is LanSetupView lanView)
        {
            lanView.BackRequested -= OnContentBack;
        }
        else if (ScreenHost.Content is ResultsView resultsView)
        {
            resultsView.RematchRequested -= OnResultsRematch;
            resultsView.MainMenuRequested -= OnResultsMainMenu;
            resultsView.ReplayRequested -= OnResultsReplay;
        }

        ScreenHost.Content = null;
    }

    private void UpdateWindowTitle()
    {
        Title = _model is { CurrentScreen: AppScreen.Battle, Battle.IsTraining: true }
            ? "KAGEYOMI — Тренировка"
            : "KAGEYOMI";
    }

    private void FocusCurrentScreen()
    {
        if (_model is null) return;
        switch (_model.CurrentScreen)
        {
            case AppScreen.MainMenu:
                FocusMainMenuItem(_contentMenuFocus);
                break;
            case AppScreen.LocalSetup:
            case AppScreen.TrainingSetup:
                (ScreenHost.Content as MatchSetupView)?.FocusInitial();
                break;
            case AppScreen.HowToPlay:
                (ScreenHost.Content as HowToPlayView)?.FocusInitial();
                break;
            case AppScreen.LanHost:
            case AppScreen.LanJoin:
                (ScreenHost.Content as LanSetupView)?.FocusInitial();
                break;
            case AppScreen.Results:
                (ScreenHost.Content as ResultsView)?.FocusInitial();
                break;
            case AppScreen.Battle:
                BattleScreen?.Focus();
                break;
        }
    }

    private void FocusMainMenuItem(MenuFocusTarget target)
    {
        switch (target)
        {
            case MenuFocusTarget.Host: MainMenu.FocusHostMatch(); break;
            case MenuFocusTarget.Join: MainMenu.FocusJoinMatch(); break;
            case MenuFocusTarget.HowToPlay: MainMenu.FocusHowToPlay(); break;
            case MenuFocusTarget.Settings: MainMenu.FocusSettings(); break;
            case MenuFocusTarget.Exit: MainMenu.FocusExit(); break;
            default: MainMenu.FocusLocalMatch(); break;
        }
    }

    private void ChangeDisplayMode(int direction)
    {
        if (DataContext is not MainViewModel model) return;
        var index = Array.IndexOf(DisplayModes, model.DisplayMode);
        var mode = DisplayModes[(index + direction + DisplayModes.Length) % DisplayModes.Length];
        model.DisplayMode = mode;
        ApplyDisplayMode(mode);
    }

    private void ApplyDisplayMode(DisplayMode mode)
    {
        WindowState = mode switch
        {
            DisplayMode.Fullscreen => WindowState.FullScreen,
            DisplayMode.Windowed => WindowState.Normal,
            _ => WindowState.Maximized
        };
    }

    private void OnStartLocal(object? sender, RoutedEventArgs e) => OpenMatchSetup(training: false, MenuFocusTarget.Local);
    private void OnOpenLanHost(object? sender, RoutedEventArgs e) => OpenLanScreen(host: true);
    private void OnOpenLanJoin(object? sender, RoutedEventArgs e) => OpenLanScreen(host: false);

    private void OpenLanScreen(bool host)
    {
        if (_isClosed || _preparation is not null || BattleLoadingOverlay.IsVisible ||
            DataContext is not MainViewModel model || model.HasBattle)
            return;

        _contentMenuFocus = host ? MenuFocusTarget.Host : MenuFocusTarget.Join;
        var opened = host ? model.OpenLanHost() : model.OpenLanJoin();
        if (!opened)
            return;

        Dispatcher.UIThread.Post(FocusCurrentScreen, DispatcherPriority.Loaded);
    }

    private void OnOpenHowToPlay(object? sender, RoutedEventArgs e)
    {
        if (_isClosed || _preparation is not null || BattleLoadingOverlay.IsVisible ||
            DataContext is not MainViewModel model || model.HasBattle)
            return;

        _contentMenuFocus = MenuFocusTarget.HowToPlay;
        if (!model.OpenHowToPlay())
            return;

        Dispatcher.UIThread.Post(FocusCurrentScreen, DispatcherPriority.Loaded);
    }

    private void OpenMatchSetup(bool training, MenuFocusTarget focusTarget)
    {
        if (_isClosed || _preparation is not null || BattleLoadingOverlay.IsVisible ||
            DataContext is not MainViewModel model || model.HasBattle)
            return;

        _contentMenuFocus = focusTarget;
        if (!model.OpenMatchSetup(training))
            return;

        Dispatcher.UIThread.Post(FocusCurrentScreen, DispatcherPriority.Loaded);
    }

    private async void OnMatchSetupStart(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel model ||
            model.CurrentScreen is not (AppScreen.LocalSetup or AppScreen.TrainingSetup))
            return;

        await StartLocalAsync(model.MatchSetup.BuildConfiguration());
    }

    private void OnContentBack(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel model || model.HasBattle)
            return;

        if (model.CurrentScreen is AppScreen.LanHost or AppScreen.LanJoin)
        {
            var lan = model.CurrentScreen == AppScreen.LanHost ? model.LanHostSetup : model.LanJoinSetup;
            if (lan.IsBusy)
            {
                // Пока идёт ожидание/подключение, Esc и «Назад» только отменяют операцию.
                lan.CancelConnection();
                return;
            }
        }

        model.NavigateToMainMenu();
        FocusMainMenuItem(_contentMenuFocus);
    }

    private void SubscribeLanSetup(LanSetupViewModel setup)
    {
        if (setup.IsHost)
        {
            if (ReferenceEquals(_observedLanHost, setup))
                return;
            if (_observedLanHost is not null)
                _observedLanHost.ConnectionSucceeded -= OnLanConnectionSucceeded;
            _observedLanHost = setup;
            _observedLanHost.ConnectionSucceeded += OnLanConnectionSucceeded;
        }
        else
        {
            if (ReferenceEquals(_observedLanJoin, setup))
                return;
            if (_observedLanJoin is not null)
                _observedLanJoin.ConnectionSucceeded -= OnLanConnectionSucceeded;
            _observedLanJoin = setup;
            _observedLanJoin.ConnectionSucceeded += OnLanConnectionSucceeded;
        }
    }

    private void UnsubscribeLanSetup()
    {
        if (_observedLanHost is not null)
        {
            _observedLanHost.ConnectionSucceeded -= OnLanConnectionSucceeded;
            _observedLanHost = null;
        }
        if (_observedLanJoin is not null)
        {
            _observedLanJoin.ConnectionSucceeded -= OnLanConnectionSucceeded;
            _observedLanJoin = null;
        }
    }

    private async void OnLanConnectionSucceeded(object? sender, LanEndpointSettings settings)
    {
        if (_isClosed || _model is not { HasBattle: false } model)
            return;

        if (!model.TryTakeEstablishedLanSession(out var session) || session is null)
            return;

        await StartLanAsync(session);
    }

    private async void OnResultsRematch(object? sender, RoutedEventArgs e)
    {
        if (_model is not { CurrentScreen: AppScreen.Results, Battle: { } battle } model)
            return;

        if (battle.IsNetworked)
        {
            await battle.RequestRematchAsync();
            SyncResultsNetworkState();
            return;
        }

        battle.RestartMatchCommand.Execute().Subscribe(_ => { });
        model.DismissResults();
        Dispatcher.UIThread.Post(() => BattleScreen?.Focus(), DispatcherPriority.Loaded);
    }

    private async void OnResultsMainMenu(object? sender, RoutedEventArgs e)
    {
        if (_model is not { CurrentScreen: AppScreen.Results } model)
            return;

        var battle = model.Battle;
        if (battle is { IsNetworked: true, IsDisconnected: false })
        {
            try { await battle.DeclineRematchAsync(); }
            catch { }
        }

        _contentMenuFocus = battle?.IsNetworked == true ? MenuFocusTarget.Host : MenuFocusTarget.Local;
        model.ReturnToMenu();
        FocusMainMenuItem(_contentMenuFocus);
    }

    /// <summary>
    /// Готовит тяжёлые ресурсы боя и запускает матч с параметрами подготовки.
    /// Без аргумента используется локальный матч по умолчанию (диагностика/прямой запуск).
    /// </summary>
    public async Task StartLocalAsync(MatchConfiguration? configuration = null, int? timeLimitFrames = null)
    {
        if (_isClosed || BattleLoadingOverlay.IsVisible || DataContext is not MainViewModel model || model.HasBattle)
            return;

        bool fromSetup = model.CurrentScreen is AppScreen.LocalSetup or AppScreen.TrainingSetup;
        if (fromSetup)
            configuration ??= model.MatchSetup.BuildConfiguration();
        else if (model.CurrentScreen != AppScreen.MainMenu)
        {
            return;
        }

        configuration ??= MatchConfiguration.LocalDefault;

        if (!await EnsureBattleViewPreparedAsync(configuration.IsTraining ? "Подготовка тренировки…" : "Подготовка боя…"))
            return;

        model.StartPreparedLocal(configuration, timeLimitFrames);
        HidePreparation();
        Dispatcher.UIThread.Post(() => BattleScreen?.Focus(), DispatcherPriority.Loaded);
    }

    private async Task StartLanAsync(INetworkMatchSession session)
    {
        if (_isClosed || BattleLoadingOverlay.IsVisible || DataContext is not MainViewModel model || model.HasBattle)
        {
            await DisposeLanSessionSafelyAsync(session);
            return;
        }

        if (!await EnsureBattleViewPreparedAsync("Подготовка боя…"))
        {
            await DisposeLanSessionSafelyAsync(session);
            return;
        }

        model.StartPreparedLan(session);
        HidePreparation();
        Dispatcher.UIThread.Post(() => BattleScreen?.Focus(), DispatcherPriority.Loaded);
    }

    private async Task<bool> EnsureBattleViewPreparedAsync(string loadingMessage)
    {
        if (_battleView is not null)
            return true;

        EnsureOverlayBackdrop();
        using var request = new CancellationTokenSource();
        _preparation = request;
        BattleLoadingText.Text = loadingMessage;
        BattleLoadingOverlay.IsVisible = true;
        BeginLoadingPulse();
        MainMenu.IsEnabled = false;
        ScreenHost.IsEnabled = false;
        BattleLoadingOverlay.Focus();
        try
        {
            var token = request.Token;
            await Task.WhenAll(SakuraArena.PrepareAsync(token), Task.Run(() => InkMeter.Preload(token), token));
            if (token.IsCancellationRequested)
                return false;

            _battleView = new BattleView();
            _battleView.MenuRequested += OnBattleMenu;
            _battleView.ReturnToMenuRequested += OnBattleTerminalReturnToMenu;
            return true;
        }
        catch (Exception error)
        {
            if (!request.IsCancellationRequested)
            {
                StopLoadingPulse();
                System.Diagnostics.Trace.TraceError($"Battle preparation failed: {error}");
                BattleLoadingText.Text = "Ошибка загрузки боя. Esc — в меню";
            }
            return false;
        }
        finally
        {
            if (ReferenceEquals(_preparation, request))
                _preparation = null;
        }
    }

    private static async Task DisposeLanSessionSafelyAsync(INetworkMatchSession session)
    {
        try
        {
            await session.DisconnectAsync("Отменено до начала боя.").ConfigureAwait(false);
        }
        catch
        {
        }

        try
        {
            await session.DisposeAsync().ConfigureAwait(false);
        }
        catch
        {
        }
    }

    internal void CancelPreparation()
    {
        if (_preparation is not null)
        {
            _preparation.Cancel();
            SakuraArena.CancelPendingLoad();
            _preparation = null;
        }
        if (!_isClosed && BattleLoadingOverlay.IsVisible)
            HidePreparation();
    }

    private void HidePreparation()
    {
        StopLoadingPulse();
        BattleLoadingOverlay.IsVisible = false;
        MainMenu.IsEnabled = true;
        ScreenHost.IsEnabled = true;
        if (_model?.IsMainMenuVisible == true)
            MainMenu.FocusLocalMatch();
        else if (_model?.CurrentScreen is AppScreen.LocalSetup or AppScreen.TrainingSetup)
            (ScreenHost.Content as MatchSetupView)?.FocusInitial();
    }

    private void BeginLoadingPulse()
    {
        var (_, token) = _loadingPulseTokens.Begin();
        _ = UiMotion.RunPulseAsync(BattleLoadingText, 0.56, 1.0, UiMotion.LoadingPulsePeriod, token);
    }

    private void StopLoadingPulse()
    {
        _loadingPulseTokens.Cancel();
        BattleLoadingText.Opacity = 1.0;
    }

    private void OnSettings(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel model) return;
        EnsureSettingsAssets();
        _pauseAnimator.CancelAndReset();
        model.IsSettingsOpen = true;
        SettingsOverlay.IsVisible = true;
        SettingsOverlay.IsHitTestVisible = true;
        // Из главного меню фон суми-э показывается сразу (исключает чёрную вспышку,
        // поскольку MainMenu скрывается одновременно с IsSettingsOpen=true).
        _ = _settingsAnimator.PlayOpenAsync(animateScrim: model.HasBattle, onCompleted: () =>
        {
            if (_model is { IsSettingsOpen: true, HasBattle: false })
                MainMenu.SceneControl.SetSuspended(true);
        });
        SettingsScreen.FocusInitial();
    }

    private void OnCloseSettings(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel model) return;
        model.FlushPendingSettingsSave();
        MainMenu.SceneControl.SetSuspended(false);
        SettingsOverlay.IsHitTestVisible = false;
        model.IsSettingsOpen = false;
        SettingsScreen.ResetHighlight();
        _ = _settingsAnimator.PlayCloseAsync(animateScrim: true, onCompleted: () =>
        {
            if (_model is { IsSettingsOpen: false })
                SettingsOverlay.IsVisible = false;
        });
        if (model.IsBattleMenuOpen)
        {
            PauseOverlay.IsVisible = true;
            PauseOverlay.IsHitTestVisible = true;
            _ = _pauseAnimator.PlayOpenAsync(animateScrim: true);
            _pauseHighlight.FocusSilently(ContinueBattle);
        }
        else
        {
            MainMenu.FocusSettings();
        }
    }

    private void OnResetSettingsRequested(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel model) return;
        Confirm(
            "Сбросить настройки?",
            "Сбросить",
            () =>
            {
                model.ResetSettingsToDefaults();
                ApplyDisplayMode(model.DisplayMode);
                SettingsScreen.FocusInitial();
            },
            fromPause: false,
            bodyText: "Все параметры будут возвращены к значениям по умолчанию.",
            fromSettings: true);
    }

    private void OnExit(object? sender, RoutedEventArgs e)
    {
        _contentMenuFocus = MenuFocusTarget.Exit;
        Confirm("Выйти из игры?", "Выйти", Close, fromPause: false,
            bodyText: "Приложение будет закрыто.");
    }

    private void OnBattleTerminalReturnToMenu(object? sender, RoutedEventArgs e)
    {
        if (_model is not { HasBattle: true } model)
            return;

        _resumeFocus = null;
        _contentMenuFocus = model.Battle?.IsNetworked == true ? MenuFocusTarget.Host : MenuFocusTarget.Local;
        model.ReturnToMenu();
        _pauseHighlight.Reset();
        _confirmHighlight.Reset();
        FocusMainMenuItem(_contentMenuFocus);
    }

    private void OnBattleMenu(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel { CurrentScreen: AppScreen.Battle, HasBattle: true } model)
            return;

        EnsurePauseAssets();
        _resumeFocus = FocusManager?.GetFocusedElement() as Control;
        _confirmAnimator.CancelAndReset();
        PauseOverlay.IsVisible = true;
        PauseOverlay.IsHitTestVisible = true;
        PauseItems.IsVisible = true;
        ConfirmNavigation.IsVisible = false;
        _confirmHighlight.Reset();
        model.IsBattleMenuOpen = true;
        _ = _pauseAnimator.PlayOpenAsync(animateScrim: true);
        _pauseHighlight.FocusSilently(ContinueBattle);
    }

    private void OnResume(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel model)
        {
            PauseOverlay.IsHitTestVisible = false;
            var wasConfirmVisible = ConfirmNavigation.IsVisible;
            if (wasConfirmVisible)
                _confirmAnimator.CancelAndReset();
            ConfirmNavigation.IsVisible = false;
            model.IsBattleMenuOpen = false;
            _pauseHighlight.Reset();
            _confirmHighlight.Reset();
            _ = _pauseAnimator.PlayCloseAsync(animateScrim: true, onCompleted: () =>
            {
                if (_model is { IsPauseOverlayVisible: false })
                {
                    PauseOverlay.IsVisible = false;
                    PauseItems.IsVisible = true;
                }
            });
            if (model.Battle?.IsHandoff == true)
                BattleScreen?.FindControl<Button>("HandoffButton")?.Focus();
            else if (_resumeFocus is not { IsEffectivelyVisible: true, IsEffectivelyEnabled: true } target || !target.Focus())
                BattleScreen?.Focus();
            _resumeFocus = null;
        }
    }

    private void OnRestart(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel { Battle: { CanRestartInMatch: true } battle }) return;
        Confirm(
            "Начать заново?",
            "Начать заново",
            () =>
            {
                battle.RestartMatchCommand.Execute().Subscribe(_ => { });
                _resumeFocus = null;
                OnResume(this, e);
            },
            fromPause: true,
            bodyText: "Текущий матч начнётся заново с первого хода.");
    }

    private void OnReturnToMenu(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel { Battle: { } battle } model) return;
        void Return()
        {
            _resumeFocus = null;
            model.ReturnToMenu();
            _pauseHighlight.Reset();
            _confirmHighlight.Reset();
            _contentMenuFocus = MenuFocusTarget.Local;
            MainMenu.FocusLocalMatch();
        }

        if (battle.IsMatchFinished) Return();
        else Confirm("В главное меню?", "Главное меню", Return, fromPause: true,
            bodyText: "Текущий матч будет завершён.");
    }

    private void OnExitFromMatch(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel { Battle.IsMatchFinished: true }) Close();
        else Confirm("Выйти из игры?", "Выйти из игры", Close, fromPause: true,
            bodyText: "Текущий матч будет завершён.");
    }

    private void Confirm(string headingText, string actionText, Action action, bool fromPause,
        string? bodyText = null, bool fromSettings = false)
    {
        if (DataContext is not MainViewModel model) return;
        EnsureConfirmAssets();
        _pendingNavigation = action;
        _confirmReturnsToPause = fromPause && model.IsPauseVisible;
        _confirmReturnsToSettings = fromSettings && model.IsSettingsOpen;
        var animateScrim = !(fromPause && PauseOverlay.IsVisible);
        model.IsConfirmVisible = true;
        PauseOverlay.IsVisible = true;
        PauseOverlay.IsHitTestVisible = true;
        _pauseHighlight.Reset();
        ConfirmationHeading.Text = headingText;
        AutomationProperties.SetName(ConfirmationHeading, headingText);
        ConfirmationBody.Text = bodyText ?? "Текущий матч будет завершён.";
        AcceptNavigationLabel.Text = actionText;
        AutomationProperties.SetName(AcceptNavigation, actionText);
        if (!animateScrim)
        {
            _pauseAnimator.CancelAndReset();
            PauseItems.IsVisible = false;
            _ = _confirmAnimator.PlayOpenAsync(animateScrim: false);
        }
        else
        {
            _pauseAnimator.CancelAndReset();
            PauseItems.IsVisible = false;
            _ = _confirmAnimator.PlayOpenAsync(animateScrim: true);
        }
        // Внутренний безопасный фокус остаётся на «Отмена», но без визуального выделения при открытии.
        _confirmHighlight.FocusSilently(CancelNavigation);
    }

    private void OnCancelNavigation(object? sender, RoutedEventArgs e)
    {
        _pendingNavigation = null;
        _confirmHighlight.Reset();
        var returnsToSettings = _confirmReturnsToSettings;
        var returnsToPause = _confirmReturnsToPause;
        _confirmReturnsToPause = false;
        _confirmReturnsToSettings = false;

        if (DataContext is MainViewModel model)
            model.IsConfirmVisible = false;

        if (returnsToSettings && DataContext is MainViewModel { IsSettingsOpen: true })
        {
            PauseOverlay.IsHitTestVisible = false;
            _ = _confirmAnimator.PlayCloseAsync(animateScrim: true, onCompleted: () =>
            {
                if (_model is { IsPauseOverlayVisible: false })
                {
                    PauseOverlay.IsVisible = false;
                    PauseItems.IsVisible = false;
                }
            });
            SettingsScreen.FocusInitial();
        }
        else if (returnsToPause && DataContext is MainViewModel { IsPauseVisible: true })
        {
            PauseOverlay.IsVisible = true;
            PauseOverlay.IsHitTestVisible = true;
            _confirmAnimator.CancelAndReset();
            ConfirmNavigation.IsVisible = false;
            _ = _pauseAnimator.PlayOpenAsync(animateScrim: false);
            _pauseHighlight.FocusSilently(ContinueBattle);
        }
        else
        {
            PauseOverlay.IsHitTestVisible = false;
            _ = _confirmAnimator.PlayCloseAsync(animateScrim: true, onCompleted: () =>
            {
                if (_model is { IsPauseOverlayVisible: false })
                {
                    PauseOverlay.IsVisible = false;
                    PauseItems.IsVisible = false;
                }
            });
            FocusCurrentScreen();
        }
    }

    /// <summary>
    /// Тяжёлые растры листов васи загружаются при первом открытии экрана, а не при старте приложения.
    /// После загрузки ресурсы остаются в словаре на весь сеанс — повторного декодирования нет.
    /// </summary>
    internal void EnsureOverlayBackdrop()
    {
        if (_overlayBackdropLoaded) return;
        Resources["OverlayBackdrop"] = WashiUiAssets.SumieBackdrop;
        _overlayBackdropLoaded = true;
    }

    private void EnsureSettingsAssets()
    {
        EnsureOverlayBackdrop();
        SettingsScreen.EnsureAssets();
    }

    private void EnsurePauseAssets()
    {
        if (_pauseAssetsLoaded) return;
        Resources["PauseSheet"] = WashiUiAssets.PauseSheet;
        _pauseAssetsLoaded = true;
    }

    private void EnsureConfirmAssets()
    {
        if (_confirmAssetsLoaded) return;
        Resources["ConfirmSheet"] = WashiUiAssets.ConfirmSheet;
        _confirmAssetsLoaded = true;
    }

    private void OnAcceptNavigation(object? sender, RoutedEventArgs e)
    {
        var action = _pendingNavigation;
        _pendingNavigation = null;
        _confirmAnimator.CancelAndReset();
        _pauseAnimator.CancelAndReset();
        PauseOverlay.IsHitTestVisible = false;
        PauseOverlay.IsVisible = false;
        ConfirmNavigation.IsVisible = false;
        _confirmHighlight.Reset();
        PauseItems.IsVisible = false;
        _confirmReturnsToPause = false;
        _confirmReturnsToSettings = false;
        if (DataContext is MainViewModel model)
            model.IsConfirmVisible = false;
        action?.Invoke();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (BattleLoadingOverlay.IsVisible)
        {
            if (e.Key == Key.Escape)
                CancelPreparation();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape && _pendingNavigation is not null)
        {
            PlayUi(AudioUiCue.Back);
            OnCancelNavigation(this, e);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && DataContext is MainViewModel { IsSettingsOpen: true })
        {
            PlayUi(AudioUiCue.Back);
            OnCloseSettings(this, e);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && DataContext is MainViewModel { IsBattleMenuOpen: true })
        {
            PlayUi(AudioUiCue.Back);
            OnResume(this, e);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && DataContext is MainViewModel { CurrentScreen: AppScreen.Results })
        {
            PlayUi(AudioUiCue.Back);
            OnResultsMainMenu(this, e);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && DataContext is MainViewModel
                 {
                     HasBattle: false,
                     CurrentScreen: AppScreen.LocalSetup or AppScreen.TrainingSetup or AppScreen.HowToPlay
                         or AppScreen.LanHost or AppScreen.LanJoin
                 })
        {
            PlayUi(AudioUiCue.Back);
            OnContentBack(this, e);
            e.Handled = true;
        }
        else if (_pendingNavigation is not null && e.Key is Key.Left or Key.Right)
        {
            PlayUi(AudioUiCue.Adjust);
            var focused = FocusManager?.GetFocusedElement() as Button;
            var target = focused == CancelNavigation ? AcceptNavigation : CancelNavigation;
            _confirmHighlight.FocusFromKeyboard(target, NavigationMethod.Directional);
            e.Handled = true;
        }
        else if (DataContext is MainViewModel { IsPauseVisible: true } && _pendingNavigation is null && e.Key is Key.Up or Key.Down)
        {
            PlayUi(AudioUiCue.Adjust);
            MoveFocus(_pauseMenuButtons, _pauseHighlight, e.Key == Key.Down ? 1 : -1);
            e.Handled = true;
        }

        base.OnKeyDown(e);
    }

    private void MoveFocus(Control[] items, ExclusiveHighlightGroup group, int delta)
    {
        var focused = FocusManager?.GetFocusedElement() as Control;
        var index = Array.IndexOf(items, focused);
        var nextIndex = index < 0
            ? (delta > 0 ? 0 : items.Length - 1)
            : (index + delta + items.Length) % items.Length;
        group.FocusFromKeyboard(items[nextIndex], NavigationMethod.Directional);
    }
}
