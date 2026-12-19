using System;
using System.Globalization;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Kageyomi.App.ViewModels;

namespace Kageyomi.App.Views.Screens;

/// <summary>
/// Экраны создания LAN-матча и подключения к сопернику. Представление только
/// отображает состояние ViewModel и передаёт пользовательские намерения: запуск,
/// отмену, возврат и копирование выбранного адреса в системный буфер обмена.
/// </summary>
public partial class LanSetupView : UserControl
{
    public LanSetupView()
    {
        InitializeComponent();

        // До первого SizeChanged задаём широкую контрольную точку, чтобы привязки
        // и шаблоны не успели применить нулевые динамические размеры.
        ApplyMetrics(1920, 1080);
        ApplyResponsiveMetrics();
        SizeChanged += (_, args) => ApplyMetrics(args.NewSize.Width, args.NewSize.Height);
        AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(ApplyResponsiveMetrics, DispatcherPriority.Loaded);
    }

    /// <summary>Запрос возврата в главное меню: кнопка «Назад» или Esc вне операции.</summary>
    public event EventHandler<RoutedEventArgs>? BackRequested;

    /// <summary>
    /// Экран открывается без фокуса на полях. Внутренний фокус получает сам экран
    /// без визуального адорнера; Tab затем ведёт к первому полю, Shift+Tab — к кнопкам.
    /// </summary>
    public void FocusInitial()
    {
        if (Focus(NavigationMethod.Unspecified))
            return;

        Dispatcher.UIThread.Post(() =>
        {
            Focus(NavigationMethod.Unspecified);
        }, DispatcherPriority.Loaded);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (!e.Handled && e.Key == Key.Escape && DataContext is LanSetupViewModel escapeModel)
        {
            e.Handled = true;
            if (escapeModel.IsBusy)
                escapeModel.CancelConnection();
            else
                RequestBack();
            return;
        }

        if (!e.Handled && e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None &&
            DataContext is LanSetupViewModel model && model.IsEditingFormVisible)
        {
            if (model.CanUsePrimaryAction)
            {
                e.Handled = true;
                _ = SubmitFromKeyboardAsync(model);
                return;
            }

            model.MarkAllFieldsTouched();
            e.Handled = true;
            return;
        }

        base.OnKeyDown(e);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (DataContext is LanSetupViewModel model)
            model.CancelConnection();
        base.OnDetachedFromVisualTree(e);
    }

    private void ApplyResponsiveMetrics()
    {
        if (Bounds.Width > 0 && Bounds.Height > 0)
            ApplyMetrics(Bounds.Width, Bounds.Height);
    }

    private void ApplyMetrics(double width, double height)
    {
        if (width <= 0 || height <= 0)
            return;

        var m = LanSetupLayout.Compute(width, height);

        Resources["LanTitleFont"] = m.TitleFont;
        Resources["LanSubtitleFont"] = m.SubtitleFont;
        Resources["LanSubtitleMargin"] = new Thickness(0, 0, 0, Math.Round(m.FieldBlockGap * 0.7, 1));
        Resources["LanLabelFont"] = m.LabelFont;
        Resources["LanLabelMargin"] = new Thickness(0, 0, 0, m.LabelGap);
        Resources["LanFieldFont"] = m.FieldFont;
        Resources["LanFieldPaddingX"] = m.FieldPaddingX;
        Resources["LanFieldBlockMargin"] = new Thickness(0, m.FieldBlockGap, 0, 0);
        Resources["LanErrorFont"] = m.ErrorFont;
        Resources["LanErrorLineHeight"] = m.ErrorLineHeight;
        Resources["LanErrorReserve"] = m.ErrorReserve;
        Resources["LanErrorHeadingFont"] = m.ErrorHeadingFont;
        Resources["LanErrorDetailFont"] = m.ErrorDetailFont;
        Resources["LanErrorDetailLineHeight"] = m.ErrorDetailLineHeight;
        Resources["LanErrorBlockMargin"] = new Thickness(0, 0, 0, m.ErrorBlockGap);
        Resources["LanStatusHeadingFont"] = m.StatusHeadingFont;
        Resources["LanStatusDetailFont"] = m.StatusDetailFont;
        Resources["LanStatusDetailMargin"] = new Thickness(0, m.ErrorBlockGap, 0, 0);
        Resources["LanAddressHeadingFont"] = m.AddressHeadingFont;
        Resources["LanAddressHeadingMargin"] = new Thickness(0, 0, 0, m.FieldBlockGap);
        Resources["LanAddressFont"] = m.AddressFont;
        Resources["LanAddressMetaFont"] = m.AddressMetaFont;
        Resources["LanAddressRowHeight"] = m.AddressRowHeight;
        Resources["LanAddressRowGap"] = m.AddressRowGap;
        Resources["LanAddressRowMargin"] = new Thickness(0, 0, 0, m.AddressRowGap);
        Resources["LanAddressViewport"] = m.AddressViewportHeight;
        Resources["LanAddressScrollMargin"] = new Thickness(0, 0, 0, 0);
        Resources["LanCopyFont"] = m.CopyFont;
        Resources["LanCopyActionWidth"] = m.CopyActionWidth;

        ContentGrid.Margin = new Thickness(m.HorizontalMargin, m.TopMargin, m.HorizontalMargin, m.BottomMargin);

        HostContent.Width = m.HostContentWidth;
        HostContent.ColumnDefinitions = new ColumnDefinitions(string.Create(
            CultureInfo.InvariantCulture,
            $"{m.FormWidth:0.##},{m.ColumnGap:0.##},*"));
        JoinContent.Width = m.JoinWidth;
        HostContentWash.Width = m.HostContentWidth + 360;
        HostContentWash.Height = Math.Round(Math.Clamp(height * 0.72, 380.0, 720.0), 1);
        JoinContentWash.Width = m.JoinWidth + 360;
        JoinContentWash.Height = Math.Round(Math.Clamp(height * 0.74, 420.0, 700.0), 1);

        ApplyField(HostNameField, HostNameBox, HostNameDisplay, m.FormWidth, m.FieldHeight, m.FieldFont, m.FieldPaddingX);
        ApplyField(HostPortField, HostPortBox, HostPortDisplay, m.PortWidth, m.FieldHeight, m.FieldFont, m.FieldPaddingX);
        ApplyField(JoinNameField, JoinNameBox, JoinNameDisplay, m.JoinWidth, m.FieldHeight, m.FieldFont, m.FieldPaddingX);
        ApplyField(JoinAddressField, JoinAddressBox, JoinAddressDisplay, m.JoinWidth, m.FieldHeight, m.FieldFont, m.FieldPaddingX);
        ApplyField(JoinPortField, JoinPortBox, JoinPortDisplay, m.JoinWidth, m.FieldHeight, m.FieldFont, m.FieldPaddingX);

        ApplyButton(BackButton, BackButtonSurface, BackWash, BackLabel, m);
        ApplyButton(PrimaryButton, PrimaryButtonSurface, PrimaryWash, PrimaryLabel, m);
    }

    private static void ApplyField(Grid field, TextBox input, TextBlock display,
        double width, double height, double fontSize, double horizontalPadding)
    {
        field.Width = width;
        field.Height = height;
        input.FontSize = fontSize;
        display.FontSize = fontSize;
        input.Padding = new Thickness(horizontalPadding, 0, horizontalPadding, 0);
        display.Padding = new Thickness(horizontalPadding, 0, horizontalPadding, 0);
    }

    private static void ApplyButton(Button button, Grid surface, Ellipse wash, TextBlock label,
        LanSetupMetrics metrics)
    {
        var width = metrics.ButtonWidth;
        var height = metrics.ButtonHeight;
        button.Width = width;
        button.Height = height;
        surface.Width = width;
        surface.Height = height;
        wash.Width = Math.Round(width * 340.0 / 360.0, 1);
        wash.Height = Math.Round(height * 84.0 / 88.0, 1);
        label.FontSize = metrics.ButtonFont;
    }

    private void OnFieldLostFocus(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not LanSetupViewModel model)
            return;

        if (ReferenceEquals(sender, HostNameBox) || ReferenceEquals(sender, JoinNameBox))
            model.MarkNameTouched();
        else if (ReferenceEquals(sender, HostPortBox) || ReferenceEquals(sender, JoinPortBox))
            model.MarkPortTouched();
        else if (ReferenceEquals(sender, JoinAddressBox))
            model.MarkAddressTouched();
    }

    private async void OnCopyAddressClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: LanAddressOption option } ||
            DataContext is not LanSetupViewModel model)
            return;

        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is null)
            return;

        await model.CopyAddressAsync(option.Address, async text =>
        {
            var operation = clipboard.SetTextAsync(text);
            if (operation is not null)
                await operation;
        });
    }

    private async void OnPrimaryClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is LanSetupViewModel model)
            await model.SubmitPrimaryAsync();
    }

    private async Task SubmitFromKeyboardAsync(LanSetupViewModel model)
    {
        await model.SubmitPrimaryAsync();
    }

    private void OnBackClick(object? sender, RoutedEventArgs e) =>
        RequestBack();

    private void RequestBack()
    {
        if (DataContext is LanSetupViewModel { CanGoBack: false })
            return;
        BackRequested?.Invoke(this, new RoutedEventArgs());
    }
}
