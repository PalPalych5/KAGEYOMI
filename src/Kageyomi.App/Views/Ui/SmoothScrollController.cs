using System;
using System.Collections.Generic;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Kageyomi.App.Views.Ui;

/// <summary>
/// Чистая, тестируемая модель сглаживания вертикальной прокрутки для колёсика мыши
/// и клавиатурных шагов (PageUp/PageDown/Home/End).
/// </summary>
public sealed class SmoothScrollState
{
    public const double DampingRate = 16.0;
    public const double SettleThreshold = 0.35;
    public const double MaxStepDtSeconds = 0.05;

    public double CurrentY { get; private set; }
    public double TargetY { get; private set; }
    public double MaximumY { get; private set; }
    public bool IsAnimating { get; private set; }

    /// <summary>
    /// Распознаёт точный непрерывный ввод тачпада (дробные малые дельты),
    /// чтобы не добавлять к нему лишнюю инерцию.
    /// </summary>
    public static bool IsLikelyTouchpadDelta(double deltaY, double dtMs)
    {
        var abs = Math.Abs(deltaY);
        if (abs <= 0.0)
            return false;

        // Колёсико мыши обычно даёт дискретные значения ±1, ±2...
        // Точный тачпад присылает малые дробные импульсы и частые события.
        if (abs < 0.85)
            return true;

        var frac = Math.Abs(abs - Math.Round(abs));
        return frac > 0.05 && dtMs > 0 && dtMs < 40.0;
    }

    public static double ComputeWheelStep(double wheelDeltaY, double viewportHeight)
    {
        var baseStep = Math.Clamp(viewportHeight * 0.14, 72.0, 128.0);
        return -wheelDeltaY * baseStep;
    }

    /// <summary>
    /// Добавляет импульс колёсика мыши: накапливает цель при последовательных прокрутках
    /// и мгновенно перенацеливается от текущей позиции при смене направления.
    /// </summary>
    public void AddWheelImpulse(double wheelDeltaY, double viewportHeight, double currentY, double maximumY)
    {
        MaximumY = Math.Max(0.0, maximumY);
        CurrentY = Math.Clamp(currentY, 0.0, MaximumY);
        var step = ComputeWheelStep(wheelDeltaY, viewportHeight);
        if (Math.Abs(step) < 0.001)
            return;

        if (!IsAnimating)
        {
            TargetY = Math.Clamp(CurrentY + step, 0.0, MaximumY);
        }
        else
        {
            var currentDir = Math.Sign(TargetY - CurrentY);
            var stepDir = Math.Sign(step);
            if (currentDir != 0 && stepDir != 0 && currentDir != stepDir)
            {
                // Мгновенная смена направления от фактической позиции без «докручивания» по старому вектору.
                TargetY = Math.Clamp(CurrentY + step, 0.0, MaximumY);
            }
            else
            {
                TargetY = Math.Clamp(TargetY + step, 0.0, MaximumY);
            }
        }

        IsAnimating = Math.Abs(TargetY - CurrentY) >= SettleThreshold;
        if (!IsAnimating)
            CurrentY = TargetY;
    }

    public void SetTarget(double currentY, double targetY, double maximumY)
    {
        MaximumY = Math.Max(0.0, maximumY);
        CurrentY = Math.Clamp(currentY, 0.0, MaximumY);
        TargetY = Math.Clamp(targetY, 0.0, MaximumY);
        IsAnimating = Math.Abs(TargetY - CurrentY) >= SettleThreshold;
        if (!IsAnimating)
            CurrentY = TargetY;
    }

    /// <summary>
    /// Продвигает позицию к цели по экспоненциальному затуханию.
    /// Возвращает true, пока движение продолжается.
    /// </summary>
    public bool Step(double dtSeconds)
    {
        if (!IsAnimating)
            return false;

        var clampedDt = Math.Clamp(dtSeconds, 0.0, MaxStepDtSeconds);
        var alpha = 1.0 - Math.Exp(-clampedDt * DampingRate);
        CurrentY += (TargetY - CurrentY) * alpha;

        if (Math.Abs(TargetY - CurrentY) < SettleThreshold)
        {
            CurrentY = TargetY;
            IsAnimating = false;
            return false;
        }

        return true;
    }

    public void Cancel(double snapToY)
    {
        CurrentY = Math.Clamp(snapToY, 0.0, Math.Max(0.0, MaximumY));
        TargetY = CurrentY;
        IsAnimating = false;
    }
}

internal interface ISmoothScrollViewport : IDisposable
{
    double OffsetY { get; }
    double ExtentHeight { get; }
    double ViewportHeight { get; }
    void SetOffsetY(double value);
    event EventHandler? OffsetChanged;
}

internal sealed class ScrollViewerViewport : ISmoothScrollViewport
{
    private readonly ScrollViewer _viewer;

    public ScrollViewerViewport(ScrollViewer viewer)
    {
        _viewer = viewer;
        _viewer.PropertyChanged += OnViewerPropertyChanged;
    }

    public double OffsetY => _viewer.Offset.Y;
    public double ExtentHeight => _viewer.Extent.Height;
    public double ViewportHeight => _viewer.Viewport.Height;

    public event EventHandler? OffsetChanged;

    public void SetOffsetY(double value) => _viewer.Offset = new Vector(_viewer.Offset.X, value);

    private void OnViewerPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == ScrollViewer.OffsetProperty)
            OffsetChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose() => _viewer.PropertyChanged -= OnViewerPropertyChanged;
}

/// <summary>
/// Compositor-синхронизированный контроллер плавной вертикальной прокрутки для <see cref="ScrollViewer"/>.
/// Оставляет нативной прокрутку с тачпада и прямое перетаскивание ползунка,
/// а колёсико мыши и клавиши PageUp/PageDown/Home/End сглаживает без рывков.
/// </summary>
public sealed class SmoothScrollController : IDisposable
{
    private readonly ScrollViewer? _viewer;
    private readonly ISmoothScrollViewport _viewport;
    private readonly Func<Action<TimeSpan>, bool> _tryRequestFrame;
    private readonly SmoothScrollState _state = new();
    private readonly string _perfLabel;
    private long _lastWheelTimestamp;
    private long _lastFrameTimestamp;
    private long _animStartTimestamp;
    private long _animFirstFrameTimestamp;
    private int _animFrameCount;
    private List<double>? _animDeltas;
    private bool _frameScheduled;
    private bool _isApplyingOwnOffset;
    private long _generation;
    private bool _disposed;

    public SmoothScrollController(ScrollViewer viewer, string perfLabel = "Scroll:Guide")
    {
        _viewer = viewer;
        _viewport = new ScrollViewerViewport(viewer);
        _perfLabel = perfLabel;
        _tryRequestFrame = RequestViewerFrame;
        _viewport.OffsetChanged += OnViewportOffsetChanged;
        _viewer.AddHandler(InputElement.PointerWheelChangedEvent, OnPointerWheelChanged, RoutingStrategies.Tunnel);
        _viewer.DetachedFromVisualTree += OnDetachedFromVisualTree;
    }

    internal SmoothScrollController(
        ISmoothScrollViewport viewport,
        string perfLabel,
        Func<Action<TimeSpan>, bool> tryRequestFrame)
    {
        _viewport = viewport;
        _perfLabel = perfLabel;
        _tryRequestFrame = tryRequestFrame;
        _viewport.OffsetChanged += OnViewportOffsetChanged;
    }

    public bool IsAnimating => _state.IsAnimating;
    public double TargetY => _state.TargetY;

    public void AnimateTo(double targetY)
    {
        if (_disposed)
            return;

        var maximum = Math.Max(0.0, _viewport.ExtentHeight - _viewport.ViewportHeight);
        var clampedTarget = Math.Clamp(targetY, 0.0, maximum);
        if (UiMotion.InstantMode)
        {
            Cancel();
            ApplyOffsetY(clampedTarget);
            return;
        }

        _state.SetTarget(_viewport.OffsetY, clampedTarget, maximum);
        if (_state.IsAnimating)
            EnsureLoopRunning();
        else
            ApplyOffsetY(clampedTarget);
    }

    public void Cancel()
    {
        _generation++;
        _frameScheduled = false;
        CompletePerfSample();
        _lastFrameTimestamp = 0;
        var currentY = _viewport.OffsetY;
        var maximum = Math.Max(0.0, _viewport.ExtentHeight - _viewport.ViewportHeight);
        _state.SetTarget(currentY, currentY, maximum);
    }

    private void OnPointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (_disposed || UiMotion.InstantMode)
            return;

        // Горизонтальная прокрутка или модификаторы (масштаб) отдаются нативному обработчику.
        if (Math.Abs(e.Delta.Y) < 0.0001 || Math.Abs(e.Delta.X) > Math.Abs(e.Delta.Y) || e.KeyModifiers != KeyModifiers.None)
            return;

        var now = Stopwatch.GetTimestamp();
        var dtMs = _lastWheelTimestamp == 0 ? 100.0 : (now - _lastWheelTimestamp) * 1000.0 / Stopwatch.Frequency;
        _lastWheelTimestamp = now;

        if (SmoothScrollState.IsLikelyTouchpadDelta(e.Delta.Y, dtMs))
        {
            Cancel();
            return;
        }

        var maximum = Math.Max(0.0, _viewport.ExtentHeight - _viewport.ViewportHeight);
        if (maximum <= 0.5)
            return;

        e.Handled = true;
        _state.AddWheelImpulse(e.Delta.Y, _viewport.ViewportHeight, _viewport.OffsetY, maximum);
        if (_state.IsAnimating)
            EnsureLoopRunning();
    }

    private void EnsureLoopRunning()
    {
        if (_frameScheduled || _disposed)
            return;

        var gen = ++_generation;
        _frameScheduled = true;
        _lastFrameTimestamp = 0;
        if (UiMotion.PerfSampleRecorded is not null)
        {
            _animStartTimestamp = Stopwatch.GetTimestamp();
            _animFirstFrameTimestamp = 0;
            _animFrameCount = 0;
            _animDeltas = new List<double>(32);
        }
        else
        {
            _animDeltas = null;
        }

        if (!_tryRequestFrame(_ => OnFrame(gen)))
        {
            _frameScheduled = false;
            _animDeltas = null;
            _animFrameCount = 0;
            ApplyOffsetY(_state.TargetY);
            _state.Cancel(_state.TargetY);
        }
    }

    private void OnFrame(long generation)
    {
        if (_disposed || generation != _generation)
            return;

        _frameScheduled = false;
        var now = Stopwatch.GetTimestamp();
        double dtSeconds;
        if (_lastFrameTimestamp == 0)
        {
            _animFirstFrameTimestamp = now;
            _lastFrameTimestamp = now;
            dtSeconds = 1.0 / 60.0;
        }
        else
        {
            var rawDtMs = (now - _lastFrameTimestamp) * 1000.0 / Stopwatch.Frequency;
            _lastFrameTimestamp = now;
            _animDeltas?.Add(rawDtMs);
            dtSeconds = rawDtMs / 1000.0;
        }

        _animFrameCount++;
        var keepGoing = _state.Step(dtSeconds);
        ApplyOffsetY(_state.CurrentY);

        if (!keepGoing)
        {
            CompletePerfSample();
            return;
        }

        _frameScheduled = true;
        if (!_tryRequestFrame(_ => OnFrame(generation)))
        {
            _frameScheduled = false;
            CompletePerfSample();
        }
    }

    private bool RequestViewerFrame(Action<TimeSpan> callback)
    {
        var topLevel = _viewer is null ? null : TopLevel.GetTopLevel(_viewer);
        if (topLevel is null)
            return false;

        topLevel.RequestAnimationFrame(callback);
        return true;
    }

    private void ApplyOffsetY(double value)
    {
        _isApplyingOwnOffset = true;
        try
        {
            _viewport.SetOffsetY(value);
        }
        finally
        {
            _isApplyingOwnOffset = false;
        }
    }

    private void CompletePerfSample()
    {
        if (_animDeltas is null || _animFrameCount <= 0)
            return;

        var sample = UiMotion.BuildPerfSample(
            _perfLabel,
            _animFrameCount,
            _animFirstFrameTimestamp,
            _lastFrameTimestamp,
            _animStartTimestamp,
            _animDeltas);
        _animDeltas = null;
        _animFrameCount = 0;
        UiMotion.PerfSampleRecorded?.Invoke(sample);
    }

    private void OnViewportOffsetChanged(object? sender, EventArgs e)
    {
        if (_disposed || _isApplyingOwnOffset)
            return;

        Cancel();
    }

    private void OnDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e) => Cancel();

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        Cancel();
        _viewport.OffsetChanged -= OnViewportOffsetChanged;
        _viewport.Dispose();
        if (_viewer is not null)
        {
            _viewer.RemoveHandler(InputElement.PointerWheelChangedEvent, OnPointerWheelChanged);
            _viewer.DetachedFromVisualTree -= OnDetachedFromVisualTree;
        }
    }
}
