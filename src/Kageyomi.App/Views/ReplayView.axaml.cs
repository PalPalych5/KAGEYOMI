using System;
using System.Diagnostics;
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

    public ReplayView()
    {
        InitializeComponent();
        _timer.Tick += (_, _) =>
        {
            var elapsed = _clock.Elapsed;
            _clock.Restart();
            if (DataContext is ReplayViewModel model && model.IsPlaying)
                model.Advance(elapsed);
        };
        AttachedToVisualTree += (_, _) =>
        {
            ReplayScene.EnvironmentLayers = SakuraArena.Layers;
            _clock.Restart();
            _timer.Start();
        };
        DetachedFromVisualTree += (_, _) => Stop();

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

    internal void Stop()
    {
        ReleaseCameraPointer();
        _timer.Stop();
        _clock.Stop();
        if (DataContext is ReplayViewModel model) model.Pause();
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
