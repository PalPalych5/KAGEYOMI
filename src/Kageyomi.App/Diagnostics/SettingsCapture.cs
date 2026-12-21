using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Kageyomi.App.Models;
using Kageyomi.App.ViewModels;
using Kageyomi.App.Views;
using Kageyomi.App.Views.Screens;

namespace Kageyomi.App.Diagnostics;

/// <summary>
/// Диагностический захват экрана настроек Issue #44:
/// снимает обычный режим, открытие из паузы, диалог сброса и интерактивные состояния
/// на 1920×1080, 1280×720, 1024×768 и 800×600.
/// Запуск: KAGEYOMI.exe --capture-settings &lt;каталог&gt;.
/// </summary>
internal static class SettingsCapture
{
    public static string? OutputDirectory { get; private set; }
    public static bool IsActive => !string.IsNullOrWhiteSpace(OutputDirectory);

    public static void ParseArgs(string[] args)
    {
        for (var i = 0; i < args.Length; i++)
        {
            if (string.Equals(args[i], "--capture-settings", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                OutputDirectory = args[++i];
        }
    }

    public static void Attach(MainWindow window, MainViewModel model)
    {
        if (!IsActive) return;

        window.Opened += async (_, _) =>
        {
            try
            {
                await RunAsync(window, model, OutputDirectory!);
            }
            catch (Exception error)
            {
                Program.DiagnosticFailed = true;
                Directory.CreateDirectory(OutputDirectory!);
                File.WriteAllText(Path.Combine(OutputDirectory!, "settings_report.txt"),
                    "Status=ERROR\n" + error, Encoding.UTF8);
            }
            finally
            {
                Views.Ui.UiMotion.InstantMode = false;
                window.Close();
            }
        };
    }

    private static async Task RunAsync(MainWindow window, MainViewModel model, string dir)
    {
        Views.Ui.UiMotion.InstantMode = true;
        Directory.CreateDirectory(dir);
        var report = new StringBuilder();

        void ClickButton(string name)
        {
            var button = window.GetVisualDescendants().OfType<Button>()
                .FirstOrDefault(b => b.Name == name)
                ?? throw new InvalidOperationException($"Button '{name}' not found.");
            if (!button.IsEffectivelyEnabled)
                throw new InvalidOperationException($"Button '{name}' is disabled.");
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        string FocusedLabel()
        {
            var focused = window.FocusManager?.GetFocusedElement() as Control;
            if (focused is null) return "none";
            var automationName = AutomationProperties.GetName(focused);
            return !string.IsNullOrWhiteSpace(automationName)
                ? automationName
                : focused.Name ?? focused.GetType().Name;
        }

        async Task CaptureAllSizes(string prefix)
        {
            (int W, int H)[] sizes =
            [
                (1920, 1080),
                (1280, 720),
                (1024, 768),
                (800, 600)
            ];

            foreach (var (w, h) in sizes)
            {
                await CaptureAtSizeAsync(window, w, h, Path.Combine(dir, $"{prefix}_{w}x{h}.png"));
            }

            await ResizeAndWait(window, 1280, 720);
        }

        try
        {
            window.WindowState = WindowState.Normal;
            await ResizeAndWait(window, 1280, 720);
            await WaitFrames(4);

            // 1. Обычный пользовательский запуск (секция «Звук» доступна сразу без специальных флагов)
            ClickButton("SettingsButton");
            await WaitFrames(4);
            await Task.Delay(50);
            await WaitFrames(2);
            if (!model.IsSettingsOpen)
                throw new InvalidOperationException("Settings did not open from Main Menu.");
            var audioSection = window.GetVisualDescendants().OfType<StackPanel>()
                .FirstOrDefault(panel => panel.Name == "AudioSection");
            if (audioSection is not { IsEffectivelyVisible: true })
                throw new InvalidOperationException("Audio section must be visible on normal launch.");
            report.AppendLine($"NormalOpen=OK AudioVisible={audioSection.IsEffectivelyVisible} InitialFocus={FocusedLabel()}");
            if (FocusedLabel() == "none")
                throw new InvalidOperationException("Settings did not receive initial focus.");
            await CaptureAllSizes("settings_normal");

            // 2. Узкое окно с прокруткой вниз (показать нижние ползунки и кнопки)
            await ResizeAndWait(window, 800, 600);
            await WaitFrames(3);
            var settingsView = window.FindControl<SettingsView>("SettingsScreen")
                ?? throw new InvalidOperationException("SettingsScreen not found.");
            var bodyScroll = settingsView.FindControl<ScrollViewer>("BodyScroll");
            if (bodyScroll is not null)
            {
                bodyScroll.Offset = new Vector(0, 999);
                await WaitFrames(3);
                Shot(window, Path.Combine(dir, "settings_normal_800x600_scrolled.png"));
                bodyScroll.Offset = new Vector(0, 0);
                await WaitFrames(2);

                // Стрелки вверх/вниз водят фокус по всем элементам и прокручивают
                // содержимое к нижним ползункам и кнопкам (собственный тонкий скроллбар).
                settingsView.FocusFromKeyboard(settingsView.FindControl<SettingSelector>("DisplaySelector")!);
                for (var step = 0; step < 9; step++)
                {
                    settingsView.RaiseEvent(new KeyEventArgs
                    {
                        RoutedEvent = InputElement.KeyDownEvent,
                        Key = Key.Down
                    });
                    await WaitFrames(1);
                }
                if (FocusedLabel() != "Назад" || bodyScroll.Offset.Y <= 0.5)
                    throw new InvalidOperationException(
                        $"Keyboard navigation did not scroll Settings (focus='{FocusedLabel()}', offset={bodyScroll.Offset.Y:F1}).");
                report.AppendLine($"KeyboardScroll=OK Focus={FocusedLabel()} Offset={bodyScroll.Offset.Y:F1}");
                settingsView.ResetHighlight();
                settingsView.FocusInitial();
            }

            // 3. Проверка значений ползунков 0%, 1%, 50%, 99%, 100% одновременно
            model.Settings.MasterVolume = 100;
            model.Settings.MusicVolume = 99;
            model.Settings.AmbienceVolume = 50;
            model.Settings.CombatSfxVolume = 1;
            model.Settings.UiSfxVolume = 0;
            await ResizeAndWait(window, 1280, 720);
            await WaitFrames(3);
            Shot(window, Path.Combine(dir, "settings_sliders_levels_1280x720.png"));

            var ambienceSlider = settingsView.FindControl<VolumeSlider>("AmbienceVolumeSlider")!;
            var displaySelector = settingsView.FindControl<SettingSelector>("DisplaySelector")!;

            report.AppendLine($"InitialFocusAfterResize={FocusedLabel()}");

            // Клавиатурный фокус на переключателе
            settingsView.FocusFromKeyboard(displaySelector);
            await WaitFrames(2);
            Shot(window, Path.Combine(dir, "settings_focus_selector_1280x720.png"));

            // Клавиатурный фокус и наведение на ползунке (50%)
            settingsView.FocusFromKeyboard(ambienceSlider);
            ambienceSlider.SetInteractivePreviewState(hover: true, dragging: false);
            await WaitFrames(2);
            Shot(window, Path.Combine(dir, "settings_focus_slider_1280x720.png"));
            ambienceSlider.SetInteractivePreviewState(hover: false, dragging: false);
            settingsView.ResetHighlight();

            // 4. Диалог подтверждения сброса настроек
            await ResizeAndWait(window, 1280, 720);
            await WaitFrames(3);
            ClickButton("ResetSettingsButton");
            await WaitFrames(4);
            var confirm = window.FindControl<Control>("ConfirmNavigation");
            if (confirm is not { IsVisible: true })
                throw new InvalidOperationException("Reset confirmation dialog did not open.");
            Shot(window, Path.Combine(dir, "settings_reset_confirm_1280x720.png"));

            ClickButton("AcceptNavigation");
            await WaitFrames(4);
            if (!model.IsSettingsOpen || model.Settings.AudioSettings != AudioSettings.Default)
                throw new InvalidOperationException("Reset confirmation did not restore default settings while keeping Settings open.");
            report.AppendLine($"ResetConfirm=OK MusicAfterReset={model.Settings.MusicVolume}");

            // Возврат в главное меню
            ClickButton("BackFromSettings");
            await WaitFrames(4);
            if (model.IsSettingsOpen || !model.IsMainMenuVisible)
                throw new InvalidOperationException("Back from Settings did not return to Main Menu.");
            report.AppendLine("BackToMenu=OK");

            // 5. Открытие настроек из меню паузы поверх боя
            await window.StartLocalAsync(MatchConfiguration.LocalDefault, timeLimitFrames: 12);
            await WaitFrames(6);
            model.IsBattleMenuOpen = true;
            await WaitFrames(4);
            ClickButton("PauseSettingsButton");
            await WaitFrames(4);
            if (!model.IsSettingsOpen || !model.IsBattleMenuOpen)
                throw new InvalidOperationException("Settings did not open from Pause Menu.");
            Shot(window, Path.Combine(dir, "settings_from_pause_1280x720.png"));

            ClickButton("BackFromSettings");
            await WaitFrames(4);
            if (model.IsSettingsOpen || !model.IsPauseVisible)
                throw new InvalidOperationException("Closing Settings did not return to Pause Menu.");
            report.AppendLine("BackToPause=OK");

            model.ReturnToMenu();
            await WaitFrames(4);

            // 6. Проверка сохранения, миграции и валидации настроек при перезапуске MainViewModel
            VerifyPersistenceRoundTrip(report);

            report.AppendLine("Status=OK");
        }
        finally
        {
            File.WriteAllText(Path.Combine(dir, "settings_report.txt"), report.ToString(), Encoding.UTF8);
        }
    }

    private static void VerifyPersistenceRoundTrip(StringBuilder report)
    {
        var tempPath = Path.Combine(Path.GetTempPath(), $"kageyomi-settings-roundtrip-{Guid.NewGuid():N}.json");
        try
        {
            var first = new MainViewModel(tempPath);
            first.DisplayMode = DisplayMode.Windowed;
            first.ShowArenaGrid = true;
            first.ShowActionNames = false;
            first.Settings.MasterVolume = 60;
            first.Settings.MusicVolume = 25;
            first.Settings.AmbienceVolume = 0;
            first.Settings.CombatSfxVolume = 100;
            first.Settings.UiSfxVolume = 45;
            first.FlushPendingSettingsSave();

            var restarted = new MainViewModel(tempPath);
            if (restarted.DisplayMode != DisplayMode.Windowed ||
                !restarted.ShowArenaGrid ||
                restarted.ShowActionNames ||
                restarted.Settings.MasterVolume != 60 ||
                restarted.Settings.MusicVolume != 25 ||
                restarted.Settings.AmbienceVolume != 0 ||
                restarted.Settings.CombatSfxVolume != 100 ||
                restarted.Settings.UiSfxVolume != 45)
            {
                throw new InvalidOperationException("Settings failed to persist across MainViewModel restart.");
            }

            // Проверка обратной совместимости (файл без Audio и со старым полем Theme)
            File.WriteAllText(tempPath, """{"ShowActionNames":false,"Mode":1,"ShowArenaGrid":true,"Theme":"Dark"}""");
            var legacy = new MainViewModel(tempPath);
            if (legacy.DisplayMode != DisplayMode.Fullscreen ||
                legacy.ShowActionNames ||
                !legacy.ShowArenaGrid ||
                legacy.Settings.AudioSettings != AudioSettings.Default)
            {
                throw new InvalidOperationException("Legacy settings without Audio did not load expected defaults.");
            }

            // Проверка валидации/ограничения некорректных значений громкости
            File.WriteAllText(tempPath, """{"ShowActionNames":true,"Mode":0,"Audio":{"MasterVolume":180,"MusicVolume":-15,"AmbienceVolume":"bad","CombatSfxVolume":50.4,"UiSfxVolume":null}}""");
            var clamped = new MainViewModel(tempPath);
            if (clamped.Settings.MasterVolume != 100 ||
                clamped.Settings.MusicVolume != 0 ||
                clamped.Settings.AmbienceVolume != AudioSettings.DefaultAmbienceVolume ||
                clamped.Settings.CombatSfxVolume != 50 ||
                clamped.Settings.UiSfxVolume != AudioSettings.DefaultUiSfxVolume)
            {
                throw new InvalidOperationException("Corrupted/out-of-range Audio values were not clamped safely.");
            }

            report.AppendLine("PersistenceRoundTrip=OK LegacyMigration=OK AudioValidation=OK");
        }
        finally
        {
            try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch (IOException) { }
            try { if (File.Exists(tempPath + ".tmp")) File.Delete(tempPath + ".tmp"); } catch (IOException) { }
        }
    }

    private static async Task CaptureAtSizeAsync(Window window, int width, int height, string path)
    {
        await ResizeAndWait(window, width, height);
        await WaitFrames(3);
        if (Math.Abs(window.Bounds.Width - width) < 0.5 &&
            Math.Abs(window.Bounds.Height - height) < 0.5)
        {
            Shot(window, path);
            return;
        }

        if (window.Content is not Control content)
            throw new InvalidOperationException("Window content is missing.");

        var previousWidth = content.Width;
        var previousHeight = content.Height;
        try
        {
            content.Width = width;
            content.Height = height;
            content.Measure(new Size(width, height));
            content.Arrange(new Rect(0, 0, width, height));
            content.UpdateLayout();
            await WaitFrames(2);
            content.Measure(new Size(width, height));
            content.Arrange(new Rect(0, 0, width, height));
            content.UpdateLayout();
            Shot(content, path);
        }
        finally
        {
            content.Width = previousWidth;
            content.Height = previousHeight;
            content.InvalidateMeasure();
            content.InvalidateArrange();
        }
    }

    private static async Task ResizeAndWait(Window window, int width, int height)
    {
        window.Width = width;
        window.Height = height;
        window.Arrange(new Rect(0, 0, width, height));
        window.UpdateLayout();
        await WaitFrames(3);
    }

    private static void Shot(Control control, string path)
    {
        var width = Math.Max(1, (int)Math.Round(control.Bounds.Width));
        var height = Math.Max(1, (int)Math.Round(control.Bounds.Height));
        using var bitmap = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96));
        bitmap.Render(control);
#pragma warning disable CS0618
        bitmap.Save(path);
#pragma warning restore CS0618
    }

    private static async Task WaitFrames(int count)
    {
        for (var i = 0; i < count; i++)
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);
    }
}
