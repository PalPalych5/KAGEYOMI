using System.Globalization;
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

            if (args.Length > 0 && string.Equals(args[0], "prepare", StringComparison.OrdinalIgnoreCase))
                return RunPrepare(args[1..]);

            if (args.Length > 0 && string.Equals(args[0], "check-cc0", StringComparison.OrdinalIgnoreCase))
                return RunCheckCc0(args[1..], repoRoot);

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
                var isRestricted = manifest.Assets.Any(a =>
                    string.Equals(a.Distribution, "local-build-only", StringComparison.OrdinalIgnoreCase));

                if (isRestricted)
                {
                    string[] required = ["Music/menu_theme.wav", "Music/battle_theme.wav", "Stingers/match_victory.wav"];
                    if (manifest.Assets.Count != required.Length ||
                        !manifest.Assets.Select(a => a.Output).ToHashSet(StringComparer.Ordinal).SetEquals(required))
                        throw new InvalidDataException($"Manifest '{manifestPath}' must contain each required track exactly once.");
                }

                return VerifyManifestEntries(manifest, manifestPath, outputDir, isRestricted ? "restricted audio asset" : "audio asset");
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
                    VerifyOutput(entry, outputDir, "restricted audio asset");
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

    private static int RunCheckCc0(string[] args, string repoRoot)
    {
        var outputDir = Path.Combine(repoRoot, "src", "Kageyomi.App", "Assets", "Audio");
        var manifestPath = Path.Combine(repoRoot, "tools", "audio", "audio-assets.manifest.json");

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--output-dir" when i + 1 < args.Length:
                    outputDir = Path.GetFullPath(args[++i]);
                    break;
                case "--manifest" when i + 1 < args.Length:
                    manifestPath = Path.GetFullPath(args[++i]);
                    break;
                case "--help" or "-h":
                    PrintUsage();
                    return 0;
                default:
                    Console.Error.WriteLine($"Unknown argument for check-cc0: {args[i]}");
                    PrintUsage();
                    return 2;
            }
        }

        var manifest = AudioManifest.Load(manifestPath);
        return VerifyManifestEntries(manifest, manifestPath, outputDir, "CC0 audio asset");
    }

    private static int RunPrepare(string[] args)
    {
        string? inputPath = null;
        string? outputPath = null;
        var kind = "sfx";
        int? sampleRate = null;
        int? channels = null;
        double? peakDb = null;
        double? targetRmsDb = null;
        double? maxPeakDb = null;
        double? loopFadeSeconds = null;
        double? startSeconds = null;
        double? durationSeconds = null;
        double? maxDurationSeconds = null;
        double? fadeOutSeconds = null;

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
                case "--kind" when i + 1 < args.Length:
                    kind = args[++i].ToLowerInvariant();
                    break;
                case "--sample-rate" when i + 1 < args.Length:
                    sampleRate = ParseInt(args[++i], "--sample-rate");
                    break;
                case "--channels" when i + 1 < args.Length:
                    channels = ParseInt(args[++i], "--channels");
                    break;
                case "--peak-db" when i + 1 < args.Length:
                    peakDb = ParseDouble(args[++i], "--peak-db");
                    break;
                case "--target-rms-db" when i + 1 < args.Length:
                    targetRmsDb = ParseDouble(args[++i], "--target-rms-db");
                    break;
                case "--max-peak-db" when i + 1 < args.Length:
                    maxPeakDb = ParseDouble(args[++i], "--max-peak-db");
                    break;
                case "--loop-fade-s" when i + 1 < args.Length:
                    loopFadeSeconds = ParseDouble(args[++i], "--loop-fade-s");
                    break;
                case "--start-s" when i + 1 < args.Length:
                    startSeconds = ParseDouble(args[++i], "--start-s");
                    break;
                case "--duration-s" when i + 1 < args.Length:
                    durationSeconds = ParseDouble(args[++i], "--duration-s");
                    break;
                case "--max-duration-s" when i + 1 < args.Length:
                    maxDurationSeconds = ParseDouble(args[++i], "--max-duration-s");
                    break;
                case "--fade-out-s" when i + 1 < args.Length:
                    fadeOutSeconds = ParseDouble(args[++i], "--fade-out-s");
                    break;
                case "--help" or "-h":
                    PrintUsage();
                    return 0;
                default:
                    Console.Error.WriteLine($"Unknown argument for prepare: {args[i]}");
                    PrintUsage();
                    return 2;
            }
        }

        if (string.IsNullOrWhiteSpace(inputPath) || string.IsNullOrWhiteSpace(outputPath))
        {
            Console.Error.WriteLine("ERROR: --input and --output are required for 'prepare'.");
            PrintUsage();
            return 2;
        }

        var prep = kind switch
        {
            "sfx" => new AudioPrepSpec
            {
                Type = "sfx",
                SampleRate = sampleRate ?? 44100,
                Channels = channels ?? 1,
                PeakDb = peakDb ?? -3.0,
                TargetRmsDb = targetRmsDb,
                MaxPeakDb = maxPeakDb ?? -1.0,
                StartSeconds = startSeconds ?? 0.0,
                DurationSeconds = durationSeconds,
                MaxDurationSeconds = maxDurationSeconds,
                FadeOutSeconds = fadeOutSeconds
            },
            "ambience" => new AudioPrepSpec
            {
                Type = "ambience",
                SampleRate = sampleRate ?? 22050,
                Channels = channels ?? 1,
                TargetRmsDb = targetRmsDb ?? -28.0,
                MaxPeakDb = maxPeakDb ?? -1.5,
                LoopFadeSeconds = loopFadeSeconds ?? 1.5,
                StartSeconds = startSeconds ?? 0.0,
                DurationSeconds = durationSeconds
            },
            "music" or "music_loop" => new AudioPrepSpec
            {
                Type = kind,
                SampleRate = sampleRate ?? 22050,
                Channels = channels ?? 2,
                TargetRmsDb = targetRmsDb ?? -18.0,
                MaxPeakDb = maxPeakDb ?? -1.5,
                LoopFadeSeconds = loopFadeSeconds ?? 0.0,
                StartSeconds = startSeconds ?? 0.0,
                DurationSeconds = durationSeconds
            },
            _ => throw new InvalidDataException($"Unknown --kind '{kind}'. Expected sfx, ambience, music, or music_loop.")
        };

        var runtime = AudioProcessor.PrepareFile(inputPath, outputPath, prep);
        Console.WriteLine(
            $"{Path.GetFileName(outputPath),-32} {runtime.DurationSeconds,7:F2}s " +
            $"{runtime.SampleRate} Hz ch{runtime.Channels} " +
            $"rms={runtime.RmsDb,6:F1} peak={runtime.PeakDb,6:F1} " +
            $"bytes={runtime.Bytes} sha256={runtime.Sha256}");
        return 0;
    }

    private static int VerifyManifestEntries(AudioManifest manifest, string manifestPath, string outputDir, string label)
    {
        foreach (var entry in manifest.Assets)
        {
            if (string.IsNullOrWhiteSpace(entry.Output))
                throw new InvalidDataException($"Manifest '{manifestPath}' contains an asset with empty 'output'.");
            if (entry.Runtime.Bytes <= 0 || entry.Runtime.Sha256.Length != 64 || !entry.Runtime.Sha256.All(Uri.IsHexDigit))
                throw new InvalidDataException($"Manifest '{manifestPath}' has invalid runtime metadata for '{entry.Output}'.");

            VerifyOutput(entry, outputDir, label);
            Console.WriteLine($"OK {entry.Output}");
        }

        return 0;
    }

    private static void VerifyOutput(AudioAssetEntry entry, string outputDir, string label)
    {
        var outputPath = Path.Combine(outputDir, entry.Output.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(outputPath))
            throw new FileNotFoundException(
                $"Missing {label} {entry.Output}.");

        var actualBytes = new FileInfo(outputPath).Length;
        var actualSha = AudioFetcher.ComputeSha256File(outputPath);
        if (actualBytes != entry.Runtime.Bytes
            || !string.Equals(actualSha, entry.Runtime.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException(
                $"Asset {entry.Output} does not match manifest: expected " +
                $"{entry.Runtime.Bytes} bytes / {entry.Runtime.Sha256}, got " +
                $"{actualBytes} bytes / {actualSha}.");
        }
    }

    private static int ParseInt(string value, string option) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var result)
            ? result
            : throw new ArgumentException($"Invalid integer for {option}: '{value}'.");

    private static double ParseDouble(string value, string option) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var result)
            ? result
            : throw new ArgumentException($"Invalid number for {option}: '{value}'.");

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
        Console.WriteLine("  Kageyomi.AudioTool [--source-dir <dir>] [--output-dir <dir>] [--manifest <file>] [--check | --write-manifest]");
        Console.WriteLine("  Kageyomi.AudioTool check-cc0 [--output-dir <dir>] [--manifest <file>]");
        Console.WriteLine("  Kageyomi.AudioTool prepare --input <file> --output <wav> [--kind sfx|ambience|music] [--sample-rate <hz>] [--channels <n>] [--peak-db <db>] [--target-rms-db <db>] [--max-peak-db <db>] [--loop-fade-s <s>] [--start-s <s>] [--duration-s <s>] [--max-duration-s <s>] [--fade-out-s <s>]");
    }
}
