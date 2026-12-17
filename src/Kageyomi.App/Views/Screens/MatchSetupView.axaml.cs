using System;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Kageyomi.App.ViewModels;
using Kageyomi.App.Views.Ui;

namespace Kageyomi.App.Views.Screens;

public partial class MatchSetupView : UserControl
{
    public MatchSetupView()
    {
        InitializeComponent();
        WashiStroke.AttachToButton(
            StartMatchButton,
            height: 62.0,
            widthFactor: 1.5,
            minHorizontalPadding: 64.0,
            maxHorizontalPadding: 150.0,
            rightShiftFraction: 0.045,
            verticalOffset: 4.0);
    }

    public event EventHandler<RoutedEventArgs>? StartRequested;
    public event EventHandler<RoutedEventArgs>? BackRequested;

    public void FocusInitial()
    {
        if (PlayerOneInput.Focus(NavigationMethod.Tab))
        {
            PlayerOneInput.SelectAll();
            return;
        }

        // Поле ввода появляется в дереве после первой компоновки ContentControl:
        // повторяем попытку на Loaded, чтобы Tab/Enter работали сразу после открытия.
        Dispatcher.UIThread.Post(() =>
        {
            if (PlayerOneInput.Focus(NavigationMethod.Tab))
                PlayerOneInput.SelectAll();
        }, DispatcherPriority.Loaded);
    }

    private void OnStart(object? sender, RoutedEventArgs e) => RequestStart();

    private void RequestStart()
    {
        if (DataContext is MatchSetupViewModel { CanStart: true })
            StartRequested?.Invoke(this, new RoutedEventArgs());
    }

    private void OnBack(object? sender, RoutedEventArgs e) =>
        BackRequested?.Invoke(this, new RoutedEventArgs());

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (!e.Handled && e.Key == Key.Escape)
        {
            e.Handled = true;
            BackRequested?.Invoke(this, new RoutedEventArgs());
            return;
        }

        if (!e.Handled && e.Key == Key.Enter &&
            DataContext is MatchSetupViewModel { CanStart: true })
        {
            e.Handled = true;
            RequestStart();
            return;
        }

        base.OnKeyDown(e);
    }
}
