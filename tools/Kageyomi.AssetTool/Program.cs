using System.Globalization;
using System.Text;

namespace Kageyomi.AssetTool;

internal static class Program
{
    public static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        try
        {
            if (args.Length == 0 || args[0] is "--help" or "-h")
            {
                PrintUsage();
                return 0;
            }

            var repoRoot = FindRepoRoot();
            return args[0].ToLowerInvariant() switch
            {
                "icon" => RunIcon(args[1..], repoRoot),
                "runtime" => RunRuntime(args[1..], repoRoot),
                "resize" => RunResize(args[1..]),
                _ => UnknownCommand(args[0])
            };
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"ERROR: {ex.Message}");
            return 1;
        }
    }

    private static int RunIcon(string[] args, string repoRoot)
    {
        var signPath = Path.Combine(repoRoot, "tools", "branding", "source", "KAGEYOMI-K-mark.png");
        var paperPath = Path.Combine(repoRoot, "src", "Kageyomi.App", "Assets", "Ui", "Paper", "washi_sheet_settings.png");
        var outputPath = Path.Combine(repoRoot, "src", "Kageyomi.App", "Assets", "AppIcon.ico");
        string? previewDir = null;

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--sign" when i + 1 < args.Length:
                    signPath = Path.GetFullPath(args[++i]);
                    break;
                case "--paper" when i + 1 < args.Length:
                    paperPath = Path.GetFullPath(args[++i]);
                    break;
                case "--output" when i + 1 < args.Length:
                    outputPath = Path.GetFullPath(args[++i]);
                    break;
                case "--preview-dir" when i + 1 < args.Length:
                    previewDir = Path.GetFullPath(args[++i]);
                    break;
                case "--help" or "-h":
                    PrintUsage();
                    return 0;
                default:
                    Console.Error.WriteLine($"Unknown argument for icon: {args[i]}");
                    return 2;
            }
        }

        AppIconBuilder.BuildIconFile(signPath, paperPath, outputPath, previewDir);
        var bytes = new FileInfo(outputPath).Length;
        Console.WriteLine($"Icon: {outputPath} ({bytes} bytes, sizes {string.Join(", ", AppIconBuilder.IconSizes)} px)");
        if (!string.IsNullOrWhiteSpace(previewDir))
            Console.WriteLine($"Preview: {Path.Combine(previewDir, "app_icon_preview.png")}");
        return 0;
    }

    private static int RunRuntime(string[] args, string repoRoot)
    {
        var assetsDir = Path.Combine(repoRoot, "src", "Kageyomi.App", "Assets");
        var backupDir = Path.Combine(repoRoot, "design-workspace", "asset-source");
        var manifestPath = Path.Combine(repoRoot, "tools", "assets", "runtime-assets.manifest.json");
        var check = false;
        var dryRun = false;
        var restore = false;
        var force = false;
        var noLossless = false;
        var onlyLossless = false;
        string? oxipngPath = null;
        var requireLossless = false;

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--assets-dir" when i + 1 < args.Length:
                    assetsDir = Path.GetFullPath(args[++i]);
                    break;
                case "--backup-dir" when i + 1 < args.Length:
                    backupDir = Path.GetFullPath(args[++i]);
                    break;
                case "--manifest" when i + 1 < args.Length:
                    manifestPath = Path.GetFullPath(args[++i]);
                    break;
                case "--check":
                    check = true;
                    break;
                case "--dry-run":
                    dryRun = true;
                    break;
                case "--restore":
                    restore = true;
                    break;
                case "--force":
                    force = true;
                    break;
                case "--no-lossless":
                    noLossless = true;
                    break;
                case "--only-lossless":
                    onlyLossless = true;
                    break;
                case "--oxipng" when i + 1 < args.Length:
                    oxipngPath = Path.GetFullPath(args[++i]);
                    break;
                case "--require-lossless":
                    requireLossless = true;
                    break;
                case "--help" or "-h":
                    PrintUsage();
                    return 0;
                default:
                    Console.Error.WriteLine($"Unknown argument for runtime: {args[i]}");
                    return 2;
            }
        }

        return check
            ? RuntimeAssetPipeline.Check(assetsDir, manifestPath)
            : RuntimeAssetPipeline.Run(
                assetsDir,
                backupDir,
                manifestPath,
                dryRun,
                restore,
                force,
                noLossless,
                onlyLossless,
                oxipngPath,
                requireLossless);
    }

    private static int RunResize(string[] args)
    {
        string? inputPath = null;
        string? outputPath = null;
        int? width = null;
        int? height = null;
        var mode = ResampleMode.Premultiplied;

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--input" when i + 1 < args.Length:
                    inputPath = Path.GetFullPath(args[++i]);
                    break;
                case "--output" when i + 1 < args.Length:
                    outputPath = Path.GetFullPath(args[++i]);
                    break;
                case "--width" when i + 1 < args.Length:
                    width = ParseInt(args[++i], "--width");
                    break;
                case "--height" when i + 1 < args.Length:
                    height = ParseInt(args[++i], "--height");
                    break;
                case "--resample" when i + 1 < args.Length:
                    var rawMode = args[++i].ToLowerInvariant();
                    mode = rawMode switch
                    {
                        "premultiplied" => ResampleMode.Premultiplied,
                        "straight" => ResampleMode.Straight,
                        _ => throw new ArgumentException($"Invalid --resample value '{rawMode}'. Expected premultiplied or straight.")
                    };
                    break;
                case "--help" or "-h":
                    PrintUsage();
                    return 0;
                default:
                    Console.Error.WriteLine($"Unknown argument for resize: {args[i]}");
                    return 2;
            }
        }

        if (string.IsNullOrWhiteSpace(inputPath) || string.IsNullOrWhiteSpace(outputPath))
        {
            Console.Error.WriteLine("ERROR: --input and --output are required for 'resize'.");
            return 2;
        }

        var info = RuntimeAssetPipeline.ResizeSingle(inputPath, outputPath, width, height, mode);
        Console.WriteLine($"Resized: {outputPath} ({info.Width}x{info.Height}, {info.Bytes} bytes, sha256={info.Sha256})");
        return 0;
    }

    private static int ParseInt(string value, string option) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var result)
            ? result
            : throw new ArgumentException($"Invalid integer for {option}: '{value}'.");

    private static int UnknownCommand(string command)
    {
        Console.Error.WriteLine($"Unknown command: {command}");
        PrintUsage();
        return 2;
    }

    private static string FindRepoRoot()
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var dir = new DirectoryInfo(start);
            while (dir is not null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "KAGEYOMI.slnx")))
                    return dir.FullName;
                dir = dir.Parent;
            }
        }
        return Directory.GetCurrentDirectory();
    }

    private static void PrintUsage()
    {
        Console.WriteLine("Usage:");
        Console.WriteLine("  Kageyomi.AssetTool icon [--sign <png>] [--paper <png>] [--output <ico>] [--preview-dir <dir>]");
        Console.WriteLine("  Kageyomi.AssetTool runtime [--assets-dir <dir>] [--backup-dir <dir>] [--manifest <json>] [--check | --dry-run | --restore] [--force] [--no-lossless | --only-lossless] [--oxipng <path>] [--require-lossless]");
        Console.WriteLine("  Kageyomi.AssetTool resize --input <png> --output <png> [--width <int>] [--height <int>] [--resample premultiplied|straight]");
    }
}
