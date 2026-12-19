using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;

namespace Kageyomi.App.Views;

/// <summary>
/// Переиспользуемый ползунок громкости в художественном стиле KAGEYOMI
/// (тушевая линия, фактурное заполнение и лаконичный маркер-ромб).
/// </summary>
public partial class VolumeSlider : UserControl
{
    public const int MinValue = 0;
    public const int MaxValue = 100;
    public const int DefaultKeyboardStep = 5;
    public const int FineKeyboardStep = 1;
    public const int LargeKeyboardStep = 10;
    private const double ThumbSize = 12.0;

    public static readonly StyledProperty<string> LabelProperty =
        AvaloniaProperty.Register<VolumeSlider, string>(nameof(Label), string.Empty);

    public static readonly StyledProperty<int> ValueProperty =
        AvaloniaProperty.Register<VolumeSlider, int>(
            nameof(Value),
            defaultValue: MaxValue,
            defaultBindingMode: BindingMode.TwoWay,
            coerce: (_, raw) => Math.Clamp(raw, MinValue, MaxValue));

    public static readonly DirectProperty<VolumeSlider, string> ValueTextProperty =
        AvaloniaProperty.RegisterDirect<VolumeSlider, string>(
            nameof(ValueText),
            o => o.ValueText);

    public static readonly StyledProperty<bool> CompactProperty =
        AvaloniaProperty.Register<VolumeSlider, bool>(nameof(Compact), false);

    public static readonly StyledProperty<double> TrackWidthProperty =
        AvaloniaProperty.Register<VolumeSlider, double>(nameof(TrackWidth), 156.0);

    private bool _isDragging;

    public VolumeSlider()
    {
        InitializeComponent();

        TrackHitArea.PointerEntered += (_, _) => TrackHitArea.Classes.Set("hover", true);
        TrackHitArea.PointerExited += (_, _) =>
        {
            if (!_isDragging)
                TrackHitArea.Classes.Set("hover", false);
        };
        TrackHitArea.PointerPressed += OnTrackPointerPressed;
        TrackHitArea.PointerMoved += OnTrackPointerMoved;
        TrackHitArea.PointerReleased += OnTrackPointerReleased;
        TrackHitArea.PointerCaptureLost += OnTrackPointerCaptureLost;
        TrackSurface.SizeChanged += (_, _) => UpdateVisuals();

        UpdateVisuals();
    }

    public string Label
    {
        get => GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    public int Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, Math.Clamp(value, MinValue, MaxValue));
    }

    public string ValueText => $"{Value}%";

    public bool Compact
    {
        get => GetValue(CompactProperty);
        set => SetValue(CompactProperty, value);
    }

    public double TrackWidth
    {
        get => GetValue(TrackWidthProperty);
        set => SetValue(TrackWidthProperty, value);
    }

    /// <summary>Вызывается по окончании перетаскивания или клика по дорожке.</summary>
    public event Action? DragCompleted;

    /// <summary>
    /// Управляет локальным индикатором клавиатурного фокуса под названием параметра
    /// и акцентированием дорожки.
    /// </summary>
    internal void SetKeyboardFocused(bool active)
    {
        KeyboardFocusMark.Classes.Set("kb-active", active);
        TrackHitArea.Classes.Set("kb-active", active);
    }

    /// <summary>Устанавливает псевдосостояния наведения/перетаскивания для диагностики.</summary>
    internal void SetInteractivePreviewState(bool hover, bool dragging)
    {
        TrackHitArea.Classes.Set("hover", hover);
        TrackHitArea.Classes.Set("dragging", dragging);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ValueProperty)
        {
            RaisePropertyChanged(ValueTextProperty, $"{change.GetOldValue<int>()}%", ValueText);
            UpdateVisuals();
        }
        else if (change.Property == CompactProperty)
        {
            var compact = change.GetNewValue<bool>();
            Classes.Set("compact", compact);
            ValueTextBlock.Width = compact ? 58 : 68;
            RootGrid.Margin = compact ? new Thickness(6, 0) : new Thickness(10, 0);
        }
        else if (change.Property == TrackWidthProperty)
        {
            TrackHitArea.Width = Math.Max(72, change.GetNewValue<double>());
            UpdateVisuals();
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled) return;

        var step = e.KeyModifiers.HasFlag(KeyModifiers.Shift)
            ? FineKeyboardStep
            : DefaultKeyboardStep;

        int? next = e.Key switch
        {
            Key.Left => Value - step,
            Key.Right => Value + step,
            Key.PageDown => Value - LargeKeyboardStep,
            Key.PageUp => Value + LargeKeyboardStep,
            Key.Home => MinValue,
            Key.End => MaxValue,
            _ => null
        };

        if (next is null) return;

        e.Handled = true;
        Value = next.Value;
        DragCompleted?.Invoke();
    }

    private void OnTrackPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!IsEffectivelyEnabled || !e.GetCurrentPoint(TrackHitArea).Properties.IsLeftButtonPressed)
            return;

        Focus(NavigationMethod.Pointer);
        _isDragging = true;
        TrackHitArea.Classes.Set("dragging", true);
        e.Pointer.Capture(TrackHitArea);
        UpdateValueFromPointer(e.GetPosition(TrackSurface).X);
        e.Handled = true;
    }

    private void OnTrackPointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_isDragging) return;
        UpdateValueFromPointer(e.GetPosition(TrackSurface).X);
        e.Handled = true;
    }

    private void OnTrackPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_isDragging) return;
        UpdateValueFromPointer(e.GetPosition(TrackSurface).X);
        FinishDrag(e.Pointer);
        e.Handled = true;
    }

    private void OnTrackPointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        if (!_isDragging) return;
        FinishDrag(pointer: null);
    }

    private void FinishDrag(IPointer? pointer)
    {
        _isDragging = false;
        TrackHitArea.Classes.Set("dragging", false);
        TrackHitArea.Classes.Set("hover", TrackHitArea.IsPointerOver);
        if (pointer is not null && ReferenceEquals(pointer.Captured, TrackHitArea))
            pointer.Capture(null);
        DragCompleted?.Invoke();
    }

    private void UpdateValueFromPointer(double pointerX)
    {
        var width = TrackSurface.Bounds.Width;
        if (width <= 0)
            width = TrackHitArea.Width;

        var usableWidth = Math.Max(1.0, width - ThumbSize);
        var ratio = Math.Clamp((pointerX - ThumbSize / 2.0) / usableWidth, 0.0, 1.0);
        Value = (int)Math.Round(ratio * (MaxValue - MinValue) + MinValue, MidpointRounding.AwayFromZero);
    }

    private void UpdateVisuals()
    {
        var ratio = Math.Clamp((Value - MinValue) / (double)(MaxValue - MinValue), 0.0, 1.0);
        var width = TrackSurface.Bounds.Width > 0 ? TrackSurface.Bounds.Width : TrackHitArea.Width;
        var usableWidth = Math.Max(0.0, width - ThumbSize);
        var thumbOffset = ratio * usableWidth;

        TrackFill.Width = ratio <= 0.0 ? 0.0 : thumbOffset + ThumbSize / 2.0;

        if (TrackThumb.RenderTransform is TransformGroup group &&
            group.Children.Count > 1 &&
            group.Children[1] is TranslateTransform translate)
        {
            translate.X = thumbOffset;
        }

        TrackHitArea.Classes.Set("muted", Value == MinValue);
    }
}
