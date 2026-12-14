using System;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using YomiLite.App.ViewModels;

namespace YomiLite.App.Views;

public partial class MainWindow : Window
{
    private static readonly DisplayMode[] DisplayModes = [DisplayMode.Fullscreen, DisplayMode.Maximized, DisplayMode.Windowed];
    private Action? _pendingNavigation;
    private Control? _resumeFocus;

    public MainWindow()
    {
        InitializeComponent();
        DisplaySelector.StepRequested += ChangeDisplayMode;
        ArenaGridSelector.StepRequested += _ =>
        {
            if (DataContext is MainViewModel model) model.ShowArenaGrid = !model.ShowArenaGrid;
        };
        ActionNamesSelector.StepRequested += _ =>
        {
            if (DataContext is MainViewModel model) model.ShowActionNames = !model.ShowActionNames;
        };
        DataContextChanged += (_, _) =>
        {
            if (DataContext is MainViewModel model)
                ApplyDisplayMode(model.DisplayMode);
        };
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
                BattleScreen.Focus();
            else
                MainMenu.FocusLocalMatch();
        };
        Closed += (_, _) => MainMenu.SceneControl.DisposeResources();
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

    private void OnStartLocal(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel model)
        {
            model.StartLocal();
            BattleScreen.Focus();
        }
    }

    private void OnSettings(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel model) return;
        model.IsSettingsOpen = true;
        DisplaySelector.Focus(NavigationMethod.Tab);
    }

    private void OnCloseSettings(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel model) return;
        model.IsSettingsOpen = false;
        if (model.IsBattleMenuOpen) ContinueBattle.Focus();
        else MainMenu.FocusSettings();
    }

    private void OnExit(object? sender, RoutedEventArgs e) => Close();

    private void OnBattleMenu(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel { HasBattle: true } model)
        {
            _resumeFocus = FocusManager?.GetFocusedElement() as Control;
            model.IsBattleMenuOpen = true;
            ContinueBattle.Focus();
        }
    }

    private void OnResume(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel model)
        {
            model.IsBattleMenuOpen = false;
            if (model.Battle?.IsHandoff == true)
                BattleScreen.FindControl<Button>("HandoffButton")?.Focus();
            else if (_resumeFocus is not { IsEffectivelyVisible: true, IsEffectivelyEnabled: true } target || !target.Focus())
                BattleScreen.Focus();
            _resumeFocus = null;
        }
    }

    private void OnRestart(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel { Battle: { } battle }) return;
        Confirm("Начать заново?", "Начать заново", () =>
        {
            battle.ResetDemoCommand.Execute().Subscribe(_ => { });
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
            MainMenu.FocusLocalMatch();
        }

        if (battle.IsConfirmed) Return();
        else Confirm("В главное меню?", "Главное меню", Return);
    }

    private void OnExitFromMatch(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel { Battle.IsConfirmed: true }) Close();
        else Confirm("Выйти из игры?", "Выйти из игры", Close);
    }

    private void Confirm(string heading, string label, Action action)
    {
        _pendingNavigation = action;
        PauseItems.IsVisible = false;
        ConfirmationHeading.Text = heading;
        AcceptNavigation.Content = label;
        ConfirmNavigation.IsVisible = true;
        CancelNavigation.Focus(NavigationMethod.Tab);
    }

    private void OnCancelNavigation(object? sender, RoutedEventArgs e)
    {
        _pendingNavigation = null;
        ConfirmNavigation.IsVisible = false;
        PauseItems.IsVisible = true;
        ContinueBattle.Focus();
    }

    private void OnAcceptNavigation(object? sender, RoutedEventArgs e)
    {
        var action = _pendingNavigation;
        OnCancelNavigation(sender, e);
        action?.Invoke();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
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

        base.OnKeyDown(e);
    }
}
