using System;
using Avalonia;
using Avalonia.Controls;
using YomiLite.App.Views.MainMenu;

namespace YomiLite.App.Views.Ui;

/// <summary>
/// Присоединяемые свойства для пропорционального кистевого мазка под конкретной надписью
/// без изменения размеров самой интерактивной кнопки.
/// </summary>
public sealed class WashiStroke
{
    public const double DefaultWidthFactor = 1.46;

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
    /// Рассчитывает ширину мазка от фактической видимой ширины каллиграфической надписи.
    /// </summary>
    public static double ComputeWidth(double labelWidth, double factor = DefaultWidthFactor) =>
        Math.Round(Math.Max(0.0, labelWidth) * factor);

    /// <summary>
    /// Применяет пропорциональные размеры мазка к кнопке на основе её <see cref="InkLabel"/>.
    /// Параметр <paramref name="rightShiftFraction"/> компенсирует асимметрию правого хвоста
    /// исходного кистевого ресурса (плотный центр <c>hover_stroke.png</c> смещён влево к 45.5%).
    /// </summary>
    public static void ApplyToButton(
        Button button,
        InkLabel label,
        double height,
        double widthFactor = DefaultWidthFactor,
        double leftOverhangFraction = 0.0,
        double rightShiftFraction = 0.0,
        double verticalOffset = 0.0)
    {
        if (label.Source is null)
            return;

        var size = label.Source.Size;
        var labelWidth = label.GlyphHeight * (size.Width / size.Height);
        var strokeWidth = ComputeWidth(labelWidth, widthFactor);

        SetStrokeWidth(button, strokeWidth);
        SetStrokeHeight(button, height);

        if (leftOverhangFraction > 0.0)
        {
            var leftOffset = -Math.Round((strokeWidth - labelWidth) * leftOverhangFraction);
            SetStrokeMargin(button, new Thickness(leftOffset, verticalOffset, 0, -verticalOffset));
        }
        else if (rightShiftFraction != 0.0 || verticalOffset != 0.0)
        {
            var shift = Math.Round(strokeWidth * rightShiftFraction);
            SetStrokeMargin(button, new Thickness(shift, verticalOffset, -shift, -verticalOffset));
        }
    }
}
