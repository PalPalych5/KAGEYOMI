using System;
using System.Collections.Generic;
using System.Diagnostics;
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
    private static readonly Dictionary<string, Bitmap> Images = new();
    private static readonly object ImagesLock = new();

    // Растры, которые HUD реально запрашивает в текущих ветках Render (оба цвета и все индикаторы).
    // Резервные burst_ink_* не включены: ветка InkGauge.Burst обрабатывается super_matte-растрами.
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
    public static readonly DirectProperty<InkMeter, string> ForecastTooltipProperty =
        AvaloniaProperty.RegisterDirect<InkMeter, string>(nameof(ForecastTooltip), x => x.ForecastTooltip);

    private string _forecastDeltaText = string.Empty;
    private bool _hasForecastDelta;
    private string _forecastTooltip = string.Empty;
    public string ForecastDeltaText => _forecastDeltaText;
    public bool HasForecastDelta => _hasForecastDelta;
    public string ForecastTooltip => _forecastTooltip;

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
        string deltaUnit = percent ? " п.п." : string.Empty;
        double current = Value;
        double? future = ForecastValue;
        double delta = future.GetValueOrDefault(current) - current;
        string signed = delta.ToString("+0;-0;0").Replace('-', '−');
        bool changed = future.HasValue && Math.Abs(delta) >= 0.5;
        string tip = $"{name}\nСейчас: {current:0}{unit} / {Maximum:0}{unit}";
        if (future is double predicted)
            tip += $"\nПосле хода: {predicted:0}{unit}\nИзменение: {signed}{deltaUnit}";
        SetAndRaise(ForecastDeltaTextProperty, ref _forecastDeltaText, changed ? signed + deltaUnit : string.Empty);
        SetAndRaise(HasForecastDeltaProperty, ref _hasForecastDelta, changed);
        SetAndRaise(ForecastTooltipProperty, ref _forecastTooltip, tip);
    }

    static InkMeter() => AffectsRender<InkMeter>(GaugeProperty, RedProperty, StyleSetProperty, ValueProperty, MaximumProperty, ForecastHudProperty);

    private void DrawForecast(DrawingContext context, Bitmap fill, Bitmap empty, Rect outer, double start, double span)
    {
        if (ForecastValue is not double predicted || Maximum <= 0) return;
        double current = Math.Clamp(Value / Maximum, 0, 1);
        double future = Math.Clamp(predicted / Maximum, 0, 1);
        if (Math.Abs(current - future) < 0.0001) return;
        var area = new Rect(outer.X + outer.Width * (start + span * Math.Min(current, future)),
            outer.Y, outer.Width * span * Math.Abs(current - future), outer.Height);
        using (context.PushClip(area))
        using (context.PushOpacity(0.55))
            context.DrawImage(future > current ? fill : empty, outer);
    }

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
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        StopInterpolation();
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
        foreach (var name in HudImageNames)
            ImageFor(name, token);
    }

    internal static void DisposeImages()
    {
        lock (ImagesLock)
        {
            foreach (var bitmap in Images.Values)
                bitmap.Dispose();
            Images.Clear();
        }
    }

    private static Bitmap ImageFor(string name, CancellationToken token = default)
    {
        lock (ImagesLock)
        {
            // Closed отменяет подготовку до DisposeImages под тем же замком.
            token.ThrowIfCancellationRequested();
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
            var outer = Fit(outline, new Rect(Bounds.Size));

            using var mirror = Red ? PushHorizontalMirror(context, outer.Center.X) : default(DrawingContext.PushedState?);
            context.DrawImage(empty, outer);

            double ratio = Maximum > 0 ? Math.Clamp(DisplayValue / Maximum, 0, 1) : 0;
            if (ratio > 0)
            {
                var startX = outer.X + outer.Width * HealthFillStart;
                var spanW = outer.Width * (HealthFillEnd - HealthFillStart) * ratio;
                using (context.PushClip(new Rect(startX, outer.Y, spanW, outer.Height)))
                    context.DrawImage(fill, outer);
            }

            DrawForecast(context, fill, empty, outer, HealthFillStart, HealthFillEnd - HealthFillStart);
            context.DrawImage(outline, outer);
            return;
        }

        if (Gauge is InkGauge.Super or InkGauge.Burst)
        {
            var empty = ImageFor("super_matte_empty");
            var fill = ImageFor($"super_matte_{color}");
            var outer = Fit(empty, new Rect(Bounds.Size));

            using var mirror = Red ? PushHorizontalMirror(context, outer.Center.X) : default(DrawingContext.PushedState?);
            context.DrawImage(empty, outer);

            double ratio = Maximum > 0 ? Math.Clamp(DisplayValue / Maximum, 0, 1) : 0;
            if (ratio > 0)
            {
                var startX = outer.X + outer.Width * 0.04;
                var spanW = outer.Width * 0.92 * ratio;
                using (context.PushClip(new Rect(startX, outer.Y, spanW, outer.Height)))
                    context.DrawImage(fill, outer);
            }

            DrawForecast(context, fill, empty, outer, 0.04, 0.92);
            context.DrawImage(empty, outer);
            return;
        }

        var (full, emptyCell, count) = Gauge switch
        {
            InkGauge.Cancel => (ImageFor($"cancel_{set}_{color}"), ImageFor($"cancel_{set}_empty"), Math.Max(1, (int)Maximum)),
            InkGauge.Air => (ImageFor($"air_{set}_{color}"), ImageFor($"air_{set}_empty"), Math.Max(1, (int)Maximum)),
            _ => throw new ArgumentOutOfRangeException(nameof(Gauge))
        };

        double filled = Maximum > 0 ? Math.Clamp(Value / Maximum, 0, 1) * count : 0;
        double gap = 4;
        double step = (Bounds.Width + gap) / count;
        for (int i = 0; i < count; i++)
        {
            var slot = new Rect((Red ? count - 1 - i : i) * step, 0, Math.Max(1, step - gap), Bounds.Height);
            var amount = Math.Clamp(filled - i, 0, 1);
            if (amount < 1) context.DrawImage(emptyCell, Fit(emptyCell, slot));
            var target = Fit(full, slot);
            if (amount > 0)
            {
                var width = target.Width * amount;
                using (context.PushClip(new Rect(Red ? target.Right - width : target.X, target.Y, width, target.Height)))
                    context.DrawImage(full, target);
            }
            if (ForecastValue is double predicted && Maximum > 0)
            {
                double future = Math.Clamp(Math.Clamp(predicted / Maximum, 0, 1) * count - i, 0, 1);
                double low = Math.Min(amount, future), high = Math.Max(amount, future);
                if (high > low)
                {
                    var area = new Rect(target.X + target.Width * (Red ? 1 - high : low), target.Y,
                        target.Width * (high - low), target.Height);
                    using (context.PushClip(area))
                    using (context.PushOpacity(0.55))
                        context.DrawImage(future > amount ? full : emptyCell, target);
                }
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
