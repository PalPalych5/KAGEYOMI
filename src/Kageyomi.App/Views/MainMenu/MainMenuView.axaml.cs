using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Kageyomi.App.Views.Ui;

namespace Kageyomi.App.Views.MainMenu;

public partial class MainMenuView : UserControl
{
    public static Bitmap StrokeImage => MainMenuAssets.HoverStroke;

    public event EventHandler<RoutedEventArgs>? StartLocalRequested;
    public event EventHandler<RoutedEventArgs>? HostMatchRequested;
    public event EventHandler<RoutedEventArgs>? JoinMatchRequested;
    public event EventHandler<RoutedEventArgs>? TrainingRequested;
    public event EventHandler<RoutedEventArgs>? HowToPlayRequested;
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

        // Пропорциональные размеры кистевого мазка для всех 7 пунктов,
        // чтобы плотное тело hover_stroke.png (~75% ширины) всегда полностью охватывало текст.
        Button[] allItems =
        [
            LocalMatch, HostMatchButton, JoinMatchButton, TrainingButton, HowToPlayButton, SettingsButton, ExitButton
        ];
        foreach (var item in allItems)
        {
            WashiStroke.AttachToButton(
                item,
                height: 92.0,
                widthFactor: 1.50,
                minHorizontalPadding: 96.0,
                maxHorizontalPadding: 212.0,
                leftOverhangFraction: 0.35,
                verticalOffset: 6.0);
        }

        _enabledItems =
        [
            LocalMatch, HostMatchButton, JoinMatchButton, TrainingButton, HowToPlayButton, SettingsButton, ExitButton
        ];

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
        HostMatchButton.Click += (s, e) => HostMatchRequested?.Invoke(s, e);
        JoinMatchButton.Click += (s, e) => JoinMatchRequested?.Invoke(s, e);
        TrainingButton.Click += (s, e) => TrainingRequested?.Invoke(s, e);
        HowToPlayButton.Click += (s, e) => HowToPlayRequested?.Invoke(s, e);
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

    public void FocusHostMatch() => FocusItem(HostMatchButton);
    public void FocusJoinMatch() => FocusItem(JoinMatchButton);
    public void FocusTraining() => FocusItem(TrainingButton);
    public void FocusHowToPlay() => FocusItem(HowToPlayButton);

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

    private void FocusItem(Button item)
    {
        _hoveredItem = null;
        _focusedItem = item;
        _keyboardVisualActive = false;
        item.Focus(NavigationMethod.Unspecified);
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
