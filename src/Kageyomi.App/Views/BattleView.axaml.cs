using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ReactiveUI.Primitives;
using Kageyomi.App.Audio;
using Kageyomi.App.ViewModels;
using Kageyomi.App.Views.Ui;
using Avalonia.Controls;
using Avalonia.Data.Converters;

namespace Kageyomi.App.Views;

public partial class BattleView : UserControl
{
    internal static bool EnableInputCoalescing { get; set; } = false;
    internal static bool EnableResizeGuard { get; set; } = true;

    private bool _confirmOnSpaceRelease;
    private IPointer? _movementPointer;
    private IPointer? _cameraPointer;
    private double _cameraPointerX;
    private bool _cameraDragged;
    private double _pendingPanDelta;
    private double _pendingZoomDelta;
    private double _pendingZoomX;
    private bool _cameraFlushScheduled;
    private double _lastActionWidth = -1;
    private double _lastTileWidth = -1;
    private double _lastExpandedWidth = -1;
    private double _lastSuperWidth = -1;
    private string? _lastHudBreakpoint;
    private double _lastLeftReserve = -1;
    private double _lastRightReserve = -1;
    private bool? _lastWide;
    private bool? _lastCompact;
    private bool? _lastCompactCatalog;
    private bool? _lastMediumCatalog;
    private bool? _lastNarrowMediumCatalog;
    private BattleViewModel? _observedBattle;
    private double _lastActionLayoutWidth = -1;
    private double _lastTopRowWidth = -1;
    private double _lastHistoryWidth = -1;
    private double _lastHistoryGap = -1;
    private double _lastHistoryColumnWidth = -1;
    private double _lastTopRowHeight = -1;
    private bool? _lastStackContexts;
    private bool? _lastHistoryCompact;
    private bool _rebuildingHistoryEntries;
    private bool _lastInputWasPointer;
    private bool _suppressActionTooltip;
    private readonly UiMotion.TransitionTokenSource _actionRevealTokens = new();

    public BattleView()
    {
        InitializeComponent();
        BattleScene.EnvironmentLayers = SakuraArena.Layers;
        EnvironmentHost.Child = BattleScene.DetachEnvironment();
        AddHandler(KeyDownEvent, OnCancelKey, RoutingStrategies.Tunnel);
        AddHandler(KeyDownEvent, OnBattleKeyDown, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerPressedEvent, OnBattlePointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        BattleSceneHost.PointerMoved += OnArenaPointerMoved;
        BattleSceneHost.PointerWheelChanged += (_, e) =>
        {
            if (e.Delta.Y == 0)
                return;
            QueueCameraZoom(e.Delta.Y, e.GetPosition(BattleSceneHost).X);
            e.Handled = true;
        };
        BattleSceneHost.PointerReleased += OnArenaPointerReleased;
        BattleSceneHost.PointerCaptureLost += (_, e) =>
        {
            if (_cameraPointer == e.Pointer)
                _cameraPointer = null;
        };
        DataContextChanged += (_, _) =>
        {
            AttachBattleModel();
            ResetCameraAndPendingInput();
            if (Bounds.Width > 0)
                UpdateLayoutForWidth(Bounds.Width);
        };
        MovementAxis.AddHandler(PointerPressedEvent, BeginMovementDrag, RoutingStrategies.Tunnel);
        MovementAxis.AddHandler(PointerMovedEvent, DragMovement, RoutingStrategies.Tunnel);
        MovementAxis.AddHandler(PointerReleasedEvent, EndMovementDrag, RoutingStrategies.Tunnel);
        MovementAxis.PointerCaptureLost += (_, e) =>
        {
            if (_movementPointer == e.Pointer) _movementPointer = null;
        };
        SizeChanged += (_, args) => UpdateLayoutForWidth(args.NewSize.Width);
        LayoutUpdated += (_, _) => UpdateFrameAdvantagePosition();
        ActionLayout.PropertyChanged += (_, args) =>
        {
            if (args.Property != IsVisibleProperty)
                return;
            if (ActionLayout.IsVisible && this.IsAttachedToVisualTree() && !UiMotion.InstantMode)
                TriggerActionLayoutReveal();
            else
            {
                _actionRevealTokens.Cancel();
                UiMotion.ResetVisualState(ActionLayout, 1.0);
            }
        };
        DetachedFromVisualTree += (_, _) =>
        {
            _actionRevealTokens.Cancel();
            UiMotion.ResetVisualState(ActionLayout, 1.0);
        };
        LostFocus += (_, args) =>
        {
            if (ReferenceEquals(args.Source, this))
                _confirmOnSpaceRelease = false;
        };
    }

    public event EventHandler<RoutedEventArgs>? MenuRequested;
    public event EventHandler<RoutedEventArgs>? ReturnToMenuRequested;

    private void OnReturnToMenuFromTerminal(object? sender, RoutedEventArgs e) =>
        ReturnToMenuRequested?.Invoke(this, e);

    internal void ReleaseArenaLayers() => BattleScene.EnvironmentLayers = [];

    private void UpdateLayoutForWidth(double width)
    {
        if (width <= 0) return;

        var wide = width >= 1500;
        if (!EnableResizeGuard || _lastWide != wide) { _lastWide = wide; Classes.Set("wide", wide); }
        var compact = width < 1000;
        if (!EnableResizeGuard || _lastCompact != compact) { _lastCompact = compact; Classes.Set("compact", compact); }
        var compactCatalog = width < 1080;
        if (!EnableResizeGuard || _lastCompactCatalog != compactCatalog) { _lastCompactCatalog = compactCatalog; Classes.Set("compact-catalog", compactCatalog); }
        var mediumCatalog = width >= 1080 && width < 1360;
        if (!EnableResizeGuard || _lastMediumCatalog != mediumCatalog) { _lastMediumCatalog = mediumCatalog; Classes.Set("medium-catalog", mediumCatalog); }

        var hud = HudLayout.Compute(width);
        if (!EnableResizeGuard || _lastHudBreakpoint != hud.BreakpointClass)
        {
            _lastHudBreakpoint = hud.BreakpointClass;
            Classes.Set("hud-xl", hud.BreakpointClass == "hud-xl");
            Classes.Set("hud-lg", hud.BreakpointClass == "hud-lg");
            Classes.Set("hud-md", hud.BreakpointClass == "hud-md");
            Classes.Set("hud-sm", hud.BreakpointClass == "hud-sm");
        }
        if (!EnableResizeGuard || _lastLeftReserve != hud.LeftReserve)
        {
            _lastLeftReserve = hud.LeftReserve;
            HudBar.ColumnDefinitions[0].Width = new GridLength(hud.LeftReserve);
        }
        if (!EnableResizeGuard || _lastRightReserve != hud.RightReserve)
        {
            _lastRightReserve = hud.RightReserve;
            HudBar.ColumnDefinitions[2].Width = new GridLength(hud.RightReserve);
        }

        var deckLayout = BattleDeckLayout.Compute(width, _observedBattle?.HasBattleHistory == true);
        bool historyLayoutChanged = false;
        if (!EnableResizeGuard || _lastTopRowHeight != deckLayout.TopRowHeight)
        {
            _lastTopRowHeight = deckLayout.TopRowHeight;
            DecisionTopRow.Height = deckLayout.TopRowHeight;
        }
        if (!EnableResizeGuard || _lastStackContexts != deckLayout.StackContexts)
        {
            _lastStackContexts = deckLayout.StackContexts;
            ContextGroups.Classes.Set("stacked", deckLayout.StackContexts);
            BattleHistoryPanel.Classes.Set("stacked", deckLayout.StackContexts);
            historyLayoutChanged = true;
        }
        if (!EnableResizeGuard || _lastHistoryCompact != deckLayout.HistoryCompact)
        {
            _lastHistoryCompact = deckLayout.HistoryCompact;
            BattleHistoryPanel.Classes.Set("compact-history", deckLayout.HistoryCompact);
            historyLayoutChanged = true;
        }
        var actionWidth = deckLayout.ActionWidth;
        if (!EnableResizeGuard || _lastActionWidth != actionWidth)
        {
            _lastActionWidth = actionWidth;
            ActionTray.Width = actionWidth;
        }
        if (!EnableResizeGuard || _lastActionLayoutWidth != deckLayout.ActionLayoutWidth)
        {
            _lastActionLayoutWidth = deckLayout.ActionLayoutWidth;
            ActionLayout.Width = deckLayout.ActionLayoutWidth;
        }
        if (!EnableResizeGuard || _lastTopRowWidth != deckLayout.TopRowWidth)
        {
            _lastTopRowWidth = deckLayout.TopRowWidth;
            DecisionTopRow.Width = deckLayout.TopRowWidth;
        }
        var historyWidth = deckLayout.HistoryWidth;
        if (!EnableResizeGuard || _lastHistoryWidth != historyWidth)
        {
            _lastHistoryWidth = historyWidth;
            BattleHistoryPanel.Width = historyWidth;
        }
        var historyGap = historyWidth > 0 ? deckLayout.HistoryGap : 0;
        if (!EnableResizeGuard || _lastHistoryGap != historyGap)
        {
            _lastHistoryGap = historyGap;
            BattleHistoryPanel.Margin = new Thickness(0, 0, historyGap, 0);
        }
        var historyColumnWidth = historyWidth > 0 ? historyWidth + historyGap : 0;
        if (!EnableResizeGuard || _lastHistoryColumnWidth != historyColumnWidth)
        {
            _lastHistoryColumnWidth = historyColumnWidth;
            DecisionTopRow.ColumnDefinitions[0].Width = new GridLength(historyColumnWidth);
        }
        if (historyLayoutChanged && historyWidth > 0)
            Dispatcher.UIThread.Post(RebuildHistoryEntries, DispatcherPriority.Loaded);
        // Резервируем промежутки между группами, отступы карточек и дополнительное место для подписи супер-атаки.
        var extra = width < 1080 ? 11 : 0;
        var gutters = width < 1080 ? 32 : 64;
        var superExtra = width >= 1360 ? 32 : 20;
        var tilePool = actionWidth - gutters - 32 - superExtra - extra;
        var tile = Math.Floor(tilePool / 16);
        // При дробном DPI округление вёрстки увеличивает шаг плитки (до ~0.8 px на плитку).
        // Если строка заполнена почти точно (остаток < 4 px), уменьшаем плитку на 1 px,
        // иначе четвёртая группа переносится на вторую строку.
        if (tilePool - 16 * tile < 4) tile -= 1;
        // Пока плитка уже 67 px, длинные подписи «Ожидание»/«Уклонение» не помещаются надёжно:
        // показываем сокращения, как в компактном каталоге.
        var narrowMediumCatalog = mediumCatalog && tile < 67;
        if (!EnableResizeGuard || _lastNarrowMediumCatalog != narrowMediumCatalog) { _lastNarrowMediumCatalog = narrowMediumCatalog; Classes.Set("narrow-medium-catalog", narrowMediumCatalog); }
        var expanded = tile + extra;
        var superWidth = tile + superExtra;
        if (!EnableResizeGuard || _lastExpandedWidth != expanded) { _lastExpandedWidth = expanded; Resources["ExpandedWidth"] = expanded; }
        if (!EnableResizeGuard || _lastTileWidth != tile) { _lastTileWidth = tile; Resources["TileWidth"] = tile; }
        if (!EnableResizeGuard || _lastSuperWidth != superWidth) { _lastSuperWidth = superWidth; Resources["SuperWidth"] = superWidth; }
    }

    private void UpdateFrameAdvantagePosition()
    {
        if (!FrameAdvantageSlot.IsVisible ||
            ActiveRibbonSlot.TranslatePoint(new Point(0, 0), FrameAdvantageOverlay) is not { } anchor)
            return;

        // Прозрачная область подсказки точно перекрывает ленту активного игрока
        // без добавления второго мазка и без влияния на высоту HUD.
        double width = Math.Max(1, ActiveRibbonSlot.Bounds.Width);
        double height = Math.Max(1, ActiveRibbonSlot.Bounds.Height);
        if (Math.Abs(FrameAdvantageSlot.Width - width) > 0.5)
            FrameAdvantageSlot.Width = width;
        if (Math.Abs(FrameAdvantageSlot.Height - height) > 0.5)
            FrameAdvantageSlot.Height = height;
        if (Canvas.GetLeft(FrameAdvantageSlot) != anchor.X)
            Canvas.SetLeft(FrameAdvantageSlot, anchor.X);
        if (Canvas.GetTop(FrameAdvantageSlot) != anchor.Y)
            Canvas.SetTop(FrameAdvantageSlot, anchor.Y);
    }

    private void AttachBattleModel()
    {
        if (_observedBattle is not null)
            _observedBattle.PropertyChanged -= OnBattleViewModelPropertyChanged;

        _observedBattle = DataContext as BattleViewModel;
        if (_observedBattle is not null)
            _observedBattle.PropertyChanged += OnBattleViewModelPropertyChanged;

        UpdateHistoryVisibility();
    }

    private void OnBattleViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(BattleViewModel.HasBattleHistory)
            or nameof(BattleViewModel.BattleHistory)
            or nameof(BattleViewModel.BattleHistoryRecent))
        {
            if (Bounds.Width > 0)
                UpdateLayoutForWidth(Bounds.Width);
            UpdateHistoryVisibility();
        }

        if (e.PropertyName is nameof(BattleViewModel.InspectedAction)
            or nameof(BattleViewModel.HasSelectedAction)
            or nameof(BattleViewModel.ActionGroups)
            or nameof(BattleViewModel.ContextActions)
            or nameof(BattleViewModel.IsHandoff)
            or nameof(BattleViewModel.IsConfirmed)
            or nameof(BattleViewModel.CanEdit)
            or nameof(BattleViewModel.ShowResolutionStatus)
            or nameof(BattleViewModel.ShowTerminalStatus)
            or nameof(BattleViewModel.IsMatchFinished)
            or nameof(BattleViewModel.TurnError))
        {
            CloseTooltips();
        }
    }

    private void UpdateHistoryVisibility()
    {
        if (BattleHistoryPanel is null)
            return;

        // Карточка хроники присутствует постоянно, включая пустой матч:
        // её заголовок, фон и размеры фиксированы, меняется только содержимое.
        if (!BattleHistoryPanel.IsVisible)
            BattleHistoryPanel.IsVisible = true;

        if (_observedBattle?.HasBattleHistory == true)
            Dispatcher.UIThread.Post(RebuildHistoryEntries, DispatcherPriority.Loaded);
        else
            ClearHistoryEntries();
    }

    private void OnHistoryViewportSizeChanged(object? sender, SizeChangedEventArgs e) =>
        RebuildHistoryEntries();

    private void ClearHistoryEntries()
    {
        if (BattleHistoryEntries is null || BattleHistoryEntries.Children.Count == 0)
            return;

        CloseTooltips();
        BattleHistoryEntries.Children.Clear();
        BattleHistoryEntries.Spacing = 0;
    }

    private void RebuildHistoryEntries()
    {
        if (BattleHistoryEntries is null || _rebuildingHistoryEntries)
            return;

        _rebuildingHistoryEntries = true;
        try
        {
            ClearHistoryEntries();
            if (!BattleHistoryPanel.IsVisible || _observedBattle is not { HasBattleHistory: true } battle)
                return;

            double availableWidth = BattleHistoryViewport.Bounds.Width;
            double availableHeight = BattleHistoryViewport.Bounds.Height;
            if (availableWidth <= 1 || availableHeight <= 1)
                return;

            var lines = new List<BattleHistoryLine>();
            var heights = new List<double>();
            bool compactHistory = _lastHistoryCompact == true;
            foreach (var entry in battle.BattleHistoryRecent)
            {
                var line = new BattleHistoryLine(compactHistory)
                {
                    Entry = entry
                };
                line.ApplyFontFamily(FontFamily);
                line.Measure(new Size(availableWidth, double.PositiveInfinity));
                lines.Add(line);
                heights.Add(line.DesiredSize.Height);
            }

            int visibleCount = BattleHistoryFitting.CountFitting(heights, availableHeight);
            BattleHistoryEntries.Spacing =
                BattleHistoryFitting.ComputeEvenSpacing(heights, visibleCount, availableHeight);
            for (int i = 0; i < visibleCount; i++)
            {
                lines[i].ShowSeparator = i < visibleCount - 1;
                BattleHistoryEntries.Children.Add(lines[i]);
            }
        }
        finally
        {
            _rebuildingHistoryEntries = false;
        }
    }

    private void OnCatalogSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (e.NewSize.Height > 0)
        {
            DecisionDeck.MinHeight = e.NewSize.Height + ActionLayout.Margin.Top + ActionLayout.Margin.Bottom;
        }
    }

    private void OnDiChoice(object? sender, Kageyomi.App.Models.SpatialOption option)
    {
        if (DataContext is BattleViewModel battle && battle.IsDiAvailable)
            battle.DiSelection = option;
    }

    private void BeginMovementDrag(object? sender, PointerPressedEventArgs e)
    {
        if (_movementPointer is not null || !e.GetCurrentPoint(MovementAxis).Properties.IsLeftButtonPressed) return;
        _movementPointer = e.Pointer;
        e.Pointer.Capture(MovementAxis);
        SelectMovement(e.GetPosition(MovementAxis).X, focus: true);
        e.Handled = true;
    }

    private void DragMovement(object? sender, PointerEventArgs e)
    {
        if (e.Pointer != _movementPointer) return;
        SelectMovement(e.GetPosition(MovementAxis).X, focus: false);
        e.Handled = true;
    }

    private void EndMovementDrag(object? sender, PointerReleasedEventArgs e)
    {
        if (e.Pointer != _movementPointer || e.InitialPressMouseButton != MouseButton.Left) return;
        SelectMovement(e.GetPosition(MovementAxis).X, focus: true);
        _movementPointer = null;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    private void SelectMovement(double x, bool focus)
    {
        var closest = MovementAxis.GetVisualDescendants().OfType<ListBoxItem>()
            .MinBy(item => Math.Abs((item.TranslatePoint(new Point(item.Bounds.Width / 2, 0), MovementAxis)?.X ?? 0) - x));
        if (closest?.DataContext is not MovementPosition position) return;
        if (focus) closest.Focus(NavigationMethod.Pointer);
        if (DataContext is BattleViewModel battle) battle.SelectedPosition = position;
    }

    private void OnPauseClick(object? sender, RoutedEventArgs e)
    {
        CloseTooltips();
        MenuRequested?.Invoke(this, e);
    }

    private void OnArenaPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        Focus(NavigationMethod.Pointer);
        if (_cameraPointer is not null || e.Pointer.Type != PointerType.Mouse ||
            !e.GetCurrentPoint(BattleSceneHost).Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (e.ClickCount == 2)
        {
            ResetCameraAndPendingInput();
            e.Handled = true;
            return;
        }

        _cameraPointer = e.Pointer;
        _cameraPointerX = e.GetPosition(BattleSceneHost).X;
        _cameraDragged = false;
        e.Pointer.Capture(BattleSceneHost);
        e.Handled = true;
    }

    private void OnArenaPointerMoved(object? sender, PointerEventArgs e)
    {
        if (e.Pointer != _cameraPointer || BattleSceneHost.Bounds.Width <= 0)
            return;

        var x = e.GetPosition(BattleSceneHost).X;
        var delta = x - _cameraPointerX;
        if (!_cameraDragged && Math.Abs(delta) < 3)
            return;

        _cameraDragged = true;
        QueueCameraPan(delta);
        _cameraPointerX = x;
        e.Handled = true;
    }

    private void OnArenaPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.Pointer != _cameraPointer || e.InitialPressMouseButton != MouseButton.Left)
            return;

        _cameraPointer = null;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    private void OnResetCamera(object? sender, RoutedEventArgs e)
    {
        ResetCameraAndPendingInput();
        Focus();
    }

    private void ResetCameraAndPendingInput()
    {
        _pendingPanDelta = 0;
        _pendingZoomDelta = 0;
        BattleScene.ResetCamera();
    }

    private void QueueCameraPan(double delta)
    {
        if (!EnableInputCoalescing)
        {
            BattleScene.PanBy(delta);
            return;
        }
        _pendingPanDelta += delta;
        ScheduleCameraFlush();
    }

    private void QueueCameraZoom(double wheelDelta, double viewportX)
    {
        if (!EnableInputCoalescing)
        {
            BattleScene.ZoomAt(wheelDelta, viewportX);
            return;
        }
        _pendingZoomDelta += wheelDelta;
        _pendingZoomX = viewportX;
        ScheduleCameraFlush();
    }

    private void ScheduleCameraFlush()
    {
        if (_cameraFlushScheduled)
            return;

        if (TopLevel.GetTopLevel(this) is not { } topLevel)
        {
            FlushPendingCameraInput();
            return;
        }

        _cameraFlushScheduled = true;
        topLevel.RequestAnimationFrame(_ => FlushPendingCameraInput());
    }

    private void FlushPendingCameraInput()
    {
        _cameraFlushScheduled = false;
        var pan = _pendingPanDelta;
        var zoom = _pendingZoomDelta;
        var zoomX = _pendingZoomX;
        _pendingPanDelta = 0;
        _pendingZoomDelta = 0;

        if (zoom != 0)
            BattleScene.ZoomAt(zoom, zoomX);
        if (pan != 0)
            BattleScene.PanBy(pan);
    }

    private void OnCancelKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape)
            return;

        _confirmOnSpaceRelease = false;
        // Туннельный обработчик получает Esc раньше списка. Открытый прогноз
        // закрывается первым, не отменяя выбранное действие и не вызывая паузу.
        if (_observedBattle?.CancelCurrentSelection() == true)
        {
            e.Handled = true;
            return;
        }

        UiAudio.Request(this, AudioUiCue.Back);
        var closedTooltip = CloseTooltips();
        if (DataContext is BattleViewModel battle && battle.CancelCurrentSelection())
            Focus();
        else if (!closedTooltip)
            MenuRequested?.Invoke(this, e);

        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Space && IsFocused)
        {
            _confirmOnSpaceRelease = DataContext is BattleViewModel { CanLockIn: true };
            e.Handled = true;
        }
        else if (e.Key == Key.Home && IsFocused)
        {
            ResetCameraAndPendingInput();
            e.Handled = true;
        }
        else if (e.Key == Key.B && DataContext is BattleViewModel { CanEdit: true } battle && battle.Burst.IsAvailable)
        {
            UiAudio.Request(this, AudioUiCue.Click);
            battle.SelectActionCommand.Execute(battle.Burst).SubscribeSafe(_ => { });
            e.Handled = true;
        }

        base.OnKeyDown(e);
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        // Нажатие, начавшееся на плитке действия или на экране передачи хода, не может подтверждать решение.
        if (e.Key == Key.Space)
        {
            if (_confirmOnSpaceRelease && IsFocused && ConfirmDecision.Command?.CanExecute(null) == true)
            {
                UiAudio.Request(this, AudioUiCue.Confirm);
                OnDecisionTransition(this, e);
                ConfirmDecision.Command.Execute(null);
                e.Handled = true;
            }

            _confirmOnSpaceRelease = false;
        }

        base.OnKeyUp(e);
    }

    private void OnBattlePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        _lastInputWasPointer = true;
        CloseTooltips();
        ClearKeyboardFocusOnPointerClick(e.Source);
    }

    private void ClearKeyboardFocusOnPointerClick(object? source)
    {
        if (source is not Visual sourceVisual)
            return;

        var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Control;
        if (focused is null || ReferenceEquals(focused, this))
            return;
        if (!ReferenceEquals(focused, sourceVisual) && !focused.IsVisualAncestorOf(sourceVisual))
            return;

        // Повторный клик по уже сфокусированному элементу не снимает :focus-visible:
        // сбрасываем фокус на экран, затем обычная pointer-фокусировка вернёт его элементу.
        Focus(NavigationMethod.Pointer);
    }

    private void OnBattleKeyDown(object? sender, KeyEventArgs e)
    {
        _lastInputWasPointer = false;
    }

    private void OnActionFocus(object? sender, FocusChangedEventArgs args)
    {
        if (sender is Control control &&
            !_suppressActionTooltip &&
            args.NavigationMethod is NavigationMethod.Tab or NavigationMethod.Directional)
        {
            ToolTip.SetIsOpen(control, true);
        }
    }

    private void OnActionBlur(object? sender, RoutedEventArgs args)
    {
        if (sender is Control control)
        {
            ToolTip.SetIsOpen(control, false);
        }
    }

    private void OnDecisionTransition(object? sender, RoutedEventArgs args)
    {
        bool pointerInitiated = _lastInputWasPointer;
        CloseTooltips();

        Dispatcher.UIThread.Post(() =>
        {
            if (DataContext is not BattleViewModel battle)
            {
                return;
            }

            Control? next = battle.IsHandoff ? HandoffButton :
                battle.IsConfirmed ? this :
                ActionTray.GetVisualDescendants().OfType<RadioButton>()
                    .FirstOrDefault(button => button.IsEffectivelyEnabled);
            if (next is null)
            {
                return;
            }

            _suppressActionTooltip = true;
            try
            {
                next.Focus(TransitionFocusNavigation(pointerInitiated));
            }
            finally
            {
                _suppressActionTooltip = false;
            }

            CloseTooltips();
        }, DispatcherPriority.Loaded);
    }

    internal static NavigationMethod TransitionFocusNavigation(bool pointerInitiated) =>
        pointerInitiated ? NavigationMethod.Pointer : NavigationMethod.Tab;

    private bool CloseTooltips()
    {
        var closed = false;
        foreach (var control in this.GetVisualDescendants().OfType<Control>())
        {
            if (ToolTip.GetIsOpen(control))
            {
                ToolTip.SetIsOpen(control, false);
                closed = true;
            }
        }

        return closed;
    }

    private void TriggerActionLayoutReveal()
    {
        var (generation, token) = _actionRevealTokens.Begin();
        var (_, translate) = UiMotion.EnsureMotionTransform(ActionLayout, RelativePoint.TopLeft);
        ActionLayout.Opacity = 0.0;
        translate.Y = 5.0;
        _ = RunActionLayoutRevealAsync(generation, token, translate);
    }

    private async System.Threading.Tasks.Task RunActionLayoutRevealAsync(
        int generation,
        System.Threading.CancellationToken token,
        Avalonia.Media.TranslateTransform translate)
    {
        try
        {
            await UiMotion.RunTimelineAsync(
                ActionLayout,
                TimeSpan.FromMilliseconds(160),
                UiMotion.EaseOut,
                progress =>
                {
                    if (!_actionRevealTokens.IsCurrent(generation))
                        return;

                    ActionLayout.Opacity = progress;
                    translate.Y = 5.0 * (1.0 - progress);
                },
                token);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (_actionRevealTokens.IsCurrent(generation))
                UiMotion.ResetVisualState(ActionLayout, 1.0);
        }
    }
}

public sealed class BattleIconConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string key && parameter is ResourceDictionary icons && icons.TryGetValue(key, out var icon)
            ? icon
            : null;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
