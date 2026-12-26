using System;
using Avalonia;
using Avalonia.Controls;

namespace Kageyomi.App.Views.Ui;

/// <summary>
/// Присоединяемые свойства для пропорционального кистевого мазка под конкретной текстовой надписью
/// без изменения размеров самой интерактивной кнопки и без покадрового пересчёта.
/// </summary>
public sealed class WashiStroke
{
    public const double DefaultWidthFactor = 1.46;
    public const double DefaultVerticalOffsetFraction = 0.065;

    public static readonly AttachedProperty<double> StrokeWidthProperty =
        AvaloniaProperty.RegisterAttached<WashiStroke, Control, double>("StrokeWidth", double.NaN);

    public static readonly AttachedProperty<double> StrokeHeightProperty =
        AvaloniaProperty.RegisterAttached<WashiStroke, Control, double>("StrokeHeight", 44.0);

    public static readonly AttachedProperty<Thickness> StrokeMarginProperty =
        AvaloniaProperty.RegisterAttached<WashiStroke, Control, Thickness>("StrokeMargin", default);

    public static double GetStrokeWidth(Control element) => element.GetValue(StrokeWidthProperty);
    public static void SetStrokeWidth(Control element, double value) => element.SetValue(StrokeWidthProperty, value);

    public static double GetStrokeHeight(Control element) => element.GetValue(StrokeHeightProperty);
    public static void SetStrokeHeight(Control element, double value) => element.SetValue(StrokeHeightProperty, value);

    public static Thickness GetStrokeMargin(Control element) => element.GetValue(StrokeMarginProperty);
    public static void SetStrokeMargin(Control element, Thickness value) => element.SetValue(StrokeMarginProperty, value);

    /// <summary>
    /// Рассчитывает ширину мазка от фактической ширины текстовой надписи.
    /// </summary>
    public static double ComputeWidth(
        double labelWidth,
        double factor = DefaultWidthFactor,
        double minHorizontalPadding = 0.0,
        double maxHorizontalPadding = double.PositiveInfinity)
    {
        var width = Math.Max(0.0, labelWidth);
        var extra = Math.Clamp(width * Math.Max(0.0, factor - 1.0), minHorizontalPadding, maxHorizontalPadding);
        return Math.Round(width + extra);
    }

    /// <summary>
    /// Привязывает пропорциональные размеры мазка к текстовой надписи кнопки.
    /// Пересчёт выполняется только при изменении текста/размера надписи, а не на каждом кадре.
    /// </summary>
    public static void AttachToButton(
        Button button,
        double height,
        double widthFactor = DefaultWidthFactor,
        double minHorizontalPadding = 0.0,
        double maxHorizontalPadding = double.PositiveInfinity,
        double leftOverhangFraction = 0.0,
        double rightShiftFraction = 0.0,
        double? verticalOffset = null)
    {
        if (button.Content is not TextBlock label)
            return;

        var resolvedVerticalOffset = verticalOffset ?? Math.Round(height * DefaultVerticalOffsetFraction);
        double lastWidth = -1.0;

        void Apply(double labelWidth)
        {
            if (labelWidth <= 0.0 || Math.Abs(labelWidth - lastWidth) < 0.5)
                return;

            lastWidth = labelWidth;
            var strokeWidth = ComputeWidth(labelWidth, widthFactor, minHorizontalPadding, maxHorizontalPadding);
            SetStrokeWidth(button, strokeWidth);
            SetStrokeHeight(button, height);

            if (leftOverhangFraction > 0.0)
            {
                var leftOffset = -Math.Round((strokeWidth - labelWidth) * leftOverhangFraction);
                SetStrokeMargin(button, new Thickness(leftOffset, resolvedVerticalOffset, 0, -resolvedVerticalOffset));
            }
            else if (rightShiftFraction != 0.0 || resolvedVerticalOffset != 0.0)
            {
                var shift = Math.Round(strokeWidth * rightShiftFraction);
                SetStrokeMargin(button, new Thickness(shift, resolvedVerticalOffset, -shift, -resolvedVerticalOffset));
            }
            else
            {
                SetStrokeMargin(button, default);
            }
        }

        // Обновляем ширину мазка при изменении размера/текста и после прикрепления к дереву (когда стили применены).
        void MeasureAndApply()
        {
            label.Measure(Size.Infinity);
            Apply(label.DesiredSize.Width);
        }

        MeasureAndApply();
        IDisposable? textSub = label.GetObservable(TextBlock.TextProperty).Subscribe(new ActionObserver<string?>(_ => MeasureAndApply()));
        void OnAttached(object? _, VisualTreeAttachmentEventArgs __)
        {
            textSub ??= label.GetObservable(TextBlock.TextProperty).Subscribe(new ActionObserver<string?>(_ => MeasureAndApply()));
            MeasureAndApply();
        }
        void OnSizeChanged(object? _, SizeChangedEventArgs e) => Apply(e.NewSize.Width);
        void OnDetached(object? _, VisualTreeAttachmentEventArgs __)
        {
            textSub?.Dispose();
            textSub = null;
        }
        label.AttachedToVisualTree += OnAttached;
        label.DetachedFromVisualTree += OnDetached;
        label.SizeChanged += OnSizeChanged;
    }

    private sealed class ActionObserver<T>(Action<T> onNext) : IObserver<T>
    {
        public void OnCompleted() { }
        public void OnError(Exception error) { }
        public void OnNext(T value) => onNext(value);
    }
}
