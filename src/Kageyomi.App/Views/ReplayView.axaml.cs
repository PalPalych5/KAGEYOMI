using System;
using System.Diagnostics;
using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Kageyomi.App.ViewModels;

namespace Kageyomi.App.Views;

public partial class ReplayView : UserControl
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly Stopwatch _clock = new();
    private IPointer? _cameraPointer;
    private double _cameraX;
    private ReplayViewModel? _model;
    private bool _attached;

    public ReplayView()
    {
        InitializeComponent();
        _timer.Tick += (_, _) =>
        {
            var elapsed = _clock.Elapsed;
            _clock.Restart();
            if (_model is { IsPlaying: true } model)
                model.Advance(elapsed, frame => ReplayScene.Frame = frame);
        };
        AttachedToVisualTree += (_, _) =>
        {
            _attached = true;
            ReplayScene.EnvironmentLayers = SakuraArena.Layers;
            AttachModel();
        };
        DetachedFromVisualTree += (_, _) => Stop();
        DataContextChanged += (_, _) =>
        {
            if (_attached) AttachModel();
        };

        ReplayScene.PointerWheelChanged += (_, e) =>
        {
            ReplayScene.ZoomAt(e.Delta.Y, e.GetPosition(ReplayScene).X);
            e.Handled = true;
        };
        ReplayScene.PointerPressed += (_, e) =>
        {
            if (_cameraPointer is not null || e.Pointer.Type != PointerType.Mouse ||
                !e.GetCurrentPoint(ReplayScene).Properties.IsLeftButtonPressed) return;
            _cameraPointer = e.Pointer;
            _cameraX = e.GetPosition(ReplayScene).X;
            e.Pointer.Capture(ReplayScene);
            e.Handled = true;
        };
        ReplayScene.PointerMoved += (_, e) =>
        {
            if (e.Pointer != _cameraPointer) return;
            double x = e.GetPosition(ReplayScene).X;
            ReplayScene.PanBy(x - _cameraX);
            _cameraX = x;
            e.Handled = true;
        };
        ReplayScene.PointerReleased += (_, e) =>
        {
            if (e.Pointer != _cameraPointer || e.InitialPressMouseButton != MouseButton.Left) return;
            ReleaseCameraPointer();
            e.Handled = true;
        };
        ReplayScene.PointerCaptureLost += (_, e) =>
        {
            if (e.Pointer == _cameraPointer) _cameraPointer = null;
        };
    }

    public event EventHandler<RoutedEventArgs>? CloseRequested;

    public void FocusInitial() => PlayPauseButton.Focus();

    private void AttachModel()
    {
        DetachModel();
        _model = DataContext as ReplayViewModel;
        if (_model is not { } model) return;
        ReplayScene.Frame = model.VisualFrame;
        ReplayScene.ResetCamera();
        model.PropertyChanged += OnModelPropertyChanged;
        SyncPlaybackTimer();
    }

    private void OnModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_model is not { } model) return;
        if (e.PropertyName == nameof(ReplayViewModel.VisualFrame))
            ReplayScene.Frame = model.VisualFrame;
        else if (e.PropertyName == nameof(ReplayViewModel.IsPlaying))
            SyncPlaybackTimer();
    }

    private void SyncPlaybackTimer()
    {
        if (_model is { IsPlaying: true })
        {
            _clock.Restart();
            _timer.Start();
        }
        else
        {
            _timer.Stop();
            _clock.Stop();
        }
    }

    private void DetachModel()
    {
        if (_model is not null)
        {
            _model.PropertyChanged -= OnModelPropertyChanged;
            _model.Pause();
            _model = null;
        }
        _timer.Stop();
        _clock.Stop();
    }

    internal void Stop()
    {
        _attached = false;
        ReleaseCameraPointer();
        DetachModel();
        ReplayScene.EnvironmentLayers = [];
    }

    private void ReleaseCameraPointer()
    {
        var pointer = _cameraPointer;
        _cameraPointer = null;
        pointer?.Capture(null);
    }

    private void OnPlayPause(object? sender, RoutedEventArgs e)
    {
        _clock.Restart();
        if (DataContext is ReplayViewModel model) model.TogglePlayback();
    }

    private void OnRestart(object? sender, RoutedEventArgs e)
    {
        _clock.Restart();
        if (DataContext is ReplayViewModel model) model.Restart();
    }

    private void OnResetCamera(object? sender, RoutedEventArgs e) => ReplayScene.ResetCamera();
    private void OnClose(object? sender, RoutedEventArgs e) => CloseRequested?.Invoke(this, e);
}
