using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using YomiLite.App.ViewModels;
using YomiLite.App.Views;

namespace YomiLite.App;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var model = new MainViewModel();
            Resources["BattleShowArenaGrid"] = model.ShowArenaGrid;
            model.PropertyChanged += (_, change) =>
            {
                if (change.PropertyName == nameof(MainViewModel.ShowArenaGrid))
                    Resources["BattleShowArenaGrid"] = model.ShowArenaGrid;
            };

            var window = new MainWindow { DataContext = model };
            if (Diagnostics.BattlePerformanceBenchmark.CurrentOptions is { } perfOptions)
                Diagnostics.BattlePerformanceBenchmark.Attach(window, perfOptions);
            desktop.MainWindow = window;
        }

        base.OnFrameworkInitializationCompleted();
    }
}
