using Avalonia;
using Avalonia.Controls;
using Kageyomi.Core;
using Kageyomi.Rendering.Controls.Layers;
using Kageyomi.Rendering.Models;
using Kageyomi.Rendering.Geometry;

namespace Kageyomi.Rendering.Controls;

public class BattleSceneControl : Grid
{
    private readonly EnvironmentLayer _environment = new();
    private readonly ArenaLayer _arenaLayer = new();
    private readonly FighterLayer _fighterLayer = new();
    private readonly PredictionLayer _predictionLayer = new();
    private readonly EffectsLayer _effectsLayer = new();

    private double _horizontalPan;
    private double _zoom = CoordinateTransform.StartZoom;
    private bool _automatic = true;
    private CoordinateTransform _camera;

    internal bool IsAutomaticCamera => _automatic;
    internal CoordinateTransform Camera => _camera;
    internal bool HasPrediction => _predictionLayer.HasPrediction;

    // Предыдущая проекция именно Core, не демонстрационный Frame.
    // Храним между окнами решений; сбрасываем при разрыве последовательности.
    private RenderFrame? _lastSnapshotFrame;

    public static readonly StyledProperty<bool> ShowGridProperty =
        AvaloniaProperty.Register<BattleSceneControl, bool>(nameof(ShowGrid), false);

    public bool ShowGrid
    {
        get => GetValue(ShowGridProperty);
        set => SetValue(ShowGridProperty, value);
    }

    public IReadOnlyList<ArenaPlane> EnvironmentLayers
    {
        get => _environment.Planes;
        set
        {
            _environment.Planes = value;
            _environment.InvalidateVisual();
        }
    }

    public void PanBy(double screenDelta)
    {
        if (!_camera.IsValid || !double.IsFinite(screenDelta) || screenDelta == 0)
            return;

        _automatic = false;
        _horizontalPan -= screenDelta / _camera.Scale;
        UpdateCamera(Frame);
    }

    public void ZoomAt(double wheelDelta, double viewportX)
    {
        if (!_camera.IsValid || !double.IsFinite(wheelDelta) || wheelDelta == 0 || !double.IsFinite(viewportX))
            return;

        var minimum = Math.Min(_zoom, CoordinateTransform.OverviewZoom(
            Bounds.Width, _camera.Scale / _zoom, _camera.ArenaWidth));
        var zoom = Math.Clamp(_zoom * Math.Pow(1.15, wheelDelta),
            minimum, CoordinateTransform.MaxZoom);
        if (zoom == _zoom)
            return;

        // Прокрутка за пределами масштаба не отключает автокамеру.
        _automatic = false;
        var cursorOffset = viewportX - Bounds.Width / 2;
        _horizontalPan += cursorOffset / _camera.Scale * (1 - _zoom / zoom);
        _zoom = zoom;
        UpdateCamera(Frame);
    }

    public void ResetCamera()
    {
        _horizontalPan = 0;
        _automatic = true;
        _zoom = CoordinateTransform.StartZoom;
        UpdateCamera(Frame);
    }

    /// <summary>
    /// Входной снимок кадра для App. При изменении <see cref="Snapshot"/> на новое ненулевое значение
    /// (<c>!Equals(oldValue, newValue)</c>) он проецируется в <see cref="Frame"/> через
    /// <see cref="RenderFrameAdapter"/>. Присваивание <c>null</c> сохраняет последний
    /// отрисованный кадр и сбрасывает историю проекции. Повторное присваивание того же значения
    /// <see cref="FrameSnapshot"/> не вызывает уведомление Avalonia об изменении свойства и не
    /// перепроецирует <see cref="Frame"/>. Не смешивайте <see cref="Snapshot"/> и <see cref="Frame"/> в обычной работе.
    /// </summary>
    public static readonly StyledProperty<FrameSnapshot?> SnapshotProperty =
        AvaloniaProperty.Register<BattleSceneControl, FrameSnapshot?>(nameof(Snapshot));

    /// <summary>
    /// Входной снимок кадра для App. Изменение свойства на другое ненулевое значение проецирует его
    /// в <see cref="Frame"/>; присваивание <c>null</c> не меняет отображаемый кадр.
    /// </summary>
    public FrameSnapshot? Snapshot
    {
        get => GetValue(SnapshotProperty);
        set => SetValue(SnapshotProperty, value);
    }

    /// <summary>
    /// Низкоуровневый вход кадра для автономной разработки и демонстрации Rendering.
    /// Прямое присваивание перекрывает отображаемый кадр до следующего изменения <see cref="Snapshot"/>
    /// на другое ненулевое значение (либо сброса в <c>null</c> и повторного присваивания).
    /// Не смешивайте <see cref="Frame"/> и <see cref="Snapshot"/> в обычной работе.
    /// </summary>
    public static readonly StyledProperty<RenderFrame> FrameProperty =
        AvaloniaProperty.Register<BattleSceneControl, RenderFrame>(
            nameof(Frame),
            defaultValue: new RenderFrame(
                FrameIndex: 0,
                WorldLeft: -6,
                WorldRight: 6,
                WorldFloorY: 0,
                ArenaHeight: 6,
                Player1: new RenderFighter(-1.5, 0, 1),
                Player2: new RenderFighter(1.5, 0, -1)));

    /// <summary>
    /// Низкоуровневый вход кадра. Прямая запись этого свойства перекрывает отображаемый кадр
    /// до следующего изменения <see cref="Snapshot"/> на другое ненулевое значение.
    /// </summary>
    public RenderFrame Frame
    {
        get => GetValue(FrameProperty);
        set => SetValue(FrameProperty, value);
    }

    /// <summary>Снимки гипотетического будущего. Не заменяют авторитетный Frame или Snapshot.</summary>
    public static readonly StyledProperty<IReadOnlyList<FrameSnapshot>?> PredictionFramesProperty =
        AvaloniaProperty.Register<BattleSceneControl, IReadOnlyList<FrameSnapshot>?>(nameof(PredictionFrames));

    public IReadOnlyList<FrameSnapshot>? PredictionFrames
    {
        get => GetValue(PredictionFramesProperty);
        set => SetValue(PredictionFramesProperty, value);
    }

    public BattleSceneControl()
    {
        // Порядок добавления определяет порядок наложения слоёв.
        Children.Add(_environment);
        Children.Add(_arenaLayer);
        Children.Add(_fighterLayer);
        Children.Add(_predictionLayer);
        Children.Add(_effectsLayer);

        ClipToBounds = true;
        UpdateLayers(default, Frame);
    }

    /// <summary>
    /// Передаёт фон внешнему контейнеру для размещения под HUD. Без вызова
    /// автономная сцена рисует фон в собственных границах, как и в демо.
    /// </summary>
    public Control DetachEnvironment()
    {
        Children.Remove(_environment);
        return _environment;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == SnapshotProperty)
        {
            _predictionLayer?.Clear();
            if (Snapshot is { } snapshot)
                ApplySnapshot(snapshot);
            else
                _lastSnapshotFrame = null;
        }

        if (change.Property == PredictionFramesProperty && _predictionLayer is not null)
            _predictionLayer.UpdatePrediction(Frame, PredictionFrames);

        if (change.Property == ShowGridProperty && _arenaLayer is not null)
            UpdateCamera(Frame, track: false);

        if (change.Property == FrameProperty &&
            _arenaLayer is not null &&
            _fighterLayer is not null &&
            _effectsLayer is not null)
        {
            _predictionLayer?.Clear();
            UpdateLayers(change.GetOldValue<RenderFrame>(), Frame);
        }
    }

    private void ApplySnapshot(FrameSnapshot snapshot)
    {
        var frame = RenderFrameAdapter.FromSnapshot(snapshot, _lastSnapshotFrame);
        _lastSnapshotFrame = frame;
        SetCurrentValue(FrameProperty, frame);
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        UpdateCamera(Frame);
    }

    private void UpdateLayers(in RenderFrame previous, in RenderFrame frame)
    {
        bool arenaChanged = previous.WorldLeft != frame.WorldLeft || previous.WorldRight != frame.WorldRight ||
            previous.WorldFloorY != frame.WorldFloorY || previous.ArenaHeight != frame.ArenaHeight;
        if (arenaChanged || _automatic)
        {
            bool consecutive = !arenaChanged && (long)frame.FrameIndex == (long)previous.FrameIndex + 1;
            // Даже неподвижные бойцы получают следующие кадры: камера должна
            // успеть прийти к цели. При перемотке/сбросе истории сразу кадрируем заново.
            UpdateCamera(frame, smooth: consecutive, skipUnchanged: !arenaChanged);
        }

        _fighterLayer.UpdateFrame(in frame);
        _effectsLayer.UpdateFrame(in frame);
    }

    private void UpdateCamera(in RenderFrame frame, bool smooth = false,
        bool track = true, bool skipUnchanged = false)
    {
        var previousCamera = _camera;
        if (_automatic && track && AutomaticCamera.TryCalculate(Bounds.Size, in frame, out var target))
        {
            if (smooth && _camera.IsValid)
                target = AutomaticCamera.Advance(Bounds.Size, in frame,
                    new CameraTarget(_horizontalPan, _zoom), target);
            _zoom = target.Zoom;
            _horizontalPan = target.Pan;
        }

        _camera = CreateCamera(frame);
        if (_camera.IsValid)
        {
            var visibleWidth = Bounds.Width / _camera.Scale;
            var limit = AutomaticCamera.PanLimit(frame.ArenaWidth, visibleWidth);
            var pan = Math.Clamp(_horizontalPan, -limit, limit);
            if (pan != _horizontalPan)
            {
                _horizontalPan = pan;
                _camera = CreateCamera(frame);
            }
        }

        // При установившейся камере не перерисовываем фон на каждом Wait.
        // Изменение размера, сетки и ручное управление проходят без этой оптимизации.
        if (skipUnchanged && previousCamera.IsValid && _camera.IsValid &&
            previousCamera.Scale == _camera.Scale && previousCamera.Left == _camera.Left &&
            previousCamera.GroundY == _camera.GroundY)
            return;

        _environment.UpdateCamera(_camera, Bounds.Height, _zoom);
        _arenaLayer.UpdateCamera(_camera, ShowGrid);
        _fighterLayer.UpdateCamera(_camera);
        _predictionLayer.UpdateCamera(_camera);
        _effectsLayer.UpdateCamera(_camera);
    }

    private CoordinateTransform CreateCamera(in RenderFrame frame)
    {
        return CoordinateTransform.ForViewport(Bounds.Size, frame.WorldLeft, frame.WorldRight,
            frame.WorldFloorY, frame.ArenaHeight, _horizontalPan, _zoom);
    }
}
