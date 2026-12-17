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
    // Сдержанный кистевой мазок главного действия: высота 46, чуть шире подписи,
    // с небольшим смещением вправо и вниз, чтобы мазок не выглядел «кнопкой-плашкой».
    public const double PrimaryStrokeHeight = 46.0;
    public const double PrimaryStrokeWidthFactor = 1.34;
    public const double PrimaryStrokeMinHorizontalPadding = 38.0;
    public const double PrimaryStrokeMaxHorizontalPadding = 88.0;
    public const double PrimaryStrokeRightShiftFraction = 0.035;
    public const double PrimaryStrokeVerticalOffset = 3.0;

    public MatchSetupView()
    {
        InitializeComponent();
        WashiStroke.AttachToButton(
            StartMatchButton,
            height: PrimaryStrokeHeight,
            widthFactor: PrimaryStrokeWidthFactor,
            minHorizontalPadding: PrimaryStrokeMinHorizontalPadding,
            maxHorizontalPadding: PrimaryStrokeMaxHorizontalPadding,
            rightShiftFraction: PrimaryStrokeRightShiftFraction,
            verticalOffset: PrimaryStrokeVerticalOffset);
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
