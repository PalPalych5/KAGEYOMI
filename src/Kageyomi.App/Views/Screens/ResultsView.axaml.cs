using System;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Kageyomi.App.ViewModels;
using Kageyomi.App.Views.Ui;

namespace Kageyomi.App.Views.Screens;

/// <summary>
/// Экран результатов матча. Только поднимает намерения пользователя: решение о переходе
/// (реванш, повтор, главное меню) принимает оркестратор в MainWindow. Esc здесь не
/// перехватывается — глобальную обработку выполняет MainWindow.
/// </summary>
public partial class ResultsView : UserControl
{
    public ResultsView()
    {
        InitializeComponent();
        // Мазок только у главного действия «Реванш»: высота 46, пропорционально
        // надписи Caveat 27 с запасом по бокам и небольшим сдвигом вправо под хвост кисти.
        WashiStroke.AttachToButton(
            RematchButton,
            height: 46.0,
            widthFactor: 1.34,
            minHorizontalPadding: 38.0,
            maxHorizontalPadding: 88.0,
            rightShiftFraction: 0.035,
            verticalOffset: 3.0);
    }

    /// <summary>Пользователь выбрал реванш.</summary>
    public event EventHandler<RoutedEventArgs>? RematchRequested;

    /// <summary>Пользователь выбрал возврат в главное меню.</summary>
    public event EventHandler<RoutedEventArgs>? MainMenuRequested;

    /// <summary>Пользователь выбрал просмотр повтора (только при <see cref="ResultsViewModel.CanReplay"/>).</summary>
    public event EventHandler<RoutedEventArgs>? ReplayRequested;

    /// <summary>
    /// Переводит фокус на главное действие экрана. Реванш приоритетнее повтора;
    /// повтор получает фокус только как запасной вариант, если реванш недоступен для фокуса
    /// и повтор показан. Клавиатурный способ навигации включает видимое состояние фокуса.
    /// </summary>
    public void FocusInitial()
    {
        if (RematchButton.Focus(NavigationMethod.Tab))
            return;

        if (DataContext is ResultsViewModel { CanReplay: true } && ReplayButton.Focus(NavigationMethod.Tab))
            return;

        // Экран мог быть только что создан после завершения матча: если шаблон ещё
        // не применён, повторяем фокус после загрузки, не забирая его у пользователя.
        Dispatcher.UIThread.Post(() =>
        {
            if (RematchButton.Focus(NavigationMethod.Tab))
                return;
            if (DataContext is ResultsViewModel { CanReplay: true })
                ReplayButton.Focus(NavigationMethod.Tab);
        }, DispatcherPriority.Loaded);
    }

    private void OnRematch(object? sender, RoutedEventArgs e) =>
        RematchRequested?.Invoke(this, new RoutedEventArgs());

    private void OnMainMenu(object? sender, RoutedEventArgs e) =>
        MainMenuRequested?.Invoke(this, new RoutedEventArgs());

    private void OnReplay(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ResultsViewModel { CanReplay: true })
            ReplayRequested?.Invoke(this, new RoutedEventArgs());
    }
}
