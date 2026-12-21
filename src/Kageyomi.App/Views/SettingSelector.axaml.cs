using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Kageyomi.App.Audio;
using Kageyomi.App.Views.Ui;

namespace Kageyomi.App.Views;

public partial class SettingSelector : UserControl
{
    private readonly UiMotion.TransitionTokenSource _valueFlashTokens = new();
    public static readonly StyledProperty<string> LabelProperty =
        AvaloniaProperty.Register<SettingSelector, string>(nameof(Label), "");
    public static readonly StyledProperty<string> ValueProperty =
        AvaloniaProperty.Register<SettingSelector, string>(nameof(Value), "");
    public static readonly StyledProperty<bool> CompactProperty =
        AvaloniaProperty.Register<SettingSelector, bool>(nameof(Compact), false);
    public static readonly StyledProperty<double> ValueColumnWidthProperty =
        AvaloniaProperty.Register<SettingSelector, double>(nameof(ValueColumnWidth), 208.0);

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

    public bool Compact
    {
        get => GetValue(CompactProperty);
        set => SetValue(CompactProperty, value);
    }

    public double ValueColumnWidth
    {
        get => GetValue(ValueColumnWidthProperty);
        set => SetValue(ValueColumnWidthProperty, value);
    }

    public event Action<int>? StepRequested;

    /// <summary>
    /// Управляет локальным индикатором клавиатурного фокуса под названием параметра.
    /// Наведение мыши выделяет только конкретные стрелки и не затрагивает всю строку.
    /// </summary>
    internal void SetKeyboardFocused(bool active) =>
        KeyboardFocusMark.Classes.Set("kb-active", active);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == CompactProperty)
        {
            var compact = change.GetNewValue<bool>();
            Classes.Set("compact", compact);
            RootGrid.Margin = compact ? new Thickness(6, 0) : new Thickness(10, 0);
        }
        else if (change.Property == ValueColumnWidthProperty)
        {
            var width = Math.Max(140.0, change.GetNewValue<double>());
            ValueGrid.ColumnDefinitions[1].Width = new GridLength(width);
        }
        else if (change.Property == ValueProperty &&
                 this.IsAttachedToVisualTree() &&
                 !UiMotion.InstantMode &&
                 !string.Equals(change.GetOldValue<string>(), change.GetNewValue<string>(), StringComparison.Ordinal))
        {
            TriggerValueClarify();
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _valueFlashTokens.Cancel();
        if (ValueText is not null)
            ValueText.Opacity = 1.0;
        base.OnDetachedFromVisualTree(e);
    }

    private void TriggerValueClarify()
    {
        if (ValueText is null)
            return;

        var (generation, token) = _valueFlashTokens.Begin();
        ValueText.Opacity = 0.45;
        _ = RunValueClarifyAsync(generation, token);
    }

    private async System.Threading.Tasks.Task RunValueClarifyAsync(
        int generation,
        System.Threading.CancellationToken token)
    {
        try
        {
            await UiMotion.RunTimelineAsync(
                ValueText,
                TimeSpan.FromMilliseconds(120),
                UiMotion.EaseOut,
                progress =>
                {
                    if (_valueFlashTokens.IsCurrent(generation))
                        ValueText.Opacity = 0.45 + 0.55 * progress;
                },
                token);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (_valueFlashTokens.IsCurrent(generation))
                ValueText.Opacity = 1.0;
        }
    }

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
        if (e.Handled) return;

        if (e.Key is Key.Left or Key.Right)
        {
            UiAudio.Request(this, AudioUiCue.Adjust);
            e.Handled = true;
            StepRequested?.Invoke(e.Key == Key.Left ? -1 : 1);
        }
        else if (e.Key is Key.Enter or Key.Space)
        {
            UiAudio.Request(this, AudioUiCue.Adjust);
            e.Handled = true;
            StepRequested?.Invoke(1);
        }
    }
}
