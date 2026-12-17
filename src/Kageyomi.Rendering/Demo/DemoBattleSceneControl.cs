
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Kageyomi.Rendering.Controls;

namespace Kageyomi.Rendering.Demo;

public sealed class DemoBattleSceneControl : BattleSceneControl
{
    private const int ResizePauseMs = 150;

    private int _frameIndex;
    private long _lastResizeTimestamp;

    private readonly DispatcherTimer _timer = new()
    {
        Interval = TimeSpan.FromSeconds(
            1.0 / DemoFrameProvider.FramesPerSecond)
    };

    public DemoBattleSceneControl()
    {
        _timer.Tick += OnTick;
        SizeChanged += OnSceneSizeChanged;
    }

    protected override void OnAttachedToVisualTree(
        VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);

        _frameIndex = 0;
        _lastResizeTimestamp = Stopwatch.GetTimestamp();

        Frame = DemoFrameProvider.GetFrame(_frameIndex);

        if (!Design.IsDesignMode)
            _timer.Start();
    }

    protected override void OnDetachedFromVisualTree(
        VisualTreeAttachmentEventArgs e)
    {
        _timer.Stop();

        base.OnDetachedFromVisualTree(e);
    }

    private void OnSceneSizeChanged(
        object? sender, SizeChangedEventArgs e)
    {
        _lastResizeTimestamp = Stopwatch.GetTimestamp();
    }

    private void OnTick(object? sender, EventArgs e)
    {
        // Не продвигаем воспроизведение,
        // пока пользователь изменяет размер окна.
        if (Stopwatch.GetElapsedTime(_lastResizeTimestamp)
            .TotalMilliseconds < ResizePauseMs)
        {
            return;
        }

        // Продвигаемся строго на один кадр.
        _frameIndex =
            (_frameIndex + 1) % DemoFrameProvider.FrameCount;

        Frame = DemoFrameProvider.GetFrame(_frameIndex);
    }
}
