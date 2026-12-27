using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Kageyomi.App.Views.Ui;

namespace Kageyomi.App.Views;

public enum InkGauge { Health, Burst, Super, Cancel, Air }

public enum InkStyleSet { Ink, Watercolor }

public sealed class InkMeter : ProgressBar
{
    public const double CancelLimit = Core.SimulationConstants.DefaultMaxFreeCancelCharges;
    public const double AirLimit = Core.SimulationConstants.DefaultMaxAirOptions;

    private const double HealthFillStart = 0.0211;
    private const double HealthFillEnd = 0.9922;

    public static readonly StyledProperty<InkGauge> GaugeProperty =
        AvaloniaProperty.Register<InkMeter, InkGauge>(nameof(Gauge));
    public static readonly StyledProperty<bool> RedProperty =
        AvaloniaProperty.Register<InkMeter, bool>(nameof(Red));
    public static readonly StyledProperty<InkStyleSet> StyleSetProperty =
        AvaloniaProperty.Register<InkMeter, InkStyleSet>(nameof(StyleSet), InkStyleSet.Ink);

    // Растры HUD декодируются один раз. Словарь заполняется фоновой предзагрузкой при входе в бой,
    // чтобы первый кадр боя с текущим оформлением не декодировал PNG.
    private static readonly Dictionary<string, Bitmap> Images = [];
    private static readonly Lock ImagesLock = new();

    // Растры, которые HUD реально запрашивает в текущих ветках Render (оба цвета и все индикаторы).
    private static readonly string[] HudImageNames =
    [
        "hb_empty", "hb_blue", "hb_red", "hb_outline",
        "super_matte_empty", "super_matte_blue", "super_matte_red",
        "cancel_ink_blue", "cancel_ink_red", "cancel_ink_empty",
        "air_ink_blue", "air_ink_red", "air_ink_empty",
    ];

    public static readonly StyledProperty<Kageyomi.App.Models.FighterHudDisplay?> ForecastHudProperty =
        AvaloniaProperty.Register<InkMeter, Kageyomi.App.Models.FighterHudDisplay?>(nameof(ForecastHud));

    public Kageyomi.App.Models.FighterHudDisplay? ForecastHud
    {
        get => GetValue(ForecastHudProperty);
        set => SetValue(ForecastHudProperty, value);
    }

    private double? ForecastValue => ForecastHud is { } hud ? Gauge switch
    {
        InkGauge.Health => hud.Health,
        InkGauge.Burst => hud.BurstPercent,
        InkGauge.Super => hud.SuperPercent,
        InkGauge.Cancel => hud.FreeCancels,
        InkGauge.Air => hud.AirOptions,
        _ => null
    } : null;

    public static readonly DirectProperty<InkMeter, string> ForecastDeltaTextProperty =
        AvaloniaProperty.RegisterDirect<InkMeter, string>(nameof(ForecastDeltaText), x => x.ForecastDeltaText);
    public static readonly DirectProperty<InkMeter, bool> HasForecastDeltaProperty =
        AvaloniaProperty.RegisterDirect<InkMeter, bool>(nameof(HasForecastDelta), x => x.HasForecastDelta);
    public static readonly DirectProperty<InkMeter, string> ForecastArrowTextProperty =
        AvaloniaProperty.RegisterDirect<InkMeter, string>(nameof(ForecastArrowText), x => x.ForecastArrowText);
    public static readonly DirectProperty<InkMeter, string> ForecastTooltipProperty =
        AvaloniaProperty.RegisterDirect<InkMeter, string>(nameof(ForecastTooltip), x => x.ForecastTooltip);
    public static readonly DirectProperty<InkMeter, bool> IsAnimatingForecastProperty =
        AvaloniaProperty.RegisterDirect<InkMeter, bool>(nameof(IsAnimatingForecast), x => x.IsAnimatingForecast);

    private string _forecastDeltaText = string.Empty;
    private string _forecastArrowText = string.Empty;
    private bool _hasForecastDelta;
    private string _forecastTooltip = string.Empty;
    private bool _subscribedToPulse;
    private double _forecastPhase;
    public string ForecastDeltaText => _forecastDeltaText;
    public string ForecastArrowText => _forecastArrowText;
    public bool HasForecastDelta => _hasForecastDelta;
    public string ForecastTooltip => _forecastTooltip;
    public bool IsAnimatingForecast => _hasForecastDelta && _forecastPhase >= 0.5;

    private void SyncPulseSubscription()
    {
        bool shouldRun = _hasForecastDelta && this.IsAttachedToVisualTree();
        if (shouldRun && !_subscribedToPulse)
        {
            _subscribedToPulse = true;
            _forecastPhase = ForecastPulse.Phase;
            ForecastPulse.Subscribe(OnForecastPulse);
        }
        else if (!shouldRun && _subscribedToPulse)
        {
            _subscribedToPulse = false;
            ForecastPulse.Unsubscribe(OnForecastPulse);
            _forecastPhase = 0.0;
            RaisePropertyChanged(IsAnimatingForecastProperty, true, false);
        }
    }

    private void OnForecastPulse(double phase)
    {
        bool wasShowing = _forecastPhase >= 0.5;
        _forecastPhase = phase;
        bool nowShowing = _forecastPhase >= 0.5;
        if (wasShowing != nowShowing)
            RaisePropertyChanged(IsAnimatingForecastProperty, wasShowing, nowShowing);
        InvalidateVisual();
    }

    private void UpdateForecastText()
    {
        string name = Gauge switch
        {
            InkGauge.Health => "Здоровье",
            InkGauge.Burst => "Всплеск",
            InkGauge.Super => "Супер",
            InkGauge.Cancel => "Отмены",
            InkGauge.Air => "Воздушные действия",
            _ => string.Empty
        };
        bool percent = Gauge is InkGauge.Burst or InkGauge.Super;
        string unit = percent ? "%" : string.Empty;
        double current = Value;
        double? future = ForecastValue;
        double delta = future.GetValueOrDefault(current) - current;
        string signed = delta.ToString("+0;-0;0", CultureInfo.CurrentCulture).Replace('-', '−');
        bool changed = future.HasValue && Math.Abs(delta) >= 0.5;
        string arrowText = changed && future is double predVal ? $"→ {predVal:0}{unit}" : string.Empty;
        string tip = $"{name}\nСейчас: {current:0}{unit} / {Maximum:0}{unit}";
        if (future is double predicted)
            tip += $"\nПосле хода: {predicted:0}{unit} ({signed}{unit})";
        SetAndRaise(ForecastDeltaTextProperty, ref _forecastDeltaText, changed ? signed + unit : string.Empty);
        SetAndRaise(ForecastArrowTextProperty, ref _forecastArrowText, arrowText);
        SetAndRaise(HasForecastDeltaProperty, ref _hasForecastDelta, changed);
        SetAndRaise(ForecastTooltipProperty, ref _forecastTooltip, tip);
        SyncPulseSubscription();
    }

    static InkMeter() => AffectsRender<InkMeter>(GaugeProperty, RedProperty, StyleSetProperty, ValueProperty, MaximumProperty, ForecastHudProperty);

    /// <summary>
    /// Единое правило синхронизации цифр, непрерывных шкал и дискретных индикаторов:
    /// фаза &lt; 0.5 показывает факт, фаза &gt;= 0.5 — прогноз (без наложения пустого и полного растров).
    /// </summary>
    public static double ResolveDisplayedValue(double actual, double? forecast, double phase, bool hasDelta)
        => hasDelta && forecast is double predicted && phase >= 0.5 ? predicted : actual;

    /// <summary>Единое правило для дискретных зарядов (Отмена / Воздух): всегда целые значки без частичной обрезки.</summary>
    public static int ResolveDisplayedDiscreteCount(double actual, double? forecast, double phase, bool hasDelta, int maxCount)
        => (int)Math.Clamp(Math.Round(ResolveDisplayedValue(actual, forecast, phase, hasDelta)), 0, maxCount);

    private double ActiveRenderRatio => Maximum > 0
        ? Math.Clamp(ResolveDisplayedValue(DisplayValue, ForecastValue, _forecastPhase, _hasForecastDelta) / Maximum, 0, 1)
        : 0;

    private double ActiveForecastOpacity => _hasForecastDelta
        ? Math.Clamp(0.55 + 0.45 * Math.Abs(_forecastPhase * 2.0 - 1.0), 0.55, 1.0)
        : 1.0;

    private DispatcherTimer? _interpTimer;
    private double _displayValue;
    private double _startValue;
    private double _targetValue;
    private long _interpStartTimestamp;
    private bool _hasDisplayValue;

    public double DisplayValue => _hasDisplayValue ? _displayValue : Value;

    /// <summary>
    /// Определяет, нужно ли мгновенно установить отображаемое значение шкалы (первый показ,
    /// отключение от дерева, сброс матча до максимума или дискретный индикатор).
    /// </summary>
    public static bool ShouldSnapImmediately(
        InkGauge gauge,
        bool isAttached,
        bool hasPreviousValue,
        double previous,
        double target,
        double maximum)
    {
        if (!isAttached || !hasPreviousValue)
            return true;

        if (gauge is InkGauge.Cancel or InkGauge.Air)
            return true;

        if (maximum > 0 && target >= maximum - 0.001 && previous < maximum - 0.001)
            return true;

        return Math.Abs(target - previous) < 0.01;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        SnapDisplayValue(Value);
        UpdateForecastText();
        SyncPulseSubscription();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        StopInterpolation();
        if (_subscribedToPulse)
        {
            _subscribedToPulse = false;
            ForecastPulse.Unsubscribe(OnForecastPulse);
            _forecastPhase = 0.0;
        }
        _displayValue = Value;
        _hasDisplayValue = true;
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == ForecastHudProperty || change.Property == ValueProperty ||
            change.Property == MaximumProperty || change.Property == GaugeProperty)
            UpdateForecastText();

        if (change.Property == MaximumProperty || change.Property == GaugeProperty)
        {
            SnapDisplayValue(Value);
        }
        else if (change.Property == ValueProperty)
        {
            var target = change.GetNewValue<double>();
            if (ShouldSnapImmediately(Gauge, this.IsAttachedToVisualTree(), _hasDisplayValue, _displayValue, target, Maximum))
                SnapDisplayValue(target);
            else
                BeginInterpolation(target);
        }
    }

    private void SnapDisplayValue(double value)
    {
        StopInterpolation();
        _displayValue = value;
        _targetValue = value;
        _hasDisplayValue = true;
        InvalidateVisual();
    }

    private void BeginInterpolation(double target)
    {
        _startValue = _displayValue;
        _targetValue = target;
        _interpStartTimestamp = Stopwatch.GetTimestamp();

        if (_interpTimer is null)
        {
            _interpTimer = new DispatcherTimer(DispatcherPriority.Render)
            {
                Interval = TimeSpan.FromMilliseconds(16)
            };
            _interpTimer.Tick += OnInterpolationTick;
        }

        if (!_interpTimer.IsEnabled)
            _interpTimer.Start();
    }

    private void OnInterpolationTick(object? sender, EventArgs e)
    {
        var elapsed = Stopwatch.GetElapsedTime(_interpStartTimestamp);
        var duration = UiMotion.MeterDuration;
        if (elapsed >= duration)
        {
            SnapDisplayValue(_targetValue);
            return;
        }

        var t = Math.Clamp(elapsed.TotalMilliseconds / duration.TotalMilliseconds, 0.0, 1.0);
        var eased = UiMotion.EaseOut.Ease(t);
        _displayValue = _startValue + (_targetValue - _startValue) * eased;
        InvalidateVisual();
    }

    private void StopInterpolation()
    {
        if (_interpTimer is not null)
        {
            _interpTimer.Stop();
            _interpTimer.Tick -= OnInterpolationTick;
            _interpTimer = null;
        }
    }

    public InkGauge Gauge
    {
        get => GetValue(GaugeProperty);
        set => SetValue(GaugeProperty, value);
    }

    public bool Red
    {
        get => GetValue(RedProperty);
        set => SetValue(RedProperty, value);
    }

    public InkStyleSet StyleSet
    {
        get => GetValue(StyleSetProperty);
        set => SetValue(StyleSetProperty, value);
    }

    /// <summary>Фоновая подготовка всех растров HUD до первого кадра боя (вызывается из загрузчика боевой сцены).</summary>
    internal static void Preload(CancellationToken token)
    {
        lock (ImagesLock)
        {
            // Задача может впервые получить управление уже после Closed и DisposeImages.
            token.ThrowIfCancellationRequested();
            _imagesDisposed = false;
        }

        foreach (var name in HudImageNames)
            ImageFor(name, token);
    }

    private static bool _imagesDisposed;

    internal static void DisposeImages()
    {
        lock (ImagesLock)
        {
            _imagesDisposed = true;
            foreach (var bitmap in Images.Values)
                bitmap.Dispose();
            Images.Clear();
        }
    }

    private static Bitmap? ImageFor(string name, CancellationToken token = default)
    {
        lock (ImagesLock)
        {
            // Closed отменяет подготовку до DisposeImages под тем же замком.
            token.ThrowIfCancellationRequested();
            if (_imagesDisposed) return null;
            if (Images.TryGetValue(name, out var image)) return image;
            using var stream = AssetLoader.Open(new Uri($"avares://KAGEYOMI/Assets/ShadowInk/Hud/Washi/{name}.png"));
            return Images[name] = new Bitmap(stream);
        }
    }

    public override void Render(DrawingContext context)
    {
        using var _ = context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.HighQuality });
        var color = Red ? "red" : "blue";
        var set = StyleSet == InkStyleSet.Watercolor ? "wc" : "ink";

        if (Gauge == InkGauge.Health)
        {
            var empty = ImageFor("hb_empty");
            var fill = ImageFor($"hb_{color}");
            var outline = ImageFor("hb_outline");
            if (empty is null || fill is null || outline is null) return;
            var outer = Fit(outline, new Rect(Bounds.Size));

            using var mirror = Red ? PushHorizontalMirror(context, outer.Center.X) : default(DrawingContext.PushedState?);
            context.DrawImage(empty, outer);

            double ratio = ActiveRenderRatio;
            if (ratio > 0)
            {
                var startX = outer.X + outer.Width * HealthFillStart;
                var spanW = outer.Width * (HealthFillEnd - HealthFillStart) * ratio;
                using (context.PushClip(new Rect(startX, outer.Y, spanW, outer.Height)))
                using (context.PushOpacity(ActiveForecastOpacity))
                    context.DrawImage(fill, outer);
            }

            context.DrawImage(outline, outer);
            return;
        }

        if (Gauge is InkGauge.Super or InkGauge.Burst)
        {
            var empty = ImageFor("super_matte_empty");
            var fill = ImageFor($"super_matte_{color}");
            if (empty is null || fill is null) return;
            var outer = Fit(empty, new Rect(Bounds.Size));

            using var mirror = Red ? PushHorizontalMirror(context, outer.Center.X) : default(DrawingContext.PushedState?);
            context.DrawImage(empty, outer);

            double ratio = ActiveRenderRatio;
            if (ratio > 0)
            {
                var startX = outer.X + outer.Width * 0.04;
                var spanW = outer.Width * 0.92 * ratio;
                using (context.PushClip(new Rect(startX, outer.Y, spanW, outer.Height)))
                using (context.PushOpacity(ActiveForecastOpacity))
                    context.DrawImage(fill, outer);
            }

            context.DrawImage(empty, outer);
            return;
        }

        var (full, emptyCell, count) = Gauge switch
        {
            InkGauge.Cancel => (ImageFor($"cancel_{set}_{color}"), ImageFor($"cancel_{set}_empty"), Math.Max(1, (int)Maximum)),
            InkGauge.Air => (ImageFor($"air_{set}_{color}"), ImageFor($"air_{set}_empty"), Math.Max(1, (int)Maximum)),
            _ => throw new InvalidOperationException($"Unsupported ink gauge: {Gauge}.")
        };
        if (full is null || emptyCell is null) return;

        int actualCount = (int)Math.Clamp(Math.Round(Value), 0, count);
        int shownCount = ResolveDisplayedDiscreteCount(Value, ForecastValue, _forecastPhase, _hasForecastDelta, count);
        double gap = 4;
        double step = (Bounds.Width + gap) / count;
        for (int i = 0; i < count; i++)
        {
            var slot = new Rect((Red ? count - 1 - i : i) * step, 0, Math.Max(1, step - gap), Bounds.Height);
            bool isFilled = i < shownCount;
            bool isChangingSlot = _hasForecastDelta && ((i < actualCount) != (i < shownCount) ||
                (ForecastValue is double predCount && (i < actualCount) != (i < (int)Math.Clamp(Math.Round(predCount), 0, count))));
            var image = isFilled ? full : emptyCell;
            var target = Fit(image, slot);
            if (isChangingSlot)
            {
                using (context.PushOpacity(ActiveForecastOpacity))
                    context.DrawImage(image, target);
            }
            else
            {
                context.DrawImage(image, target);
            }
        }
    }

    private static DrawingContext.PushedState PushHorizontalMirror(DrawingContext context, double centerX) =>
        context.PushTransform(
            Matrix.CreateTranslation(-centerX, 0) *
            Matrix.CreateScale(-1, 1) *
            Matrix.CreateTranslation(centerX, 0));

    private static Rect Fit(Bitmap image, Rect slot)
    {
        var scale = Math.Min(slot.Width / image.Size.Width, slot.Height / image.Size.Height);
        return slot.CenterRect(new Rect(image.Size * scale));
    }
}
