using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;
using Kageyomi.App.ViewModels;

namespace Kageyomi.App.Views.Ui;

/// <summary>
/// Контекстные типы художественных переходов между экранами KAGEYOMI
/// в эстетике Japanese Ink &amp; Washi Minimalism.
/// </summary>
public enum ScreenTransitionKind
{
    None,
    WashiVeil,
    InkCurtain,
    InkToWashi
}

/// <summary>
/// Направление раскрытия листа бумаги васи.
/// </summary>
public enum WashiUnfurlDirection
{
    Vertical,
    Horizontal
}

/// <summary>
/// Сводка замера реальных кадров одной анимации во время интерактивного прохода.
/// </summary>
public sealed record AnimationPerfSample(
    string Label,
    int FrameCount,
    double DurationMs,
    double FirstFrameLatencyMs,
    double AvgFrameMs,
    double P95FrameMs,
    double MaxFrameMs,
    int DroppedFrames)
{
    public double Fps => DurationMs > 0.0 && FrameCount > 1
        ? (FrameCount - 1) * 1000.0 / DurationMs
        : 0.0;
}

/// <summary>
/// Единые длительности, кривые плавности и compositor-синхронизированный движок
/// переходов на базе <see cref="TopLevel.RequestAnimationFrame"/>.
/// Характер движения — сдержанный, без пружин, отскоков и чрезмерного свечения.
/// </summary>
public static class UiMotion
{
    public static readonly TimeSpan FastDuration = TimeSpan.FromMilliseconds(90);
    public static readonly TimeSpan InteractiveDuration = TimeSpan.FromMilliseconds(140);
    public static readonly TimeSpan MeterDuration = TimeSpan.FromMilliseconds(160);
    public static readonly TimeSpan SheetOpenDuration = TimeSpan.FromMilliseconds(240);
    public static readonly TimeSpan SheetCloseDuration = TimeSpan.FromMilliseconds(190);
    public static readonly TimeSpan ScreenWashiDuration = TimeSpan.FromMilliseconds(300);
    public static readonly TimeSpan ScreenInkDuration = TimeSpan.FromMilliseconds(340);
    public static readonly TimeSpan LoadingPulsePeriod = TimeSpan.FromMilliseconds(1500);

    public static readonly Easing EaseOut = new CubicEaseOut();
    public static readonly Easing EaseIn = new CubicEaseIn();
    public static readonly Easing EaseInOut = new SineEaseInOut();
    public static readonly Easing ScreenEase = new CubicEaseInOut();

    /// <summary>
    /// Принудительно завершает переходы за один шаг. Включается только статическими
    /// диагностиками скриншотов (GameScreensCapture / SettingsCapture), чтобы снимки
    /// экранов не попадали в середину плавного проявления.
    /// </summary>
    internal static bool InstantMode { get; set; }

    /// <summary>
    /// Диагностический хук замера реальных кадров анимации (null в обычном запуске — нулевой overhead).
    /// </summary>
    internal static Action<AnimationPerfSample>? PerfSampleRecorded { get; set; }

    /// <summary>
    /// Выбирает художественный переход в зависимости от пары экранов.
    /// </summary>
    public static ScreenTransitionKind ResolveScreenTransition(AppScreen from, AppScreen to)
    {
        if (from == to)
            return ScreenTransitionKind.None;

        if ((from == AppScreen.Battle && to == AppScreen.Results) ||
            (from == AppScreen.Results && to == AppScreen.Battle))
            return ScreenTransitionKind.InkToWashi;

        if (to == AppScreen.Battle || from == AppScreen.Battle)
            return ScreenTransitionKind.InkCurtain;

        return ScreenTransitionKind.WashiVeil;
    }

    /// <summary>
    /// Создаёт и гарантирует TransformGroup (ScaleTransform + TranslateTransform) на элементе.
    /// </summary>
    internal static (ScaleTransform Scale, TranslateTransform Translate) EnsureMotionTransform(
        Control target,
        RelativePoint origin)
    {
        target.RenderTransformOrigin = origin;

        if (target.RenderTransform is TransformGroup group &&
            group.Children.Count == 2 &&
            group.Children[0] is ScaleTransform existingScale &&
            group.Children[1] is TranslateTransform existingTranslate)
        {
            return (existingScale, existingTranslate);
        }

        var scale = new ScaleTransform(1.0, 1.0);
        var translate = new TranslateTransform(0.0, 0.0);
        target.RenderTransform = new TransformGroup
        {
            Children = { scale, translate }
        };
        return (scale, translate);
    }

    /// <summary>
    /// Безопасно сбрасывает прозрачность и трансформации элемента.
    /// </summary>
    internal static void ResetVisualState(Control target, double opacity = 1.0)
    {
        target.Opacity = opacity;
        if (target.RenderTransform is TransformGroup group &&
            group.Children.Count == 2 &&
            group.Children[0] is ScaleTransform scale &&
            group.Children[1] is TranslateTransform translate)
        {
            scale.ScaleX = 1.0;
            scale.ScaleY = 1.0;
            translate.X = 0.0;
            translate.Y = 0.0;
        }
    }

    /// <summary>
    /// Запускает плавную анимацию, синхронизированную с vsync через <see cref="TopLevel.RequestAnimationFrame"/>.
    /// Отсчёт времени начинается на первом кадре ПОСЛЕ завершения layout/декодирования,
    /// а шаг времени ограничен 33 мс, чтобы единичный всплеск не съедал всю анимацию.
    /// </summary>
    internal static Task RunTimelineAsync(
        Visual host,
        TimeSpan duration,
        Easing easing,
        Action<double> onProgress,
        CancellationToken cancellationToken,
        string? perfLabel = null)
    {
        if (cancellationToken.IsCancellationRequested)
            return Task.CompletedTask;

        var topLevel = TopLevel.GetTopLevel(host);
        if (InstantMode || topLevel is null || duration <= TimeSpan.Zero)
        {
            onProgress(1.0);
            return Task.CompletedTask;
        }

        return RunTimelineCoreAsync(
            duration,
            easing,
            onProgress,
            cancellationToken,
            perfLabel,
            callback => topLevel.RequestAnimationFrame(callback));
    }

    internal static Task RunTimelineCoreAsync(
        TimeSpan duration,
        Easing easing,
        Action<double> onProgress,
        CancellationToken cancellationToken,
        string? perfLabel,
        Action<Action<TimeSpan>> requestFrame)
    {
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var durationMs = duration.TotalMilliseconds;
        var startRequestTimestamp = Stopwatch.GetTimestamp();
        var recordPerf = perfLabel is not null && PerfSampleRecorded is not null;
        List<double>? deltas = recordPerf ? new List<double>(32) : null;
        long firstFrameTimestamp = 0;
        long lastFrameTimestamp = 0;
        double elapsedMs = 0.0;
        int frameCount = 0;

        var gate = new object();
        var completed = false;
        CancellationTokenRegistration registration = default;

        void Complete(bool canceled)
        {
            CancellationTokenRegistration toDispose;
            AnimationPerfSample? sample = null;
            lock (gate)
            {
                if (completed)
                    return;

                completed = true;
                toDispose = registration;
                registration = default;
                if (recordPerf && frameCount > 0 && perfLabel is not null)
                {
                    sample = BuildPerfSample(
                        perfLabel,
                        frameCount,
                        firstFrameTimestamp,
                        lastFrameTimestamp,
                        startRequestTimestamp,
                        deltas!);
                }
            }

            toDispose.Dispose();
            try
            {
                if (sample is not null)
                    PerfSampleRecorded?.Invoke(sample);
            }
            finally
            {
                if (canceled)
                    tcs.TrySetCanceled(cancellationToken);
                else
                    tcs.TrySetResult();
            }
        }

        bool IsCompleted()
        {
            lock (gate)
                return completed;
        }

        void OnFrame(TimeSpan _)
        {
            var canceled = false;
            var finished = false;
            double? progressValue = null;
            lock (gate)
            {
                if (completed)
                    return;

                if (cancellationToken.IsCancellationRequested)
                {
                    canceled = true;
                }
                else
                {
                    var now = Stopwatch.GetTimestamp();
                    if (frameCount == 0)
                    {
                        firstFrameTimestamp = now;
                        lastFrameTimestamp = now;
                        elapsedMs = 0.0;
                    }
                    else
                    {
                        var rawDtMs = (now - lastFrameTimestamp) * 1000.0 / Stopwatch.Frequency;
                        lastFrameTimestamp = now;
                        deltas?.Add(rawDtMs);
                        // Защита от «поедания» кадров первым всплеском layout/upload.
                        elapsedMs += Math.Clamp(rawDtMs, 0.0, 33.3);
                    }

                    frameCount++;
                    var t = Math.Clamp(elapsedMs / durationMs, 0.0, 1.0);
                    progressValue = easing.Ease(t);

                    if (t >= 1.0)
                        finished = true;
                }
            }

            if (canceled)
            {
                Complete(canceled: true);
                return;
            }

            if (progressValue is double p)
                onProgress(p);

            if (finished)
            {
                Complete(canceled: false);
                return;
            }

            if (IsCompleted())
                return;

            requestFrame(OnFrame);
        }

        var currentRegistration = cancellationToken.Register(() => Complete(canceled: true));
        var alreadyCompleted = false;
        lock (gate)
        {
            if (completed)
                alreadyCompleted = true;
            else
                registration = currentRegistration;
        }

        if (alreadyCompleted)
            currentRegistration.Dispose();
        else if (!IsCompleted())
            requestFrame(OnFrame);

        return tcs.Task;
    }

    /// <summary>
    /// Запускает плавное «дыхание» прозрачности (для состояний загрузки и ожидания LAN)
    /// через <see cref="TopLevel.RequestAnimationFrame"/>.
    /// </summary>
    internal static Task RunPulseAsync(
        Control target,
        double minOpacity,
        double maxOpacity,
        TimeSpan period,
        CancellationToken cancellationToken)
    {
        var topLevel = TopLevel.GetTopLevel(target);
        if (InstantMode || topLevel is null || period <= TimeSpan.Zero || cancellationToken.IsCancellationRequested)
        {
            target.Opacity = maxOpacity;
            return Task.CompletedTask;
        }

        return RunPulseCoreAsync(
            target,
            minOpacity,
            maxOpacity,
            period,
            cancellationToken,
            callback => topLevel.RequestAnimationFrame(callback));
    }

    internal static Task RunPulseCoreAsync(
        Control target,
        double minOpacity,
        double maxOpacity,
        TimeSpan period,
        CancellationToken cancellationToken,
        Action<Action<TimeSpan>> requestFrame)
    {
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var periodMs = period.TotalMilliseconds;
        long lastTimestamp = 0;
        double phaseMs = 0.0;

        var gate = new object();
        var completed = false;
        CancellationTokenRegistration registration = default;

        void Complete()
        {
            CancellationTokenRegistration toDispose;
            lock (gate)
            {
                if (completed)
                    return;

                completed = true;
                toDispose = registration;
                registration = default;
            }

            toDispose.Dispose();
            try
            {
                target.Opacity = maxOpacity;
            }
            finally
            {
                tcs.TrySetResult();
            }
        }

        bool IsCompleted()
        {
            lock (gate)
                return completed;
        }

        void OnFrame(TimeSpan _)
        {
            var canceled = false;
            double? nextOpacity = null;
            lock (gate)
            {
                if (completed)
                    return;

                if (cancellationToken.IsCancellationRequested)
                {
                    canceled = true;
                }
                else
                {
                    var now = Stopwatch.GetTimestamp();
                    if (lastTimestamp == 0)
                    {
                        lastTimestamp = now;
                    }
                    else
                    {
                        var dtMs = (now - lastTimestamp) * 1000.0 / Stopwatch.Frequency;
                        lastTimestamp = now;
                        phaseMs = (phaseMs + Math.Clamp(dtMs, 0.0, 50.0)) % periodMs;
                    }

                    var wave = 0.5 + 0.5 * Math.Cos(2.0 * Math.PI * phaseMs / periodMs);
                    nextOpacity = minOpacity + (maxOpacity - minOpacity) * wave;
                }
            }

            if (canceled)
            {
                Complete();
                return;
            }

            if (nextOpacity is double opacity)
                target.Opacity = opacity;

            if (IsCompleted())
                return;

            requestFrame(OnFrame);
        }

        var currentRegistration = cancellationToken.Register(Complete);
        var alreadyCompleted = false;
        lock (gate)
        {
            if (completed)
                alreadyCompleted = true;
            else
                registration = currentRegistration;
        }

        if (alreadyCompleted)
            currentRegistration.Dispose();
        else if (!IsCompleted())
            requestFrame(OnFrame);

        return tcs.Task;
    }

    internal static AnimationPerfSample BuildPerfSample(
        string label,
        int frameCount,
        long firstFrameTimestamp,
        long lastFrameTimestamp,
        long startRequestTimestamp,
        List<double> deltas)
    {
        var firstLatencyMs = firstFrameTimestamp > startRequestTimestamp
            ? (firstFrameTimestamp - startRequestTimestamp) * 1000.0 / Stopwatch.Frequency
            : 0.0;
        var totalDurationMs = lastFrameTimestamp > firstFrameTimestamp
            ? (lastFrameTimestamp - firstFrameTimestamp) * 1000.0 / Stopwatch.Frequency
            : 0.0;

        if (deltas.Count == 0)
        {
            return new AnimationPerfSample(label, frameCount, totalDurationMs, firstLatencyMs, 0.0, 0.0, 0.0, 0);
        }

        var sorted = new List<double>(deltas);
        sorted.Sort();
        double sum = 0.0;
        int dropped = 0;
        for (var i = 0; i < deltas.Count; i++)
        {
            sum += deltas[i];
            if (deltas[i] > 25.0)
                dropped++;
        }

        var avg = sum / deltas.Count;
        var p95Index = Math.Min(sorted.Count - 1, (int)Math.Ceiling(sorted.Count * 0.95) - 1);
        var p95 = sorted[Math.Max(0, p95Index)];
        var max = sorted[^1];

        return new AnimationPerfSample(label, frameCount, totalDurationMs, firstLatencyMs, avg, p95, max, dropped);
    }

    /// <summary>
    /// Поколенческий токен отмены: при запуске нового перехода предыдущий немедленно отменяется,
    /// а устаревший callback не может перезаписать состояние нового.
    /// </summary>
    public sealed class TransitionTokenSource : IDisposable
    {
        private CancellationTokenSource? _cts;
        private int _generation;
        private bool _disposed;

        public int CurrentGeneration => Volatile.Read(ref _generation);

        public (int Generation, CancellationToken Token) Begin()
        {
            CancelCurrent();
            var generation = Interlocked.Increment(ref _generation);
            if (_disposed)
                return (generation, new CancellationToken(canceled: true));

            var cts = new CancellationTokenSource();
            _cts = cts;
            return (generation, cts.Token);
        }

        public bool IsCurrent(int generation) => !_disposed && Volatile.Read(ref _generation) == generation;

        public void Cancel()
        {
            Interlocked.Increment(ref _generation);
            CancelCurrent();
        }

        private void CancelCurrent()
        {
            var previous = Interlocked.Exchange(ref _cts, null);
            if (previous is null)
                return;

            try
            {
                previous.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
            finally
            {
                previous.Dispose();
            }
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            Cancel();
        }
    }
}
