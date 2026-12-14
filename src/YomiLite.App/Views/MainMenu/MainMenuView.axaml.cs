using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using YomiLite.App.Views.Ui;

namespace YomiLite.App.Views.MainMenu;

public partial class MainMenuView : UserControl
{
    public static Bitmap StrokeImage => MainMenuAssets.HoverStroke;

    public event EventHandler<RoutedEventArgs>? StartLocalRequested;
    public event EventHandler<RoutedEventArgs>? SettingsRequested;
    public event EventHandler<RoutedEventArgs>? ExitRequested;

    private readonly Button[] _enabledItems;
    private readonly ScaleTransform _stageScale = new(1.0, 1.0);
    private readonly TranslateTransform _stageTranslate = new(0.0, 0.0);
    private Button? _hoveredItem;
    private Button? _focusedItem;
    private Button? _diagPressedItem;
    private bool _keyboardVisualActive;

    public MainMenuView()
    {
        InitializeComponent();

        Logo.Source = MainMenuAssets.Logo;
        Logo.Width = MainMenuLayout.LogoWidth;
        Logo.Height = MainMenuLayout.LogoHeight;
        Canvas.SetLeft(Logo, MainMenuLayout.LogoLeft);
        Canvas.SetTop(Logo, MainMenuLayout.LogoTop);

        Canvas.SetLeft(Items, MainMenuLayout.ItemsLeft);
        Canvas.SetTop(Items, MainMenuLayout.ItemsTop);

        InkLabel[] labels = [Label0, Label1, Label2, Label3, Label4, Label5, Label6];
        for (var i = 0; i < labels.Length; i++)
        {
            labels[i].Source = MainMenuAssets.Label(i);
            labels[i].GlyphHeight = MainMenuLayout.GlyphHeight;
        }

        // Пропорциональные размеры кистевого мазка для каждого пункта по плотной части hover_stroke.png
        // (плотное тело занимает ~75% ширины с более длинным правым хвостом).
        WashiStroke.ApplyToButton(LocalMatch, Label0, height: 84.0, widthFactor: 1.56, leftOverhangFraction: 0.36);
        WashiStroke.ApplyToButton(SettingsButton, Label5, height: 84.0, widthFactor: 1.61, leftOverhangFraction: 0.38);
        WashiStroke.ApplyToButton(ExitButton, Label6, height: 80.0, widthFactor: 1.66, leftOverhangFraction: 0.36);

        _enabledItems = [LocalMatch, SettingsButton, ExitButton];

        foreach (var item in _enabledItems)
        {
            item.PointerEntered += (_, _) =>
            {
                _keyboardVisualActive = false;
                _hoveredItem = item;
                UpdateHighlight();
            };
            item.PointerExited += (_, _) =>
            {
                if (_hoveredItem == item)
                {
                    _hoveredItem = null;
                    UpdateHighlight();
                }
            };
            item.GotFocus += (_, e) =>
            {
                _focusedItem = item;
                _hoveredItem = null;
                _keyboardVisualActive = e.NavigationMethod is NavigationMethod.Tab or NavigationMethod.Directional;
                UpdateHighlight();
            };
            item.LostFocus += (_, _) =>
            {
                if (_focusedItem == item)
                {
                    _focusedItem = null;
                    _keyboardVisualActive = false;
                    UpdateHighlight();
                }
            };
        }

        PointerExited += (_, _) =>
        {
            if (_hoveredItem is not null)
            {
                _hoveredItem = null;
                UpdateHighlight();
            }
        };

        LocalMatch.Click += (s, e) => StartLocalRequested?.Invoke(s, e);
        SettingsButton.Click += (s, e) => SettingsRequested?.Invoke(s, e);
        ExitButton.Click += (s, e) => ExitRequested?.Invoke(s, e);

        Stage.RenderTransform = new TransformGroup
        {
            Children = { _stageScale, _stageTranslate }
        };

        ApplyLayout(Bounds.Size);
    }

    public void FocusLocalMatch()
    {
        _hoveredItem = null;
        _focusedItem = LocalMatch;
        _keyboardVisualActive = false;
        LocalMatch.Focus(NavigationMethod.Unspecified);
        UpdateHighlight();
    }

    public void FocusSettings()
    {
        _hoveredItem = null;
        _focusedItem = SettingsButton;
        _keyboardVisualActive = false;
        SettingsButton.Focus(NavigationMethod.Unspecified);
        UpdateHighlight();
    }

    public void FocusExit()
    {
        _hoveredItem = null;
        _focusedItem = ExitButton;
        _keyboardVisualActive = false;
        ExitButton.Focus(NavigationMethod.Unspecified);
        UpdateHighlight();
    }

    internal MainMenuSceneControl SceneControl => Scene;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty)
            Scene?.SyncAnimationLoop();
    }

    internal void SetHoverForDiagnostics(Button? item)
    {
        _hoveredItem = item;
        UpdateHighlight();
    }

    internal void SetPressedForDiagnostics(Button? item)
    {
        _diagPressedItem = item;
        UpdateHighlight();
    }

    internal void ClearPointerForDiagnostics()
    {
        _hoveredItem = null;
        _diagPressedItem = null;
        UpdateHighlight();
    }

    private void UpdateHighlight()
    {
        // Режимы мыши и клавиатуры строго разделены:
        // при уходе курсора в промежуток выделение исчезает и не возвращается к первому пункту.
        var active = _keyboardVisualActive ? _focusedItem : _hoveredItem;
        foreach (var item in _enabledItems)
        {
            item.Classes.Set("highlighted", item == active);
            item.Classes.Set("diag-pressed", item == _diagPressedItem);
        }
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        ApplyLayout(e.NewSize);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key is Key.Down or Key.Up)
        {
            var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Button;
            var index = Array.IndexOf(_enabledItems, focused);
            var delta = e.Key == Key.Down ? 1 : -1;
            var nextIndex = index < 0
                ? (delta > 0 ? 0 : _enabledItems.Length - 1)
                : (index + delta + _enabledItems.Length) % _enabledItems.Length;
            _enabledItems[nextIndex].Focus(NavigationMethod.Directional);
            _keyboardVisualActive = true;
            _hoveredItem = null;
            UpdateHighlight();
            e.Handled = true;
            return;
        }

        base.OnKeyDown(e);
    }

    private void ApplyLayout(Size viewport)
    {
        if (viewport.Width <= 0 || viewport.Height <= 0)
            return;

        var placement = MainMenuLayout.Compute(viewport);

        _stageScale.ScaleX = placement.StageScale;
        _stageScale.ScaleY = placement.StageScale;
        _stageTranslate.X = placement.StageOffsetX;
        _stageTranslate.Y = placement.StageOffsetY;
    }
}
