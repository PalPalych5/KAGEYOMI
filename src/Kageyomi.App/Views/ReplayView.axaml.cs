using System;
using System.Diagnostics;
using System.ComponentModel;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Kageyomi.App.Models;
using Kageyomi.App.ViewModels;
using Kageyomi.App.Views.Ui;

namespace Kageyomi.App.Views;

public partial class ReplayView : UserControl
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly Stopwatch _clock = new();
    private IPointer? _cameraPointer;
    private double _cameraX;
    private ReplayViewModel? _model;
    private bool _attached;
    private bool _environmentDetached;
    private bool _syncingSpeed;
    private string? _hudBreakpoint;
    private bool? _compact;
    private IReadOnlyList<BattleHistoryEntry>? _renderedHistory;

    public ReplayView()
    {
        InitializeComponent();
        SizeChanged += (_, e) => UpdateLayoutForWidth(e.NewSize.Width);
        Speed0.IsCheckedChanged += OnSpeedChecked;
        Speed1.IsCheckedChanged += OnSpeedChecked;
        Speed2.IsCheckedChanged += OnSpeedChecked;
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
            if (!_environmentDetached)
            {
                // Пейзаж лежит под HUD, как на боевом экране; камера работает только в строке арены.
                _environmentDetached = true;
                EnvironmentHost.Child = ReplayScene.DetachEnvironment();
            }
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
        SyncSpeed();
        RebuildChronicle();
        if (Bounds.Width > 0) UpdateLayoutForWidth(Bounds.Width);
    }

    private void OnModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_model is not { } model) return;
        if (e.PropertyName == nameof(ReplayViewModel.VisualFrame))
            ReplayScene.Frame = model.VisualFrame;
        else if (e.PropertyName == nameof(ReplayViewModel.IsPlaying))
            SyncPlaybackTimer();
        else if (e.PropertyName == nameof(ReplayViewModel.SpeedIndex))
            SyncSpeed();
        else if (e.PropertyName == nameof(ReplayViewModel.BattleHistory))
            RebuildChronicle();
    }

    private void UpdateLayoutForWidth(double width)
    {
        if (width <= 0) return;
        var hud = HudLayout.Compute(width);
        if (_hudBreakpoint != hud.BreakpointClass)
        {
            _hudBreakpoint = hud.BreakpointClass;
            Classes.Set("hud-xl", hud.BreakpointClass == "hud-xl");
            Classes.Set("hud-lg", hud.BreakpointClass == "hud-lg");
            Classes.Set("hud-md", hud.BreakpointClass == "hud-md");
            Classes.Set("hud-sm", hud.BreakpointClass == "hud-sm");
        }
        HudBar.ColumnDefinitions[0].Width = new GridLength(hud.LeftReserve);
        HudBar.ColumnDefinitions[2].Width = new GridLength(hud.RightReserve);

        bool compact = width < 1000;
        if (_compact != compact)
        {
            _compact = compact;
            Classes.Set("compact", compact);
            RebuildChronicle(force: true);
        }
    }

    private void SyncSpeed()
    {
        if (_model is not { } model) return;
        _syncingSpeed = true;
        try
        {
            Speed0.IsChecked = model.SpeedIndex == 0;
            Speed1.IsChecked = model.SpeedIndex == 1;
            Speed2.IsChecked = model.SpeedIndex == 2;
        }
        finally
        {
            _syncingSpeed = false;
        }
    }

    private void OnSpeedChecked(object? sender, RoutedEventArgs e)
    {
        if (_syncingSpeed || _model is not { } model) return;
        if (sender is RadioButton { IsChecked: true, Tag: string tag } && int.TryParse(tag, out int index))
            model.SpeedIndex = index;
    }

    private void RebuildChronicle(bool force = false)
    {
        var history = _model?.BattleHistory;
        if (!force && ReferenceEquals(history, _renderedHistory)) return;
        _renderedHistory = history;
        ChronicleEntries.Children.Clear();
        bool any = history is { Count: > 0 };
        ChronicleEmptyText.IsVisible = !any;
        if (!any) return;
        // В модели порядок хронологический; как и на боевом экране, новое событие показываем сверху.
        for (int i = history!.Count - 1; i >= 0; i--)
        {
            var line = new BattleHistoryLine(_compact == true, inlineDamage: true) { Entry = history[i], ShowSeparator = false };
            line.ApplyFontFamily(FontFamily);
            ChronicleEntries.Children.Add(line);
        }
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
