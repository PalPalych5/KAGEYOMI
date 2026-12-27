using System.Text.Json;
using System.Text.Json.Serialization;
using SkiaSharp;

namespace Kageyomi.AssetTool;

internal sealed class RuntimeManifest
{
    public const int SupportedVersion = 2;

    [JsonPropertyName("version")]
    public int Version { get; set; } = SupportedVersion;

    [JsonPropertyName("generator")]
    public string? Generator { get; set; }

    [JsonPropertyName("pillow")]
    public string? Pillow { get; set; }

    [JsonPropertyName("files")]
    public Dictionary<string, RuntimeManifestEntry> Files { get; set; } = [with(StringComparer.Ordinal)];

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static RuntimeManifest Load(string path)
    {
        if (!File.Exists(path))
            return new RuntimeManifest();

        var data = JsonSerializer.Deserialize<RuntimeManifest>(File.ReadAllText(path), JsonOptions)
            ?? throw new InvalidDataException($"Manifest is empty or invalid: {path}");

        if (data.Version != SupportedVersion)
            throw new InvalidDataException($"{path}: unsupported manifest version {data.Version} (expected {SupportedVersion}).");

        data.Files ??= [with(StringComparer.Ordinal)];
        return data;
    }

    public void Save(string path)
    {
        var sorted = new RuntimeManifest
        {
            Version = SupportedVersion,
            Generator = "tools/Kageyomi.AssetTool",
            Files = new Dictionary<string, RuntimeManifestEntry>(
                Files.OrderBy(static kv => kv.Key, StringComparer.Ordinal),
                StringComparer.Ordinal)
        };
        var json = JsonSerializer.Serialize(sorted, JsonOptions) + Environment.NewLine;
        PngMetadata.WriteBytesAtomic(path, System.Text.Encoding.UTF8.GetBytes(json));
    }
}

internal sealed class RuntimeManifestEntry
{
    [JsonPropertyName("basis")]
    public string? Basis { get; set; }

    [JsonPropertyName("category")]
    public string? Category { get; set; }

    [JsonPropertyName("resample")]
    public string? Resample { get; set; }

    [JsonPropertyName("lossless")]
    public RuntimeLosslessInfo? Lossless { get; set; }

    [JsonPropertyName("original")]
    public RuntimeImageInfo? Original { get; set; }

    [JsonPropertyName("runtime")]
    public RuntimeImageInfo Runtime { get; set; } = new();
}

internal sealed class RuntimeLosslessInfo
{
    [JsonPropertyName("savedBytes")]
    public long SavedBytes { get; set; }

    [JsonPropertyName("tool")]
    public string Tool { get; set; } = string.Empty;
}

internal sealed class RuntimeImageInfo
{
    [JsonPropertyName("bytes")]
    public long Bytes { get; set; }

    [JsonPropertyName("height")]
    public int Height { get; set; }

    [JsonPropertyName("sha256")]
    public string Sha256 { get; set; } = string.Empty;

    [JsonPropertyName("width")]
    public int Width { get; set; }
}

internal static class RuntimeAssetPipeline
{
    public static int Check(string assetsDir, string manifestPath)
    {
        if (!Directory.Exists(assetsDir))
            throw new DirectoryNotFoundException($"Assets directory not found: {assetsDir}");

        var manifest = RuntimeManifest.Load(manifestPath);
        var problems = new List<string>();
        var checkedCount = 0;

        foreach (var rule in RuntimeAssetRules.All)
        {
            var path = ResolveSafePath(assetsDir, rule.Path);
            if (!File.Exists(path))
            {
                problems.Add($"нет файла правила: {rule.Path}");
                continue;
            }

            using var codec = SKCodec.Create(path)
                ?? throw new InvalidDataException($"Cannot read image header: {path}");
            var target = RuntimeAssetRules.ComputeTargetSize(rule, codec.Info.Width, codec.Info.Height);
            if (target is { } t)
                problems.Add($"{rule.Path}: требуется правайзинг {codec.Info.Width}x{codec.Info.Height} -> {t.Width}x{t.Height}");

            if (!manifest.Files.ContainsKey(rule.Path))
                problems.Add($"{rule.Path}: нет записи в манифесте");
        }

        foreach (var rel in RuntimeAssetRules.KeepOriginal.Keys)
        {
            if (!manifest.Files.ContainsKey(rel))
                problems.Add($"{rel}: нет записи в манифесте (исключение из правайзинга)");
        }

        foreach (var (rel, entry) in manifest.Files.OrderBy(static kv => kv.Key, StringComparer.Ordinal))
        {
            var path = ResolveSafePath(assetsDir, rel);
            if (!File.Exists(path))
            {
                problems.Add($"нет файла из манифеста: {rel}");
                continue;
            }

            checkedCount++;
            var actualBytes = new FileInfo(path).Length;
            var actualSha = PngMetadata.ComputeSha256File(path);
            if (entry.Runtime.Bytes != actualBytes ||
                !string.Equals(entry.Runtime.Sha256, actualSha, StringComparison.OrdinalIgnoreCase))
            {
                var shortExpected = entry.Runtime.Sha256.Length >= 12 ? entry.Runtime.Sha256[..12] : entry.Runtime.Sha256;
                problems.Add($"{rel}: файл изменён вне пайплайна (ожидался sha {shortExpected})");
                continue;
            }

            using var codec = SKCodec.Create(path)
                ?? throw new InvalidDataException($"Cannot read image header: {path}");
            if (entry.Runtime.Width != codec.Info.Width || entry.Runtime.Height != codec.Info.Height)
                problems.Add($"{rel}: размер {codec.Info.Width}x{codec.Info.Height} != манифест {entry.Runtime.Width}x{entry.Runtime.Height}");
        }

        foreach (var problem in problems)
            Console.Error.WriteLine($"ОШИБКА: {problem}");

        Console.WriteLine($"Проверено записей манифеста: {checkedCount}; правил: {RuntimeAssetRules.All.Count}; проблем: {problems.Count}");
        return problems.Count == 0 ? 0 : 1;
    }

    public static RuntimeImageInfo ResizeSingle(
        string inputPath,
        string outputPath,
        int? targetWidth,
        int? targetHeight,
        ResampleMode mode)
    {
        if (!File.Exists(inputPath))
            throw new FileNotFoundException($"Input image not found: {inputPath}", inputPath);

        var preserved = PngMetadata.ReadPreservedChunks(inputPath);
        using var source = LanczosResampler.LoadRgba8888(inputPath);
        var rule = new ResizeRule(Path.GetFileName(inputPath), "custom", targetWidth, targetHeight, "manual resize", mode);
        var computed = RuntimeAssetRules.ComputeTargetSize(rule, source.Width, source.Height);

        if (computed is { } target)
        {
            using var resized = LanczosResampler.Resize(source, target.Width, target.Height, mode);
            PngMetadata.SavePngWithChunks(resized, outputPath, preserved);
        }
        else
        {
            PngMetadata.SavePngWithChunks(source, outputPath, preserved);
        }

        using var outCodec = SKCodec.Create(outputPath)
            ?? throw new InvalidDataException($"Cannot decode output image: {outputPath}");

        return new RuntimeImageInfo
        {
            Width = outCodec.Info.Width,
            Height = outCodec.Info.Height,
            Bytes = new FileInfo(outputPath).Length,
            Sha256 = PngMetadata.ComputeSha256File(outputPath)
        };
    }

    public static int Run(string assetsDir, string backupDir, string manifestPath, bool dryRun, bool restore, bool force)
    {
        if (!Directory.Exists(assetsDir))
            throw new DirectoryNotFoundException($"Assets directory not found: {assetsDir}");

        var manifest = RuntimeManifest.Load(manifestPath);

        if (restore)
        {
            var restorable = manifest.Files.Where(static kv => kv.Value.Original is not null).ToList();
            if (restorable.Count == 0)
                throw new InvalidDataException("Manifest contains no original hashes for restore.");

            foreach (var (rel, _) in restorable)
            {
                var src = ResolveSafePath(backupDir, rel);
                var dst = ResolveSafePath(assetsDir, rel);
                if (!File.Exists(src))
                    throw new FileNotFoundException($"Missing backup original: {src}", src);
                if (dryRun)
                {
                    Console.WriteLine($"  будет восстановлен: {rel}");
                    continue;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                File.Copy(src, dst, overwrite: true);
            }

            if (!dryRun)
                Console.WriteLine($"Восстановлено файлов: {restorable.Count} из {backupDir}");
            return 0;
        }

        var changedCount = 0;
        var skippedCount = 0;

        foreach (var rule in RuntimeAssetRules.All)
        {
            var dstPath = ResolveSafePath(assetsDir, rule.Path);
            if (!File.Exists(dstPath))
                throw new FileNotFoundException($"Rule asset not found: {rule.Path}", dstPath);

            using var codec = SKCodec.Create(dstPath)
                ?? throw new InvalidDataException($"Cannot read image header: {dstPath}");
            var target = RuntimeAssetRules.ComputeTargetSize(rule, codec.Info.Width, codec.Info.Height);
            if (target is null)
            {
                skippedCount++;
                continue;
            }

            var backupPath = ResolveSafePath(backupDir, rule.Path);
            var sourcePath = File.Exists(backupPath) ? backupPath : dstPath;

            if (!force && manifest.Files.TryGetValue(rule.Path, out var existing))
            {
                var currentSha = PngMetadata.ComputeSha256File(dstPath);
                var originalSha = existing.Original?.Sha256;
                if (!string.Equals(currentSha, existing.Runtime.Sha256, StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(currentSha, originalSha, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException(
                        $"{rule.Path}: файл изменён вне пайплайна. Используйте --force или сохраните оригинал в backup.");
                }
            }

            if (dryRun)
            {
                Console.WriteLine($"  будет изменён: {rule.Path} {codec.Info.Width}x{codec.Info.Height} -> {target.Value.Width}x{target.Value.Height}");
                changedCount++;
                continue;
            }

            if (!File.Exists(backupPath))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(backupPath)!);
                File.Copy(dstPath, backupPath, overwrite: false);
            }

            var info = ResizeSingle(sourcePath, dstPath, target.Value.Width, target.Value.Height, rule.Resample);
            manifest.Files[rule.Path] = new RuntimeManifestEntry
            {
                Basis = rule.Basis,
                Category = rule.Category,
                Resample = rule.Resample == ResampleMode.Premultiplied ? "premultiplied" : "straight",
                Original = ReadImageInfo(backupPath),
                Runtime = info
            };
            changedCount++;
            Console.WriteLine($"OK {rule.Path} -> {info.Width}x{info.Height} ({info.Bytes} B)");
        }

        if (!dryRun)
            manifest.Save(manifestPath);

        Console.WriteLine($"Готово: изменено {changedCount}, без изменений {skippedCount}.");
        return 0;
    }

    private static RuntimeImageInfo ReadImageInfo(string path)
    {
        using var codec = SKCodec.Create(path)
            ?? throw new InvalidDataException($"Cannot read image header: {path}");
        return new RuntimeImageInfo
        {
            Width = codec.Info.Width,
            Height = codec.Info.Height,
            Bytes = new FileInfo(path).Length,
            Sha256 = PngMetadata.ComputeSha256File(path)
        };
    }

    private static string ResolveSafePath(string rootDir, string relativePath)
    {
        if (Path.IsPathRooted(relativePath))
            throw new InvalidDataException($"Absolute asset path is not allowed: {relativePath}");

        var fullRoot = Path.GetFullPath(rootDir);
        var fullPath = Path.GetFullPath(Path.Combine(fullRoot, relativePath.Replace('/', Path.DirectorySeparatorChar)));
        var rootWithSep = fullRoot.EndsWith(Path.DirectorySeparatorChar) ? fullRoot : fullRoot + Path.DirectorySeparatorChar;
        if (!fullPath.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Asset path escapes root directory: {relativePath}");

        return fullPath;
    }
}
