using SkiaSharp;

namespace Kageyomi.AssetTool;

internal enum ResampleMode
{
    Premultiplied,
    Straight
}

/// <summary>
/// Детерминированный двухпроходный сепарабельный ресемплер Lanczos-3 (IEEE-754 double).
/// Поддерживает режимы premultiplied (корректные полупрозрачные края) и straight (исторический профиль Pillow).
/// </summary>
internal static class LanczosResampler
{
    private const double SupportRadius = 3.0;

    public static SKBitmap LoadRgba8888(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException($"Image file not found: {path}", path);

        using var decoded = SKBitmap.Decode(path)
            ?? throw new InvalidDataException($"Failed to decode image: {path}");

        return EnsureRgba8888Unpremul(decoded);
    }

    public static SKBitmap EnsureRgba8888Unpremul(SKBitmap source)
    {
        var info = new SKImageInfo(source.Width, source.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        var copy = new SKBitmap(info);
        if (source.ColorType == SKColorType.Rgba8888 && source.AlphaType == SKAlphaType.Unpremul)
        {
            source.GetPixelSpan().CopyTo(copy.GetPixelSpan());
            return copy;
        }

        using var canvas = new SKCanvas(copy);
        canvas.Clear(SKColors.Transparent);
        canvas.DrawBitmap(source, 0, 0);
        return copy;
    }

    public static SKBitmap Crop(SKBitmap source, SKRectI rect)
    {
        var clamped = new SKRectI(
            Math.Clamp(rect.Left, 0, source.Width),
            Math.Clamp(rect.Top, 0, source.Height),
            Math.Clamp(rect.Right, 0, source.Width),
            Math.Clamp(rect.Bottom, 0, source.Height));

        if (clamped.Width <= 0 || clamped.Height <= 0)
            throw new ArgumentOutOfRangeException(nameof(rect), $"Crop rectangle {rect} is empty for image {source.Width}x{source.Height}.");

        var dst = new SKBitmap(new SKImageInfo(clamped.Width, clamped.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        var srcBytes = source.GetPixelSpan();
        var dstBytes = dst.GetPixelSpan();
        var rowBytes = clamped.Width * 4;
        var srcStride = source.RowBytes;
        var dstStride = dst.RowBytes;

        for (var y = 0; y < clamped.Height; y++)
        {
            var srcOffset = (clamped.Top + y) * srcStride + clamped.Left * 4;
            srcBytes.Slice(srcOffset, rowBytes).CopyTo(dstBytes.Slice(y * dstStride, rowBytes));
        }

        return dst;
    }

    public static SKBitmap Resize(SKBitmap source, int targetWidth, int targetHeight, ResampleMode mode)
    {
        if (targetWidth <= 0 || targetHeight <= 0)
            throw new ArgumentOutOfRangeException(nameof(targetWidth), $"Target size must be positive: {targetWidth}x{targetHeight}.");

        var srcRgba = source.ColorType == SKColorType.Rgba8888 && source.AlphaType == SKAlphaType.Unpremul
            ? source
            : EnsureRgba8888Unpremul(source);
        var ownsSrc = !ReferenceEquals(srcRgba, source);

        try
        {
            var srcW = srcRgba.Width;
            var srcH = srcRgba.Height;
            if (srcW == targetWidth && srcH == targetHeight)
            {
                var same = new SKBitmap(new SKImageInfo(srcW, srcH, SKColorType.Rgba8888, SKAlphaType.Unpremul));
                srcRgba.GetPixelSpan().CopyTo(same.GetPixelSpan());
                return same;
            }

            var srcPixels = new double[srcW * srcH * 4];
            var srcSpan = srcRgba.GetPixelSpan();
            var srcStride = srcRgba.RowBytes;

            for (var y = 0; y < srcH; y++)
            {
                var rowStart = y * srcStride;
                var outRow = y * srcW * 4;
                for (var x = 0; x < srcW; x++)
                {
                    var si = rowStart + x * 4;
                    var di = outRow + x * 4;
                    double r = srcSpan[si];
                    double g = srcSpan[si + 1];
                    double b = srcSpan[si + 2];
                    double a = srcSpan[si + 3];

                    if (mode == ResampleMode.Premultiplied)
                    {
                        var af = a / 255.0;
                        srcPixels[di] = r * af;
                        srcPixels[di + 1] = g * af;
                        srcPixels[di + 2] = b * af;
                        srcPixels[di + 3] = a;
                    }
                    else
                    {
                        srcPixels[di] = r;
                        srcPixels[di + 1] = g;
                        srcPixels[di + 2] = b;
                        srcPixels[di + 3] = a;
                    }
                }
            }

            // Горизонтальный проход.
            var midPixels = new double[targetWidth * srcH * 4];
            var xCoeffs = BuildCoefficients(srcW, targetWidth);
            for (var y = 0; y < srcH; y++)
            {
                var srcRow = y * srcW * 4;
                var midRow = y * targetWidth * 4;
                for (var dx = 0; dx < targetWidth; dx++)
                {
                    var entry = xCoeffs[dx];
                    double r = 0, g = 0, b = 0, a = 0;
                    for (var k = 0; k < entry.Weights.Length; k++)
                    {
                        var sx = entry.Start + k;
                        var si = srcRow + sx * 4;
                        var w = entry.Weights[k];
                        r += srcPixels[si] * w;
                        g += srcPixels[si + 1] * w;
                        b += srcPixels[si + 2] * w;
                        a += srcPixels[si + 3] * w;
                    }

                    var di = midRow + dx * 4;
                    midPixels[di] = r;
                    midPixels[di + 1] = g;
                    midPixels[di + 2] = b;
                    midPixels[di + 3] = a;
                }
            }

            // Вертикальный проход.
            var dst = new SKBitmap(new SKImageInfo(targetWidth, targetHeight, SKColorType.Rgba8888, SKAlphaType.Unpremul));
            var dstSpan = dst.GetPixelSpan();
            var dstStride = dst.RowBytes;
            var yCoeffs = BuildCoefficients(srcH, targetHeight);

            for (var dy = 0; dy < targetHeight; dy++)
            {
                var entry = yCoeffs[dy];
                var dstRow = dy * dstStride;
                for (var dx = 0; dx < targetWidth; dx++)
                {
                    double r = 0, g = 0, b = 0, a = 0;
                    for (var k = 0; k < entry.Weights.Length; k++)
                    {
                        var sy = entry.Start + k;
                        var mi = (sy * targetWidth + dx) * 4;
                        var w = entry.Weights[k];
                        r += midPixels[mi] * w;
                        g += midPixels[mi + 1] * w;
                        b += midPixels[mi + 2] * w;
                        a += midPixels[mi + 3] * w;
                    }

                    var di = dstRow + dx * 4;
                    if (mode == ResampleMode.Premultiplied)
                    {
                        var outA = Math.Clamp(a, 0.0, 255.0);
                        if (outA > 0.0)
                        {
                            var inv = 255.0 / outA;
                            dstSpan[di] = ClampByte(r * inv);
                            dstSpan[di + 1] = ClampByte(g * inv);
                            dstSpan[di + 2] = ClampByte(b * inv);
                        }
                        else
                        {
                            dstSpan[di] = 0;
                            dstSpan[di + 1] = 0;
                            dstSpan[di + 2] = 0;
                        }
                        dstSpan[di + 3] = ClampByte(outA);
                    }
                    else
                    {
                        dstSpan[di] = ClampByte(r);
                        dstSpan[di + 1] = ClampByte(g);
                        dstSpan[di + 2] = ClampByte(b);
                        dstSpan[di + 3] = ClampByte(a);
                    }
                }
            }

            return dst;
        }
        finally
        {
            if (ownsSrc)
                srcRgba.Dispose();
        }
    }

    public static void AlphaComposite(SKBitmap dst, SKBitmap src, int offsetX, int offsetY)
    {
        var dstSpan = dst.GetPixelSpan();
        var srcSpan = src.GetPixelSpan();
        var dstStride = dst.RowBytes;
        var srcStride = src.RowBytes;

        for (var sy = 0; sy < src.Height; sy++)
        {
            var dy = offsetY + sy;
            if ((uint)dy >= (uint)dst.Height)
                continue;

            for (var sx = 0; sx < src.Width; sx++)
            {
                var dx = offsetX + sx;
                if ((uint)dx >= (uint)dst.Width)
                    continue;

                var si = sy * srcStride + sx * 4;
                var di = dy * dstStride + dx * 4;

                var srcA = srcSpan[si + 3] / 255.0;
                if (srcA <= 0.0)
                    continue;

                var dstA = dstSpan[di + 3] / 255.0;
                var outA = srcA + dstA * (1.0 - srcA);
                if (outA <= 0.0)
                    continue;

                var srcFactor = srcA / outA;
                var dstFactor = dstA * (1.0 - srcA) / outA;

                dstSpan[di] = ClampByte(srcSpan[si] * srcFactor + dstSpan[di] * dstFactor);
                dstSpan[di + 1] = ClampByte(srcSpan[si + 1] * srcFactor + dstSpan[di + 1] * dstFactor);
                dstSpan[di + 2] = ClampByte(srcSpan[si + 2] * srcFactor + dstSpan[di + 2] * dstFactor);
                dstSpan[di + 3] = ClampByte(outA * 255.0);
            }
        }
    }

    private static FilterEntry[] BuildCoefficients(int srcSize, int dstSize)
    {
        var scale = srcSize / (double)dstSize;
        var filterScale = Math.Max(1.0, scale);
        var support = SupportRadius * filterScale;
        var result = new FilterEntry[dstSize];

        for (var i = 0; i < dstSize; i++)
        {
            var center = (i + 0.5) * scale;
            var start = Math.Max(0, (int)Math.Floor(center - support + 0.5));
            var end = Math.Min(srcSize, (int)Math.Floor(center + support + 0.5));
            var count = Math.Max(1, end - start);
            var weights = new double[count];
            double sum = 0.0;

            for (var k = 0; k < count; k++)
            {
                var x = (start + k + 0.5 - center) / filterScale;
                var w = Lanczos3(x);
                weights[k] = w;
                sum += w;
            }

            if (Math.Abs(sum) > 1e-12)
            {
                var inv = 1.0 / sum;
                for (var k = 0; k < count; k++)
                    weights[k] *= inv;
            }

            result[i] = new FilterEntry(start, weights);
        }

        return result;
    }

    private static double Lanczos3(double x)
    {
        var ax = Math.Abs(x);
        if (ax >= SupportRadius)
            return 0.0;
        if (ax < 1e-12)
            return 1.0;

        return Sinc(x) * Sinc(x / SupportRadius);
    }

    private static double Sinc(double x)
    {
        var px = Math.PI * x;
        return Math.Sin(px) / px;
    }

    private static byte ClampByte(double value) =>
        (byte)Math.Clamp(Math.Round(value, MidpointRounding.ToEven), 0.0, 255.0);

    private readonly record struct FilterEntry(int Start, double[] Weights);
}
