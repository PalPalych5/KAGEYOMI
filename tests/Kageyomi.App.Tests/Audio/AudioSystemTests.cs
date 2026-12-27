using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using Kageyomi.App.Audio;
using Kageyomi.App.Models;
using Xunit;

namespace Kageyomi.App.Tests;

public sealed class AudioSystemTests
{
    private readonly ITestOutputHelper _output;

    public AudioSystemTests(ITestOutputHelper output) => _output = output;

    private static AudioSettings FullSettings() => new(100, 100, 100, 100, 100);

    [Fact]
    public void MixerMixesMonoAndStereoClipsAndFinishesOneShots()
    {
        var mixer = new AudioMixer(outputSampleRate: 1000, clockMs: () => 0);
        mixer.SetSettings(FullSettings());
        var mono = new PcmClip("mono", [1000, 2000, 3000], sampleRate: 1000, channels: 1);
        Assert.True(mixer.PlayOneShot(mono, AudioBus.UiSfx, gain: 1f, maxVoices: 1, minIntervalMs: 0));

        var rendered = AudioTestData.Render(mixer, 5);
        Assert.Equal(1000, rendered[0].Left);
        Assert.Equal(1000, rendered[0].Right);
        Assert.Equal(2000, rendered[1].Left);
        Assert.Equal(3000, rendered[2].Left);
        Assert.Equal(0, rendered[3].Left);
        Assert.Equal(0, mixer.ActiveVoiceCount);

        var stereo = AudioTestData.StereoConstantClip("stereo", 1000, 6000, frames: 2);
        Assert.True(mixer.PlayOneShot(stereo, AudioBus.UiSfx, gain: 1f, maxVoices: 1, minIntervalMs: 0));
        var stereoRendered = AudioTestData.Render(mixer, 1);
        Assert.Equal(1000, stereoRendered[0].Left);
        Assert.Equal(6000, stereoRendered[0].Right);
    }

    [Fact]
    public void MixerAppliesMasterAndChannelGains()
    {
        var mixer = new AudioMixer(outputSampleRate: 1000, clockMs: () => 0);
        mixer.SetSettings(new AudioSettings(MasterVolume: 50, MusicVolume: 50, AmbienceVolume: 100, CombatSfxVolume: 100, UiSfxVolume: 50));
        var clip = AudioTestData.ConstantClip("ui", 16384, frames: 100);
        Assert.True(mixer.PlayOneShot(clip, AudioBus.UiSfx, gain: 1f, maxVoices: 1, minIntervalMs: 0));

        // 0.5 (sample) * 0.5 (master) * 0.5 (ui) * 32767 ≈ 4096.
        var rendered = AudioTestData.Render(mixer, 1);
        Assert.InRange(rendered[0].Left, 4090, 4100);
        Assert.InRange(rendered[0].Right, 4090, 4100);

        Assert.Equal(0.25, mixer.GetBusGain(AudioBus.UiSfx), precision: 6);
        Assert.Equal(0.25, mixer.GetBusGain(AudioBus.Music), precision: 6);
        Assert.Equal(0.5, mixer.GetBusGain(AudioBus.Ambience), precision: 6);
        Assert.Equal(0.5, mixer.GetBusGain(AudioBus.CombatSfx), precision: 6);

        mixer.SetSettings(new AudioSettings(0, 100, 100, 100, 100));
        Assert.Equal(0.0, mixer.GetBusGain(AudioBus.UiSfx), precision: 6);
        mixer.Reset();
    }

    [Fact]
    public void MixerLoopsCrossfadesAndDoesNotRestartSameLoop()
    {
        var mixer = new AudioMixer(outputSampleRate: 1000, clockMs: () => 0);
        mixer.SetSettings(FullSettings());
        var first = AudioTestData.ConstantClip("loop-a", 10000);
        var second = AudioTestData.ConstantClip("loop-b", 20000);

        mixer.SetLoop("music", first, AudioBus.Music, gain: 1f, crossfadeMs: 100);
        Assert.Equal(1, mixer.ActiveVoiceCount);
        mixer.SetLoop("music", first, AudioBus.Music, gain: 1f, crossfadeMs: 100);
        Assert.Equal(1, mixer.ActiveVoiceCount);

        var settled = AudioTestData.Render(mixer, 150);
        Assert.InRange(settled[^1].Left, 9990, 10010);

        mixer.SetLoop("music", second, AudioBus.Music, gain: 1f, crossfadeMs: 100);
        Assert.Equal(2, mixer.ActiveVoiceCount);
        var blend = AudioTestData.Render(mixer, 50);
        Assert.InRange(blend[^1].Left, 14000, 16000);
        var afterFade = AudioTestData.Render(mixer, 100);
        Assert.Equal(1, mixer.ActiveVoiceCount);
        Assert.InRange(afterFade[^1].Left, 19990, 20010);

        mixer.SetLoop("music", null, AudioBus.Music, gain: 1f, crossfadeMs: 100);
        var fadeOut = AudioTestData.Render(mixer, 150);
        Assert.Equal(0, mixer.ActiveVoiceCount);
        Assert.NotEqual(0, fadeOut[0].Left);
        Assert.All(fadeOut.Skip(100), sample => Assert.Equal(0, sample.Left));
    }

    [Fact]
    public void PauseDucksMusicAndAmbienceSuppressesCombatButKeepsUi()
    {
        var musicMixer = new AudioMixer(outputSampleRate: 1000, clockMs: () => 0);
        musicMixer.SetSettings(FullSettings());
        musicMixer.SetLoop("music", AudioTestData.ConstantClip("music", 10000), AudioBus.Music, 1f, 0);
        Assert.Equal(10000, AudioTestData.Render(musicMixer, 1)[0].Left);

        musicMixer.SetPaused(true);
        var ducked = AudioTestData.Render(musicMixer, 200);
        Assert.InRange(ducked[^1].Left, 3490, 3510);
        Assert.Equal(0.35, musicMixer.GetBusGain(AudioBus.Music), precision: 4);

        musicMixer.SetPaused(false);
        var restored = AudioTestData.Render(musicMixer, 200);
        Assert.InRange(restored[^1].Left, 9990, 10010);

        var combatMixer = new AudioMixer(outputSampleRate: 1000, clockMs: () => 0);
        combatMixer.SetSettings(FullSettings());
        var hit = AudioTestData.ConstantClip("hit", 10000, frames: 1000);
        Assert.True(combatMixer.PlayOneShot(hit, AudioBus.CombatSfx, 1f, 1, 0));
        Assert.NotEqual(0, AudioTestData.Render(combatMixer, 1)[0].Left);
        combatMixer.SetPaused(true);
        Assert.False(combatMixer.PlayOneShot(hit, AudioBus.CombatSfx, 1f, 1, 0));
        var faded = AudioTestData.Render(combatMixer, 200);
        Assert.Equal(0, combatMixer.ActiveVoiceCount);
        Assert.All(faded, sample => Assert.Equal(0, sample.Left));

        var uiMixer = new AudioMixer(outputSampleRate: 1000, clockMs: () => 0);
        uiMixer.SetSettings(FullSettings());
        uiMixer.SetPaused(true);
        Assert.True(uiMixer.PlayOneShot(AudioTestData.ConstantClip("ui", 10000), AudioBus.UiSfx, 1f, 1, 0));
        Assert.InRange(AudioTestData.Render(uiMixer, 1)[0].Left, 9990, 10010);
    }

    [Fact]
    public void CooldownAndPerClipPolyphonyPreventDuplicateSounds()
    {
        long now = 0;
        var mixer = new AudioMixer(outputSampleRate: 1000, clockMs: () => now);
        mixer.SetSettings(FullSettings());
        var clip = AudioTestData.ConstantClip("click", 5000, frames: 1000);

        Assert.True(mixer.PlayOneShot(clip, AudioBus.UiSfx, 1f, maxVoices: 2, minIntervalMs: 50));
        Assert.False(mixer.PlayOneShot(clip, AudioBus.UiSfx, 1f, maxVoices: 2, minIntervalMs: 50));
        now = 50;
        Assert.True(mixer.PlayOneShot(clip, AudioBus.UiSfx, 1f, maxVoices: 2, minIntervalMs: 50));
        now = 100;
        Assert.False(mixer.PlayOneShot(clip, AudioBus.UiSfx, 1f, maxVoices: 2, minIntervalMs: 0));
        Assert.Equal(2, mixer.ActiveVoiceCount);
        Assert.Equal(2, mixer.StartedOneShotCount);
        Assert.Equal(2, mixer.RejectedOneShotCount);

        AudioTestData.Render(mixer, 1000);
        now = 200;
        Assert.True(mixer.PlayOneShot(clip, AudioBus.UiSfx, 1f, maxVoices: 2, minIntervalMs: 50));
    }

    [Fact]
    public void GlobalVoiceLimitPreventsUncontrolledOverlapAndOutputIsClamped()
    {
        var mixer = new AudioMixer(outputSampleRate: 1000, clockMs: () => 0);
        mixer.SetSettings(FullSettings());
        int accepted = 0;
        for (int i = 0; i < AudioMixer.MaxVoices + 5; i++)
        {
            var clip = AudioTestData.ConstantClip($"clip-{i}", 32767, frames: 100);
            if (mixer.PlayOneShot(clip, AudioBus.UiSfx, gain: 2f, maxVoices: 1, minIntervalMs: 0))
                accepted++;
        }

        Assert.Equal(AudioMixer.MaxVoices, accepted);
        Assert.Equal(AudioMixer.MaxVoices, mixer.ActiveVoiceCount);
        var rendered = AudioTestData.Render(mixer, 5);
        Assert.All(rendered, sample =>
        {
            Assert.InRange(sample.Left, short.MinValue, short.MaxValue);
            Assert.InRange(sample.Right, short.MinValue, short.MaxValue);
        });
        Assert.Equal(short.MaxValue, rendered[0].Left);
    }

    [Fact]
    public void WavDecoderReadsPcmAndSkipsUnknownChunks()
    {
        short[] samples = [0, 100, -100, 32767, -32768, 42];
        byte[] bytes = AudioTestWav.CreatePcm16(samples, 44100, channels: 2, extraChunkId: "LIST", extraChunkData: [1, 2, 3]);
        var clip = WavPcmDecoder.Decode(new MemoryStream(bytes), "test");
        Assert.Equal(44100, clip.SampleRate);
        Assert.Equal(2, clip.Channels);
        Assert.Equal(samples, clip.Samples);
        Assert.Equal(3, clip.FrameCount);
    }

    [Fact]
    public void WavDecoderRejectsInvalidFiles()
    {
        Assert.Throws<InvalidDataException>(() =>
            WavPcmDecoder.Decode(new MemoryStream("not a wave"u8.ToArray()), "bad"));

        byte[] valid = AudioTestWav.CreatePcm16([1, 2, 3], 44100, 1);
        Assert.Throws<InvalidDataException>(() =>
            WavPcmDecoder.Decode(new MemoryStream(valid.AsSpan(0, 20).ToArray()), "truncated"));

        byte[] eightBit = valid.ToArray();
        // fmt chunk bits per sample located at offset 12 + 8 + 14.
        BitConverter.TryWriteBytes(eightBit.AsSpan(12 + 8 + 14, 2), (ushort)8);
        Assert.Throws<InvalidDataException>(() =>
            WavPcmDecoder.Decode(new MemoryStream(eightBit), "8bit"));
        Assert.Throws<ArgumentNullException>(() => WavPcmDecoder.Decode(null!, "null"));
    }

    [Fact]
    public async Task GameAudioDirectorSwitchesTracksPlaysCuesAndAppliesSettings()
    {
        var provider = new TestAudioAssetProvider();
        provider.AddAllCatalogWaves();
        var output = new FakeAudioOutput();
        using var director = new GameAudioDirector(provider, output);
        await director.WaitForPendingLoadsAsync();
        Assert.True(director.IsAvailable);
        Assert.Equal(1, output.StartCount);
        Assert.NotNull(output.Source);
        Assert.Equal(AudioFormat.Output, output.Format);

        director.Apply(new AudioSettings(80, 60, 70, 90, 50));
        Assert.Equal(0.48, director.Mixer.GetBusGain(AudioBus.Music), precision: 6);

        director.SetMusic(AudioMusicTrack.Menu);
        director.SetAmbience(AudioAmbienceTrack.Menu);
        director.StartPreload();
        await director.WaitForPendingLoadsAsync();
        Assert.Equal(AudioMusicTrack.Menu, director.CurrentMusic);
        Assert.Equal(AudioAmbienceTrack.Menu, director.CurrentAmbience);
        Assert.Equal(2, director.Mixer.ActiveVoiceCount);

        director.SetMusic(AudioMusicTrack.Menu);
        Assert.Equal(2, director.Mixer.ActiveVoiceCount);

        director.SetMusic(AudioMusicTrack.Battle);
        await director.WaitForPendingLoadsAsync();
        Assert.Equal(AudioMusicTrack.Battle, director.CurrentMusic);
        Assert.Equal(3, director.Mixer.ActiveVoiceCount);
        var buffer = new short[44100 * 2];
        output.Source!.Render(buffer);
        Assert.Equal(2, director.Mixer.ActiveVoiceCount);

        director.PlayUi(AudioUiCue.Click);
        Assert.Equal(3, director.Mixer.ActiveVoiceCount);
        director.PlayCombat(AudioCombatCue.MatchStart);
        Assert.Equal(4, director.Mixer.ActiveVoiceCount);

        director.SetPaused(true);
        Assert.True(director.Mixer.IsPaused);
        director.SetPaused(false);
        Assert.False(director.Mixer.IsPaused);

        director.SetMusic(AudioMusicTrack.None);
        director.SetAmbience(AudioAmbienceTrack.None);
        output.Source.Render(buffer);
        output.Source.Render(buffer);
        Assert.Equal(0, director.Mixer.ActiveVoiceCount);
    }

    [Fact]
    public async Task GameAudioDirectorDegradesSafelyWithoutDeviceOrAssets()
    {
        var provider = new TestAudioAssetProvider { ThrowForAll = true };
        var failedOutput = new FakeAudioOutput { StartResult = false };
        using (var director = new GameAudioDirector(provider, failedOutput))
        {
            await director.WaitForPendingLoadsAsync();
            Assert.False(director.IsAvailable);
            director.Apply(AudioSettings.Default);
            director.SetMusic(AudioMusicTrack.Menu);
            director.SetAmbience(AudioAmbienceTrack.Battle);
            director.PlayUi(AudioUiCue.Click);
            director.PlayCombat(AudioCombatCue.HitHeavy);
            director.SetPaused(true);
            director.SetPaused(false);
            await director.WaitForPendingLoadsAsync();
            Assert.Equal(0, director.Mixer.ActiveVoiceCount);
        }
        Assert.Equal(1, failedOutput.DisposeCount);

        var throwingOutput = new FakeAudioOutput { ThrowOnStart = true };
        using (var director = new GameAudioDirector(provider, throwingOutput))
        {
            await director.WaitForPendingLoadsAsync();
            Assert.False(director.IsAvailable);
            director.SetMusic(AudioMusicTrack.Menu);
            director.PlayUi(AudioUiCue.Confirm);
            await director.WaitForPendingLoadsAsync();
        }

        var runningOutput = new FakeAudioOutput();
        var corruptProvider = new TestAudioAssetProvider();
        corruptProvider.AddRaw("Music/menu_theme.wav", "corrupt"u8.ToArray());
        corruptProvider.AddRaw("Ui/ui_click.wav", []);
        using (var director = new GameAudioDirector(corruptProvider, runningOutput))
        {
            await director.WaitForPendingLoadsAsync();
            Assert.True(director.IsAvailable);
            director.SetMusic(AudioMusicTrack.Menu);
            director.PlayUi(AudioUiCue.Click);
            await director.WaitForPendingLoadsAsync();
            Assert.Equal(0, director.Mixer.ActiveVoiceCount);
        }
    }

    [Fact]
    public async Task DirectorDisposeIsIdempotentAndCleansUpEvenIfOutputDisposeThrows()
    {
        var provider = new TestAudioAssetProvider();
        provider.AddAllCatalogWaves();
        var output = new FakeAudioOutput();
        var director = new GameAudioDirector(provider, output);
        await director.WaitForPendingLoadsAsync();
        director.SetMusic(AudioMusicTrack.Menu);
        await director.WaitForPendingLoadsAsync();
        Assert.Equal(1, director.Mixer.ActiveVoiceCount);

        output.ThrowOnDispose = true;
        director.Dispose();
        director.Dispose();
        Assert.Equal(1, output.DisposeCount);
        Assert.Equal(0, director.Mixer.ActiveVoiceCount);
        director.SetMusic(AudioMusicTrack.Menu);
        director.PlayUi(AudioUiCue.Click);
        Assert.False(director.IsAvailable);
        Assert.Equal(0, director.Mixer.ActiveVoiceCount);
    }

    [Fact]
    public void OutcomeResolverSelectsStinger()
    {
        var draw = new Kageyomi.Core.MatchOutcome(Kageyomi.Core.MatchOutcomeType.Draw, null, Kageyomi.Core.MatchEndReason.TimeExpired);
        Assert.Equal(AudioCombatCue.MatchDraw, AudioCoordinator.ResolveOutcomeCue(draw, false, null));

        var p1Wins = Kageyomi.Core.MatchOutcome.Knockout(Kageyomi.Core.PlayerId.Player1);
        Assert.Equal(AudioCombatCue.MatchVictory, AudioCoordinator.ResolveOutcomeCue(p1Wins, false, null));
        Assert.Equal(AudioCombatCue.MatchVictory, AudioCoordinator.ResolveOutcomeCue(p1Wins, true, Kageyomi.Core.PlayerId.Player1));
        Assert.Equal(AudioCombatCue.MatchDefeat, AudioCoordinator.ResolveOutcomeCue(p1Wins, true, Kageyomi.Core.PlayerId.Player2));
    }

    [Fact]
    public void CommittedCc0AudioAssetsExistAreValidWavAndDocumented()
    {
        string root = FindRepoRoot();
        string audioRoot = Path.Combine(root, "src", "Kageyomi.App", "Assets", "Audio");
        string notice = File.ReadAllText(Path.Combine(audioRoot, "NOTICE.md"));
        string gitignore = File.ReadAllText(Path.Combine(root, ".gitignore"));
        Assert.True(File.Exists(Path.Combine(audioRoot, "CC0-1.0.txt")));
        Assert.True(File.Exists(Path.Combine(root, "tools", "audio", "audio-assets.manifest.json")));
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(root, "tools"), "*.py", SearchOption.AllDirectories));
        Assert.True(File.Exists(Path.Combine(root, "tools", "Kageyomi.AudioTool", "Kageyomi.AudioTool.csproj")));
        Assert.True(File.Exists(Path.Combine(root, "tools", "audio", "restricted-audio.manifest.json")));

        var paths = AudioCatalog.AllRelativePaths.ToArray();
        Assert.NotEmpty(paths);
        Assert.DoesNotContain("Ui/ui_adjust.wav", paths);
        Assert.Contains("Music/menu_theme.wav", paths);
        Assert.Contains("Music/battle_theme.wav", paths);
        Assert.Contains("Ambience/menu_garden.wav", paths);
        Assert.Contains("Ambience/battle_waterfall.wav", paths);

        string committedManifestPath = Path.Combine(root, "tools", "audio", "audio-assets.manifest.json");
        string restrictedManifestPath = Path.Combine(root, "tools", "audio", "restricted-audio.manifest.json");
        using var committedManifest = JsonDocument.Parse(File.ReadAllText(committedManifestPath));
        using var restrictedManifest = JsonDocument.Parse(File.ReadAllText(restrictedManifestPath));
        var committedAssets = committedManifest.RootElement.GetProperty("assets").EnumerateArray().ToArray();
        var restrictedAssets = restrictedManifest.RootElement.GetProperty("assets").EnumerateArray().ToArray();
        var assets = committedAssets.Concat(restrictedAssets).ToArray();
        Assert.Equal(paths.Length, assets.Length);
        Assert.Equal(paths.Length, assets.Select(asset => asset.GetProperty("output").GetString()).Distinct().Count());
        Assert.Equal(3, restrictedAssets.Length);

        foreach (var asset in committedAssets)
        {
            Assert.Equal("CC0 1.0 Universal", asset.GetProperty("source").GetProperty("license").GetString());
            ValidateManifestAsset(audioRoot, notice, paths, asset);
        }

        foreach (var asset in restrictedAssets)
        {
            string output = asset.GetProperty("output").GetString()!;
            Assert.Contains(output, paths);
            Assert.Contains(output, notice);
            Assert.Equal("local-build-only", asset.GetProperty("distribution").GetString());
            Assert.NotEqual("CC0 1.0 Universal", asset.GetProperty("source").GetProperty("license").GetString());
            Assert.False(string.IsNullOrWhiteSpace(asset.GetProperty("source").GetProperty("credit").GetString()));
            Assert.False(string.IsNullOrWhiteSpace(asset.GetProperty("source").GetProperty("termsNote").GetString()));
            Assert.False(string.IsNullOrWhiteSpace(asset.GetProperty("source").GetProperty("author").GetString()));
            Assert.False(string.IsNullOrWhiteSpace(asset.GetProperty("source").GetProperty("pageUrl").GetString()));
            Assert.Contains($"src/Kageyomi.App/Assets/Audio/{output}", gitignore);
        }
    }

    [Fact]
    public void RestrictedAudioAssetsMatchManifestWhenRequiredOrPresent()
    {
        string root = FindRepoRoot();
        string audioRoot = Path.Combine(root, "src", "Kageyomi.App", "Assets", "Audio");
        string notice = File.ReadAllText(Path.Combine(audioRoot, "NOTICE.md"));
        var paths = AudioCatalog.AllRelativePaths.ToArray();
        string restrictedManifestPath = Path.Combine(root, "tools", "audio", "restricted-audio.manifest.json");
        using var restrictedManifest = JsonDocument.Parse(File.ReadAllText(restrictedManifestPath));
        var restrictedAssets = restrictedManifest.RootElement.GetProperty("assets").EnumerateArray().ToArray();

        string? requireEnv = Environment.GetEnvironmentVariable("KAGEYOMI_REQUIRE_RESTRICTED_AUDIO");
        bool requireAll = string.Equals(requireEnv, "1", StringComparison.OrdinalIgnoreCase) ||
                          string.Equals(requireEnv, "true", StringComparison.OrdinalIgnoreCase);

        bool validated = ValidateRestrictedAudioAssets(audioRoot, notice, paths, restrictedAssets, requireAll);
        if (!validated)
            _output.WriteLine("Non-strict mode: all 3 restricted audio assets are absent; skipping file checks.");
    }

    [Fact]
    public void RestrictedAssetValidationRejectsPartialCorruptedOrMissingWhenStrict()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"kageyomi-audio-validation-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        try
        {
            string notice = "Music/menu_theme.wav Music/battle_theme.wav Stingers/match_victory.wav";
            var paths = new[] { "Music/menu_theme.wav", "Music/battle_theme.wav", "Stingers/match_victory.wav" };
            string restrictedManifestPath = Path.Combine(FindRepoRoot(), "tools", "audio", "restricted-audio.manifest.json");
            using var restrictedManifest = JsonDocument.Parse(File.ReadAllText(restrictedManifestPath));
            var restrictedAssets = restrictedManifest.RootElement.GetProperty("assets").EnumerateArray().ToArray();

            // (a) All missing + non-strict passes
            Assert.False(ValidateRestrictedAudioAssets(tempRoot, notice, paths, restrictedAssets, requireAll: false));

            // (b) All missing + strict fails
            Assert.ThrowsAny<Exception>(() =>
                ValidateRestrictedAudioAssets(tempRoot, notice, paths, restrictedAssets, requireAll: true));

            // (c) Partial set (1 of 3) + non-strict fails
            string menuPath = Path.Combine(tempRoot, "Music", "menu_theme.wav");
            Directory.CreateDirectory(Path.GetDirectoryName(menuPath)!);
            File.WriteAllBytes(menuPath, [1, 2, 3, 4]);
            Assert.ThrowsAny<Exception>(() =>
                ValidateRestrictedAudioAssets(tempRoot, notice, paths, restrictedAssets, requireAll: false));

            // (d) Corrupted/wrong-hash file even when all 3 paths exist + non-strict fails
            string battlePath = Path.Combine(tempRoot, "Music", "battle_theme.wav");
            string victoryPath = Path.Combine(tempRoot, "Stingers", "match_victory.wav");
            Directory.CreateDirectory(Path.GetDirectoryName(victoryPath)!);
            File.WriteAllBytes(battlePath, [1, 2, 3, 4]);
            File.WriteAllBytes(victoryPath, [1, 2, 3, 4]);
            Assert.ThrowsAny<Exception>(() =>
                ValidateRestrictedAudioAssets(tempRoot, notice, paths, restrictedAssets, requireAll: false));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public async System.Threading.Tasks.Task MissingRestrictedAudioAssetsDegradeSafelyWhileCc0AssetsKeepPlaying()
    {
        var restrictedPaths = new HashSet<string>(StringComparer.Ordinal)
        {
            "Music/menu_theme.wav",
            "Music/battle_theme.wav",
            "Stingers/match_victory.wav"
        };
        var provider = new TestAudioAssetProvider();
        foreach (var path in AudioCatalog.AllRelativePaths)
        {
            if (!restrictedPaths.Contains(path))
                provider.AddConstantWave(path, 1200, frames: 441, sampleRate: path.StartsWith("Ambience/", StringComparison.Ordinal) ? 22050 : 44100);
        }

        var output = new FakeAudioOutput();
        using var director = new GameAudioDirector(provider, output);
        director.Apply(FullSettings());

        director.SetMusic(AudioMusicTrack.Menu);
        director.SetMusic(AudioMusicTrack.Battle);
        director.PlayCombat(AudioCombatCue.MatchVictory);
        await director.WaitForPendingLoadsAsync();
        Assert.Equal(0, director.Mixer.ActiveVoiceCount);

        director.SetAmbience(AudioAmbienceTrack.Menu);
        director.PlayUi(AudioUiCue.Click);
        director.PlayCombat(AudioCombatCue.HitLight);
        await director.WaitForPendingLoadsAsync();
        Assert.Equal(3, director.Mixer.ActiveVoiceCount);
    }

    [Fact]
    public async System.Threading.Tasks.Task CorruptedRestrictedAudioAssetIsRejectedWithoutCrashing()
    {
        var provider = new TestAudioAssetProvider();
        provider.AddRaw("Music/battle_theme.wav", "not-a-wav"u8.ToArray());
        provider.AddRaw("Stingers/match_victory.wav", [0x01, 0x02, 0x03]);
        var output = new FakeAudioOutput();
        using var director = new GameAudioDirector(provider, output);
        director.Apply(FullSettings());

        director.SetMusic(AudioMusicTrack.Battle);
        director.PlayCombat(AudioCombatCue.MatchVictory);
        await director.WaitForPendingLoadsAsync();
        Assert.Equal(0, director.Mixer.ActiveVoiceCount);
    }

    private static bool ValidateRestrictedAudioAssets(
        string audioRoot,
        string notice,
        string[] catalogPaths,
        JsonElement[] restrictedAssets,
        bool requireAll)
    {
        int presentCount = restrictedAssets.Count(asset =>
        {
            string output = asset.GetProperty("output").GetString()!;
            return File.Exists(Path.Combine(audioRoot, output.Replace('/', Path.DirectorySeparatorChar)));
        });

        if (presentCount == 0 && !requireAll)
            return false;

        if (presentCount != restrictedAssets.Length)
        {
            throw new InvalidOperationException(
                requireAll
                    ? $"Expected all {restrictedAssets.Length} restricted audio assets, found {presentCount}."
                    : $"Incomplete restricted audio set: found {presentCount} of {restrictedAssets.Length} files.");
        }

        foreach (var asset in restrictedAssets)
            ValidateManifestAsset(audioRoot, notice, catalogPaths, asset);

        return true;
    }

    private static void ValidateManifestAsset(
        string audioRoot,
        string notice,
        string[] catalogPaths,
        JsonElement asset)
    {
        string output = asset.GetProperty("output").GetString()!;
        Assert.Contains(output, catalogPaths);
        Assert.Contains(output, notice);
        Assert.False(string.IsNullOrWhiteSpace(asset.GetProperty("source").GetProperty("author").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(asset.GetProperty("source").GetProperty("pageUrl").GetString()));

        string file = Path.Combine(audioRoot, output.Replace('/', Path.DirectorySeparatorChar));
        Assert.True(File.Exists(file), $"Missing audio asset: {output}");
        using (var stream = File.OpenRead(file))
        {
            var clip = WavPcmDecoder.Decode(stream, output);
            int expectedRate = output.StartsWith("Music/", StringComparison.Ordinal) ||
                               output.StartsWith("Ambience/", StringComparison.Ordinal)
                ? 22050
                : 44100;
            Assert.Equal(expectedRate, clip.SampleRate);
            Assert.InRange(clip.Channels, 1, 2);
            double duration = clip.FrameCount / (double)clip.SampleRate;
            Assert.True(duration >= 0.02, $"{output} is too short");
            if (output.StartsWith("Music/", StringComparison.Ordinal))
                Assert.True(duration >= 30.0, $"{output} should be a full music loop");
            if (output.StartsWith("Ambience/", StringComparison.Ordinal))
                Assert.True(duration >= 15.0, $"{output} should be an ambience loop");
            Assert.Contains(clip.Samples, sample => sample != 0);
        }

        var runtime = asset.GetProperty("runtime");
        Assert.Equal(runtime.GetProperty("bytes").GetInt64(), new FileInfo(file).Length);
        string expectedHash = runtime.GetProperty("sha256").GetString()!;
        string actualHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(file))).ToLowerInvariant();
        Assert.Equal(expectedHash, actualHash);
    }

    [Fact]
    public void UiCueResolverClassifiesButtonsAndDefaultsToClick()
    {
        Assert.Equal(AudioUiCue.Back, UiAudioCueResolver.Resolve("BackFromSettings"));
        Assert.Equal(AudioUiCue.Back, UiAudioCueResolver.Resolve("BackFromSetup"));
        Assert.Equal(AudioUiCue.Back, UiAudioCueResolver.Resolve("BackButton"));
        Assert.Equal(AudioUiCue.Back, UiAudioCueResolver.Resolve("CancelNavigation"));
        Assert.Equal(AudioUiCue.Confirm, UiAudioCueResolver.Resolve("AcceptNavigation"));
        Assert.Equal(AudioUiCue.Confirm, UiAudioCueResolver.Resolve("StartMatchButton"));
        Assert.Equal(AudioUiCue.Confirm, UiAudioCueResolver.Resolve("ConfirmDecision"));
        Assert.Equal(AudioUiCue.Adjust, UiAudioCueResolver.Resolve("PrevArrow"));
        Assert.Equal(AudioUiCue.Click, UiAudioCueResolver.Resolve("LocalMatch"));
        Assert.Equal(AudioUiCue.Click, UiAudioCueResolver.Resolve(null));
    }

    [Fact]
    public void WaveOutBackendPlaysContinuouslyOrDegradesSafelyOnWindows()
    {
        if (!OperatingSystem.IsWindows())
        {
            _output.WriteLine("Non-Windows platform: real waveOut device unavailable, safe degradation path only.");
            return;
        }

        using var output = new WaveOutAudioOutput();
        var source = new ZeroAudioSource();
        bool started = output.TryStart(source, AudioFormat.Output);
        if (started)
        {
            _output.WriteLine("Real Windows waveOut device: playback verified.");
            Assert.True(
                SpinWait.SpinUntil(() => source.CallCount > 3, TimeSpan.FromSeconds(2)),
                $"Expected continuous rendering beyond initial buffers, got {source.CallCount}.");
            Assert.True(output.IsRunning);
        }
        else
        {
            _output.WriteLine("Real Windows waveOut device unavailable: safe degradation verified (TryStart=false).");
            Assert.False(output.IsRunning);
        }
        output.Dispose();
        Assert.False(output.IsRunning);
    }

    [Fact]
    public void ImmediateWaveOutStartDisposeOnWindowsDoesNotCrash()
    {
        if (!OperatingSystem.IsWindows())
        {
            _output.WriteLine("Non-Windows platform: real waveOut lifecycle test skipped.");
            return;
        }

        int startedCount = 0;
        int degradedCount = 0;
        for (int i = 0; i < 5; i++)
        {
            var output = new WaveOutAudioOutput();
            bool started = output.TryStart(new ZeroAudioSource(), AudioFormat.Output);
            if (started)
                startedCount++;
            else
                degradedCount++;
            output.Dispose();
            Assert.False(output.IsRunning);
        }
        _output.WriteLine(startedCount > 0
            ? $"Real waveOut lifecycle verified on device ({startedCount}/5 started)."
            : $"Real waveOut device unavailable; safe degradation verified ({degradedCount}/5 returned false).");
    }

    private sealed class ZeroAudioSource : IAudioSampleSource
    {
        private int _calls;
        public int CallCount => Volatile.Read(ref _calls);

        public void Render(Span<short> destination)
        {
            destination.Clear();
            Interlocked.Increment(ref _calls);
        }
    }

    private static string FindRepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "KAGEYOMI.slnx")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new DirectoryNotFoundException("Repository root not found.");
    }
}
