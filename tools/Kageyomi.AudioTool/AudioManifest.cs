using System.Text.Json;
using System.Text.Json.Serialization;

namespace Kageyomi.AudioTool;

internal sealed class AudioManifest
{
    public int Schema { get; set; } = 1;
    public string Generator { get; set; } = "tools/Kageyomi.AudioTool";
    public List<AudioAssetEntry> Assets { get; set; } = [];

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static AudioManifest Load(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException($"Manifest not found: {path}", path);

        var json = File.ReadAllText(path);
        return JsonSerializer.Deserialize<AudioManifest>(json, JsonOptions)
            ?? throw new InvalidDataException($"Manifest is empty or invalid: {path}");
    }

    public void Save(string path)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, JsonOptions) + Environment.NewLine);
        File.Move(tmp, path, overwrite: true);
    }
}

internal sealed class AudioAssetEntry
{
    public string Output { get; set; } = string.Empty;
    public string Kind { get; set; } = string.Empty;
    public string Distribution { get; set; } = "local-build-only";
    public string Transform { get; set; } = string.Empty;
    public AudioSourceSpec Source { get; set; } = new();
    public AudioPrepSpec Prep { get; set; } = new();
    public AudioRuntimeSpec Runtime { get; set; } = new();
}

internal sealed class AudioSourceSpec
{
    public string Kind { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Author { get; set; } = string.Empty;
    public string PageUrl { get; set; } = string.Empty;
    public string DownloadUrl { get; set; } = string.Empty;
    public List<string>? FallbackUrls { get; set; }
    public string? PackUrl { get; set; }
    public string? Path { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string? Format { get; set; }
    public long? Bytes { get; set; }
    public long? ArchiveBytes { get; set; }
    public string? ArchiveMember { get; set; }
    public long? ArchiveMemberBytes { get; set; }
    public string Sha256 { get; set; } = string.Empty;
    public string License { get; set; } = string.Empty;
    public string LicenseUrl { get; set; } = string.Empty;
    public string Credit { get; set; } = string.Empty;
    public string TermsNote { get; set; } = string.Empty;
}

internal sealed class AudioPrepSpec
{
    public string Type { get; set; } = string.Empty;
    public int Channels { get; set; }
    public int SampleRate { get; set; }
    public double? LoopFadeSeconds { get; set; }
    public double? TargetRmsDb { get; set; }
    public double? MaxPeakDb { get; set; }
    public double? PeakDb { get; set; }
    public double? StartSeconds { get; set; }
    public double? DurationSeconds { get; set; }
    public double? MaxDurationSeconds { get; set; }
    public double? FadeOutSeconds { get; set; }
}

internal sealed class AudioRuntimeSpec
{
    public long Bytes { get; set; }
    public string Sha256 { get; set; } = string.Empty;
    public double DurationSeconds { get; set; }
    public int SampleRate { get; set; }
    public int Channels { get; set; }
    public string Subtype { get; set; } = "PCM_16";
    public double RmsDb { get; set; }
    public double PeakDb { get; set; }
}
