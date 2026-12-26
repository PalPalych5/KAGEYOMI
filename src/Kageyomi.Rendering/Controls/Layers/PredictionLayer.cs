using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Kageyomi.Core;
using Kageyomi.Rendering.Geometry;
using Kageyomi.Rendering.Models;
using Kageyomi.Rendering.Renderers;

namespace Kageyomi.Rendering.Controls.Layers;

/// <summary>
/// Независимый визуальный просмотр кадров гипотезы. Никогда не меняет живой кадр
/// сцены, эффекты или камеру; не запускает симуляцию.
/// </summary>
internal sealed class PredictionLayer : Control
{
    private static readonly IBrush BlueTrace = new SolidColorBrush(Color.FromArgb(145, 153, 212, 236));
    private static readonly IBrush RedTrace = new SolidColorBrush(Color.FromArgb(145, 236, 159, 150));
    private static readonly IPen BluePen = new Pen(BlueTrace, 1.8);
    private static readonly IPen RedPen = new Pen(RedTrace, 1.8);

    // Половинная скорость: даже короткие удары читаются в цикле прогноза.
    private const int FramesPerTick = 1;
    private const int EndHoldTicks = 12;
    private const double ForecastEffectOpacity = 0.55;
    private readonly FighterRenderer _renderer = new();
    private readonly FrameEffectsRenderer _effects = new();
    private readonly DispatcherTimer _timer = new()
    {
        Interval = TimeSpan.FromSeconds(2.0 / SimulationConstants.FramesPerSecond)
    };
    private RenderFrameTimeline? _timeline;
    private RenderFrame _baseFrame;
    private CoordinateTransform _camera;
    private int _offset;
    private int _holdTicks;
    private bool _attached;
    private Trace? _bluePath;
    private Trace? _redPath;

    private sealed record Trace(StreamGeometry Geometry, Point Endpoint);

    public PredictionLayer()
    {
        IsHitTestVisible = false;
        _timer.Tick += (_, _) => Advance();
        AttachedToVisualTree += (_, _) =>
        {
            _attached = true;
            if (_timeline is not null)
                _timer.Start();
        };
        DetachedFromVisualTree += (_, _) =>
        {
            _attached = false;
            _timer.Stop();
        };
    }

    internal bool HasPrediction => _timeline is not null;

    internal void UpdatePrediction(RenderFrame baseFrame, IReadOnlyList<FrameSnapshot>? snapshots)
    {
        Clear();
        if (snapshots is not { Count: > 0 })
            return;

        try
        {
            // Полная последовательная проекция от уже показанной позы: ноги, ткань,
            // переходы и ориентация совпадают с обычным воспроизведением.
            _timeline = RenderFrameTimeline.Build(snapshots, baseFrame);
        }
        catch (ArgumentException ex) when (ex is not ArgumentNullException)
        {
            // Запоздалый либо разорванный прогноз не отображаем.
            return;
        }

        _baseFrame = baseFrame;
        RebuildPaths();
        if (_attached)
            _timer.Start();
        InvalidateVisual();
    }

    internal void Clear()
    {
        if (_timer.IsEnabled)
            _timer.Stop();
        _offset = 0;
        _holdTicks = 0;
        if (_timeline is null)
            return;

        _timeline = null;
        _bluePath = null;
        _redPath = null;
        InvalidateVisual();
    }

    internal void UpdateCamera(in CoordinateTransform camera)
    {
        _camera = camera;
        if (_timeline is not null)
        {
            RebuildPaths();
            InvalidateVisual();
        }
    }

    private void RebuildPaths()
    {
        if (!_camera.IsValid || _timeline is not { } timeline)
        {
            _bluePath = null;
            _redPath = null;
            return;
        }

        _bluePath = BuildTrajectory(timeline, true);
        _redPath = BuildTrajectory(timeline, false);
    }

    private void Advance()
    {
        if (_timeline is not { } timeline)
            return;

        if (_offset < timeline.Count - 1)
            _offset = Math.Min(timeline.Count - 1, _offset + FramesPerTick);
        else if (++_holdTicks >= EndHoldTicks)
        {
            _offset = 0;
            _holdTicks = 0;
        }
        else
            return;

        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (!_camera.IsValid || _timeline is not { } timeline)
            return;

        DrawTrajectory(context, _bluePath, BluePen, BlueTrace);
        DrawTrajectory(context, _redPath, RedPen, RedTrace);

        var frame = timeline.GetFrame(timeline.FirstFrameIndex + _offset);
        _renderer.DrawGhost(context, in _camera, frame.Player1, true);
        _renderer.DrawGhost(context, in _camera, frame.Player2, false);

        // Те же мазки, снаряды и эффекты контакта, что и в бою.
        // Прозрачность отличает гипотезу от уже произошедших событий.
        using (context.PushOpacity(ForecastEffectOpacity))
            _effects.Draw(context, in _camera, in frame, _baseFrame.FrameIndex);
    }

    private static void DrawTrajectory(DrawingContext context, Trace? trace, IPen pen, IBrush brush)
    {
        if (trace is null)
            return;
        context.DrawGeometry(null, pen, trace.Geometry);
        context.DrawEllipse(brush, null, trace.Endpoint, 3, 3);
    }

    private Trace? BuildTrajectory(RenderFrameTimeline timeline, bool playerOne)
    {
        var start = playerOne ? _baseFrame.Player1 : _baseFrame.Player2;
        Point previous = _camera.ToScreen(start.X, start.Y + 0.06);
        var geometry = new StreamGeometry();
        bool moved = false;
        using (var path = geometry.Open())
        {
            path.BeginFigure(previous, false);
            for (int i = 0; i < timeline.Count; i++)
            {
                var frame = timeline.GetFrame(timeline.FirstFrameIndex + i);
                var fighter = playerOne ? frame.Player1 : frame.Player2;
                Point point = _camera.ToScreen(fighter.X, fighter.Y + 0.06);
                if (point == previous)
                    continue;
                path.LineTo(point);
                previous = point;
                moved = true;
            }
            path.EndFigure(false);
        }

        return moved ? new Trace(geometry, previous) : null;
    }
}
