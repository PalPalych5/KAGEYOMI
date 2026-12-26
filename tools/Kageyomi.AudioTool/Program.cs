using System.Text;

namespace Kageyomi.AudioTool;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        try
        {
            var repoRoot = FindRepoRoot();
            var sourceDir = Path.Combine(repoRoot, "design-workspace", "audio", "restricted-source");
            var outputDir = Path.Combine(repoRoot, "src", "Kageyomi.App", "Assets", "Audio");
            var manifestPath = Path.Combine(repoRoot, "tools", "audio", "restricted-audio.manifest.json");
            var checkOnly = false;
            var writeManifest = false;

            for (var i = 0; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "--source-dir" when i + 1 < args.Length:
                        sourceDir = Path.GetFullPath(args[++i]);
                        break;
                    case "--output-dir" when i + 1 < args.Length:
                        outputDir = Path.GetFullPath(args[++i]);
                        break;
                    case "--manifest" when i + 1 < args.Length:
                        manifestPath = Path.GetFullPath(args[++i]);
                        break;
                    case "--check":
                        checkOnly = true;
                        break;
                    case "--write-manifest":
                        writeManifest = true;
                        break;
                    case "--help" or "-h":
                        PrintUsage();
                        return 0;
                    default:
                        Console.Error.WriteLine($"Unknown argument: {args[i]}");
                        PrintUsage();
                        return 2;
                }
            }

            var manifest = AudioManifest.Load(manifestPath);

            if (checkOnly)
            {
                string[] required = ["Music/menu_theme.wav", "Music/battle_theme.wav", "Stingers/match_victory.wav"];
                if (manifest.Assets.Count != required.Length ||
                    !manifest.Assets.Select(a => a.Output).ToHashSet(StringComparer.Ordinal).SetEquals(required))
                    throw new InvalidDataException($"Manifest '{manifestPath}' must contain each required track exactly once.");

                foreach (var entry in manifest.Assets)
                {
                    if (string.IsNullOrWhiteSpace(entry.Output))
                        throw new InvalidDataException($"Manifest '{manifestPath}' contains an asset with empty 'output'.");
                    if (entry.Runtime.Bytes <= 0 || entry.Runtime.Sha256.Length != 64 || !entry.Runtime.Sha256.All(Uri.IsHexDigit))
                        throw new InvalidDataException($"Manifest '{manifestPath}' has invalid runtime metadata for '{entry.Output}'.");

                    VerifyOutput(entry, outputDir);
                    Console.WriteLine($"OK {entry.Output}");
                }
                return 0;
            }

            using var fetcher = new AudioFetcher();
            foreach (var entry in manifest.Assets)
            {
                var sourcePath = await fetcher.EnsureSourceAsync(entry, sourceDir);
                var runtime = AudioProcessor.PrepareEntry(entry, sourcePath, outputDir);
                Console.WriteLine(
                    $"{entry.Output,-32} {runtime.DurationSeconds,7:F2}s " +
                    $"{runtime.SampleRate} Hz ch{runtime.Channels} " +
                    $"rms={runtime.RmsDb,6:F1} peak={runtime.PeakDb,6:F1} " +
                    $"sha256={runtime.Sha256}");

                if (writeManifest)
                {
                    entry.Runtime = runtime;
                }
                else
                {
                    if (entry.Runtime.Bytes != runtime.Bytes
                        || !string.Equals(entry.Runtime.Sha256, runtime.Sha256, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new InvalidOperationException(
                            $"Prepared {entry.Output} does not match manifest: expected " +
                            $"{entry.Runtime.Bytes} bytes / {entry.Runtime.Sha256}, got " +
                            $"{runtime.Bytes} bytes / {runtime.Sha256}. " +
                            "If the approved source or preparation changed intentionally, regenerate the " +
                            "manifest with --write-manifest.");
                    }
                    VerifyOutput(entry, outputDir);
                }
            }

            if (writeManifest)
            {
                manifest.Generator = "tools/Kageyomi.AudioTool";
                manifest.Save(manifestPath);
                Console.WriteLine($"Wrote {manifestPath}");
                return 0;
            }

            Console.WriteLine($"Verified {manifest.Assets.Count} restricted audio assets.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"ERROR: {ex.Message}");
            return 1;
        }
    }

    private static void VerifyOutput(AudioAssetEntry entry, string outputDir)
    {
        var outputPath = Path.Combine(outputDir, entry.Output.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(outputPath))
            throw new FileNotFoundException(
                $"Missing restricted audio asset {entry.Output}. Run: dotnet run --project tools/Kageyomi.AudioTool");

        var actualBytes = new FileInfo(outputPath).Length;
        var actualSha = AudioFetcher.ComputeSha256File(outputPath);
        if (actualBytes != entry.Runtime.Bytes
            || !string.Equals(actualSha, entry.Runtime.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException(
                $"Restricted audio asset {entry.Output} does not match manifest: expected " +
                $"{entry.Runtime.Bytes} bytes / {entry.Runtime.Sha256}, got " +
                $"{actualBytes} bytes / {actualSha}. " +
                "Regenerate with: dotnet run --project tools/Kageyomi.AudioTool");
        }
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
        Console.WriteLine("Usage: Kageyomi.AudioTool [--source-dir <dir>] [--output-dir <dir>] [--manifest <file>] [--check | --write-manifest]");
    }
}
