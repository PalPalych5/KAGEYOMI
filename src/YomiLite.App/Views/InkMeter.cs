using System;
using System.Collections.Generic;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace YomiLite.App.Views;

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

    static InkMeter() => AffectsRender<InkMeter>(GaugeProperty, RedProperty, StyleSetProperty, ValueProperty, MaximumProperty);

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
            using var stream = AssetLoader.Open(new Uri($"avares://YomiLite.App/Assets/ShadowInk/Hud/Washi/{name}.png"));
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

            double ratio = Maximum > 0 ? Math.Clamp(Value / Maximum, 0, 1) : 0;
            if (ratio > 0)
            {
                var startX = outer.X + outer.Width * HealthFillStart;
                var spanW = outer.Width * (HealthFillEnd - HealthFillStart) * ratio;
                using (context.PushClip(new Rect(startX, outer.Y, spanW, outer.Height)))
                    context.DrawImage(fill, outer);
            }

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

            double ratio = Maximum > 0 ? Math.Clamp(Value / Maximum, 0, 1) : 0;
            if (ratio > 0)
            {
                var startX = outer.X + outer.Width * 0.04;
                var spanW = outer.Width * 0.92 * ratio;
                using (context.PushClip(new Rect(startX, outer.Y, spanW, outer.Height)))
                    context.DrawImage(fill, outer);
            }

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
            if (amount <= 0) continue;
            var target = Fit(full, slot);
            var width = target.Width * amount;
            using (context.PushClip(new Rect(Red ? target.Right - width : target.X, target.Y, width, target.Height)))
                context.DrawImage(full, target);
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
