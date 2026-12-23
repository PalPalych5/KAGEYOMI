using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Kageyomi.App.Views.Ui;

public partial class OpponentForecastPicker : UserControl
{
    public OpponentForecastPicker()
    {
        InitializeComponent();
        OptionsScroll.AddHandler(PointerWheelChangedEvent, OnWheel, RoutingStrategies.Tunnel | RoutingStrategies.Bubble, handledEventsToo: false);
        OptionsScroll.AddHandler(KeyDownEvent, OnPopupKeyDown, RoutingStrategies.Tunnel);
        PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty && !IsVisible) PickerToggle.IsChecked = false;
        };
    }

    internal bool TryClosePopup()
    {
        if (PickerToggle.IsChecked != true)
            return false;

        PickerToggle.IsChecked = false;
        // После закрытия клавиатурный фокус не остаётся в скрытом списке.
        PickerToggle.Focus();
        return true;
    }

    private void OnPopupKeyDown(object? sender, KeyEventArgs e)
    {
        // Запасной обработчик на случай отдельного маршрута событий Popup.
        if (e.Key == Key.Escape && TryClosePopup())
            e.Handled = true;
    }

    private void OnWheel(object? sender, PointerWheelEventArgs e)
    {
        var scroll = OptionsScroll;
        if (e.Delta.Y == 0) return;
        scroll.Offset = new Avalonia.Vector(scroll.Offset.X,
            System.Math.Clamp(scroll.Offset.Y - e.Delta.Y * 48, 0, System.Math.Max(0, scroll.Extent.Height - scroll.Viewport.Height)));
        e.Handled = true;
    }

    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (PickerToggle is not null) PickerToggle.IsChecked = false;
    }
}
