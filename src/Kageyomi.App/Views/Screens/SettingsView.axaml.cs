using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Kageyomi.App.Audio;
using Kageyomi.App.ViewModels;
using Kageyomi.App.Views.Ui;

namespace Kageyomi.App.Views.Screens;

public partial class SettingsView : UserControl
{
    private readonly Control[] _interactiveControls;
    private readonly VolumeSlider[] _volumeSliders;
    private readonly ExclusiveHighlightGroup _highlight;
    private SettingsViewModel? _model;
    private bool _assetsLoaded;
    private bool _isTwoColumnAssets;
    private bool _syncingScrollBar;

    public SettingsView()
    {
        InitializeComponent();

        _volumeSliders =
        [
            MasterVolumeSlider,
            MusicVolumeSlider,
            AmbienceVolumeSlider,
            CombatSfxVolumeSlider,
            UiSfxVolumeSlider
        ];

        _interactiveControls =
        [
            DisplaySelector,
            ArenaGridSelector,
            ActionNamesSelector,
            MasterVolumeSlider,
            MusicVolumeSlider,
            AmbienceVolumeSlider,
            CombatSfxVolumeSlider,
            UiSfxVolumeSlider,
            ResetSettingsButton,
            BackFromSettings
        ];

        _highlight = new ExclusiveHighlightGroup(this, _interactiveControls, hoverTracksAllItems: false);

        DisplaySelector.StepRequested += direction => DisplayModeStepRequested?.Invoke(direction);
        ArenaGridSelector.StepRequested += _ => _model?.ToggleArenaGrid();
        ActionNamesSelector.StepRequested += _ => _model?.ToggleActionNames();

        foreach (var slider in _volumeSliders)
        {
            slider.DragCompleted += () =>
            {
                _model?.FlushPendingSave();
                UiAudio.Request(this, AudioUiCue.Adjust);
            };
        }

        DataContextChanged += (_, _) => AttachModel();
        SizeChanged += (_, _) => ApplyLayout();
        BodyScroll.ScrollChanged += (_, _) => SyncScrollBar();
        SettingsScrollBar.ValueChanged += OnScrollBarValueChanged;
    }

    public event Action<int>? DisplayModeStepRequested;
    public event EventHandler<RoutedEventArgs>? BackRequested;
    public event EventHandler<RoutedEventArgs>? ResetRequested;

    internal void EnsureAssets()
    {
        _assetsLoaded = true;
        UpdateSheetBitmap(_isTwoColumnAssets);
    }

    internal void FocusInitial()
    {
        ApplyLayout();
        if (_highlight.FocusSilently(DisplaySelector))
            return;

        Dispatcher.UIThread.Post(() =>
        {
            if (!IsEffectivelyVisible)
                return;
            ApplyLayout();
            _highlight.FocusSilently(DisplaySelector);
        }, DispatcherPriority.Loaded);
    }

    internal void ResetHighlight() => _highlight.Reset();

    internal void FocusFromKeyboard(Control control) =>
        _highlight.FocusFromKeyboard(control, NavigationMethod.Directional);

    private void AttachModel()
    {
        _model = DataContext as SettingsViewModel;
        ApplyLayout();
    }

    internal void ApplyLayout()
    {
        var width = Bounds.Width > 0 ? Bounds.Width : 1280.0;
        var height = Bounds.Height > 0 ? Bounds.Height : 720.0;
        var metrics = SettingsLayout.Calculate(width, height);

        SheetFrame.Width = metrics.SheetWidth;
        SheetFrame.Height = metrics.SheetHeight;
        SheetContent.Margin = new Thickness(
            metrics.ContentMarginHorizontal,
            metrics.ContentMarginTop,
            metrics.ContentMarginHorizontal,
            metrics.ContentMarginBottom);

        TitleText.FontSize = metrics.TitleFontSize;
        DisplayGroupHeading.FontSize = metrics.GroupTitleFontSize;
        GameGroupHeading.FontSize = metrics.GroupTitleFontSize;
        AudioGroupHeading.FontSize = metrics.GroupTitleFontSize;

        DisplaySelector.Compact = metrics.IsCompact;
        ArenaGridSelector.Compact = metrics.IsCompact;
        ActionNamesSelector.Compact = metrics.IsCompact;
        DisplaySelector.ValueColumnWidth = metrics.ValueColumnWidth;
        ArenaGridSelector.ValueColumnWidth = metrics.ValueColumnWidth;
        ActionNamesSelector.ValueColumnWidth = metrics.ValueColumnWidth;

        foreach (var slider in _volumeSliders)
        {
            slider.Compact = metrics.IsCompact;
            slider.TrackWidth = metrics.SliderTrackWidth;
        }

        _isTwoColumnAssets = metrics.IsTwoColumn;
        if (_assetsLoaded)
            UpdateSheetBitmap(metrics.IsTwoColumn);

        if (metrics.IsTwoColumn)
        {
            ColumnsGrid.ColumnDefinitions[0].Width = new GridLength(1.14, GridUnitType.Star);
            ColumnsGrid.ColumnDefinitions[1].Width = GridLength.Auto;
            ColumnsGrid.ColumnDefinitions[2].Width = new GridLength(1.0, GridUnitType.Star);
            ColumnDivider.IsVisible = true;
            RowSectionDivider.IsVisible = false;
            FooterScrollDivider.IsVisible = false;
            Grid.SetColumn(AudioSection, 2);
            Grid.SetRow(AudioSection, 0);
            ColumnsGrid.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top;
            BodyScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
            BodyScroll.Padding = new Thickness(0);
            TitleUnderline.Margin = new Thickness(48, 2, 48, 12);
        }
        else
        {
            ColumnsGrid.ColumnDefinitions[0].Width = new GridLength(1, GridUnitType.Star);
            ColumnsGrid.ColumnDefinitions[1].Width = new GridLength(0);
            ColumnsGrid.ColumnDefinitions[2].Width = new GridLength(0);
            ColumnDivider.IsVisible = false;
            RowSectionDivider.IsVisible = true;
            FooterScrollDivider.IsVisible = true;
            Grid.SetColumn(AudioSection, 0);
            Grid.SetRow(AudioSection, 2);
            ColumnsGrid.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top;
            BodyScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
            BodyScroll.Padding = new Thickness(0, 0, 12, 0);
            TitleUnderline.Margin = new Thickness(24, 2, 24, 6);
        }

        if (BodyScroll.Offset.Y > 0 && BodyScroll.Extent.Height <= BodyScroll.Viewport.Height + 0.5)
            BodyScroll.Offset = new Vector(BodyScroll.Offset.X, 0);
        Dispatcher.UIThread.Post(SyncScrollBar, DispatcherPriority.Loaded);
    }

    private void SyncScrollBar()
    {
        if (SettingsScrollBar is null || BodyScroll is null)
            return;

        var viewport = Math.Max(0, BodyScroll.Viewport.Height);
        var maximum = Math.Max(0, BodyScroll.Extent.Height - viewport);

        _syncingScrollBar = true;
        try
        {
            SettingsScrollBar.Minimum = 0;
            SettingsScrollBar.Maximum = maximum;
            SettingsScrollBar.ViewportSize = viewport;
            SettingsScrollBar.Value = Math.Clamp(BodyScroll.Offset.Y, 0, maximum);
            SettingsScrollBar.IsVisible = maximum > 0.5;
        }
        finally
        {
            _syncingScrollBar = false;
        }
    }

    private void OnScrollBarValueChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (_syncingScrollBar || BodyScroll is null)
            return;

        var maximum = Math.Max(0, BodyScroll.Extent.Height - BodyScroll.Viewport.Height);
        var target = Math.Clamp(e.NewValue, 0, maximum);
        if (Math.Abs(BodyScroll.Offset.Y - target) > 0.01)
            BodyScroll.Offset = new Vector(BodyScroll.Offset.X, target);
    }

    private void UpdateSheetBitmap(bool landscape) =>
        SheetImage.Source = landscape ? WashiUiAssets.ConfirmSheet : WashiUiAssets.SettingsSheet;

    private void OnBackClick(object? sender, RoutedEventArgs e)
    {
        _model?.FlushPendingSave();
        BackRequested?.Invoke(this, e);
    }

    private void OnResetClick(object? sender, RoutedEventArgs e) =>
        ResetRequested?.Invoke(this, e);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || e.Key is not (Key.Up or Key.Down))
            return;

        var visible = GetVisibleFocusableControls();
        if (visible.Count == 0)
            return;

        var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Control;
        var index = focused is null ? -1 : visible.IndexOf(focused);
        var nextIndex = index < 0
            ? (e.Key == Key.Down ? 0 : visible.Count - 1)
            : (index + (e.Key == Key.Down ? 1 : -1) + visible.Count) % visible.Count;

        var next = visible[nextIndex];
        e.Handled = true;
        _highlight.FocusFromKeyboard(next, NavigationMethod.Directional);
        if (BodyScroll.Extent.Height > BodyScroll.Viewport.Height + 0.5)
            next.BringIntoView();
    }

    private List<Control> GetVisibleFocusableControls()
    {
        var result = new List<Control>(_interactiveControls.Length);
        foreach (var control in _interactiveControls)
        {
            if (control.IsEffectivelyVisible && control.IsEffectivelyEnabled)
                result.Add(control);
        }

        return result;
    }
}
