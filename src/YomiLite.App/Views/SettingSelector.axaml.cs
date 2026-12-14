using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace YomiLite.App.Views;

public partial class SettingSelector : UserControl
{
    public static readonly StyledProperty<string> LabelProperty =
        AvaloniaProperty.Register<SettingSelector, string>(nameof(Label), "");
    public static readonly StyledProperty<string> ValueProperty =
        AvaloniaProperty.Register<SettingSelector, string>(nameof(Value), "");

    public SettingSelector() => InitializeComponent();

    public string Label
    {
        get => GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    public string Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public event Action<int>? StepRequested;

    /// <summary>
    /// Управляет локальным индикатором клавиатурного фокуса под названием параметра.
    /// Наведение мыши выделяет только конкретные стрелки и не затрагивает всю строку.
    /// </summary>
    internal void SetKeyboardFocused(bool active) =>
        KeyboardFocusMark.Classes.Set("kb-active", active);

    private void OnPrevious(object? sender, RoutedEventArgs e) => StepWithPointer(-1);
    private void OnNext(object? sender, RoutedEventArgs e) => StepWithPointer(1);

    private void StepWithPointer(int direction)
    {
        Focus(NavigationMethod.Pointer);
        StepRequested?.Invoke(direction);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!e.Handled && e.Key is Key.Left or Key.Right)
        {
            e.Handled = true;
            StepRequested?.Invoke(e.Key == Key.Left ? -1 : 1);
        }
    }
}
