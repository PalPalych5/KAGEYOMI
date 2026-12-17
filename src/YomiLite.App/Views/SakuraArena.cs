using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SkiaSharp;
using YomiLite.Rendering.Models;

namespace YomiLite.App.Views;

/// <summary>
/// Загружает слои Sakura при первом входе в бой и хранит их до закрытия окна.
/// </summary>
internal static class SakuraArena
{
    // Исходный диапазон 3456 px включает оба ствола. Дополнительные пиксели покрывают только запас по краям.
    internal static PlaneLayout Foreground => new(new Point(.5, 1671d / 1920), 1, 1, 1, 1,
        WorldWidth: 38.5 * 3840 / 3456);

    // Водопад и его отражение имеют общую береговую линию на исходном холсте.
    internal static PlaneLayout Shore => new(new Point(.5, .93), .62, .105, 1, .18, MinimumAnchorY: .82);

    // Необязательная максимальная ширина при загрузке для масштабирования текстур в рантайме (исходные файлы на диске не изменяются).
    internal static int? RuntimeMaxLayerWidth { get; set; }
    internal static bool TrimTransparentMargins { get; set; } = true;

    private static readonly object Gate = new();
    private static IReadOnlyList<ArenaPlane>? _layers;
    private static Task<IReadOnlyList<ArenaPlane>>? _loadTask;
    private static CancellationTokenSource? _loadCts;
    private static int _loadGeneration;

    /// <summary>
    /// Подмена декодирования для тестов жизненного цикла без графического контекста.
    /// </summary>
    internal static Func<CancellationToken, IReadOnlyList<ArenaPlane>>? LoadOverrideForTests { get; set; }

    /// <summary>true, если тяжёлые растры арены уже подготовлены и доступны без ожидания.</summary>
    internal static bool IsPrepared => Volatile.Read(ref _layers) is not null;

    /// <summary>Подготовленные слои. До вызова <see cref="PrepareAsync"/> доступ невозможен намеренно.</summary>
    internal static IReadOnlyList<ArenaPlane> Layers => Volatile.Read(ref _layers)
        ?? throw new InvalidOperationException("Arena layers are requested before preparation.");

    /// <summary>
    /// Единственная точка подготовки растров арены. Декодирование, обрезка и масштабирование
    /// выполняются в фоне; повторные вызовы возвращают тот же результат без повторной загрузки.
    /// Отмена <paramref name="cancellationToken"/> прекращает только ожидание, не повреждая
    /// общий кэш; незавершённая загрузка отменяется отдельно через <see cref="CancelPendingLoad"/>.
    /// </summary>
    internal static Task<IReadOnlyList<ArenaPlane>> PrepareAsync(CancellationToken cancellationToken)
    {
        Task<IReadOnlyList<ArenaPlane>> task;
        lock (Gate)
        {
            if (_layers is not null)
                return Task.FromResult(_layers);

            if (_loadTask is null)
            {
                var cts = new CancellationTokenSource();
                var generation = ++_loadGeneration;
                _loadCts = cts;
                // Task.Run без токена: загрузка должна дойти до своего finally и очистить состояние
                // даже если отмена запрошена до первого шага. Токен проверяется внутри LoadLayers.
                _loadTask = Task.Run(() => LoadLayers(generation, cts));
                _ = _loadTask.ContinueWith(
                    static failed => _ = failed.Exception,
                    CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);
            }

            task = _loadTask;
        }

        return task.WaitAsync(cancellationToken);
    }

    /// <summary>
    /// Отменяет незавершённую фоновую загрузку (быстрый выход из боя, закрытие окна).
    /// Уже подготовленные ресурсы не затрагиваются.
    /// </summary>
    internal static void CancelPendingLoad()
    {
        lock (Gate)
        {
            if (_layers is not null)
                return;

            // Поколение отсекает полностью загруженный, но уже ненужный результат:
            // он будет освобождён своим загрузчиком и не опубликуется.
            _loadGeneration++;
            _loadCts?.Cancel();
            _loadTask = null;
            _loadCts = null;
        }
    }

    /// <summary>Освобождает растры при закрытии приложения. Повторный вызов безопасен.</summary>
    internal static void DisposeLoaded()
    {
        IReadOnlyList<ArenaPlane>? layers;
        lock (Gate)
        {
            _loadGeneration++;
            _loadCts?.Cancel();
            _loadCts = null;
            _loadTask = null;
            layers = _layers;
            _layers = null;
        }

        if (layers is null)
            return;

        DisposeLayers(layers);
    }

    private static void DisposeLayers(IReadOnlyList<ArenaPlane> layers)
    {
        for (var i = 0; i < layers.Count; i++)
        {
            (layers[i].Image as IDisposable)?.Dispose();
        }
    }

    private static IReadOnlyList<ArenaPlane> LoadLayers(int generation, CancellationTokenSource cancellation)
    {
        var cancellationToken = cancellation.Token;
        var planes = new List<ArenaPlane>(6);
        IReadOnlyList<ArenaPlane>? result = null;
        IReadOnlyList<ArenaPlane>? owned = planes;
        var published = false;
        try
        {
            if (LoadOverrideForTests is { } loadOverride)
            {
                result = loadOverride(cancellationToken);
                owned = result;
            }
            else
            {
                foreach (var layer in LayerSources)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    planes.Add(Load(layer.File, layer.Layout, layer.FloorFill, layer.IsOpaque, cancellationToken));
                }

                result = Array.AsReadOnly(planes.ToArray());
            }

            cancellationToken.ThrowIfCancellationRequested();
            lock (Gate)
            {
                if (generation == _loadGeneration)
                {
                    _layers = result;
                    _loadTask = null;
                    _loadCts = null;
                    published = true;
                }
            }

            if (!published)
                throw new OperationCanceledException(cancellationToken);

            owned = null;
            return result;
        }
        catch
        {
            if (!published && owned is not null)
                DisposeLayers(owned);

            lock (Gate)
            {
                // Сбрасываем задачу только если её не заменила более новая загрузка:
                // после падения следующий вход в бой должен иметь возможность повторить попытку.
                if (generation == _loadGeneration)
                {
                    _loadTask = null;
                    _loadCts = null;
                }
            }

            throw;
        }
        finally
        {
            // Dispose сериализован с CancelPendingLoad/DisposeLoaded через Gate:
            // CancellationTokenSource нельзя отменять одновременно с Dispose.
            lock (Gate)
                cancellation.Dispose();
        }
    }

    private static readonly (string File, PlaneLayout Layout, IBrush? FloorFill, bool IsOpaque)[] LayerSources =
    [
        ("01_sky.jpg", new(new Point(.5, .99), 1.012, .012, 0, 0), null, true),
        ("02_fuji.png", new(new Point(.5, .93), .62, .03, 1, .06, MinimumAnchorY: .66), null, false),
        ("03_hills.png", Shore, null, false),
        ("05_lake.png", Shore, null, false),
        ("04_cliffs_temples.png", Shore, null, false),
        // Строка 1671 начинает сплошной силуэт. Стволы обрамляют игровую область ±18.
        ("06_foreground.png", Foreground, new SolidColorBrush(Color.FromRgb(11, 11, 9)), false),
    ];

    private static ArenaPlane Load(string file, PlaneLayout layout, IBrush? floorFill, bool isOpaque,
        CancellationToken cancellationToken)
    {
        using var stream = AssetLoader.Open(new Uri($"avares://YomiLite.App/Assets/Arenas/Sakura/{file}"));
        if (!TrimTransparentMargins && RuntimeMaxLayerWidth is null)
            return new ArenaPlane(new Bitmap(stream), layout, floorFill);

        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        ms.Position = 0;

        using var decoded = SKBitmap.Decode(ms);
        if (decoded is null)
            throw new InvalidOperationException($"Failed to decode arena layer: {file}");

        cancellationToken.ThrowIfCancellationRequested();

        var origW = decoded.Width;
        var origH = decoded.Height;
        var sourceAspect = (double)origW / origH;

        var cropX = 0;
        var cropY = 0;
        var cropW = origW;
        var cropH = origH;

        if (TrimTransparentMargins && !isOpaque && decoded.BytesPerPixel == 4)
        {
            FindOpaqueBounds(decoded, out cropX, out cropY, out cropW, out cropH, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
        }

        Rect? contentBounds = (cropX != 0 || cropY != 0 || cropW != origW || cropH != origH)
            ? new Rect((double)cropX / origW, (double)cropY / origH, (double)cropW / origW, (double)cropH / origH)
            : null;

        SKBitmap? working = null;
        try
        {
            var src = decoded;
            if (contentBounds is not null)
            {
                working = new SKBitmap(new SKImageInfo(cropW, cropH, decoded.ColorType, decoded.AlphaType));
                if (!decoded.ExtractSubset(working, SKRectI.Create(cropX, cropY, cropW, cropH)))
                {
                    using var canvas = new SKCanvas(working);
                    canvas.Clear(SKColors.Transparent);
                    canvas.DrawBitmap(decoded, SKRect.Create(cropX, cropY, cropW, cropH), SKRect.Create(0, 0, cropW, cropH));
                }
                src = working;
            }

            if (RuntimeMaxLayerWidth is int maxFullW && origW > maxFullW)
            {
                var scale = (double)maxFullW / origW;
                var dstW = Math.Max(1, (int)Math.Round(src.Width * scale));
                var dstH = Math.Max(1, (int)Math.Round(src.Height * scale));
                var resizedInfo = new SKImageInfo(dstW, dstH, SKColorType.Bgra8888, isOpaque ? SKAlphaType.Opaque : SKAlphaType.Premul);
                var resized = new SKBitmap(resizedInfo);
                var sampling = new SKSamplingOptions(SKCubicResampler.CatmullRom);
                if (src.ScalePixels(resized, sampling))
                {
                    working?.Dispose();
                    working = resized;
                    src = working;
                }
                else
                {
                    resized.Dispose();
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            var finalBitmap = ToAvaloniaBitmap(src, isOpaque, cancellationToken);
            return new ArenaPlane(finalBitmap, layout, floorFill, contentBounds, sourceAspect);
        }
        finally
        {
            working?.Dispose();
        }
    }

    private static void FindOpaqueBounds(SKBitmap bmp, out int minX, out int minY, out int cropW, out int cropH,
        CancellationToken cancellationToken)
    {
        var w = bmp.Width;
        var h = bmp.Height;
        var stride = bmp.RowBytes;
        var span = bmp.GetPixelSpan();
        minX = w;
        minY = h;
        var maxX = -1;
        var maxY = -1;

        for (var y = 0; y < h; y++)
        {
            if ((y & 63) == 0)
                cancellationToken.ThrowIfCancellationRequested();

            var row = y * stride;
            for (var x = 0; x < w; x++)
            {
                if (span[row + x * 4 + 3] != 0)
                {
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
            }
        }

        if (maxX < minX || maxY < minY)
        {
            minX = 0;
            minY = 0;
            cropW = 1;
            cropH = 1;
            return;
        }

        cropW = maxX - minX + 1;
        cropH = maxY - minY + 1;
    }

    private static Bitmap ToAvaloniaBitmap(SKBitmap src, bool isOpaque, CancellationToken cancellationToken)
    {
        SKBitmap? converted = null;
        try
        {
            var targetAlpha = isOpaque ? SKAlphaType.Opaque : SKAlphaType.Premul;
            if (src.ColorType != SKColorType.Bgra8888 || src.AlphaType != targetAlpha)
            {
                converted = new SKBitmap(new SKImageInfo(src.Width, src.Height, SKColorType.Bgra8888, targetAlpha));
                using var canvas = new SKCanvas(converted);
                canvas.DrawBitmap(src, 0, 0);
                src = converted;
            }

            var pixelFormat = PixelFormat.Bgra8888;
            var alphaFormat = isOpaque ? AlphaFormat.Opaque : AlphaFormat.Premul;
            var wb = new WriteableBitmap(
                new PixelSize(src.Width, src.Height),
                new Vector(96, 96),
                pixelFormat,
                alphaFormat);

            try
            {
                using (var fb = wb.Lock())
                {
                    var srcSpan = src.GetPixelSpan();
                    var copyBytesPerRow = Math.Min(src.RowBytes, fb.RowBytes);
                    var rowBuffer = new byte[copyBytesPerRow];
                    for (var y = 0; y < src.Height; y++)
                    {
                        if ((y & 63) == 0)
                            cancellationToken.ThrowIfCancellationRequested();

                        srcSpan.Slice(y * src.RowBytes, copyBytesPerRow).CopyTo(rowBuffer);
                        Marshal.Copy(rowBuffer, 0, fb.Address + y * fb.RowBytes, copyBytesPerRow);
                    }
                }

                return wb;
            }
            catch
            {
                wb.Dispose();
                throw;
            }
        }
        finally
        {
            converted?.Dispose();
        }
    }
}
