using System;
using System.Threading;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Kageyomi.App.Views.Screens;

/// <summary>
/// Растры экрана результатов: полноэкранный светлый пейзаж и по три нормализованных
/// состояния каждого бойца (победа, поражение, ничья). Исходные изображения очищены от
/// фонового шума и белого ореола по контуру, а фигуры приведены к общей сцене 1920×1080:
/// стоящий боец — 480 design-px от макушки до опоры, опустившийся на колено — 314.
/// Поэтому проигравший читается как тот же человек в другой позе, а не как увеличенная
/// копия. Растры декодируются один раз и освобождаются при закрытии окна.
/// </summary>
public static class ResultsAssets
{
    private const string Root = "avares://KAGEYOMI/Assets/Screens/Results/";

    private static readonly Lock Gate = new();
    private static Bitmap? _background;
    private static Bitmap? _azureVictory;
    private static Bitmap? _azureDraw;
    private static Bitmap? _azureDefeat;
    private static Bitmap? _vermilionVictory;
    private static Bitmap? _vermilionDraw;
    private static Bitmap? _vermilionDefeat;

    /// <summary>Сколько растров реально декодировано за время жизни процесса.</summary>
    internal static int DecodeCount { get; private set; }

    public static Bitmap Background => Get(ref _background, "results_background.jpg");
    public static Bitmap AzureVictory => Get(ref _azureVictory, "fighter_azure_victory.png");
    public static Bitmap AzureDraw => Get(ref _azureDraw, "fighter_azure_draw.png");
    public static Bitmap AzureDefeat => Get(ref _azureDefeat, "fighter_azure_defeat.png");
    public static Bitmap VermilionVictory => Get(ref _vermilionVictory, "fighter_vermilion_victory.png");
    public static Bitmap VermilionDraw => Get(ref _vermilionDraw, "fighter_vermilion_draw.png");
    public static Bitmap VermilionDefeat => Get(ref _vermilionDefeat, "fighter_vermilion_defeat.png");

    private static Bitmap Get(ref Bitmap? slot, string file)
    {
        lock (Gate)
        {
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
            _azureVictory?.Dispose();
            _azureDraw?.Dispose();
            _azureDefeat?.Dispose();
            _vermilionVictory?.Dispose();
            _vermilionDraw?.Dispose();
            _vermilionDefeat?.Dispose();
            _background = null;
            _azureVictory = null;
            _azureDraw = null;
            _azureDefeat = null;
            _vermilionVictory = null;
            _vermilionDraw = null;
            _vermilionDefeat = null;
            DecodeCount = 0;
        }
    }

    internal static void ResetForTests() => Dispose();
}
