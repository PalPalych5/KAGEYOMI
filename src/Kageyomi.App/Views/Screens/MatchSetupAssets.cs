using System;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Kageyomi.App.Views.Screens;

/// <summary>
/// Растры финального экрана подготовки локального матча. Декодируются один раз
/// при первом открытии экрана и переиспользуются при повторных открытиях; при
/// закрытии окна освобождаются. Спрайт-лист здесь намеренно не загружается —
/// используются только четыре независимых оптимизированных мазка.
/// </summary>
public static class MatchSetupAssets
{
    private const string Root = "avares://KAGEYOMI/Assets/Screens/MatchSetup/";

    private static readonly object Gate = new();
    private static Bitmap? _background;
    private static Bitmap? _buttonBack;
    private static Bitmap? _buttonStart;
    private static Bitmap? _inputPlayerOne;
    private static Bitmap? _inputPlayerTwo;
    private static Bitmap? _selectionPlayerOne;
    private static Bitmap? _selectionPlayerTwo;

    /// <summary>Сколько растров реально декодировано за время жизни процесса.</summary>
    internal static int DecodeCount { get; private set; }

    public static Bitmap Background => Get(ref _background, "local_setup_background.jpg");
    public static Bitmap ButtonBack => Get(ref _buttonBack, "brush_button_back.png");
    public static Bitmap ButtonStart => Get(ref _buttonStart, "brush_button_start.png");
    public static Bitmap InputPlayerOne => Get(ref _inputPlayerOne, "brush_input_player1.png");
    public static Bitmap InputPlayerTwo => Get(ref _inputPlayerTwo, "brush_input_player2.png");
    public static Bitmap SelectionPlayerOne => Get(ref _selectionPlayerOne, "selection_player1.png");
    public static Bitmap SelectionPlayerTwo => Get(ref _selectionPlayerTwo, "selection_player2.png");

    /// <summary>Фоновая предзагрузка 7 растров подготовки матча без дублирующего декодирования.</summary>
    internal static void Preload(System.Threading.CancellationToken token)
    {
        Get(ref _background, "local_setup_background.jpg", token);
        Get(ref _buttonBack, "brush_button_back.png", token);
        Get(ref _buttonStart, "brush_button_start.png", token);
        Get(ref _inputPlayerOne, "brush_input_player1.png", token);
        Get(ref _inputPlayerTwo, "brush_input_player2.png", token);
        Get(ref _selectionPlayerOne, "selection_player1.png", token);
        Get(ref _selectionPlayerTwo, "selection_player2.png", token);
    }

    private static Bitmap Get(ref Bitmap? slot, string file, System.Threading.CancellationToken token = default)
    {
        lock (Gate)
        {
            token.ThrowIfCancellationRequested();
            if (slot is null)
            {
                using var stream = AssetLoader.Open(new Uri(Root + file));
                slot = new Bitmap(stream);
                DecodeCount++;
            }

            return slot;
        }
    }

    /// <summary>Освобождает декодированные растры после закрытия окна.</summary>
    internal static void Dispose()
    {
        lock (Gate)
        {
            _background?.Dispose();
            _buttonBack?.Dispose();
            _buttonStart?.Dispose();
            _inputPlayerOne?.Dispose();
            _inputPlayerTwo?.Dispose();
            _selectionPlayerOne?.Dispose();
            _selectionPlayerTwo?.Dispose();
            _background = null;
            _buttonBack = null;
            _buttonStart = null;
            _inputPlayerOne = null;
            _inputPlayerTwo = null;
            _selectionPlayerOne = null;
            _selectionPlayerTwo = null;
            DecodeCount = 0;
        }
    }

    internal static void ResetForTests() => Dispose();
}
