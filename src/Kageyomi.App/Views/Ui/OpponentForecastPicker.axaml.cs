using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using System.Linq;

namespace Kageyomi.App.Views.Ui;

public partial class OpponentForecastPicker : UserControl
{
    public OpponentForecastPicker()
    {
        InitializeComponent();
        Options.AddHandler(PointerWheelChangedEvent, OnWheel, RoutingStrategies.Tunnel);
        PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty && !IsVisible) PickerToggle.IsChecked = false;
        };
    }

    private void OnWheel(object? sender, PointerWheelEventArgs e)
    {
        var scroll = Options.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
        if (scroll is null) return;
        scroll.Offset = new Avalonia.Vector(scroll.Offset.X,
            System.Math.Clamp(scroll.Offset.Y - e.Delta.Y * 48, 0, System.Math.Max(0, scroll.Extent.Height - scroll.Viewport.Height)));
        e.Handled = true;
    }

    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (PickerToggle is not null) PickerToggle.IsChecked = false;
    }
}
