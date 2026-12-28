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
    public event EventHandler<RoutedEventArgs>? HowToPlayRequested;
    public event EventHandler<RoutedEventArgs>? SettingsRequested;
    public event EventHandler<RoutedEventArgs>? ExitRequested;

    private readonly Button[] _enabledItems;
    private readonly ExclusiveHighlightGroup _highlight;
    private readonly ScaleTransform _stageScale = new(1.0, 1.0);
    private readonly TranslateTransform _stageTranslate = new(0.0, 0.0);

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

        _enabledItems =
        [
            LocalMatch, HostMatchButton, JoinMatchButton, HowToPlayButton, SettingsButton, ExitButton
        ];

        // Пропорциональные размеры кистевого мазка для всех 6 пунктов,
        // чтобы плотное тело hover_stroke.png (~75% ширины) всегда полностью охватывало текст.
        foreach (var item in _enabledItems)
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

        _highlight = new ExclusiveHighlightGroup(this, _enabledItems);

        LocalMatch.Click += (s, e) => StartLocalRequested?.Invoke(s, e);
        HostMatchButton.Click += (s, e) => HostMatchRequested?.Invoke(s, e);
        JoinMatchButton.Click += (s, e) => JoinMatchRequested?.Invoke(s, e);
        HowToPlayButton.Click += (s, e) => HowToPlayRequested?.Invoke(s, e);
        SettingsButton.Click += (s, e) => SettingsRequested?.Invoke(s, e);
        ExitButton.Click += (s, e) => ExitRequested?.Invoke(s, e);

        Stage.RenderTransform = new TransformGroup
        {
            Children = { _stageScale, _stageTranslate }
        };

        ApplyLayout(Bounds.Size);
    }

    public void FocusLocalMatch() => _highlight.FocusSilently(LocalMatch);
    public void FocusHostMatch() => _highlight.FocusSilently(HostMatchButton);
    public void FocusJoinMatch() => _highlight.FocusSilently(JoinMatchButton);
    public void FocusHowToPlay() => _highlight.FocusSilently(HowToPlayButton);
    public void FocusSettings() => _highlight.FocusSilently(SettingsButton);
    public void FocusExit() => _highlight.FocusSilently(ExitButton);

    internal MainMenuSceneControl SceneControl => Scene;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty)
            Scene?.SyncAnimationLoop();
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
            _highlight.FocusFromKeyboard(_enabledItems[nextIndex], NavigationMethod.Directional);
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
