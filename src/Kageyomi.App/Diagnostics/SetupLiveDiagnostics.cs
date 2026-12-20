using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Kageyomi.App.ViewModels;
using Kageyomi.App.Views;
using Kageyomi.App.Views.Screens;

namespace Kageyomi.App.Diagnostics;

/// <summary>
/// Проверка экрана подготовки в живом окне настоящими событиями ОС: курсор
/// перемещается Win32 SetCursorPos (наведение получает PointerOverPreProcessor
/// Avalonia), клики и клавиши идут через mouse_event/keybd_event. Псевдоклассы
/// принудительно не выставляются. Запуск: KAGEYOMI.exe --verify-setup-live &lt;каталог&gt;.
/// </summary>
internal static class SetupLiveDiagnostics
{
    private const int SwRestore = 9;
    private const uint MouseEventLeftDown = 0x0002;
    private const uint MouseEventLeftUp = 0x0004;
    private const uint MouseEventMove = 0x0001;
    private const uint KeyEventKeyUp = 0x0002;
    private const uint KeyEventUnicode = 0x0004;

    private const byte VkTab = 0x09;
    private const byte VkEnter = 0x0D;
    private const byte VkShift = 0x10;
    private const byte VkControl = 0x11;
    private const byte VkEscape = 0x1B;
    private const byte VkBack = 0x08;
    private const byte VkA = 0x41;
    private const byte VkC = 0x43;
    private const byte VkV = 0x56;
    private const byte Vk1 = 0x31;
    private const byte VkLeft = 0x25;
    private const byte VkRight = 0x27;
    private const byte VkHome = 0x24;
    private const byte VkEnd = 0x23;

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public ushort VirtualKey;
        public ushort ScanCode;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct NativeInput
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(8)] public KeyboardInput Keyboard;
    }

    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] private static extern bool BringWindowToTop(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern IntPtr SetFocus(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
    [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool attach);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);
    [DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] private static extern uint MapVirtualKey(uint code, uint mapType);
    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, NativeInput[] inputs, int size);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool OpenClipboard(IntPtr owner);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool EmptyClipboard();
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetClipboardData(uint format, IntPtr data);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool CloseClipboard();
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr GlobalLock(IntPtr memory);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GlobalUnlock(IntPtr memory);

    public static string? OutputDirectory { get; private set; }
    public static bool IsActive => !string.IsNullOrWhiteSpace(OutputDirectory);

    public static void ParseArgs(string[] args)
    {
        for (var i = 0; i < args.Length - 1; i++)
            if (string.Equals(args[i], "--verify-setup-live", StringComparison.OrdinalIgnoreCase))
                OutputDirectory = args[i + 1];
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
                File.WriteAllText(Path.Combine(OutputDirectory!, "live_report.txt"),
                    "Status=ERROR\n" + error, Encoding.UTF8);
            }
            finally
            {
                window.Close();
            }
        };
    }

    private static async Task RunAsync(MainWindow window, MainViewModel model, string dir)
    {
        Directory.CreateDirectory(dir);
        var log = new StringBuilder();
        var hwnd = window.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        async Task EnsureForeground()
        {
            if (GetForegroundWindow() == hwnd) return;
            ShowWindow(hwnd, SwRestore);
            window.Topmost = true;
            window.Activate();
            BringWindowToTop(hwnd);
            SetForegroundWindow(hwnd);
            if (GetForegroundWindow() != hwnd)
            {
                var foregroundThread = GetWindowThreadProcessId(GetForegroundWindow(), out _);
                var currentThread = GetCurrentThreadId();
                AttachThreadInput(currentThread, foregroundThread, true);
                SetForegroundWindow(hwnd);
                BringWindowToTop(hwnd);
                SetFocus(hwnd);
                AttachThreadInput(currentThread, foregroundThread, false);
            }

            await Task.Delay(350);
        }

        ShowWindow(hwnd, SwRestore);
        window.Topmost = true;
        window.Activate();
        SetForegroundWindow(hwnd);
        await EnsureForeground();
        await Task.Delay(500);

        void Log(string line) => log.AppendLine(line);

        T Find<T>(string name) where T : Control =>
            window.GetVisualDescendants().OfType<T>().Single(control => control.Name == name);

        Button Button(string name) => Find<Button>(name);
        TextBox Input(string name) => Find<TextBox>(name);
        Grid Field(string name) => Find<Grid>(name);
        Image FieldBrush(string name) => Field(name).GetVisualDescendants().OfType<Image>().First();
        Image ButtonBrush(Button button) => button.GetVisualDescendants().OfType<Image>()
            .First(i => i.Classes.Contains("brush-surface"));
        TextBlock ButtonLabel(Button button) => button.GetVisualDescendants().OfType<TextBlock>()
            .First(t => t.Classes.Contains("brush-button-label"));
        ScrollViewer ScrollOf(TextBox input) => input.GetVisualDescendants().OfType<ScrollViewer>()
            .First(s => s.Name == "PART_ScrollViewer");
        string ScrollState(TextBox input, ScrollViewer scroll)
        {
            var max = Math.Max(0, scroll.Extent.Width - scroll.Viewport.Width);
            var visibleBars = input.GetVisualDescendants().OfType<ScrollBar>()
                .Count(bar => bar.IsVisible && bar.Opacity > 0.001);
            return $"caret={input.CaretIndex}/{input.Text!.Length}; offset={scroll.Offset.X:F1}/{max:F1}; extent={scroll.Extent.Width:F1}; viewport={scroll.Viewport.Width:F1}; hbar={scroll.HorizontalScrollBarVisibility}; visibleBars={visibleBars}";
        }

        Point ToScreen(Control control, double localX, double localY)
        {
            var inWindow = control.TranslatePoint(new Point(localX, localY), window)
                ?? throw new InvalidOperationException($"Cannot translate {control.Name} to window.");
            var screen = window.PointToScreen(inWindow);
            return new Point(screen.X, screen.Y);
        }

        async Task Frames(int count = 3)
        {
            for (var i = 0; i < count; i++)
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);
            await Task.Delay(70);
        }

        void MoveToScreen(Point point)
        {
            SetCursorPos((int)Math.Round(point.X), (int)Math.Round(point.Y));
            mouse_event(MouseEventMove, 0, 0, 0, UIntPtr.Zero);
        }

        async Task MoveTo(Point screen, int settleMs = 230)
        {
            MoveToScreen(screen);
            await Task.Delay(settleMs);
            await Frames(2);
        }

        async Task MoveToSky()
        {
            var p = ToScreen(window, 640, 100);
            SetCursorPos((int)Math.Round(p.X), (int)Math.Round(p.Y));
            mouse_event(MouseEventMove, 0, 0, 0, UIntPtr.Zero);
            await Task.Delay(230);
            await Frames(2);
        }

        async Task Hover(Control control, double lx = 0.5, double ly = 0.5)
        {
            await MoveTo(ToScreen(control, control.Bounds.Width * lx, control.Bounds.Height * ly));
        }

        async Task ClickWindowPoint(double x, double y)
        {
            await EnsureForeground();
            await MoveTo(ToScreen(window, x, y), 150);
            mouse_event(MouseEventLeftDown, 0, 0, 0, UIntPtr.Zero);
            await Task.Delay(70);
            mouse_event(MouseEventLeftUp, 0, 0, 0, UIntPtr.Zero);
            await Task.Delay(220);
            await Frames(3);
        }

        async Task ClickAt(Control control, double lx = 0.5, double ly = 0.5)
        {
            await EnsureForeground();
            await Hover(control, lx, ly);
            mouse_event(MouseEventLeftDown, 0, 0, 0, UIntPtr.Zero);
            await Task.Delay(70);
            mouse_event(MouseEventLeftUp, 0, 0, 0, UIntPtr.Zero);
            await Task.Delay(220);
            await Frames(3);
        }

        async Task DoubleClickAt(Control control, double lx, double ly)
        {
            await MoveTo(ToScreen(control, control.Bounds.Width * lx, control.Bounds.Height * ly), 150);
            mouse_event(MouseEventLeftDown, 0, 0, 0, UIntPtr.Zero);
            await Task.Delay(35);
            mouse_event(MouseEventLeftUp, 0, 0, 0, UIntPtr.Zero);
            await Task.Delay(45);
            mouse_event(MouseEventLeftDown, 0, 0, 0, UIntPtr.Zero);
            await Task.Delay(35);
            mouse_event(MouseEventLeftUp, 0, 0, 0, UIntPtr.Zero);
            await Task.Delay(220);
            await Frames(3);
        }

        async Task DragAt(Control control, double fromX, double toX)
        {
            var y = control.Bounds.Height * 0.5;
            var from = ToScreen(control, fromX, y);
            var to = ToScreen(control, toX, y);
            await MoveTo(from, 120);
            mouse_event(MouseEventLeftDown, 0, 0, 0, UIntPtr.Zero);
            await Task.Delay(50);
            for (var i = 1; i <= 10; i++)
            {
                SetCursorPos(
                    (int)Math.Round(from.X + (to.X - from.X) * i / 10.0),
                    (int)Math.Round(from.Y));
                mouse_event(MouseEventMove, 0, 0, 0, UIntPtr.Zero);
                await Task.Delay(25);
            }

            await Task.Delay(120);
            await Frames(2);
        }

        void KeyDown(byte vk, params byte[] modifiers)
        {
            foreach (var m in modifiers)
                keybd_event(m, (byte)MapVirtualKey(m, 0), 0, UIntPtr.Zero);
            keybd_event(vk, (byte)MapVirtualKey(vk, 0), 0, UIntPtr.Zero);
        }

        void KeyUp(byte vk, params byte[] modifiers)
        {
            keybd_event(vk, (byte)MapVirtualKey(vk, 0), KeyEventKeyUp, UIntPtr.Zero);
            for (var i = modifiers.Length - 1; i >= 0; i--)
                keybd_event(modifiers[i], (byte)MapVirtualKey(modifiers[i], 0), KeyEventKeyUp, UIntPtr.Zero);
        }

        async Task Tap(byte vk, params byte[] modifiers)
        {
            KeyDown(vk, modifiers);
            await Task.Delay(35);
            KeyUp(vk, modifiers);
            await Task.Delay(160);
            await Frames(3);
        }

        async Task TypeUnicode(string text)
        {
            var inputs = new List<NativeInput>(text.Length * 2);
            foreach (var ch in text)
            {
                inputs.Add(new NativeInput { Type = 1, Keyboard = new KeyboardInput { ScanCode = ch, Flags = KeyEventUnicode } });
                inputs.Add(new NativeInput { Type = 1, Keyboard = new KeyboardInput { ScanCode = ch, Flags = KeyEventUnicode | KeyEventKeyUp } });
            }

            var sent = SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<NativeInput>());
            if (sent != inputs.Count)
                throw new InvalidOperationException($"SendInput отправил {sent} из {inputs.Count}; ошибка {Marshal.GetLastWin32Error()}.");
            await Task.Delay(180);
            await Frames(4);
        }

        async Task SetClipboard(string text)
        {
            for (var attempt = 0; attempt < 10 && !OpenClipboard(hwnd); attempt++)
                await Task.Delay(30);
            try
            {
                if (!EmptyClipboard()) throw new InvalidOperationException("EmptyClipboard failed.");
                var bytes = (text.Length + 1) * 2;
                var handle = GlobalAlloc(0x0002, (UIntPtr)bytes);
                if (handle == IntPtr.Zero) throw new InvalidOperationException("GlobalAlloc failed.");
                var target = GlobalLock(handle);
                try
                {
                    var chars = text.ToCharArray();
                    Marshal.Copy(chars, 0, target, chars.Length);
                    Marshal.WriteInt16(target, chars.Length * 2, 0);
                }
                finally
                {
                    GlobalUnlock(handle);
                }

                if (SetClipboardData(13, handle) == IntPtr.Zero)
                    throw new InvalidOperationException("SetClipboardData failed.");
            }
            finally
            {
                CloseClipboard();
            }

            await Task.Delay(80);
        }

        string Focused()
        {
            var focused = window.FocusManager?.GetFocusedElement() as Control;
            if (focused is null) return "none";
            var name = AutomationProperties.GetName(focused);
            return string.IsNullOrWhiteSpace(name) ? focused.Name ?? focused.GetType().Name : name;
        }

        static string ColorOf(IBrush? brush) => brush is ISolidColorBrush solid
            ? $"#{solid.Color.A:x2}{solid.Color.R:x2}{solid.Color.G:x2}{solid.Color.B:x2}"
            : "none";

        void Shot(string name)
        {
            var width = Math.Max(1, (int)Math.Round(window.Bounds.Width));
            var height = Math.Max(1, (int)Math.Round(window.Bounds.Height));
            using var bmp = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96));
            bmp.Render(window);
#pragma warning disable CS0618
            bmp.Save(Path.Combine(dir, name));
#pragma warning restore CS0618
        }

        void Assert(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        try
        {
            window.WindowState = WindowState.Normal;
            window.Width = 1280;
            window.Height = 720;
            window.Arrange(new Rect(0, 0, 1280, 720));
            window.UpdateLayout();
            await Task.Delay(350);

            // Эталон: главное меню в покое и под настоящим курсором (тот же язык,
            // что настраиваем у подготовки: покой — чёрная тушь, наведение — мазок).
            await MoveToSky();
            Shot("live_00_menu_reference_1280x720.png");
            var localMatch = Button("LocalMatch");
            await Hover(localMatch);
            Shot("live_00b_menu_hover_reference_1280x720.png");
            for (var attempt = 0; attempt < 3 && model.CurrentScreen == AppScreen.MainMenu; attempt++)
            {
                await EnsureForeground();
                await ClickAt(localMatch);
                await Task.Delay(500);
            }

            Assert(model.CurrentScreen == AppScreen.LocalSetup,
                $"Реальный клик по «Локальный матч» не открыл подготовку: {model.CurrentScreen}.");
            Log($"MenuClick=OK; foreground={GetForegroundWindow() == hwnd}");

            var start = Button("StartMatchButton");
            var back = Button("BackFromSetup");
            var startImage = ButtonBrush(start);
            var startLabel = ButtonLabel(start);
            var backImage = ButtonBrush(back);
            var backLabel = ButtonLabel(back);
            var one = Input("PlayerOneInput");
            var two = Input("PlayerTwoInput");
            var oneField = Field("PlayerOneField");
            var twoField = Field("PlayerTwoField");
            var oneImage = FieldBrush("PlayerOneField");
            var twoImage = FieldBrush("PlayerTwoField");

            await MoveToSky();
            Assert(Focused() == "Подготовка к бою",
                $"При открытии фокус должен быть на экране подготовки, получено: {Focused()}.");
            Assert(!one.IsFocused && !two.IsFocused, "Поля не должны получать фокус при открытии.");
            Assert(one.SelectedText == "" && two.SelectedText == "",
                "При открытии не должно быть выделения имени.");
            Assert(startImage.Opacity == 0 && backImage.Opacity == 0,
                "В покое у кнопок не должно быть кистевых подложек.");
            Assert(ColorOf(startLabel.Foreground) == "#ff18110d" && ColorOf(backLabel.Foreground) == "#ff18110d",
                $"В покое подписи кнопок должны быть чёрной тушью: start={ColorOf(startLabel.Foreground)}, back={ColorOf(backLabel.Foreground)}.");
            Assert(Math.Abs(oneImage.Opacity - 1.0) < 0.01 && Math.Abs(twoImage.Opacity - 1.0) < 0.01,
                $"В покое оба поля должны иметь постоянный насыщенный мазок 100%: {oneImage.Opacity:F2}/{twoImage.Opacity:F2}.");
            Assert(ColorOf(one.Foreground) == "#ffffffff" && ColorOf(two.Foreground) == "#ffffffff",
                $"В покое текст полей должен быть светлым: {ColorOf(one.Foreground)}/{ColorOf(two.Foreground)}.");
            Assert(ColorOf(one.CaretBrush) == "#ffffffff" && ColorOf(two.CaretBrush) == "#ffffffff" &&
                   ColorOf(one.PlaceholderForeground) == "#d9ffffff" && ColorOf(two.PlaceholderForeground) == "#d9ffffff",
                "Каретка и placeholder полей должны быть светлыми в любом состоянии.");
            Assert(ToolTip.GetTip(start) is null && ToolTip.GetTip(back) is null,
                "У кнопок подготовки не должно быть дублирующих ToolTip.");
            Assert(AutomationProperties.GetName(start) == "Начать бой" &&
                   AutomationProperties.GetName(back) == "Назад к главному меню",
                "Accessibility-имена кнопок должны сохраняться.");
            Shot("live_01_initial_1280x720.png");
            Log("01_Initial=OK: focused=Подготовка к бою; fields unfocused, no selection; fields brush 1.00 (blue/red) + white text/caret; buttons 0 + ink text; ToolTip=none; AutomationName preserved");

            // Наведение на «Начать бой»: полноценный киноварный мазок + светлая подпись.
            await Hover(start);
            Assert(start.IsPointerOver && !back.IsPointerOver, "PointerOver кнопки Start не выставлен.");
            Assert(Math.Abs(startImage.Opacity - 1.0) < 0.01 && startImage.IsVisible,
                $"Наведение Start не раскрыло мазок: {startImage.Opacity:F2}.");
            Assert(ColorOf(startLabel.Foreground) == "#fff3e2c2",
                $"Наведение Start не перевело подпись в #F3E2C2: {ColorOf(startLabel.Foreground)}.");
            Assert(backImage.Opacity == 0, "Наведение Start не должно задевать «Назад».");
            Shot("live_02_hover_start_1280x720.png");
            Log($"02_HoverStart=OK: pointerover={start.IsPointerOver}; brush=1.00; label={ColorOf(startLabel.Foreground)}; backBrush=0");

            // Наведение на «Назад»: чёрная тушь + светлая подпись.
            await Hover(back);
            Assert(back.IsPointerOver && !start.IsPointerOver, "PointerOver «Назад» не выставлен.");
            Assert(Math.Abs(backImage.Opacity - 1.0) < 0.01,
                $"Наведение «Назад» не раскрыло чёрный мазок: {backImage.Opacity:F2}.");
            Assert(ColorOf(backLabel.Foreground) == "#fff3e2c2",
                $"Наведение «Назад» не перевело подпись в #F3E2C2: {ColorOf(backLabel.Foreground)}.");
            Assert(startImage.Opacity == 0, "Наведение «Назад» не должно задевать Start.");
            Shot("live_03_hover_back_1280x720.png");
            Log($"03_HoverBack=OK: pointerover={back.IsPointerOver}; brush=1.00; label={ColorOf(backLabel.Foreground)}; startBrush=0");

            // Наведение на поле 1: мазок уже постоянный насыщенный; P2 тоже постоянный.
            await Hover(oneField);
            Assert(oneField.IsPointerOver && !oneField.IsFocused, "Наведение на P1 должно работать без фокуса.");
            Assert(Math.Abs(oneImage.Opacity - 1.0) < 0.01, $"Мазок P1 при наведении должен остаться 100%: {oneImage.Opacity:F2}.");
            Assert(ColorOf(one.Foreground) == "#ffffffff",
                $"Текст P1 при наведении должен остаться белым: {ColorOf(one.Foreground)}.");
            Assert(Math.Abs(twoImage.Opacity - 1.0) < 0.01 && ColorOf(two.Foreground) == "#ffffffff",
                $"P2 при наведении на P1 должен иметь постоянный мазок и белый текст: brush={twoImage.Opacity:F2}, text={ColorOf(two.Foreground)}.");
            Shot("live_04_hover_field1_1280x720.png");
            Log($"04_HoverField1=OK: pointerover={oneField.IsPointerOver}; P1 brush=1.00 white; P2 brush=1.00 white (fields constant, no reveal-on-hover)");

            await Hover(twoField);
            Assert(twoField.IsPointerOver && !twoField.IsFocused, "Наведение на P2 должно работать без фокуса.");
            Assert(Math.Abs(twoImage.Opacity - 1.0) < 0.01, $"Мазок P2 при наведении должен остаться 100%: {twoImage.Opacity:F2}.");
            Assert(ColorOf(two.Foreground) == "#ffffffff",
                $"Текст P2 при наведении должен остаться белым: {ColorOf(two.Foreground)}.");
            Assert(Math.Abs(oneImage.Opacity - 1.0) < 0.01 && ColorOf(one.Foreground) == "#ffffffff",
                $"P1 при наведении на P2 должен иметь постоянный мазок и белый текст: brush={oneImage.Opacity:F2}, text={ColorOf(one.Foreground)}.");
            Shot("live_05_hover_field2_1280x720.png");
            Log($"05_HoverField2=OK: pointerover={twoField.IsPointerOver}; P2 brush=1.00 white; P1 brush=1.00 white (fields constant)");

            // Клик в середину P2: фокус остаётся насыщенным и после ухода курсора, каретка в точке клика.
            await ClickAt(two, 0.5, 0.5);
            await MoveToSky();
            var caretAfterClick = two.CaretIndex;
            var lenAfterClick = two.Text!.Length;
            Assert(two.IsFocused && !one.IsFocused, $"Клик по P2 не сфокусировал его: {Focused()}.");
            Assert(two.SelectedText == "", $"Одиночный клик не должен выделять имя: '{two.SelectedText}'.");
            Assert(caretAfterClick > 0 && caretAfterClick < lenAfterClick,
                $"Клик в середину не поставил каретку внутрь имени: {caretAfterClick} из {lenAfterClick}.");
            Assert(Math.Abs(twoImage.Opacity - 1.0) < 0.01 && ColorOf(two.Foreground) == "#ffffffff",
                $"Фокус P2 после ухода курсора должен оставать мазок насыщенным и текст белым: {twoImage.Opacity:F2}, {ColorOf(two.Foreground)}.");
            Assert(Math.Abs(oneImage.Opacity - 1.0) < 0.01 && ColorOf(one.Foreground) == "#ffffffff",
                "P1 должен оставаться на постоянном насыщенном мазке с белым текстом.");
            Shot("live_06_editing_caret_1280x720.png");
            Log($"06_EditingCaret=OK: focused={Focused()}; caret={caretAfterClick}/{lenAfterClick}; selection=0; P2 brush=1.00 white text while pointer is away");

            // Реальный ввод с клавиатуры (!) в каретку и Backspace.
            await Tap(Vk1, VkShift);
            var typed = two.Text!;
            var expectedTyped = "Игрок 2".Insert(caretAfterClick, "!");
            Assert(typed == expectedTyped && model.MatchSetup.PlayerTwoName == expectedTyped,
                $"Реальный ввод не вставился в каретку: text='{typed}', VM='{model.MatchSetup.PlayerTwoName}', expected='{expectedTyped}'.");
            Assert(two.CaretIndex == caretAfterClick + 1, $"Каретка не сдвинулась после ввода: {two.CaretIndex}.");
            Shot("live_07_editing_typed_1280x720.png");
            Log($"07_EditingTyped=OK: text='{typed}'; VM='{model.MatchSetup.PlayerTwoName}'; caret={two.CaretIndex}");

            await Tap(VkBack);
            Assert(two.Text == "Игрок 2" && model.MatchSetup.PlayerTwoName == "Игрок 2",
                $"Backspace не отменил ввод: '{two.Text}' / '{model.MatchSetup.PlayerTwoName}'.");
            Log("08_Backspace=OK: text='Игрок 2'");

            // Ctrl+A с клавиатуры: утверждённый мазок сухой кисти (Вариант B, ImageBrush Opacity=0.52) + белый текст.
            await Tap(VkA, VkControl);
            Assert(two.SelectedText == "Игрок 2", $"Ctrl+A не выделил имя: '{two.SelectedText}'.");
            Assert(two.SelectionBrush is IImageBrush imageBrush && Math.Abs(imageBrush.Opacity - 0.52) < 0.01,
                $"SelectionBrush не равен утверждённому ImageBrush (Opacity=0.52): {two.SelectionBrush?.GetType().Name} (Opacity={(two.SelectionBrush as IImageBrush)?.Opacity}).");
            Assert(ColorOf(two.SelectionForegroundBrush) == "#ffffffff",
                $"Текст выделения не белый: {ColorOf(two.SelectionForegroundBrush)}.");
            Assert(ColorOf(two.Foreground) == "#ffffffff" && twoImage.Opacity == 1,
                "Выделение должно оставаться на насыщенном мазке с белым текстом.");
            Shot("live_08_selection_all_1280x720.png");
            Log($"08_SelectionAll=OK: selected='{two.SelectedText}'; brush={ColorOf(two.SelectionBrush)}; selectionForeground={ColorOf(two.SelectionForegroundBrush)}; text={ColorOf(two.Foreground)}");

            // Двойной клик мышью: выделяется слово, а не всё имя.
            await DoubleClickAt(two, 0.5, 0.5);
            var word = two.SelectedText;
            Assert(word.Length > 0 && word.Length < "Игрок 2".Length,
                $"Двойной клик должен выделить слово: '{word}'.");
            Shot("live_09_selection_double_click_1280x720.png");
            Log($"09_SelectionDoubleClick=OK: selected='{word}'");

            // Выделение протяжкой мыши.
            var textStart = ToScreen(two, two.Bounds.Width * 0.5 - 32, two.Bounds.Height * 0.5).X;
            var textEnd = ToScreen(two, two.Bounds.Width * 0.5 + 32, two.Bounds.Height * 0.5).X;
            await DragAt(two, two.Bounds.Width * 0.5 - 32, two.Bounds.Width * 0.5 + 32);
            var dragged = two.SelectedText;
            mouse_event(MouseEventLeftUp, 0, 0, 0, UIntPtr.Zero);
            await Task.Delay(200);
            await Frames(3);
            Assert(dragged.Length >= 3 && dragged.Length < "Игрок 2".Length,
                $"Протяжка мышью должна выделить часть имени: '{dragged}' (x {textStart:F0}..{textEnd:F0}).");
            Shot("live_10_selection_mouse_drag_1280x720.png");
            Log($"10_SelectionDrag=OK: selected='{dragged}'");

            // Копирование/вставка реальными Ctrl+C/Ctrl+V в P1.
            await Tap(VkA, VkControl);
            Assert(two.SelectedText == "Игрок 2", $"Перед копированием Ctrl+A не выделил имя: '{two.SelectedText}'.");
            await Tap(VkC, VkControl);
            await ClickAt(one, 0.5, 0.5);
            Assert(one.IsFocused, "Клик по P1 не сфокусировал поле.");
            await MoveToSky();
            await Tap(VkA, VkControl);
            await Tap(VkV, VkControl);
            Assert(one.Text == "Игрок 2" && model.MatchSetup.PlayerOneName == "Игрок 2",
                $"Ctrl+C/Ctrl+V не перенесли имя: text='{one.Text}', VM='{model.MatchSetup.PlayerOneName}'.");
            Log("11_CopyPaste=OK: P1 after paste='Игрок 2'");
            model.MatchSetup.PlayerOneName = "Игрок 1";
            await Task.Delay(160);
            await Frames(3);

            // Очищаем P2 и P1 реальными Ctrl+A/Backspace: пустые поля показывают placeholder.
            await ClickAt(two, 0.5, 0.5);
            await MoveToSky();
            await Tap(VkA, VkControl);
            await Tap(VkBack);
            Assert(two.Text == "" && model.MatchSetup.PlayerTwoName == "",
                $"P2 не очищен: '{two.Text}' / '{model.MatchSetup.PlayerTwoName}'.");
            Assert(two.PlaceholderText == "Игрок 2" && two.IsFocused && Math.Abs(twoImage.Opacity - 1.0) < 0.01,
                "Пустое поле P2 должно оставаться в фокусе на насыщенном мазке.");
            Assert(ColorOf(two.PlaceholderForeground) == "#d9ffffff",
                $"Placeholder на насыщенном мазке не светлый: {ColorOf(two.PlaceholderForeground)}.");
            Shot("live_11_empty_field_focused_1280x720.png");
            Log($"12_EmptyFieldFocused=OK: P2=''; placeholder='{two.PlaceholderText}'; color={ColorOf(two.PlaceholderForeground)}; brush=1.00");

            // Очищаем и P1; возвращаемся в меню реальным Escape и открываем заново:
            // оба пустых поля в спокойном состоянии сохраняют насыщенный мазок
            // 100% и светлый placeholder.
            await ClickAt(one, 0.5, 0.5);
            await MoveToSky();
            await Tap(VkA, VkControl);
            await Tap(VkBack);
            Assert(one.Text == "" && model.MatchSetup.PlayerOneName == "",
                $"P1 не очищен: '{one.Text}' / '{model.MatchSetup.PlayerOneName}'.");
            await Tap(VkEscape);
            await Frames(6);
            Assert(model.CurrentScreen == AppScreen.MainMenu, "Escape из поля не вернул в главное меню.");
            await ClickAt(localMatch);
            await Task.Delay(300);
            await MoveToSky();
            Assert(model.CurrentScreen == AppScreen.LocalSetup, "Повторное открытие подготовки не удалось.");
            one = Input("PlayerOneInput");
            two = Input("PlayerTwoInput");
            oneField = Field("PlayerOneField");
            twoField = Field("PlayerTwoField");
            oneImage = FieldBrush("PlayerOneField");
            twoImage = FieldBrush("PlayerTwoField");
            back = Button("BackFromSetup");
            start = Button("StartMatchButton");
            backImage = ButtonBrush(back);
            backLabel = ButtonLabel(back);
            startImage = ButtonBrush(start);
            startLabel = ButtonLabel(start);
            Assert(one.Text == "" && two.Text == "", "Пустые имена не сохранились при возврате в подготовку.");
            Assert(!one.IsFocused && !two.IsFocused, "После повторного открытия фокус не должен быть в поле.");
            Assert(ColorOf(one.PlaceholderForeground) == "#d9ffffff" && ColorOf(two.PlaceholderForeground) == "#d9ffffff",
                $"В спокойном состоянии placeholder должен быть светлым: {ColorOf(one.PlaceholderForeground)}/{ColorOf(two.PlaceholderForeground)}.");
            Assert(Math.Abs(oneImage.Opacity - 1.0) < 0.01 && Math.Abs(twoImage.Opacity - 1.0) < 0.01,
                "Пустые поля в покое должны иметь постоянный насыщенный мазок 100%.");
            Assert(ColorOf(one.Foreground) == "#ffffffff" && ColorOf(two.Foreground) == "#ffffffff",
                "Текст пустых полей в покое должен оставаться светлым.");
            Shot("live_12_empty_fields_normal_1280x720.png");
            Log($"13_EmptyFieldsNormal=OK: P1='{one.PlaceholderText}', P2='{two.PlaceholderText}', placeholder={ColorOf(one.PlaceholderForeground)}, brush=1.00 (constant)");

            // Возвращаем имена для кадров клавиатурной навигации.
            model.MatchSetup.PlayerOneName = "Игрок 1";
            model.MatchSetup.PlayerTwoName = "Игрок 2";
            await Task.Delay(180);
            await Frames(4);

            // Реальная клавиатурная навигация Tab / Shift+Tab / Enter / Escape.
            await Tap(VkTab);
            Assert(one.IsFocused, $"Tab #1 должен вести в P1: {Focused()}.");
            Assert(Math.Abs(oneImage.Opacity - 1.0) < 0.01 && ColorOf(one.Foreground) == "#ffffffff",
                $"Фокус P1 с клавиатуры должен оставить мазок 100% и белый текст: {oneImage.Opacity:F2}/{ColorOf(one.Foreground)}.");
            Shot("live_13_keyboard_field1_focus_1280x720.png");
            Log($"14_KeyboardField1=OK: focused={Focused()}; brush=1.00; text={ColorOf(one.Foreground)}");

            await Tap(VkTab);
            Assert(two.IsFocused, $"Tab #2 должен вести в P2: {Focused()}.");
            await Tap(VkTab);
            Assert(back.IsFocused, $"Tab #3 должен вести на «Назад»: {Focused()}.");
            Assert(Math.Abs(backImage.Opacity - 1.0) < 0.01 && ColorOf(backLabel.Foreground) == "#fff3e2c2",
                $"Фокус «Назад» с клавиатуры должен быть виден как мазок + светлая подпись: {backImage.Opacity:F2}/{ColorOf(backLabel.Foreground)}.");
            Shot("live_14_keyboard_back_focus_1280x720.png");
            Log($"15_KeyboardBack=OK: focused={Focused()}; brush={backImage.Opacity:F2}; label={ColorOf(backLabel.Foreground)}");

            await Tap(VkTab);
            Assert(start.IsFocused, $"Tab #4 должен вести на «Начать бой»: {Focused()}.");
            Assert(Math.Abs(startImage.Opacity - 1.0) < 0.01 && ColorOf(startLabel.Foreground) == "#fff3e2c2",
                $"Фокус Start с клавиатуры должен быть виден: {startImage.Opacity:F2}/{ColorOf(startLabel.Foreground)}.");
            Assert(Math.Abs(backImage.Opacity) < 0.01, "Черта/мазок «Назад» не должен оставаться при фокусе Start.");
            Assert(Math.Abs(oneImage.Opacity - 1.0) < 0.01 && Math.Abs(twoImage.Opacity - 1.0) < 0.01 &&
                   ColorOf(one.Foreground) == "#ffffffff" && ColorOf(two.Foreground) == "#ffffffff",
                "Поля должны сохранять постоянный мазок 100% и белый текст без фокуса.");
            Shot("live_15_keyboard_start_focus_1280x720.png");
            Log($"16_KeyboardStart=OK: focused={Focused()}; brush={startImage.Opacity:F2}; label={ColorOf(startLabel.Foreground)}");

            await Tap(VkTab, VkShift);
            Assert(back.IsFocused, $"Shift+Tab со Start должен вернуть на «Назад»: {Focused()}.");
            await Tap(VkEnter);
            await Frames(6);
            Assert(model.CurrentScreen == AppScreen.MainMenu,
                $"Enter на «Назад» не вернул в меню: {model.CurrentScreen}.");
            Log("17_KeyboardEnterBack=OK: MainMenu");

            // Длинные имена: реальный ввод, Home/End/стрелки, клик мышью, вставка.
            const string LongOne = "Александр Македонский Великий Полководец";
            const string LongPasted = "Великий Красный Самурай из Киото и Эдо";
            await ClickAt(localMatch);
            await Task.Delay(300);
            await MoveToSky();
            one = Input("PlayerOneInput");
            two = Input("PlayerTwoInput");
            oneField = Field("PlayerOneField");
            twoField = Field("PlayerTwoField");
            var oneScroll = ScrollOf(one);
            var twoScroll = ScrollOf(two);
            Log($"LONG_InitialCentered: P1[{one.Text}] {ScrollState(one, oneScroll)} font={one.FontSize:F1}; P2[{two.Text}] {ScrollState(two, twoScroll)} font={two.FontSize:F1}");

            await ClickAt(one, 0.5, 0.5);
            await Tap(VkA, VkControl);
            const string LongPrefix = "Александр Македон";
            const string LongTail = "ский Великий Полководец";
            await TypeUnicode(LongPrefix);
            await Frames(4);
            Assert(one.Text == LongPrefix && one.CaretIndex == LongPrefix.Length &&
                   oneScroll.Offset.X <= 0.5 && oneScroll.Extent.Width <= oneScroll.Viewport.Width + 0.5,
                $"Начало длинного имени должно помещаться без прокрутки: {ScrollState(one, oneScroll)}.");
            Shot("live_17_long_name_typing_prefix_1280x720.png");
            Log($"LONG_TypedPrefix: {ScrollState(one, oneScroll)} font={one.FontSize:F1}");
            await TypeUnicode(LongTail);
            await Frames(4);
            Assert(one.Text == LongOne && model.MatchSetup.PlayerOneName == LongOne,
                $"Реальный ввод длинного имени не сохранился целиком: text='{one.Text}', vm='{model.MatchSetup.PlayerOneName}'.");
            Assert(oneScroll.Extent.Width > oneScroll.Viewport.Width,
                $"Длинное имя не получило горизонтальную прокрутку: extent={oneScroll.Extent.Width:F1}, viewport={oneScroll.Viewport.Width:F1}.");
            var endOffset = oneScroll.Offset.X;
            Assert(one.CaretIndex == LongOne.Length && endOffset > 0,
                $"Ввод в конец не сдвинул текст за кареткой: caret={one.CaretIndex}, offset={endOffset:F1}.");
            Assert(one.ClipToBounds && oneScroll.Viewport.Width <= oneField.Bounds.Width - 40.0 + 1.0,
                $"Текст/вьюпорт выходят за границы мазка: clip={one.ClipToBounds}, viewport={oneScroll.Viewport.Width:F1}, field={oneField.Bounds.Width:F1}.");
            Shot("live_17_long_name_typed_1280x720.png");
            Log($"LONG_TypedEnd: {ScrollState(one, oneScroll)} font={one.FontSize:F1}; textMatches={one.Text == LongOne}; vmMatches={model.MatchSetup.PlayerOneName == LongOne}");

            await Tap(VkHome);
            Assert(one.CaretIndex == 0 && oneScroll.Offset.X <= 0.5,
                $"Home не показал начало длинного имени: caret={one.CaretIndex}, offset={oneScroll.Offset.X:F1}.");
            Shot("live_18_long_name_home_1280x720.png");
            Log($"LONG_Home: {ScrollState(one, oneScroll)}");

            await Tap(VkEnd);
            Assert(one.CaretIndex == LongOne.Length && endOffset > 0 && oneScroll.Offset.X > 0,
                $"End не вернул хвост длинного имени: {ScrollState(one, oneScroll)}.");
            foreach (var _ in Enumerable.Range(0, 30))
                await Tap(VkLeft);
            var middleOffset = oneScroll.Offset.X;
            Assert(one.CaretIndex == LongOne.Length - 30 && middleOffset < endOffset && middleOffset >= 0,
                $"Стрелки влево не сдвинули видимую часть: {ScrollState(one, oneScroll)} (endOffset={endOffset:F1}).");
            Shot("live_19_long_name_arrows_1280x720.png");
            Log($"LONG_LeftArrows: {ScrollState(one, oneScroll)}; endOffset={endOffset:F1}");
            foreach (var _ in Enumerable.Range(0, 30))
                await Tap(VkRight);
            Assert(one.CaretIndex == LongOne.Length && Math.Abs(oneScroll.Offset.X - endOffset) < 1.0,
                $"Стрелки вправо не вернули каретку к концу: {ScrollState(one, oneScroll)} (endOffset={endOffset:F1}).");
            Log($"LONG_RightArrows: {ScrollState(one, oneScroll)}");

            await Tap(VkHome);
            await ClickAt(one, 0.72, 0.5);
            await MoveToSky();
            await Frames(3);
            Assert(one.IsFocused && one.CaretIndex > 0 && one.CaretIndex < LongOne.Length,
                $"Клик мышью в длинное имя не поставил каретку внутрь: {ScrollState(one, oneScroll)}.");
            Log($"LONG_MouseClick: {ScrollState(one, oneScroll)}");
            Shot("live_20_long_name_mouse_click_1280x720.png");

            await ClickAt(two, 0.5, 0.5);
            await Tap(VkA, VkControl);
            await SetClipboard(LongPasted);
            await Tap(VkV, VkControl);
            await Frames(4);
            Assert(two.Text == LongPasted && model.MatchSetup.PlayerTwoName == LongPasted,
                $"Вставка длинного имени исказила значение: text='{two.Text}', vm='{model.MatchSetup.PlayerTwoName}'.");
            Assert(twoScroll.Extent.Width > twoScroll.Viewport.Width && twoScroll.Offset.X > 0,
                $"После вставки длинное имя не прокрутилось к каретке: {ScrollState(two, twoScroll)}.");
            Shot("live_21_long_name_pasted_1280x720.png");
            Log($"LONG_Pasted: {ScrollState(two, twoScroll)}; textMatches={two.Text == LongPasted}; vmMatches={model.MatchSetup.PlayerTwoName == LongPasted}");

            // Уход фокуса: длинные имена остаются целиком в модели, текст не
            // выходит за мазок; оба поля сохраняют постоянный насыщенный мазок.
            await ClickWindowPoint(640, 290);
            await MoveToSky();
            await Frames(4);
            Assert(!one.IsFocused && !two.IsFocused,
                $"Клик по фону не снял фокус с полей: P1={one.IsFocused}, P2={two.IsFocused}.");
            Assert(one.Text == LongOne && model.MatchSetup.PlayerOneName == LongOne &&
                   two.Text == LongPasted && model.MatchSetup.PlayerTwoName == LongPasted,
                "Длинные имена потерялись после потери фокуса.");
            Log($"LONG_Rest: P1[{one.Text}] {ScrollState(one, oneScroll)}; P2[{two.Text}] {ScrollState(two, twoScroll)}");
            Shot("live_22_long_names_rest_1280x720.png");

            // Нажатие кнопки настоящим удержанием мыши: длинные имена целиком
            // уходят в матч и HUD.
            start = Button("StartMatchButton");
            startImage = ButtonBrush(start);
            startLabel = ButtonLabel(start);
            await Hover(start);
            Assert(start.IsPointerOver && Math.Abs(startImage.Opacity - 1.0) < 0.01,
                "Start должен быть под курсором с полным мазком перед нажатием.");
            mouse_event(MouseEventLeftDown, 0, 0, 0, UIntPtr.Zero);
            await Task.Delay(220);
            await Frames(3);
            Assert(Math.Abs(startImage.Opacity - 0.90) < 0.01,
                $"Нажатие должно слегка приглушить мазок до 0.90: {startImage.Opacity:F2}.");
            Assert(ColorOf(startLabel.Foreground) == "#ffdcc39a",
                $"Нажатие должно перевести подпись в #DCC39A: {ColorOf(startLabel.Foreground)}.");
            Shot("live_16_button_pressed_1280x720.png");
            Log($"18_ButtonPressed=OK: brush={startImage.Opacity:F2}; label={ColorOf(startLabel.Foreground)}");

            mouse_event(MouseEventLeftUp, 0, 0, 0, UIntPtr.Zero);
            var clock = Stopwatch.StartNew();
            while (model.CurrentScreen != AppScreen.Battle && clock.ElapsedMilliseconds < 15000)
            {
                await Task.Delay(40);
                await Frames(1);
            }

            Assert(model.CurrentScreen == AppScreen.Battle && model.Battle is not null,
                "Настоящий клик по «Начать бой» не запустил матч.");
            var startedBattle = model.Battle!;
            Assert(startedBattle.PlayerOneName == LongOne && startedBattle.PlayerTwoName == LongPasted &&
                   startedBattle.BlueFighter.Name == LongOne && startedBattle.RedFighter.Name == LongPasted,
                $"Полные длинные имена не дошли до боя/HUD: " +
                $"{startedBattle.PlayerOneName}/{startedBattle.PlayerTwoName} / {startedBattle.BlueFighter.Name}/{startedBattle.RedFighter.Name}.");
            Log($"19_MouseStart=OK: CurrentScreen={model.CurrentScreen}; Battle=Local; namesFull=True; " +
                $"HUD={startedBattle.BlueFighter.Name}/{startedBattle.RedFighter.Name}");
            Log("Status=OK");
        }
        finally
        {
            File.WriteAllText(Path.Combine(dir, "live_report.txt"), log.ToString(), Encoding.UTF8);
        }
    }
}
