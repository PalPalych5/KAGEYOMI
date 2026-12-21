using Avalonia;
using Avalonia.Controls;
using Kageyomi.App.Models;

namespace Kageyomi.App.Views;

public partial class FighterHud : UserControl
{
    public static readonly StyledProperty<FighterHudDisplay?> ForecastHudProperty =
        AvaloniaProperty.Register<FighterHud, FighterHudDisplay?>(nameof(ForecastHud));

    public FighterHudDisplay? ForecastHud
    {
        get => GetValue(ForecastHudProperty);
        set => SetValue(ForecastHudProperty, value);
    }

    public FighterHud()
    {
        InitializeComponent();
    }
}
