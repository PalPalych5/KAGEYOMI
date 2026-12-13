using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SkiaSharp;
using YomiLite.Rendering.Models;

namespace YomiLite.App.Views;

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

    public static IReadOnlyList<ArenaPlane> Layers { get; } = BuildLayers();

    private static IReadOnlyList<ArenaPlane> BuildLayers() => Array.AsReadOnly<ArenaPlane>(
    [
        Load("01_sky.jpg", new(new Point(.5, .99), 1.012, .012, 0, 0), isOpaque: true),
        Load("02_fuji.png", new(new Point(.5, .93), .62, .03, 1, .06, MinimumAnchorY: .66)),
        Load("03_hills.png", Shore),
        Load("05_lake.png", Shore),
        Load("04_cliffs_temples.png", Shore),
        // Строка 1671 начинает сплошной силуэт. Стволы обрамляют игровую область ±18.
        Load("06_foreground.png", Foreground, new SolidColorBrush(Color.FromRgb(11, 11, 9)))
    ]);

    internal static IReadOnlyList<ArenaPlane> BuildCustomLayers(bool trimTransparent, int? maxWidth)
    {
        var prevTrim = TrimTransparentMargins;
        var prevMax = RuntimeMaxLayerWidth;
        try
        {
            TrimTransparentMargins = trimTransparent;
            RuntimeMaxLayerWidth = maxWidth;
            return BuildLayers();
        }
        finally
        {
            TrimTransparentMargins = prevTrim;
            RuntimeMaxLayerWidth = prevMax;
        }
    }

    private static ArenaPlane Load(string file, PlaneLayout layout, IBrush? floorFill = null, bool isOpaque = false)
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

        var origW = decoded.Width;
        var origH = decoded.Height;
        var sourceAspect = (double)origW / origH;

        var cropX = 0;
        var cropY = 0;
        var cropW = origW;
        var cropH = origH;

        if (TrimTransparentMargins && !isOpaque && decoded.BytesPerPixel == 4)
        {
            FindOpaqueBounds(decoded, out cropX, out cropY, out cropW, out cropH);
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

            var finalBitmap = ToAvaloniaBitmap(src, isOpaque);
            return new ArenaPlane(finalBitmap, layout, floorFill, contentBounds, sourceAspect);
        }
        finally
        {
            working?.Dispose();
        }
    }

    private static void FindOpaqueBounds(SKBitmap bmp, out int minX, out int minY, out int cropW, out int cropH)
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

    private static Bitmap ToAvaloniaBitmap(SKBitmap src, bool isOpaque)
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

            using (var fb = wb.Lock())
            {
                var srcSpan = src.GetPixelSpan();
                var copyBytesPerRow = Math.Min(src.RowBytes, fb.RowBytes);
                var rowBuffer = new byte[copyBytesPerRow];
                for (var y = 0; y < src.Height; y++)
                {
                    srcSpan.Slice(y * src.RowBytes, copyBytesPerRow).CopyTo(rowBuffer);
                    Marshal.Copy(rowBuffer, 0, fb.Address + y * fb.RowBytes, copyBytesPerRow);
                }
            }

            return wb;
        }
        finally
        {
            converted?.Dispose();
        }
    }
}
