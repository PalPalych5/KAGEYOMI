using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Kageyomi.App.ViewModels;

namespace Kageyomi.App.Views.Screens;

public partial class MatchSetupView : UserControl
{
    public MatchSetupView()
    {
        InitializeComponent();
        SizeChanged += (_, _) => FitStage();

        // Тонкий светлый контур фокуса принадлежит всему полю-мазку, а не только
        // внутреннему TextBox. Классы состояния дают видимый фокус без анимаций.
        PlayerOneInput.GotFocus += (_, _) => PlayerOneField.Classes.Set("field-focused", true);
        PlayerOneInput.LostFocus += (_, _) => PlayerOneField.Classes.Set("field-focused", false);
        PlayerTwoInput.GotFocus += (_, _) => PlayerTwoField.Classes.Set("field-focused", true);
        PlayerTwoInput.LostFocus += (_, _) => PlayerTwoField.Classes.Set("field-focused", false);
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
        ApplyField(PlayerOneField, PlayerOneInput, PlayerOneFocusMark, metrics.LeftField,
            metrics.FieldFontSize, metrics.FieldHorizontalPadding);
        ApplyField(PlayerTwoField, PlayerTwoInput, PlayerTwoFocusMark, metrics.RightField,
            metrics.FieldFontSize, metrics.FieldHorizontalPadding);

        // Крупные кнопки — в нижних углах, зеркально; при 4:3/16:10 сдвигаются
        // внутрь видимой области, сохраняя размер и пропорции концепта.
        ApplyButton(BackFromSetup, metrics.BackButton);
        ApplyButton(StartMatchButton, metrics.StartButton);
    }

    private static void ApplyField(Grid field, TextBox input, Border focusMark, Rect rect,
        double fontSize, double horizontalPadding)
    {
        Canvas.SetLeft(field, rect.X);
        Canvas.SetTop(field, rect.Y);
        field.Width = rect.Width;
        field.Height = rect.Height;
        input.FontSize = fontSize;
        input.Padding = new Thickness(horizontalPadding, 0, horizontalPadding, 0);
        focusMark.Width = Math.Max(72.0, rect.Width * 0.42);
        focusMark.Height = Math.Max(3.5, rect.Height * 0.06);
        focusMark.Margin = new Thickness(0, 0, 0, Math.Max(8.0, rect.Height * 0.18));
    }

    private static void ApplyButton(Button button, Rect rect)
    {
        Canvas.SetLeft(button, rect.X);
        Canvas.SetTop(button, rect.Y);
    }

    public event EventHandler<RoutedEventArgs>? StartRequested;
    public event EventHandler<RoutedEventArgs>? BackRequested;

    public void FocusInitial()
    {
        if (PlayerOneInput.Focus(NavigationMethod.Tab))
        {
            PlayerOneInput.SelectAll();
            return;
        }

        // Поле ввода появляется в дереве после первой компоновки ContentControl:
        // повторяем попытку на Loaded, чтобы Tab/Enter работали сразу после открытия.
        Dispatcher.UIThread.Post(() =>
        {
            if (PlayerOneInput.Focus(NavigationMethod.Tab))
                PlayerOneInput.SelectAll();
        }, DispatcherPriority.Loaded);
    }

    private void OnStart(object? sender, RoutedEventArgs e) => RequestStart();

    private void RequestStart()
    {
        if (DataContext is MatchSetupViewModel { CanStart: true })
            StartRequested?.Invoke(this, new RoutedEventArgs());
    }

    private void OnBack(object? sender, RoutedEventArgs e) =>
        BackRequested?.Invoke(this, new RoutedEventArgs());

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (!e.Handled && e.Key == Key.Escape)
        {
            e.Handled = true;
            BackRequested?.Invoke(this, new RoutedEventArgs());
            return;
        }

        if (!e.Handled && e.Key == Key.Enter &&
            DataContext is MatchSetupViewModel { CanStart: true })
        {
            e.Handled = true;
            RequestStart();
            return;
        }

        base.OnKeyDown(e);
    }
}
