using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Kageyomi.App.Audio;
using Kageyomi.App.ViewModels;
using Kageyomi.App.Views.Ui;

namespace Kageyomi.App.Views.Screens;

/// <summary>
/// Экраны создания LAN-матча и подключения к сопернику. Представление только
/// отображает состояние ViewModel и передаёт пользовательские намерения: запуск,
/// отмену, возврат и копирование выбранного адреса в системный буфер обмена.
/// </summary>
public partial class LanSetupView : UserControl
{
    private static readonly TimeSpan CopyFeedbackLifetime = TimeSpan.FromSeconds(2);
    private UiMotion.TransitionTokenSource _pulseTokens = new();
    private DispatcherTimer? _copyFeedbackTimer;
    private TextBox[]? _inputFields;
    private LanSetupViewModel? _observedModel;

    public LanSetupView()
    {
        InitializeComponent();
        WireLongTextEditing();

        // До первого SizeChanged задаём широкую контрольную точку, чтобы привязки
        // и шаблоны не успели применить нулевые динамические размеры.
        ApplyMetrics(1920, 1080);
        ApplyResponsiveMetrics();
        SizeChanged += (_, args) => ApplyMetrics(args.NewSize.Width, args.NewSize.Height);
        DataContextChanged += (_, _) => AttachModel();
        AttachedToVisualTree += (_, _) =>
        {
            AttachModel();
            Dispatcher.UIThread.Post(ApplyResponsiveMetrics, DispatcherPriority.Loaded);
        };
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
            UiAudio.Request(this, AudioUiCue.Back);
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
                UiAudio.Request(this, AudioUiCue.Confirm);
                e.Handled = true;
                _ = SubmitFromKeyboardAsync(model);
                return;
            }

            UiAudio.Request(this, AudioUiCue.Denied);
            model.MarkAllFieldsTouched();
            e.Handled = true;
            return;
        }

        base.OnKeyDown(e);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        StopStatusPulse();
        _pulseTokens.Dispose();
        _pulseTokens = new();
        DetachModel();
        _copyFeedbackTimer?.Stop();
        _copyFeedbackTimer = null;
        if (DataContext is LanSetupViewModel model)
            model.CancelConnection();
        base.OnDetachedFromVisualTree(e);
    }

    private void AttachModel()
    {
        var next = DataContext as LanSetupViewModel;
        if (ReferenceEquals(_observedModel, next))
        {
            UpdateStatusPulse();
            return;
        }

        DetachModel();
        _observedModel = next;
        if (_observedModel is not null)
            _observedModel.PropertyChanged += OnModelPropertyChanged;
        UpdateStatusPulse();
    }

    private void DetachModel()
    {
        _copyFeedbackTimer?.Stop();
        _copyFeedbackTimer = null;
        if (_observedModel is not null)
        {
            _observedModel.PropertyChanged -= OnModelPropertyChanged;
            _observedModel = null;
        }
    }

    private void OnModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(LanSetupViewModel.IsBusy)
            or nameof(LanSetupViewModel.IsWaitingForOpponent)
            or nameof(LanSetupViewModel.IsConnecting))
        {
            Dispatcher.UIThread.Post(UpdateStatusPulse);
        }
    }

    private void UpdateStatusPulse()
    {
        if (!this.IsAttachedToVisualTree() || _observedModel is not { IsBusy: true } model)
        {
            StopStatusPulse();
            return;
        }

        Control? target = model.IsWaitingForOpponent
            ? HostWaitingTitle
            : model.IsConnecting
                ? JoinConnectingTitle
                : null;
        if (target is null)
        {
            StopStatusPulse();
            return;
        }

        var (_, token) = _pulseTokens.Begin();
        _ = UiMotion.RunPulseAsync(target, 0.58, 1.0, UiMotion.LoadingPulsePeriod, token);
    }

    private void StopStatusPulse()
    {
        _pulseTokens.Cancel();
        if (HostWaitingTitle is not null)
            HostWaitingTitle.Opacity = 1.0;
        if (JoinConnectingTitle is not null)
            JoinConnectingTitle.Opacity = 1.0;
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
        Resources["LanSubtitleMargin"] = new Thickness(0, 0, 0, m.FieldBlockGap);
        Resources["LanLabelFont"] = m.LabelFont;
        Resources["LanLabelMargin"] = new Thickness(0, 0, 0, m.LabelGap);
        Resources["LanFieldPresenterMargin"] = new Thickness(m.FieldGlyphOverhangX, 0, m.FieldGlyphOverhangX, 0);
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
        Resources["LanAddressRowMargin"] = new Thickness(0, 0, 0, m.AddressRowGap);
        Resources["LanAddressViewport"] = m.AddressViewportHeight;
        Resources["LanAddressScrollMargin"] = new Thickness(0, 0, 0, 0);
        Resources["LanAddressCopyGap"] = m.CopyGap;
        Resources["LanCopyIconSize"] = m.CopyIconSize;
        Resources["LanCopyHitSize"] = m.CopyHitSize;
        Resources["LanCopyUnderlineWidth"] = m.CopyUnderlineWidth;

        ContentGrid.Margin = new Thickness(m.HorizontalMargin, m.TopMargin, m.HorizontalMargin, m.BottomMargin);

        HostContent.Width = m.HostContentWidth;
        HostContent.ColumnDefinitions = new ColumnDefinitions(string.Create(
            CultureInfo.InvariantCulture,
            $"{m.FormWidth:0.##},{m.ColumnGap:0.##},*"));
        JoinContent.Width = m.JoinWidth;
        AddressScroll.Width = m.AddressWidth;
        PageSubtitle.MaxWidth = m.AddressWidth;
        HostContentWash.Width = m.HostContentWidth + 360;
        HostContentWash.Height = Math.Round(Math.Clamp(height * 0.72, 380.0, 720.0), 1);
        JoinContentWash.Width = m.JoinWidth + 360;
        JoinContentWash.Height = Math.Round(Math.Clamp(height * 0.74, 420.0, 700.0), 1);

        ApplyField(HostNameField, HostNameBox, HostNameDisplay,
            m.FormWidth, m.FieldHeight, m.FieldFont, m.HostFieldTextInsetX, m.FieldBottomOpticalPadding);
        ApplyField(HostPortField, HostPortBox, HostPortDisplay,
            m.PortWidth, m.FieldHeight, m.FieldFont, m.PortFieldTextInsetX, m.FieldBottomOpticalPadding);
        ApplyField(JoinNameField, JoinNameBox, JoinNameDisplay,
            m.JoinWidth, m.FieldHeight, m.FieldFont, m.JoinFieldTextInsetX, m.FieldBottomOpticalPadding);
        ApplyField(JoinAddressField, JoinAddressBox, JoinAddressDisplay,
            m.JoinWidth, m.FieldHeight, m.FieldFont, m.JoinFieldTextInsetX, m.FieldBottomOpticalPadding);
        ApplyField(JoinPortField, JoinPortBox, JoinPortDisplay,
            m.PortWidth, m.FieldHeight, m.FieldFont, m.PortFieldTextInsetX, m.FieldBottomOpticalPadding);
        if (_inputFields is not null)
        {
            foreach (var box in _inputFields)
                ScheduleFieldLayout(box);
        }

        ApplyButton(BackButton, BackButtonSurface, BackWash, BackLabel, m);
        ApplyButton(PrimaryButton, PrimaryButtonSurface, PrimaryWash, PrimaryLabel, m);
    }

    private static void ApplyField(Grid field, TextBox input, TextBlock display,
        double width, double height, double fontSize, double textInset, double bottomOpticalPadding)
    {
        field.Width = width;
        field.Height = height;
        var padding = new Thickness(textInset, 0, textInset, bottomOpticalPadding);
        input.FontSize = fontSize;
        display.FontSize = fontSize;
        input.Padding = padding;
        display.Padding = padding;
    }

    /// <summary>
    /// Готовит однострочные поля к длинным значениям. Пока текст помещается в безопасную
    /// область, он центрируется как раньше. Как только значение становится шире поля,
    /// TextBox переходит в левое выравнивание с горизонтальной прокруткой, а представление
    /// держит каретку внутри области с запасом от краёв. Внутренние отступы мазка и
    /// оптический отступ снизу не перезаписываются.
    /// </summary>
    private void WireLongTextEditing()
    {
        _inputFields =
        [
            HostNameBox,
            HostPortBox,
            JoinNameBox,
            JoinAddressBox,
            JoinPortBox
        ];

        foreach (var box in _inputFields)
        {
            box.PropertyChanged += (_, args) =>
            {
                if (args.Property == TextBox.TextProperty ||
                    args.Property == TextBox.CaretIndexProperty ||
                    args.Property == TextBox.SelectionStartProperty ||
                    args.Property == TextBox.SelectionEndProperty)
                {
                    ScheduleFieldLayout(box);
                }
            };
            box.GotFocus += (_, _) => ScheduleFieldLayout(box);
            box.LostFocus += (_, _) => ScheduleFieldLayout(box);
        }
    }

    private void ScheduleFieldLayout(TextBox box)
    {
        Dispatcher.UIThread.Post(() => UpdateFieldLayout(box), DispatcherPriority.Render);
    }

    private void UpdateFieldLayout(TextBox box)
    {
        if (!box.IsAttachedToVisualTree() || box.Bounds.Width <= 1)
            return;

        var presenter = box.GetVisualDescendants().OfType<TextPresenter>()
            .FirstOrDefault(item => item.Name == "PART_TextPresenter");
        var scroll = box.GetVisualDescendants().OfType<ScrollViewer>()
            .FirstOrDefault(item => item.Name == "PART_ScrollViewer");
        if (presenter is null || scroll is null)
            return;

        var available = box.Bounds.Width - box.Padding.Left - box.Padding.Right -
                        presenter.Margin.Left - presenter.Margin.Right;
        if (available <= 1)
            return;

        var textWidth = presenter.TextLayout.Width;
        var overflowing = !string.IsNullOrEmpty(box.Text) && textWidth > available + 0.25;

        var desiredAlignment = overflowing ? TextAlignment.Left : TextAlignment.Center;
        var desiredContentAlignment = overflowing ? HorizontalAlignment.Stretch : HorizontalAlignment.Center;
        var layoutChanged = false;
        if (box.TextAlignment != desiredAlignment)
        {
            box.TextAlignment = desiredAlignment;
            layoutChanged = true;
        }
        if (box.HorizontalContentAlignment != desiredContentAlignment)
        {
            box.HorizontalContentAlignment = desiredContentAlignment;
            layoutChanged = true;
        }
        if (layoutChanged)
        {
            // После переключения выравнивания нужен ещё один проход раскладки,
            // прежде чем позиционировать прокрутку по актуальной геометрии каретки.
            ScheduleFieldLayout(box);
            return;
        }

        if (!overflowing)
        {
            if (scroll.Offset.X != 0)
                scroll.Offset = new Vector(0, scroll.Offset.Y);
            return;
        }
        if (!box.IsFocused || scroll.Viewport.Width <= 1)
            return;

        var caretX = presenter.CursorRectangle.X + presenter.Margin.Left;
        var viewportWidth = scroll.Viewport.Width;
        var margin = Math.Min(16.0, viewportWidth * 0.08);
        var offsetX = scroll.Offset.X;
        if (caretX < offsetX + margin)
            offsetX = Math.Max(0, caretX - margin);
        else if (caretX > offsetX + viewportWidth - margin)
            offsetX = caretX - viewportWidth + margin;

        var maximum = Math.Max(0, scroll.Extent.Width - viewportWidth);
        offsetX = Math.Clamp(offsetX, 0, maximum);
        if (Math.Abs(scroll.Offset.X - offsetX) > 0.1)
            scroll.Offset = new Vector(offsetX, scroll.Offset.Y);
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

        if (ReferenceEquals(sender, HostPortBox) || ReferenceEquals(sender, JoinPortBox))
            model.MarkPortTouched();
        else if (ReferenceEquals(sender, JoinAddressBox))
            model.MarkAddressTouched();
    }

    private async void OnCopyAddressClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is not Button { DataContext: LanAddressOption option } ||
                DataContext is not LanSetupViewModel model)
                return;

            var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clipboard is null)
                return;

            var copied = await model.CopyAddressAsync(option.Address, async text =>
            {
                var operation = clipboard.SetTextAsync(text);
                if (operation is not null)
                    await operation;
            });
            if (copied && ReferenceEquals(DataContext, model))
                BeginCopyFeedback(model);
        }
        catch (Exception error)
        {
            System.Diagnostics.Trace.TraceError($"Copy address click failed: {error}");
        }
    }

    private void OnRefreshAddressesClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is LanSetupViewModel model)
            model.RefreshLocalAddresses();
    }

    private void BeginCopyFeedback(LanSetupViewModel model)
    {
        _copyFeedbackTimer?.Stop();
        var timer = new DispatcherTimer { Interval = CopyFeedbackLifetime };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (ReferenceEquals(_copyFeedbackTimer, timer))
                _copyFeedbackTimer = null;
            model.ClearCopyConfirmation();
        };
        _copyFeedbackTimer = timer;
        timer.Start();
    }

    private async void OnPrimaryClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (DataContext is LanSetupViewModel model)
                await model.SubmitPrimaryAsync();
        }
        catch (Exception error)
        {
            System.Diagnostics.Trace.TraceError($"LAN primary action failed: {error}");
        }
    }

    private async Task SubmitFromKeyboardAsync(LanSetupViewModel model)
    {
        try
        {
            await model.SubmitPrimaryAsync();
        }
        catch (Exception error)
        {
            System.Diagnostics.Trace.TraceError($"LAN keyboard submit failed: {error}");
        }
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
