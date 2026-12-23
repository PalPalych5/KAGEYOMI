using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;
using Kageyomi.App.Models;

namespace Kageyomi.App.Views;

public partial class FighterHud : UserControl
{
    public static readonly StyledProperty<FighterHudDisplay?> ForecastHudProperty =
        AvaloniaProperty.Register<FighterHud, FighterHudDisplay?>(nameof(ForecastHud));

    public FighterHudDisplay? ForecastHud
    {
        get => GetValue(ForecastHudProperty);
        set => SetValue(ForecastHudProperty, value);
    }

    private static readonly IBrush BlueForecastBrush = new SolidColorBrush(Color.Parse("#225E80"));
    private static readonly IBrush RedForecastBrush = new SolidColorBrush(Color.Parse("#9A2E20"));
    private static readonly IBrush HpActualBrush = new SolidColorBrush(Color.Parse("#18120E"));
    private static readonly IBrush StatActualBrush = new SolidColorBrush(Color.Parse("#221914"));

    private bool _subscribed;
    private double _phase;

    public FighterHud()
    {
        InitializeComponent();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        UpdateSubscription();
        ApplyDisplayedValues();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Unsubscribe();
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ForecastHudProperty || change.Property == DataContextProperty)
        {
            UpdateSubscription();
            ApplyDisplayedValues();
        }
    }

    private bool HasAnyResourceChange()
    {
        if (DataContext is not FighterHudDisplay actual || ForecastHud is not { } pred)
            return false;

        return pred.Health != actual.Health
            || pred.BurstPercent != actual.BurstPercent
            || pred.SuperPercent != actual.SuperPercent
            || pred.FreeCancels != actual.FreeCancels
            || pred.AirOptions != actual.AirOptions;
    }

    private void UpdateSubscription()
    {
        bool shouldRun = this.IsAttachedToVisualTree() && HasAnyResourceChange();
        if (shouldRun && !_subscribed)
        {
            _subscribed = true;
            _phase = ForecastPulse.Phase;
            ForecastPulse.Subscribe(OnPulse);
        }
        else if (!shouldRun && _subscribed)
        {
            Unsubscribe();
        }
    }

    private void Unsubscribe()
    {
        if (!_subscribed) return;
        _subscribed = false;
        _phase = 0.0;
        ForecastPulse.Unsubscribe(OnPulse);
    }

    private void OnPulse(double phase)
    {
        _phase = phase;
        ApplyDisplayedValues();
    }

    private void ApplyDisplayedValues()
    {
        if (DataContext is not FighterHudDisplay actual)
            return;

        var pred = ForecastHud;
        bool isRed = Classes.Contains("player-two");
        var forecastBrush = isRed ? RedForecastBrush : BlueForecastBrush;
        var hpActualBrush = HpActualBrush;
        var statActualBrush = StatActualBrush;
        bool showForecast = pred is not null && _phase >= 0.5;
        // Единая с InkMeter огибающая прозрачности: мягкое дыхание вокруг момента переключения (phase = 0.5).
        double waveOpacity = Math.Clamp(0.55 + 0.45 * Math.Abs(_phase * 2.0 - 1.0), 0.55, 1.0);

        // Здоровье
        bool hpChanged = pred is not null && pred.Health != actual.Health;
        if (hpChanged && showForecast)
        {
            FighterHpText.Text = $"{pred!.Health}/{actual.MaxHealth}";
            FighterHpText.FontStyle = FontStyle.Italic;
            FighterHpText.Foreground = forecastBrush;
            FighterHpText.Opacity = Math.Min(0.88, waveOpacity);
        }
        else
        {
            FighterHpText.Text = actual.HealthText;
            FighterHpText.FontStyle = FontStyle.Normal;
            FighterHpText.Foreground = hpActualBrush;
            FighterHpText.Opacity = hpChanged ? waveOpacity : 1.0;
        }

        // Всплеск
        bool burstChanged = pred is not null && pred.BurstPercent != actual.BurstPercent;
        ApplyStatLabel(BurstLabel1, burstChanged, showForecast,
            $"Всплеск {actual.BurstPercent}%", $"Всплеск {pred?.BurstPercent ?? actual.BurstPercent}%",
            statActualBrush, forecastBrush, waveOpacity);
        ApplyStatLabel(BurstLabel2, burstChanged, showForecast,
            $"Всплеск {actual.BurstPercent}%", $"Всплеск {pred?.BurstPercent ?? actual.BurstPercent}%",
            statActualBrush, forecastBrush, waveOpacity);

        // Супер
        bool superChanged = pred is not null && pred.SuperPercent != actual.SuperPercent;
        ApplyStatLabel(SuperLabel1, superChanged, showForecast,
            $"Супер {actual.SuperPercent}%", $"Супер {pred?.SuperPercent ?? actual.SuperPercent}%",
            statActualBrush, forecastBrush, waveOpacity);
        ApplyStatLabel(SuperLabel2, superChanged, showForecast,
            $"Супер {actual.SuperPercent}%", $"Супер {pred?.SuperPercent ?? actual.SuperPercent}%",
            statActualBrush, forecastBrush, waveOpacity);

        // Отмена и Воздух (пиктограммы анимируются в InkMeter; подпись даёт нецветовой признак курсива)
        bool cancelChanged = pred is not null && pred.FreeCancels != actual.FreeCancels;
        ApplyStatCue(CancelLabel1, cancelChanged, showForecast, statActualBrush, forecastBrush, waveOpacity);
        ApplyStatCue(CancelLabel2, cancelChanged, showForecast, statActualBrush, forecastBrush, waveOpacity);

        bool airChanged = pred is not null && pred.AirOptions != actual.AirOptions;
        ApplyStatCue(AirLabel1, airChanged, showForecast, statActualBrush, forecastBrush, waveOpacity);
        ApplyStatCue(AirLabel2, airChanged, showForecast, statActualBrush, forecastBrush, waveOpacity);
    }

    private static void ApplyStatLabel(
        TextBlock? block,
        bool changed,
        bool showForecast,
        string actualText,
        string forecastText,
        IBrush actualBrush,
        IBrush forecastBrush,
        double waveOpacity)
    {
        if (block is null) return;
        if (changed && showForecast)
        {
            block.Text = forecastText;
            block.FontStyle = FontStyle.Italic;
            block.Foreground = forecastBrush;
            block.Opacity = Math.Min(0.88, waveOpacity);
        }
        else
        {
            block.Text = actualText;
            block.FontStyle = FontStyle.Normal;
            block.Foreground = actualBrush;
            block.Opacity = changed ? waveOpacity : 1.0;
        }
    }

    private static void ApplyStatCue(
        TextBlock? block,
        bool changed,
        bool showForecast,
        IBrush actualBrush,
        IBrush forecastBrush,
        double waveOpacity)
    {
        if (block is null) return;
        if (changed && showForecast)
        {
            block.FontStyle = FontStyle.Italic;
            block.Foreground = forecastBrush;
            block.Opacity = Math.Min(0.88, waveOpacity);
        }
        else
        {
            block.FontStyle = FontStyle.Normal;
            block.Foreground = actualBrush;
            block.Opacity = changed ? waveOpacity : 1.0;
        }
    }
}
