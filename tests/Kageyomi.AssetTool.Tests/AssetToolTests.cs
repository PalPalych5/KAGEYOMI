using System.Buffers.Binary;
using Kageyomi.AssetTool;
using SkiaSharp;

namespace Kageyomi.AssetTool.Tests;

public sealed class AssetToolTests : IDisposable
{
    private readonly string _tempDir;

    public AssetToolTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"kgy-assettool-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    [Fact]
    public void LanczosResamplerPreservesDimensionsAndIsDeterministic()
    {
        using var src = new SKBitmap(new SKImageInfo(128, 64, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        using (var canvas = new SKCanvas(src))
        {
            canvas.Clear(SKColors.Transparent);
            using var paint = new SKPaint { Color = new SKColor(181, 74, 60, 220), IsAntialias = true };
            canvas.DrawCircle(64, 32, 24, paint);
        }

        using var out1 = LanczosResampler.Resize(src, 64, 32, ResampleMode.Premultiplied);
        using var out2 = LanczosResampler.Resize(src, 64, 32, ResampleMode.Premultiplied);

        Assert.Equal(64, out1.Width);
        Assert.Equal(32, out1.Height);
        Assert.True(out1.GetPixelSpan().SequenceEqual(out2.GetPixelSpan()));
        Assert.NotNull(PngMetadata.ComputeAlphaBbox(out1));
    }

    [Fact]
    public void PngMetadataRoundtripsPreservedChunks()
    {
        using var bmp = new SKBitmap(new SKImageInfo(16, 16, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        bmp.Erase(new SKColor(40, 80, 120, 255));

        var chunks = new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["sRGB"] = [0],
            ["pHYs"] = [0, 0, 0x0B, 0x13, 0, 0, 0x0B, 0x13, 1],
            ["gAMA"] = [0, 0, 0xB1, 0x8F]
        };

        var path = Path.Combine(_tempDir, "meta.png");
        PngMetadata.SavePngWithChunks(bmp, path, chunks);

        var loaded = PngMetadata.ReadPreservedChunks(path);
        Assert.True(PngMetadata.ChunksEqual(chunks, loaded));
    }

    [Fact]
    public void AppIconBuilderProducesDeterministicSevenFrameIcoAndPreview()
    {
        var repoRoot = FindRepoRoot();
        var signPath = Path.Combine(repoRoot, "tools", "branding", "source", "KAGEYOMI-K-mark.png");
        var paperPath = Path.Combine(repoRoot, "src", "Kageyomi.App", "Assets", "Ui", "Paper", "washi_sheet_settings.png");
        var ico1 = Path.Combine(_tempDir, "icon1.ico");
        var ico2 = Path.Combine(_tempDir, "icon2.ico");
        var previewDir = Path.Combine(_tempDir, "preview");

        AppIconBuilder.BuildIconFile(signPath, paperPath, ico1, previewDir);
        AppIconBuilder.BuildIconFile(signPath, paperPath, ico2);

        var bytes1 = File.ReadAllBytes(ico1);
        var bytes2 = File.ReadAllBytes(ico2);
        Assert.True(bytes1.AsSpan().SequenceEqual(bytes2));

        Assert.Equal(0, BinaryPrimitives.ReadUInt16LittleEndian(bytes1.AsSpan(0, 2)));
        Assert.Equal(1, BinaryPrimitives.ReadUInt16LittleEndian(bytes1.AsSpan(2, 2)));
        Assert.Equal(7, BinaryPrimitives.ReadUInt16LittleEndian(bytes1.AsSpan(4, 2)));

        int[] expectedSizes = [16, 24, 32, 48, 64, 128, 0]; // 256 stored as 0 in ICO directory
        for (var i = 0; i < expectedSizes.Length; i++)
        {
            var entryOffset = 6 + i * 16;
            Assert.Equal(expectedSizes[i], bytes1[entryOffset]);
            Assert.Equal(expectedSizes[i], bytes1[entryOffset + 1]);
            var dataSize = (int)BinaryPrimitives.ReadUInt32LittleEndian(bytes1.AsSpan(entryOffset + 8, 4));
            var dataOffset = (int)BinaryPrimitives.ReadUInt32LittleEndian(bytes1.AsSpan(entryOffset + 12, 4));
            using var frame = SKBitmap.Decode(bytes1.AsSpan(dataOffset, dataSize));
            Assert.NotNull(frame);
            Assert.Equal(expectedSizes[i] == 0 ? 256 : expectedSizes[i], frame.Width);
        }

        Assert.True(File.Exists(Path.Combine(previewDir, "app_icon_256.png")));
        Assert.True(File.Exists(Path.Combine(previewDir, "app_icon_preview.png")));
    }

    [Fact]
    public void RuntimeManifestCheckPassesOnRepositoryAssets()
    {
        var repoRoot = FindRepoRoot();
        var assetsDir = Path.Combine(repoRoot, "src", "Kageyomi.App", "Assets");
        var manifestPath = Path.Combine(repoRoot, "tools", "assets", "runtime-assets.manifest.json");

        var exitCode = RuntimeAssetPipeline.Check(assetsDir, manifestPath);
        Assert.Equal(0, exitCode);
    }

    [Fact]
    public void ResizeSingleDownscalesAndRejectsUpscaling()
    {
        var srcPath = Path.Combine(_tempDir, "src.png");
        var dstPath = Path.Combine(_tempDir, "dst.png");
        using (var bmp = new SKBitmap(new SKImageInfo(200, 100, SKColorType.Rgba8888, SKAlphaType.Unpremul)))
        {
            bmp.Erase(new SKColor(100, 120, 140, 255));
            PngMetadata.SavePngWithChunks(bmp, srcPath, new Dictionary<string, byte[]> { ["sRGB"] = [0] });
        }

        var info = RuntimeAssetPipeline.ResizeSingle(srcPath, dstPath, 100, 50, ResampleMode.Premultiplied);
        Assert.Equal(100, info.Width);
        Assert.Equal(50, info.Height);
        Assert.True(PngMetadata.ReadPreservedChunks(dstPath).ContainsKey("sRGB"));

        // If both requested dimensions exceed source, ResizeSingle skips upscaling and keeps original size.
        var skipped = RuntimeAssetPipeline.ResizeSingle(dstPath, Path.Combine(_tempDir, "same.png"), 200, 100, ResampleMode.Premultiplied);
        Assert.Equal(100, skipped.Width);
        Assert.Equal(50, skipped.Height);

        // Mixed upscale + downscale is rejected with InvalidDataException.
        Assert.Throws<InvalidDataException>(() =>
            RuntimeAssetPipeline.ResizeSingle(dstPath, Path.Combine(_tempDir, "mixed.png"), 200, 40, ResampleMode.Premultiplied));
    }

    [Fact]
    public void RuntimeDryRunAndVerifyResizedWorkOnRepositoryAssets()
    {
        var repoRoot = FindRepoRoot();
        var assetsDir = Path.Combine(repoRoot, "src", "Kageyomi.App", "Assets");
        var manifestPath = Path.Combine(repoRoot, "tools", "assets", "runtime-assets.manifest.json");
        var backupDir = Path.Combine(_tempDir, "backup");

        var exitCode = RuntimeAssetPipeline.Run(
            assetsDir,
            backupDir,
            manifestPath,
            dryRun: true,
            restore: false,
            force: false,
            noLossless: true);
        Assert.Equal(0, exitCode);
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "KAGEYOMI.slnx")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate KAGEYOMI.slnx");
    }
}
