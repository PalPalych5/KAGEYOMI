using System;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Kageyomi.App.Models;
using Kageyomi.App.ViewModels;
using Kageyomi.App.Views;
using Kageyomi.Core;
using Kageyomi.Core.Multiplayer;

namespace Kageyomi.App.Diagnostics;

/// <summary>
/// Диагностический захват LAN-состояний интерфейса (Issue #37): снимает экран загрузки,
/// активный бой, ожидание соперника, разрешение хода, отключение, результаты и реванш
/// на разрешениях 1920×1080, 1280×720, 1024×768 и 800×600.
/// Запуск: KAGEYOMI.exe --capture-lan-screens &lt;каталог&gt;.
/// </summary>
internal static class LanScreensCapture
{
    private static readonly (int W, int H)[] Sizes =
    [
        (1920, 1080),
        (1280, 720),
        (1024, 768),
        (800, 600)
    ];

    private static readonly (int W, int H)[] SetupSizes =
    [
        (1920, 1080),
        (1280, 720),
        (800, 600)
    ];

    public static string? OutputDirectory { get; private set; }
    public static string? SetupOutputDirectory { get; private set; }
    public static bool IsActive => !string.IsNullOrWhiteSpace(OutputDirectory) || !string.IsNullOrWhiteSpace(SetupOutputDirectory);

    public static void ParseArgs(string[] args)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], "--capture-lan-screens", StringComparison.OrdinalIgnoreCase))
                OutputDirectory = args[i + 1];
            else if (string.Equals(args[i], "--capture-lan-setup", StringComparison.OrdinalIgnoreCase))
                SetupOutputDirectory = args[i + 1];
        }
    }

    public static void Attach(MainWindow window, MainViewModel model)
    {
        if (!IsActive) return;

        window.Opened += async (_, _) =>
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(SetupOutputDirectory))
                    await RunSetupCaptureAsync(window, model, SetupOutputDirectory!);
                if (!string.IsNullOrWhiteSpace(OutputDirectory))
                    await RunAsync(window, model, OutputDirectory!);
            }
            catch (Exception error)
            {
                Program.DiagnosticFailed = true;
                var dir = SetupOutputDirectory ?? OutputDirectory!;
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, "lan_report.txt"),
                    "Status=ERROR\n" + error, Encoding.UTF8);
            }
            finally
            {
                window.Close();
            }
        };
    }

    private static async Task RunSetupCaptureAsync(MainWindow window, MainViewModel model, string dir)
    {
        Directory.CreateDirectory(dir);
        // 1. Один физический интерфейс (10.x.x.x университетской сети).
        model.OpenLanHost();
        await WaitFrames(3);
        var screenHost = window.FindControl<ContentControl>("ScreenHost")
            ?? throw new InvalidOperationException("ScreenHost not found.");
        var hostView = screenHost.Content as Views.Screens.LanSetupView
            ?? throw new InvalidOperationException("LanSetupView not active inside ScreenHost.");
        var singleVm = new LanSetupViewModel(
            LanSetupMode.Host,
            new IdleConnector(),
            () => [new LanAddressCandidate("10.24.15.8", "Ethernet", LanAddressKind.LocalNetwork, HasDefaultGateway: true)]);
        hostView.DataContext = singleVm;
        await WaitFrames(3);
        foreach (var (w, h) in SetupSizes)
            await CaptureAtAsync(window, w, h, Path.Combine(dir, $"lan_host_single_{w}x{h}.png"));

        // 2. Несколько физических интерфейсов (Ethernet + Wi-Fi).
        var multiVm = new LanSetupViewModel(
            LanSetupMode.Host,
            new IdleConnector(),
            () =>
            [
                new LanAddressCandidate("10.24.15.8", "Ethernet", LanAddressKind.LocalNetwork, HasDefaultGateway: true),
                new LanAddressCandidate("192.168.1.42", "Wi‑Fi", LanAddressKind.LocalNetwork, HasDefaultGateway: true)
            ]);
        hostView.DataContext = multiVm;
        await WaitFrames(3);
        foreach (var (w, h) in SetupSizes)
            await CaptureAtAsync(window, w, h, Path.Combine(dir, $"lan_host_multi_{w}x{h}.png"));

        // 3. Подходящих физических интерфейсов нет.
        var noneVm = new LanSetupViewModel(
            LanSetupMode.Host,
            new IdleConnector(),
            () => Array.Empty<LanAddressCandidate>());
        hostView.DataContext = noneVm;
        await WaitFrames(3);
        foreach (var (w, h) in SetupSizes)
            await CaptureAtAsync(window, w, h, Path.Combine(dir, $"lan_host_none_{w}x{h}.png"));

        // 4. Состояние ожидания соперника.
        var waitingVm = new LanSetupViewModel(
            LanSetupMode.Host,
            new IdleConnector(),
            () => [new LanAddressCandidate("10.24.15.8", "Ethernet", LanAddressKind.LocalNetwork, HasDefaultGateway: true)]);
        hostView.DataContext = waitingVm;
        _ = waitingVm.SubmitPrimaryAsync();
        await WaitFrames(4);
        foreach (var (w, h) in SetupSizes)
            await CaptureAtAsync(window, w, h, Path.Combine(dir, $"lan_host_waiting_{w}x{h}.png"));
        waitingVm.CancelConnection();
        await WaitFrames(2);

        // 5. Экран подключения (Join).
        model.OpenLanJoin();
        await WaitFrames(3);
        foreach (var (w, h) in SetupSizes)
            await CaptureAtAsync(window, w, h, Path.Combine(dir, $"lan_join_{w}x{h}.png"));

        File.WriteAllText(Path.Combine(dir, "lan_setup_report.txt"), "Status=OK\n", Encoding.UTF8);
    }

    private sealed class IdleConnector : ILanMatchConnector
    {
        public Task ConnectAsync(LanEndpointSettings settings, CancellationToken cancellationToken) =>
            Task.Delay(Timeout.Infinite, cancellationToken);
    }

    private static async Task RunAsync(MainWindow window, MainViewModel model, string dir)
    {
        Directory.CreateDirectory(dir);
        var report = new StringBuilder();

        // 1. Экран загрузки боя поверх открытого LanHost (проверка непрозрачной текстуры без просвечивания).
        window.EnsureOverlayBackdrop();
        model.OpenLanHost();
        await WaitFrames(3);
        var loadingOverlay = window.FindControl<Grid>("BattleLoadingOverlay")!;
        var loadingText = window.FindControl<TextBlock>("BattleLoadingText")!;
        loadingText.Text = "Подготовка боя…";
        loadingOverlay.IsVisible = true;
        await WaitFrames(3);
        foreach (var (w, h) in Sizes)
            await CaptureAtAsync(window, w, h, Path.Combine(dir, $"01_loading_overlay_{w}x{h}.png"));
        loadingOverlay.IsVisible = false;
        report.AppendLine("Captured 01_loading_overlay across 4 resolutions.");

        // 2. Подготовка сцены боя и loopback-сессия Host + Client.
        model.NavigateToMainMenu();
        await WaitFrames(2);
        await window.StartLocalAsync(MatchConfiguration.LocalDefault, timeLimitFrames: 10);
        await WaitFrames(4);
        model.ReturnToMenu();
        await WaitFrames(2);

        var host = new LanMatchHost("Ая", timeLimitFrames: 10);
        var client = new LanMatchClient("Рэн");
        host.StartListening(IPAddress.Loopback, 0);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await Task.WhenAll(host.AcceptClientAsync(cts.Token), client.ConnectAsync("127.0.0.1", host.BoundPort, cts.Token));

        model.StartPreparedLan(host, action => Dispatcher.UIThread.Post(action));
        await WaitFrames(5);
        var battle = model.Battle!;

        // 2a. Активный выбор действия.
        await CaptureAtAsync(window, 1280, 720, Path.Combine(dir, "02_lan_battle_active_1280x720.png"));
        await CaptureAtAsync(window, 800, 600, Path.Combine(dir, "02_lan_battle_active_800x600.png"));

        // 2b. Ожидание соперника после подтверждения локального решения.
        var win = host.CurrentWindow!;
        var hostSubmit = await host.SubmitLocalChoiceAsync(win.TurnIndex, win.FrameIndex, DecisionChoice.StartMove("wait"));
        report.AppendLine($"hostSubmit={hostSubmit.IsValid} awaiting={host.IsAwaitingLocalChoice}");
        await Task.Delay(120);
        await WaitFrames(5);
        foreach (var (w, h) in Sizes)
            await CaptureAtAsync(window, w, h, Path.Combine(dir, $"03_lan_waiting_opponent_{w}x{h}.png"));
        report.AppendLine($"Waiting state: Title='{battle.ResolutionStatusTitle}' Detail='{battle.ResolutionStatusDetail}'");

        // 2c. Разрешение хода.
        var clientSubmit = await client.SubmitLocalChoiceAsync(win.TurnIndex, win.FrameIndex, DecisionChoice.StartMove("step", MoveDirection.Forward, MoveIntensity.Medium));
        report.AppendLine($"clientSubmit={clientSubmit.IsValid}");
        await WaitUntil(() => !battle.IsTurnRunning && battle.Snapshot.TurnIndex > win.TurnIndex, 6000);
        await WaitFrames(6);
        foreach (var (w, h) in Sizes)
            await CaptureAtAsync(window, w, h, Path.Combine(dir, $"04_lan_after_turn_{w}x{h}.png"));

        // 2d. Терминальное отключение во время боя.
        await client.DisconnectAsync("Сессия закрыта.");
        await WaitUntil(() => battle.IsDisconnected && battle.ShowTerminalStatus, 5000);
        await WaitFrames(5);
        foreach (var (w, h) in Sizes)
            await CaptureAtAsync(window, w, h, Path.Combine(dir, $"05_lan_disconnected_battle_{w}x{h}.png"));
        report.AppendLine($"Disconnect state: Title='{battle.TerminalStatusTitle}' Detail='{battle.TerminalStatusDetail}' CanReturn={battle.CanReturnToMenuFromTerminal}");

        // 3. Экран результатов и состояния реванша / отключения.
        model.ReturnToMenu();
        await WaitFrames(2);
        var host2 = new LanMatchHost("Ая", timeLimitFrames: 1);
        var client2 = new LanMatchClient("Рэн");
        host2.StartListening(IPAddress.Loopback, 0);
        using var cts2 = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await Task.WhenAll(host2.AcceptClientAsync(cts2.Token), client2.ConnectAsync("127.0.0.1", host2.BoundPort, cts2.Token));
        model.StartPreparedLan(host2, action => Dispatcher.UIThread.Post(action));
        await WaitFrames(3);
        var w2 = host2.CurrentWindow!;
        await Task.WhenAll(
            host2.SubmitLocalChoiceAsync(w2.TurnIndex, w2.FrameIndex, DecisionChoice.StartMove("wait")),
            client2.SubmitLocalChoiceAsync(w2.TurnIndex, w2.FrameIndex, DecisionChoice.StartMove("wait")));
        await WaitUntil(() => model.CurrentScreen == AppScreen.Results && model.Results is not null, 6000);
        await WaitFrames(5);
        await CaptureAtAsync(window, 1280, 720, Path.Combine(dir, "06_lan_results_initial_1280x720.png"));

        await host2.RequestRematchAsync();
        await WaitFrames(4);
        model.Results!.UpdateNetworkRematchState(true, false, false, null);
        await WaitFrames(3);
        await CaptureAtAsync(window, 1280, 720, Path.Combine(dir, "07_lan_results_waiting_1280x720.png"));

        model.Results!.UpdateNetworkRematchState(false, true, false, null);
        await WaitFrames(4);
        foreach (var (w, h) in Sizes)
            await CaptureAtAsync(window, w, h, Path.Combine(dir, $"08_lan_results_offer_{w}x{h}.png"));

        await client2.DisconnectAsync("Сессия закрыта.");
        await WaitUntil(() => model.Battle?.IsDisconnected == true, 5000);
        await Task.Delay(120);
        await WaitFrames(4);
        await CaptureAtAsync(window, 1280, 720, Path.Combine(dir, "09_lan_results_disconnected_1280x720.png"));

        await client2.DisposeAsync();
        model.ReturnToMenu();
        await WaitFrames(2);

        report.AppendLine("Status=OK");
        File.WriteAllText(Path.Combine(dir, "lan_report.txt"), report.ToString(), Encoding.UTF8);
    }

    private static async Task WaitUntil(Func<bool> condition, int timeoutMs)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException("Timed out waiting for condition.");
            await Task.Delay(30);
            await WaitFrames(1);
        }
    }

    private static async Task CaptureAtAsync(Window window, int width, int height, string path)
    {
        window.Width = width;
        window.Height = height;
        window.Arrange(new Rect(0, 0, width, height));
        window.UpdateLayout();
        await WaitFrames(3);

        if (window.Content is not Control content)
            throw new InvalidOperationException("Window content missing.");

        var prevW = content.Width;
        var prevH = content.Height;
        try
        {
            content.Width = width;
            content.Height = height;
            content.Measure(new Size(width, height));
            content.Arrange(new Rect(0, 0, width, height));
            content.UpdateLayout();
            await WaitFrames(1);
            var w = Math.Max(1, (int)Math.Round(content.Bounds.Width));
            var h = Math.Max(1, (int)Math.Round(content.Bounds.Height));
            using var bitmap = new RenderTargetBitmap(new PixelSize(w, h), new Vector(96, 96));
            bitmap.Render(content);
#pragma warning disable CS0618
            bitmap.Save(path);
#pragma warning restore CS0618
        }
        finally
        {
            content.Width = prevW;
            content.Height = prevH;
            content.InvalidateMeasure();
            content.InvalidateArrange();
        }
    }

    private static async Task WaitFrames(int count)
    {
        for (var i = 0; i < count; i++)
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);
    }
}
