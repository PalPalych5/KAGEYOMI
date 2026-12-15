using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using YomiLite.App.ViewModels;
using YomiLite.App.Views.MainMenu;
using YomiLite.App.Views.Ui;

namespace YomiLite.App.Views;

public partial class MainWindow : Window
{
    private static readonly DisplayMode[] DisplayModes = [DisplayMode.Fullscreen, DisplayMode.Maximized, DisplayMode.Windowed];
    private readonly Button[] _pauseMenuButtons;
    private readonly Control[] _settingsControls;
    private readonly Button[] _confirmButtons;
    private readonly ExclusiveHighlightGroup _settingsHighlight;
    private readonly ExclusiveHighlightGroup _pauseHighlight;
    private readonly ExclusiveHighlightGroup _confirmHighlight;
    private Action? _pendingNavigation;
    private Control? _resumeFocus;
    private MainViewModel? _model;
    private BattleView? _battleView;
    private bool _settingsAssetsLoaded;
    private bool _pauseAssetsLoaded;
    private bool _confirmAssetsLoaded;
    private CancellationTokenSource? _preparation;
    private bool _isClosed;

    public MainWindow()
    {
        InitializeComponent();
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
        _settingsControls =
        [
            DisplaySelector,
            ArenaGridSelector,
            ActionNamesSelector,
            BackFromSettings
        ];
        _confirmButtons =
        [
            CancelNavigation,
            AcceptNavigation
        ];

        // Пропорциональные размеры мазка под каждым пунктом паузы с компенсацией правого хвоста кисти
        // и небольшим смещением вниз для полного покрытия нижних выносных элементов каллиграфии.
        foreach (var btn in _pauseMenuButtons)
        {
            if (btn.Content is InkLabel label)
                WashiStroke.ApplyToButton(btn, label, height: 52.0, widthFactor: 1.62, rightShiftFraction: 0.048, verticalOffset: 2.0);
        }

        // Единая упрощённая модель выделения (разделение режимов мыши и клавиатуры):
        // при открытии экранов ни один элемент визуально не выделен.
        _settingsHighlight = new ExclusiveHighlightGroup(SettingsOverlay, _settingsControls, hoverTracksAllItems: false);
        _pauseHighlight = new ExclusiveHighlightGroup(PauseItems, _pauseMenuButtons);
        _confirmHighlight = new ExclusiveHighlightGroup(ConfirmNavigation, _confirmButtons);

        DisplaySelector.StepRequested += ChangeDisplayMode;
        ArenaGridSelector.StepRequested += _ =>
        {
            if (DataContext is MainViewModel model) model.ShowArenaGrid = !model.ShowArenaGrid;
        };
        ActionNamesSelector.StepRequested += _ =>
        {
            if (DataContext is MainViewModel model) model.ShowActionNames = !model.ShowActionNames;
        };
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

            if (DataContext is MainViewModel { HasBattle: true })
                Dispatcher.UIThread.Post(() => BattleScreen?.Focus(), DispatcherPriority.Loaded);
            else
                MainMenu.FocusLocalMatch();
        };
        Closed += (_, _) =>
        {
            _isClosed = true;
            DetachModel();

            if (_battleView is not null)
            {
                _battleView.MenuRequested -= OnBattleMenu;
                _battleView.ReleaseArenaLayers();
                _battleView = null;
            }

            MainMenu.SceneControl.DisposeResources();
            SakuraArena.DisposeLoaded();
            InkMeter.DisposeImages();
        };
    }

    internal BattleView? BattleScreen => BattleHost.Content as BattleView;

    private void DetachModel()
    {
        CancelPreparation();
        if (_model is not null)
        {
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
        model.PropertyChanged += OnModelPropertyChanged;
        ApplyDisplayMode(model.DisplayMode);
        SyncBattleContent();
    }

    private void OnModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.Battle))
            SyncBattleContent();
    }

    private void SyncBattleContent()
    {
        var battle = _model?.Battle;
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

    private async void OnStartLocal(object? sender, RoutedEventArgs e) => await StartLocalAsync();

    internal async Task StartLocalAsync()
    {
        if (_isClosed || BattleLoadingOverlay.IsVisible || DataContext is not MainViewModel { IsMainMenuVisible: true } model)
            return;

        if (_battleView is null)
        {
            using var request = new CancellationTokenSource();
            _preparation = request;
            BattleLoadingText.Text = "Подготовка боя…";
            BattleLoadingOverlay.IsVisible = true;
            MainMenu.IsEnabled = false;
            BattleLoadingOverlay.Focus();
            try
            {
                var token = request.Token;
                await Task.WhenAll(SakuraArena.PrepareAsync(token), Task.Run(() => InkMeter.Preload(token), token));
                if (token.IsCancellationRequested)
                    return;

                _battleView = new BattleView();
                _battleView.MenuRequested += OnBattleMenu;
            }
            catch (Exception error)
            {
                if (!request.IsCancellationRequested)
                {
                    System.Diagnostics.Trace.TraceError($"Battle preparation failed: {error}");
                    BattleLoadingText.Text = "Ошибка загрузки боя. Esc — в меню";
                }
                return;
            }
            finally
            {
                if (ReferenceEquals(_preparation, request))
                    _preparation = null;
            }
        }

        model.StartLocal();
        HidePreparation();
        Dispatcher.UIThread.Post(() => BattleScreen?.Focus(), DispatcherPriority.Loaded);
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
        BattleLoadingOverlay.IsVisible = false;
        MainMenu.IsEnabled = true;
        if (_model?.IsMainMenuVisible == true)
            MainMenu.FocusLocalMatch();
    }

    private void OnSettings(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel model) return;
        EnsureSettingsAssets();
        model.IsSettingsOpen = true;
        _settingsHighlight.FocusSilently(DisplaySelector);
    }

    private void OnCloseSettings(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel model) return;
        model.IsSettingsOpen = false;
        _settingsHighlight.Reset();
        if (model.IsBattleMenuOpen) _pauseHighlight.FocusSilently(ContinueBattle);
        else MainMenu.FocusSettings();
    }

    private void OnExit(object? sender, RoutedEventArgs e) => Close();

    private void OnBattleMenu(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel { HasBattle: true } model)
        {
            EnsurePauseAssets();
            _resumeFocus = FocusManager?.GetFocusedElement() as Control;
            model.IsBattleMenuOpen = true;
            _pauseHighlight.FocusSilently(ContinueBattle);
        }
    }

    private void OnResume(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel model)
        {
            model.IsBattleMenuOpen = false;
            _pauseHighlight.Reset();
            _confirmHighlight.Reset();
            if (model.Battle?.IsHandoff == true)
                BattleScreen?.FindControl<Button>("HandoffButton")?.Focus();
            else if (_resumeFocus is not { IsEffectivelyVisible: true, IsEffectivelyEnabled: true } target || !target.Focus())
                BattleScreen?.Focus();
            _resumeFocus = null;
        }
    }

    private void OnRestart(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel { Battle: { } battle }) return;
        Confirm(
            WashiUiAssets.TitleConfirmRestart,
            "Начать заново?",
            headingHeight: 42,
            WashiUiAssets.ActionRestart,
            "Начать заново",
            actionHeight: 29,
            () =>
            {
                battle.RestartMatchCommand.Execute().Subscribe(_ => { });
                _resumeFocus = null;
                OnResume(this, e);
            });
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
            MainMenu.FocusLocalMatch();
        }

        if (battle.IsMatchFinished) Return();
        else Confirm(
            WashiUiAssets.TitleConfirmMainMenu,
            "В главное меню?",
            headingHeight: 34,
            WashiUiAssets.ActionMainMenu,
            "Главное меню",
            actionHeight: 25,
            Return);
    }

    private void OnExitFromMatch(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel { Battle.IsMatchFinished: true }) Close();
        else Confirm(
            WashiUiAssets.TitleConfirmExit,
            "Выйти из игры?",
            headingHeight: 42,
            WashiUiAssets.ActionExit,
            "Выйти из игры",
            actionHeight: 29,
            Close);
    }

    private void Confirm(
        Bitmap headingImage,
        string headingName,
        double headingHeight,
        Bitmap actionImage,
        string actionName,
        double actionHeight,
        Action action)
    {
        EnsureConfirmAssets();
        _pendingNavigation = action;
        PauseItems.IsVisible = false;
        _pauseHighlight.Reset();
        ConfirmationHeading.Source = headingImage;
        ConfirmationHeading.GlyphHeight = headingHeight;
        AutomationProperties.SetName(ConfirmationHeading, headingName);
        AcceptNavigationLabel.Source = actionImage;
        AcceptNavigationLabel.GlyphHeight = actionHeight;
        AutomationProperties.SetName(AcceptNavigation, actionName);
        ConfirmNavigation.IsVisible = true;
        // Внутренний безопасный фокус остаётся на «Отмена», но без визуального выделения при открытии.
        _confirmHighlight.FocusSilently(CancelNavigation);
    }

    private void OnCancelNavigation(object? sender, RoutedEventArgs e)
    {
        _pendingNavigation = null;
        ConfirmNavigation.IsVisible = false;
        _confirmHighlight.Reset();
        PauseItems.IsVisible = true;
        _pauseHighlight.FocusSilently(ContinueBattle);
    }

    /// <summary>
    /// Тяжёлые растры диалогов загружаются при первом открытии экрана, а не при старте приложения.
    /// После загрузки ресурсы остаются в словаре на весь сеанс — повторного декодирования нет.
    /// </summary>
    private void EnsureSettingsAssets()
    {
        if (_settingsAssetsLoaded) return;
        Resources["OverlayBackdrop"] = WashiUiAssets.SumieBackdrop;
        Resources["SettingsSheet"] = WashiUiAssets.SettingsSheet;
        Resources["TitleSettings"] = WashiUiAssets.TitleSettings;
        Resources["ActionBack"] = WashiUiAssets.ActionBack;
        _settingsAssetsLoaded = true;
    }

    private void EnsurePauseAssets()
    {
        if (_pauseAssetsLoaded) return;
        Resources["PauseSheet"] = WashiUiAssets.PauseSheet;
        Resources["TitlePause"] = WashiUiAssets.TitlePause;
        Resources["TitleSettings"] = WashiUiAssets.TitleSettings;
        Resources["ActionContinue"] = WashiUiAssets.ActionContinue;
        Resources["ActionRestart"] = WashiUiAssets.ActionRestart;
        Resources["ActionMainMenu"] = WashiUiAssets.ActionMainMenu;
        Resources["ActionExit"] = WashiUiAssets.ActionExit;
        _pauseAssetsLoaded = true;
    }

    private void EnsureConfirmAssets()
    {
        if (_confirmAssetsLoaded) return;
        Resources["ConfirmSheet"] = WashiUiAssets.ConfirmSheet;
        Resources["ActionCancel"] = WashiUiAssets.ActionCancel;
        _confirmAssetsLoaded = true;
    }

    private void OnAcceptNavigation(object? sender, RoutedEventArgs e)
    {
        var action = _pendingNavigation;
        OnCancelNavigation(sender, e);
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
            OnCancelNavigation(this, e);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && DataContext is MainViewModel { IsSettingsOpen: true })
        {
            OnCloseSettings(this, e);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && DataContext is MainViewModel { IsBattleMenuOpen: true })
        {
            OnResume(this, e);
            e.Handled = true;
        }
        else if (_pendingNavigation is not null && e.Key is Key.Left or Key.Right)
        {
            var focused = FocusManager?.GetFocusedElement() as Button;
            var target = focused == CancelNavigation ? AcceptNavigation : CancelNavigation;
            _confirmHighlight.FocusFromKeyboard(target, NavigationMethod.Directional);
            e.Handled = true;
        }
        else if (DataContext is MainViewModel { IsSettingsOpen: true } && e.Key is Key.Up or Key.Down)
        {
            MoveFocus(_settingsControls, _settingsHighlight, e.Key == Key.Down ? 1 : -1);
            e.Handled = true;
        }
        else if (DataContext is MainViewModel { IsPauseVisible: true } && _pendingNavigation is null && e.Key is Key.Up or Key.Down)
        {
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
