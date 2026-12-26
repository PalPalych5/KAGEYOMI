using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Kageyomi.App.Audio;
using Kageyomi.App.ViewModels;
using Kageyomi.App.Views;

namespace Kageyomi.App;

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
            var isSmokeTest = !string.IsNullOrWhiteSpace(Program.SmokeTestOutputDirectory);
#if DIAGNOSTICS
            // Каждый диагностический запуск получает собственный чистый временный файл настроек,
            // чтобы не влиять на пользовательский settings.json и не наследовать состояние прошлых прогонов.
            var isDiagnostics = isSmokeTest
                || Diagnostics.BattlePerformanceBenchmark.CurrentOptions is not null
                || Diagnostics.MainMenuCapture.IsActive
                || Diagnostics.GameScreensCapture.IsActive
                || Diagnostics.LanScreensCapture.IsActive
                || Diagnostics.SettingsCapture.IsActive
                || Diagnostics.SetupMemoryBenchmark.IsActive;
#else
            var isDiagnostics = isSmokeTest;
#endif
            MainViewModel model;
            if (isDiagnostics)
            {
                var diagPath = Path.Combine(Path.GetTempPath(), "Kageyomi", $"diag_settings_{Environment.ProcessId}.json");
                TryDeleteFile(diagPath);
                model = new MainViewModel(diagPath);
                desktop.Exit += (_, _) => TryDeleteFile(diagPath);
            }
            else
            {
                model = new MainViewModel();
                var audio = GameAudioDirector.CreateDefault();
                model.AttachGameAudio(audio);
                audio.StartPreload();
            }

            Resources["BattleShowArenaGrid"] = model.ShowArenaGrid;
            model.PropertyChanged += (_, change) =>
            {
                if (change.PropertyName == nameof(MainViewModel.ShowArenaGrid))
                    Resources["BattleShowArenaGrid"] = model.ShowArenaGrid;
            };

            var window = new MainWindow { DataContext = model };
            if (isSmokeTest)
                AttachSmokeTest(window, model, Program.SmokeTestOutputDirectory!);
#if DIAGNOSTICS
            if (Diagnostics.BattlePerformanceBenchmark.CurrentOptions is { } perfOptions)
                Diagnostics.BattlePerformanceBenchmark.Attach(window, perfOptions);
            Diagnostics.MainMenuCapture.Attach(window, model);
            Diagnostics.GameScreensCapture.Attach(window, model);
            Diagnostics.LanScreensCapture.Attach(window, model);
            Diagnostics.SettingsCapture.Attach(window, model);
            Diagnostics.SetupMemoryBenchmark.Attach(window, model);
#endif
            desktop.MainWindow = window;
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static void AttachSmokeTest(MainWindow window, MainViewModel model, string outputDirectory)
    {
        window.Opened += async (_, _) =>
        {
            try
            {
                Directory.CreateDirectory(outputDirectory);
                model.OpenLanHost();
                for (var i = 0; i < 3; i++)
                    await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);

                File.WriteAllText(
                    Path.Combine(outputDirectory, "smoke_report.txt"),
                    "Status=OK\nScreen=LanHostSetup\n",
                    Encoding.UTF8);
            }
            catch (Exception error)
            {
                Program.SmokeTestFailed = true;
                try
                {
                    Directory.CreateDirectory(outputDirectory);
                    File.WriteAllText(
                        Path.Combine(outputDirectory, "smoke_report.txt"),
                        "Status=ERROR\n" + error,
                        Encoding.UTF8);
                }
                catch (IOException)
                {
                }
            }
            finally
            {
                window.Close();
            }
        };
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (IOException)
        {
        }
    }
}
