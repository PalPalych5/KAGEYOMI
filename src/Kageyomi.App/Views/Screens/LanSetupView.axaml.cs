using System;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Kageyomi.App.ViewModels;
using Kageyomi.App.Views.Ui;

namespace Kageyomi.App.Views.Screens;

/// <summary>
/// Единый экран LAN-матча для режимов Host и Join. Сетевой протокол (Issue #35)
/// не реализован: экран только проверяет ввод, показывает адреса и сообщает о зависимости.
/// Запуск оставляем как явный seam: событие <see cref="StartRequested"/> поднимается
/// только после успешного <see cref="LanSetupViewModel.TryStart"/>.
/// </summary>
public partial class LanSetupView : UserControl
{
    public LanSetupView()
    {
        InitializeComponent();

        // Пропорции мазка под основной кнопкой: высота 46 и компенсация правого хвоста кисти.
        WashiStroke.AttachToButton(
            StartLanButton,
            height: 46.0,
            widthFactor: 1.34,
            minHorizontalPadding: 38.0,
            maxHorizontalPadding: 88.0,
            rightShiftFraction: 0.035,
            verticalOffset: 3.0);
    }

    /// <summary>Запрос возврата: кнопка «Назад» или необработанный Esc.</summary>
    public event EventHandler<RoutedEventArgs>? BackRequested;

    /// <summary>
    /// Запуск подготовки матча. Поднимается только после успешного TryStart:
    /// при недоступном сетевом модуле и при ошибках валидации события нет.
    /// </summary>
    public event EventHandler<RoutedEventArgs>? StartRequested;

    /// <summary>Переводит фокус на поле имени и выделяет текущее значение.</summary>
    public void FocusInitial()
    {
        if (PlayerNameBox.Focus(NavigationMethod.Tab))
        {
            PlayerNameBox.SelectAll();
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (PlayerNameBox.Focus(NavigationMethod.Tab))
                PlayerNameBox.SelectAll();
        }, DispatcherPriority.Loaded);
    }

    private void OnStartClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not LanSetupViewModel model || !model.TryStart())
            return;

        // Готовые параметры доступны в LanSetupViewModel.PreparedSettings.
        StartRequested?.Invoke(this, new RoutedEventArgs());
    }

    private void OnBackClick(object? sender, RoutedEventArgs e) =>
        BackRequested?.Invoke(this, new RoutedEventArgs());

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (!e.Handled && e.Key == Key.Escape)
        {
            e.Handled = true;
            BackRequested?.Invoke(this, new RoutedEventArgs());
            return;
        }

        base.OnKeyDown(e);
    }
}
