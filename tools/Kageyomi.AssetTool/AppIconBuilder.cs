using System.Buffers.Binary;
using SkiaSharp;

namespace Kageyomi.AssetTool;

/// <summary>
/// Сборка многокадровой иконки приложения KAGEYOMI (.ico: 16..256 px) из знака K и листа бумаги васи.
/// Порт логики prepare_app_icon.py на SkiaSharp + детерминированный Lanczos-3.
/// </summary>
internal static class AppIconBuilder
{
    public const int MasterSize = 256;
    public static readonly int[] IconSizes = [16, 24, 32, 48, 64, 128, 256];

    private static readonly SKRectI PaperCrop = new(150, 160, 720, 700);
    private static readonly (float R, float G, float B) PaperColor = (237f, 224f, 200f);
    private const float PaperTexture = 0.75f;
    private const double CornerRadiusFraction = 44.0 / 256.0;
    private const double KWidthFraction = 214.0 / 256.0;

    public static SKBitmap BuildMaster(string signPath, string paperPath)
    {
        using var paperTile = BuildPaperTile(paperPath, MasterSize);
        using var mask = BuildRoundedMask(MasterSize, supersample: 4);
        ApplyAlphaMask(paperTile, mask);

        var canvas = new SKBitmap(new SKImageInfo(MasterSize, MasterSize, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        canvas.Erase(SKColors.Transparent);
        LanczosResampler.AlphaComposite(canvas, paperTile, 0, 0);

        using var signRaw = LoadAndCropSign(signPath);
        var targetWidth = (int)Math.Round(MasterSize * KWidthFraction, MidpointRounding.ToEven);
        SKBitmap sign;
        if (signRaw.Width != targetWidth)
        {
            var targetHeight = Math.Max(1, (int)Math.Round(signRaw.Height * targetWidth / (double)signRaw.Width, MidpointRounding.ToEven));
            sign = LanczosResampler.Resize(signRaw, targetWidth, targetHeight, ResampleMode.Straight);
        }
        else
        {
            sign = signRaw.Copy();
        }

        try
        {
            var offsetX = (MasterSize - sign.Width) / 2;
            var offsetY = (MasterSize - sign.Height) / 2;
            LanczosResampler.AlphaComposite(canvas, sign, offsetX, offsetY);
        }
        finally
        {
            sign.Dispose();
        }

        return canvas;
    }

    public static void BuildIconFile(string signPath, string paperPath, string outputPath, string? previewDir = null)
    {
        using var master = BuildMaster(signPath, paperPath);
        WriteIcoAtomic(master, outputPath);

        if (!string.IsNullOrWhiteSpace(previewDir))
        {
            Directory.CreateDirectory(previewDir);
            var png256 = Path.Combine(previewDir, "app_icon_256.png");
            PngMetadata.SavePngWithChunks(master, png256);

            var previewPath = Path.Combine(previewDir, "app_icon_preview.png");
            RenderPreview(master, previewPath);
        }
    }

    public static void WriteIcoAtomic(SKBitmap master, string outputPath)
    {
        var frames = new List<(int Size, byte[] PngBytes)>(IconSizes.Length);
        foreach (var size in IconSizes)
        {
            using var resized = size == master.Width && size == master.Height
                ? master.Copy()
                : LanczosResampler.Resize(master, size, size, ResampleMode.Premultiplied);
            var png = PngMetadata.EncodePngWithChunks(resized);
            frames.Add((size, png));
        }

        using var ms = new MemoryStream();
        Span<byte> header = stackalloc byte[6];
        BinaryPrimitives.WriteUInt16LittleEndian(header[..2], 0); // reserved
        BinaryPrimitives.WriteUInt16LittleEndian(header.Slice(2, 2), 1); // type = ICO
        BinaryPrimitives.WriteUInt16LittleEndian(header.Slice(4, 2), (ushort)frames.Count);
        ms.Write(header);

        var offset = 6 + frames.Count * 16;
        Span<byte> entry = stackalloc byte[16];
        foreach (var (size, png) in frames)
        {
            entry.Clear();
            entry[0] = size >= 256 ? (byte)0 : (byte)size;
            entry[1] = size >= 256 ? (byte)0 : (byte)size;
            entry[2] = 0; // palette
            entry[3] = 0; // reserved
            BinaryPrimitives.WriteUInt16LittleEndian(entry.Slice(4, 2), 1); // color planes
            BinaryPrimitives.WriteUInt16LittleEndian(entry.Slice(6, 2), 32); // bits per pixel
            BinaryPrimitives.WriteUInt32LittleEndian(entry.Slice(8, 4), (uint)png.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(entry.Slice(12, 4), (uint)offset);
            ms.Write(entry);
            offset += png.Length;
        }

        foreach (var (_, png) in frames)
            ms.Write(png);

        PngMetadata.WriteBytesAtomic(outputPath, ms.ToArray());
    }

    private static SKBitmap LoadAndCropSign(string path)
    {
        using var full = LanczosResampler.LoadRgba8888(path);
        var bbox = PngMetadata.ComputeAlphaBbox(full, threshold: 1)
            ?? throw new InvalidDataException($"No opaque pixels found in sign image: {path}");
        return LanczosResampler.Crop(full, bbox);
    }

    private static SKBitmap BuildPaperTile(string paperPath, int size)
    {
        using var sheet = LanczosResampler.LoadRgba8888(paperPath);
        using var patch = LanczosResampler.Crop(sheet, PaperCrop);
        var tile = LanczosResampler.Resize(patch, size, size, ResampleMode.Straight);

        var pixels = tile.GetPixelSpan();
        var count = size * size;
        var stride = tile.RowBytes;
        double sumR = 0, sumG = 0, sumB = 0;

        for (var y = 0; y < size; y++)
        {
            var row = y * stride;
            for (var x = 0; x < size; x++)
            {
                var i = row + x * 4;
                sumR += pixels[i];
                sumG += pixels[i + 1];
                sumB += pixels[i + 2];
            }
        }

        var meanR = (float)(sumR / count);
        var meanG = (float)(sumG / count);
        var meanB = (float)(sumB / count);

        for (var y = 0; y < size; y++)
        {
            var row = y * stride;
            for (var x = 0; x < size; x++)
            {
                var i = row + x * 4;
                var r = PaperColor.R + (pixels[i] - meanR) * PaperTexture;
                var g = PaperColor.G + (pixels[i + 1] - meanG) * PaperTexture;
                var b = PaperColor.B + (pixels[i + 2] - meanB) * PaperTexture;
                pixels[i] = (byte)Math.Clamp(MathF.Round(r), 0f, 255f);
                pixels[i + 1] = (byte)Math.Clamp(MathF.Round(g), 0f, 255f);
                pixels[i + 2] = (byte)Math.Clamp(MathF.Round(b), 0f, 255f);
                pixels[i + 3] = 255;
            }
        }

        return tile;
    }

    private static SKBitmap BuildRoundedMask(int size, int supersample)
    {
        var large = size * supersample;
        var radius = (float)Math.Round(large * CornerRadiusFraction, MidpointRounding.ToEven);
        using var surface = new SKBitmap(new SKImageInfo(large, large, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        using (var canvas = new SKCanvas(surface))
        {
            canvas.Clear(SKColors.Transparent);
            using var paint = new SKPaint
            {
                Color = SKColors.White,
                IsAntialias = true,
                Style = SKPaintStyle.Fill
            };
            canvas.DrawRoundRect(new SKRect(0, 0, large, large), radius, radius, paint);
        }

        return LanczosResampler.Resize(surface, size, size, ResampleMode.Straight);
    }

    private static void ApplyAlphaMask(SKBitmap target, SKBitmap mask)
    {
        var dst = target.GetPixelSpan();
        var src = mask.GetPixelSpan();
        var dstStride = target.RowBytes;
        var srcStride = mask.RowBytes;

        for (var y = 0; y < target.Height; y++)
        {
            var dr = y * dstStride;
            var sr = y * srcStride;
            for (var x = 0; x < target.Width; x++)
                dst[dr + x * 4 + 3] = src[sr + x * 4 + 3];
        }
    }

    private static void RenderPreview(SKBitmap master, string outputPath)
    {
        const int width = 1240;
        const int height = 830;
        using var sheet = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(sheet))
        {
            canvas.Clear(new SKColor(245, 242, 235));
            using var titlePaint = new SKPaint { Color = new SKColor(35, 31, 23), IsAntialias = true };
            using var mutedPaint = new SKPaint { Color = new SKColor(101, 88, 74), IsAntialias = true };
            using var lightLabelPaint = new SKPaint { Color = new SKColor(236, 227, 212), IsAntialias = true };
            using var titleFont = new SKFont(SKTypeface.Default, 28);
            using var sectionFont = new SKFont(SKTypeface.Default, 18);
            using var labelFont = new SKFont(SKTypeface.Default, 14);
            using var darkBg = new SKPaint { Color = new SKColor(30, 27, 24), IsAntialias = true };
            using var lightRowBg = new SKPaint { Color = new SKColor(250, 248, 243), IsAntialias = true };
            using var darkRowBg = new SKPaint { Color = new SKColor(33, 29, 25), IsAntialias = true };

            canvas.DrawText("KAGEYOMI — Application Icon", 40, 50, titleFont, titlePaint);
            canvas.DrawText("Washi tile with K mark · 16–256 px", 40, 80, labelFont, mutedPaint);

            canvas.DrawBitmap(master, 40, 110);
            canvas.DrawText("256 px · light", 40, 390, labelFont, mutedPaint);

            canvas.DrawRoundRect(new SKRect(32, 406, 304, 716), 14, 14, darkBg);
            canvas.DrawBitmap(master, 40, 414);
            canvas.DrawText("256 px · dark", 40, 694, labelFont, lightLabelPaint);

            canvas.DrawText("Actual sizes", 340, 114, sectionFont, titlePaint);
            int[] columns = [16, 24, 32, 48, 64, 128];
            int[] widths = [66, 66, 70, 78, 96, 180];
            const int gap = 14;
            var rowLeft = 330 + (880 - (widths.Sum() + gap * (widths.Length - 1))) / 2;

            DrawSizeRow(canvas, master, 128, lightRowBg, mutedPaint, labelFont, columns, widths, rowLeft, gap);
            DrawSizeRow(canvas, master, 340, darkRowBg, lightLabelPaint, labelFont, columns, widths, rowLeft, gap);

            canvas.DrawText("Zoom ×4", 340, 566, sectionFont, titlePaint);
            var zx = 340;
            foreach (var size in new[] { 16, 24, 32, 48 })
            {
                using var scaled = LanczosResampler.Resize(master, size, size, ResampleMode.Premultiplied);
                using var scaledImage = SKImage.FromBitmap(scaled);
                var dstRect = new SKRect(zx, 594, zx + size * 4, 594 + size * 4);
                canvas.DrawImage(scaledImage, dstRect, new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None));
                canvas.DrawText($"{size} px ×4", zx, 594 + size * 4 + 22, labelFont, mutedPaint);
                zx += size * 4 + 32;
            }
        }

        PngMetadata.SavePngWithChunks(sheet, outputPath);
    }

    private static void DrawSizeRow(
        SKCanvas canvas,
        SKBitmap master,
        int top,
        SKPaint bgPaint,
        SKPaint textPaint,
        SKFont labelFont,
        int[] columns,
        int[] widths,
        int rowLeft,
        int gap)
    {
        canvas.DrawRoundRect(new SKRect(330, top, 1210, top + 194), 12, 12, bgPaint);
        var x = rowLeft;
        for (var i = 0; i < columns.Length; i++)
        {
            var size = columns[i];
            var colW = widths[i];
            using var icon = LanczosResampler.Resize(master, size, size, ResampleMode.Premultiplied);
            canvas.DrawBitmap(icon, x + (colW - size) / 2f, top + 84 - size / 2f);
            canvas.DrawText($"{size} px", x + colW / 2f, top + 168, SKTextAlign.Center, labelFont, textPaint);
            x += colW + gap;
        }
    }
}
