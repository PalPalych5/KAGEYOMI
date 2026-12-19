using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Kageyomi.App.ViewModels;

namespace Kageyomi.App.Views.Screens;

/// <summary>
/// Экран результатов матча: светлый пейзаж во весь экран и сцена 1920×1080 с бойцами,
/// исходом, здоровьем, статистикой и двумя действиями в нижних углах. Только поднимает
/// намерения пользователя: решение о переходе (реванш, повтор, главное меню) принимает
/// оркестратор в MainWindow. Esc здесь не перехватывается — его обрабатывает MainWindow.
/// </summary>
public partial class ResultsView : UserControl
{
    private const double WinnerReasonTop = 394.0;
    private const double DrawReasonTop = 324.0;
    private const double BaseReasonFontSize = 24.0;
    private const double BaseStatLabelFontSize = 20.0;
    private const double BaseStatValueFontSize = 30.0;
    private const double MinReasonRenderedSize = 12.5;
    private const double MinStatLabelRenderedSize = 12.0;
    private const double MinStatValueRenderedSize = 14.0;

    public ResultsView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => PositionReason();
        SizeChanged += (_, args) => ApplyResponsiveTypography(args.NewSize);
        ApplyResponsiveTypography(new Size(1920, 1080));
    }

    /// <summary>
    /// Сцена 1920×1080 масштабируется через Viewbox; на 800×600 мелкие подписи иначе
    /// сжимаются ниже читаемого размера. Увеличиваем только служебные размеры в
    /// виртуальных координатах, сохраняя композицию и крупную каллиграфию.
    /// </summary>
    private void ApplyResponsiveTypography(Size viewport)
    {
        var scale = Math.Min(viewport.Width / 1920.0, viewport.Height / 1080.0);
        if (double.IsNaN(scale) || scale <= 0)
            scale = 1.0;

        Resources["ResultsReasonFontSize"] = Math.Max(BaseReasonFontSize, MinReasonRenderedSize / scale);
        Resources["ResultsStatLabelFontSize"] = Math.Max(BaseStatLabelFontSize, MinStatLabelRenderedSize / scale);
        Resources["ResultsStatValueFontSize"] = Math.Max(BaseStatValueFontSize, MinStatValueRenderedSize / scale);
    }

    /// <summary>
    /// При победе причина стоит под именем победителя. При ничьей имени нет —
    /// причина поднимается сразу под заголовок «Ничья», остальные элементы не двигаются.
    /// </summary>
    private void PositionReason()
    {
        if (ReasonText is null)
            return;

        Canvas.SetTop(
            ReasonText,
            DataContext is ResultsViewModel { IsDraw: true } ? DrawReasonTop : WinnerReasonTop);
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
        // Начальный фокус достаётся «Реваншу» без эффекта :focus-visible: экран
        // открывается в спокойном состоянии концепта, как и подготовка боя. Как
        // только пользователь переходит клавиатурой (Tab), кистевой фокус виден.
        if (RematchButton.Focus(NavigationMethod.Unspecified))
            return;

        if (DataContext is ResultsViewModel { CanReplay: true } && ReplayButton.Focus(NavigationMethod.Unspecified))
            return;

        // Экран мог быть только что создан после завершения матча: если шаблон ещё
        // не применён, повторяем фокус после загрузки, не забирая его у пользователя.
        Dispatcher.UIThread.Post(() =>
        {
            if (RematchButton.Focus(NavigationMethod.Unspecified))
                return;
            if (DataContext is ResultsViewModel { CanReplay: true })
                ReplayButton.Focus(NavigationMethod.Unspecified);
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
