using System;
using System.Collections.Generic;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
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
    private bool _isTwoColumnAssets = false;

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
            slider.DragCompleted += () => _model?.FlushPendingSave();

        DataContextChanged += (_, _) => AttachModel();
        SizeChanged += (_, _) => ApplyLayout();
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
        _highlight.FocusSilently(DisplaySelector);
    }

    internal void ResetHighlight() => _highlight.Reset();

    internal void FlushPendingSave() => _model?.FlushPendingSave();

    internal void FocusFromKeyboard(Control control) =>
        _highlight.FocusFromKeyboard(control, NavigationMethod.Directional);

    private void AttachModel()
    {
        if (_model is not null)
        {
            _model.PropertyChanged -= OnModelPropertyChanged;
            _model = null;
        }

        if (DataContext is SettingsViewModel model)
        {
            _model = model;
            _model.PropertyChanged += OnModelPropertyChanged;
        }

        ApplyLayout();
    }

    private void OnModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SettingsViewModel.IsAudioSectionVisible))
            ApplyLayout();
    }

    internal void ApplyLayout()
    {
        var showAudio = _model?.IsAudioSectionVisible ?? false;
        var width = Bounds.Width > 0 ? Bounds.Width : 1280.0;
        var height = Bounds.Height > 0 ? Bounds.Height : 720.0;
        var metrics = SettingsLayout.Calculate(width, height, showAudio);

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

        if (!showAudio)
        {
            ColumnsGrid.ColumnDefinitions[0].Width = new GridLength(1, GridUnitType.Star);
            ColumnsGrid.ColumnDefinitions[1].Width = new GridLength(0);
            ColumnsGrid.ColumnDefinitions[2].Width = new GridLength(0);
            ColumnDivider.IsVisible = false;
            RowSectionDivider.IsVisible = false;
            FooterScrollDivider.IsVisible = false;
            Grid.SetColumn(AudioSection, 2);
            Grid.SetRow(AudioSection, 0);
            ColumnsGrid.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
            BodyScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
            BodyScroll.Padding = new Thickness(0);
            TitleUnderline.Margin = new Thickness(28, 4, 28, 14);
        }
        else if (metrics.IsTwoColumn)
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
            BodyScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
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
            BodyScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            BodyScroll.Padding = new Thickness(0, 0, 12, 0);
            TitleUnderline.Margin = new Thickness(24, 2, 24, 6);
        }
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
        if (BodyScroll.VerticalScrollBarVisibility == ScrollBarVisibility.Auto)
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
