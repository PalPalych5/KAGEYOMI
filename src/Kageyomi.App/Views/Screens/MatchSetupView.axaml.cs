using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Kageyomi.App.Audio;
using Kageyomi.App.ViewModels;

namespace Kageyomi.App.Views.Screens;

public partial class MatchSetupView : UserControl
{
    public MatchSetupView()
    {
        InitializeComponent();
        SizeChanged += (_, _) => FitStage();
    }

    private void FitStage()
    {
        if (Bounds.Width <= 0 || Bounds.Height <= 0)
            return;

        var metrics = MatchSetupLayout.Compute(Bounds.Size);

        // Фон и вся сцена — в одной системе координат 1920×1080.
        StageViewbox.Width = metrics.StageWidth;
        StageViewbox.Height = metrics.StageHeight;

        // Заголовок: крупная каллиграфия; положение и размер — по концепту/видимой зоне.
        TitleBlock.Margin = new Thickness(0, metrics.TitleTop, 0, 0);
        SetupTitle.FontSize = metrics.TitleFontSize;
        TitleUnderline.Width = metrics.UnderlineWidth;

        // Поля имён — строго зеркально слева/справа от бойцов; размеры и шрифт
        // следуют реальной видимой ширине мазка (текстуры обрезаны по alpha).
        ApplyField(PlayerOneField, PlayerOneInput, PlayerOneNameDisplay, metrics.LeftField,
            metrics.FieldFontSize, metrics.FieldHorizontalPadding);
        ApplyField(PlayerTwoField, PlayerTwoInput, PlayerTwoNameDisplay, metrics.RightField,
            metrics.FieldFontSize, metrics.FieldHorizontalPadding);

        // Крупные кнопки — в нижних углах, зеркально; при 4:3/16:10 сдвигаются
        // внутрь видимой области, сохраняя размер и пропорции концепта.
        ApplyButton(BackFromSetup, metrics.BackButton, metrics.BackButton.X > 40.1);
        ApplyButton(StartMatchButton, metrics.StartButton, metrics.StartButton.X < 1519.9);
    }

    private static void ApplyField(Grid field, TextBox input, TextBlock display, Rect rect,
        double fontSize, double horizontalPadding)
    {
        Canvas.SetLeft(field, rect.X);
        Canvas.SetTop(field, rect.Y);
        field.Width = rect.Width;
        field.Height = rect.Height;
        input.FontSize = fontSize;
        input.Padding = new Thickness(horizontalPadding, 0, horizontalPadding, 0);
        display.FontSize = fontSize;
        display.Padding = new Thickness(horizontalPadding, 0, horizontalPadding, 0);
    }

    private static void ApplyButton(Button button, Rect rect, bool inset)
    {
        Canvas.SetLeft(button, rect.X);
        Canvas.SetTop(button, rect.Y);
        // Светлое бумажное пятно нужно только там, где адаптивная раскладка
        // сдвинула кнопку с бумажного поля на тёмный камень (16:10/4:3).
        button.Classes.Set("inset", inset);
    }

    public event EventHandler<RoutedEventArgs>? StartRequested;
    public event EventHandler<RoutedEventArgs>? BackRequested;

    public void FocusInitial()
    {
        // Экран открывается без фокуса на поле и без выделения имени: оба поля
        // выглядят одинаково. Фокус получает сам экран (без визуального адорнера),
        // чтобы Tab сразу вёл к первому полю, а Shift+Tab — к последней кнопке.
        if (Focus(NavigationMethod.Unspecified))
            return;

        Dispatcher.UIThread.Post(() =>
        {
            Focus(NavigationMethod.Unspecified);
        }, DispatcherPriority.Loaded);
    }

    private void OnStart(object? sender, RoutedEventArgs e) => RequestStart();

    private void RequestStart() =>
        StartRequested?.Invoke(this, new RoutedEventArgs());

    private void OnBack(object? sender, RoutedEventArgs e) =>
        BackRequested?.Invoke(this, new RoutedEventArgs());

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (!e.Handled && e.Key == Key.Escape)
        {
            UiAudio.Request(this, AudioUiCue.Back);
            e.Handled = true;
            BackRequested?.Invoke(this, new RoutedEventArgs());
            return;
        }

        if (!e.Handled && e.Key == Key.Enter && DataContext is MatchSetupViewModel)
        {
            UiAudio.Request(this, AudioUiCue.Confirm);
            e.Handled = true;
            RequestStart();
            return;
        }

        base.OnKeyDown(e);
    }
}
