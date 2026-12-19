using Avalonia.Controls;
using Avalonia.Interactivity;
using Kageyomi.App.ViewModels;

namespace Kageyomi.App.Views.Ui;

/// <summary>
/// Изолированная панель прогноза. Подключается только явно, через DataContext типа
/// <see cref="PredictionPanelViewModel"/>; в текущем боевом экране не используется.
/// Готовый прогноз, снимок и гипотезы передаёт внешний контроллер (Issue #40).
/// </summary>
public partial class PredictionPanel : UserControl
{
    public PredictionPanel()
    {
        InitializeComponent();
    }

    private void OnClearForecastClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is PredictionPanelViewModel viewModel)
            viewModel.ClearForecast();
    }
}
