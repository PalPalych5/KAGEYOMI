using System;
using System.Threading.Tasks;
using Kageyomi.App.Audio;
using Kageyomi.App.Models;
using Xunit;

namespace Kageyomi.App.Tests.Audio;

public sealed class AudioContextRetirementTests
{
    private static int FadeFrames =>
        Math.Max(1, AudioCatalog.ContextRetireFadeMs * AudioFormat.OutputSampleRate / 1000);

    private static TestAudioAssetProvider CreateLongCueProvider(short value = 10000)
    {
        var provider = new TestAudioAssetProvider();
        foreach (var path in AudioCatalog.AllRelativePaths)
        {
            if (path.StartsWith("Music/", StringComparison.Ordinal) ||
                path.StartsWith("Ambience/", StringComparison.Ordinal))
            {
                provider.AddConstantWave(path, value, frames: 22050, sampleRate: 22050, channels: 2);
            }
            else
            {
                provider.AddConstantWave(path, value, frames: 44100, sampleRate: 44100, channels: 1);
            }
        }
        return provider;
    }

    private static short[] Render(FakeAudioOutput output, int frames)
    {
        var buffer = new short[frames * 2];
        output.Source!.Render(buffer);
        return buffer;
    }

    private static int Peak(short[] buffer)
    {
        int peak = 0;
        for (int i = 0; i < buffer.Length; i += 2)
        {
            int value = Math.Abs((int)buffer[i]);
            if (value > peak)
                peak = value;
        }
        return peak;
    }

    private static int LastLeft(short[] buffer) => Math.Abs((int)buffer[^2]);

    [Fact]
    public async Task ContextChangeFadesActiveCombatCueSmoothlyAndAllowsImmediateNewCue()
    {
        var provider = CreateLongCueProvider();
        var output = new FakeAudioOutput();
        using var director = new GameAudioDirector(provider, output, clockMs: () => 0);
        await director.WaitForPendingLoadsAsync();

        director.UpdatePlaybackContext(Battle(0, 1, AudioMatchPhase.InProgress));
        director.PlayCombat(AudioCombatCue.HitLight);
        await director.WaitForPendingLoadsAsync();
        Assert.Equal(1, director.Mixer.StartedOneShotCount);
        Assert.Equal(1, director.Mixer.ActiveVoiceCount);

        int full = LastLeft(Render(output, 5));
        Assert.True(full > 0);

        // Новый матч: уже звучащий голос должен плавно уйти, а не остаться активным.
        director.UpdatePlaybackContext(Battle(0, 2, AudioMatchPhase.InProgress));
        var first = Render(output, 1);
        Assert.True(LastLeft(first) > 0, "Fade must not abruptly zero the first frame.");
        Assert.True(LastLeft(first) <= full);

        var half = Render(output, FadeFrames / 2);
        Assert.True(LastLeft(half) > 0, "Voice stopped before reaching the fade midpoint.");
        Assert.True(LastLeft(half) < full, "Voice did not begin fading.");

        var tail = Render(output, FadeFrames + 10);
        Assert.Equal(0, LastLeft(tail));
        Assert.Equal(0, director.Mixer.ActiveVoiceCount);

        // Часы не двигались (0 мс), но новый контекст не должен наследовать cooldown
        // устаревшего голоса и обязан немедленно запустить актуальный эффект.
        director.PlayCombat(AudioCombatCue.HitLight);
        Assert.Equal(2, director.Mixer.StartedOneShotCount);
        Assert.Equal(1, director.Mixer.ActiveVoiceCount);
        Assert.True(LastLeft(Render(output, 5)) > 0);
    }

    [Fact]
    public async Task NaturalFinishRetiresCombatButOutcomeSurvivesResultsUntilNewMatchOrReplay()
    {
        var provider = CreateLongCueProvider();
        var output = new FakeAudioOutput();
        using var director = new GameAudioDirector(provider, output, clockMs: () => 0);
        await director.WaitForPendingLoadsAsync();

        director.UpdatePlaybackContext(Battle(0, 1, AudioMatchPhase.InProgress));
        director.PlayCombat(AudioCombatCue.HitLight);
        await director.WaitForPendingLoadsAsync();
        int hitFull = LastLeft(Render(output, 5));
        Assert.True(hitFull > 0);

        // Естественное завершение матча прекращает боевой эффект прошлой фазы.
        director.UpdatePlaybackContext(Battle(0, 2, AudioMatchPhase.Finished));
        Assert.True(LastLeft(Render(output, 1)) > 0);
        Render(output, FadeFrames + 10);
        Assert.Equal(0, director.Mixer.ActiveVoiceCount);

        director.PlayCombat(AudioCombatCue.MatchVictory);
        await director.WaitForPendingLoadsAsync();
        Assert.Equal(2, director.Mixer.StartedOneShotCount);
        int victoryFull = LastLeft(Render(output, 5));
        Assert.True(victoryFull > 0);
        Assert.Equal(1, director.Mixer.ActiveVoiceCount);

        // Переход на результаты сохраняет сигнал исхода текущего матча.
        director.UpdatePlaybackContext(
            new AudioPlaybackContext(1, 2, IsBattleScreen: false, AudioMatchPhase.Finished));
        var onResults = Render(output, 1000);
        Assert.Equal(victoryFull, LastLeft(onResults));
        Assert.Equal(1, director.Mixer.ActiveVoiceCount);

        // Новый матч обязан плавно прекратить сигнал прошлого исхода.
        director.UpdatePlaybackContext(Battle(1, 3, AudioMatchPhase.InProgress));
        Assert.True(LastLeft(Render(output, 1)) > 0);
        var matchFade = Render(output, FadeFrames / 2);
        Assert.True(LastLeft(matchFade) > 0);
        Assert.True(LastLeft(matchFade) < victoryFull);
        Render(output, FadeFrames + 10);
        Assert.Equal(0, director.Mixer.ActiveVoiceCount);

        director.UpdatePlaybackContext(Battle(1, 4, AudioMatchPhase.Finished));
        director.PlayCombat(AudioCombatCue.MatchDraw);
        await director.WaitForPendingLoadsAsync();
        Assert.Equal(3, director.Mixer.StartedOneShotCount);
        int drawFull = LastLeft(Render(output, 5));
        Assert.True(drawFull > 0);

        // Открытие повтора обязано прекратить живой сигнал исхода.
        director.UpdatePlaybackContext(new AudioPlaybackContext(
            NavigationGeneration: 2,
            MatchGeneration: 4,
            IsBattleScreen: false,
            AudioMatchPhase.Finished,
            IsReplay: true,
            ReplayGeneration: 1));
        Assert.True(LastLeft(Render(output, 1)) > 0);
        var drawFade = Render(output, FadeFrames / 2);
        Assert.True(LastLeft(drawFade) > 0);
        Assert.True(LastLeft(drawFade) < drawFull);
        Render(output, FadeFrames + 10);
        Assert.Equal(0, director.Mixer.ActiveVoiceCount);
    }

    [Fact]
    public async Task ReturningToBattleDuringCrossfadeReusesPlayingClip()
    {
        var provider = CreateLongCueProvider();
        var output = new FakeAudioOutput();
        using var director = new GameAudioDirector(provider, output);
        await director.WaitForPendingLoadsAsync();

        director.SetMusic(AudioMusicTrack.Battle);
        await director.WaitForPendingLoadsAsync();
        Render(output, AudioFormat.OutputSampleRate);
        director.SetMusic(AudioMusicTrack.Menu);
        await director.WaitForPendingLoadsAsync();
        var blend = Render(output, AudioFormat.OutputSampleRate / 10);
        Assert.True(LastLeft(blend) > 0);

        director.SetMusic(AudioMusicTrack.Battle);
        await director.WaitForPendingLoadsAsync();
        var resumed = Render(output, AudioFormat.OutputSampleRate);
        Assert.Equal(1, provider.OpenCount(AudioCatalog.GetMusic(AudioMusicTrack.Battle)!.RelativePath));
        Assert.Equal(1, director.Mixer.ActiveVoiceCount);
        Assert.True(LastLeft(resumed) > 0);
    }

    [Fact]
    public async Task BattleMusicIsReloadedAfterCrossfadeAndDisposalLeavesNoActiveVoices()
    {
        var provider = CreateLongCueProvider();
        var output = new FakeAudioOutput();
        var battlePath = AudioCatalog.GetMusic(AudioMusicTrack.Battle)!.RelativePath;
        using var director = new GameAudioDirector(provider, output);
        await director.WaitForPendingLoadsAsync();

        director.SetMusic(AudioMusicTrack.Battle);
        await director.WaitForPendingLoadsAsync();
        Render(output, AudioFormat.OutputSampleRate);
        Assert.Equal(1, provider.OpenCount(battlePath));

        director.SetMusic(AudioMusicTrack.Menu);
        await director.WaitForPendingLoadsAsync();
        // Завершаем полный кроссфейд, чтобы микшер отпустил голос музыки боя.
        int fadeSamples = AudioCatalog.LoopCrossfadeMs * AudioFormat.OutputSampleRate / 1000 + 64;
        Render(output, fadeSamples);
        Assert.Equal(1, director.Mixer.ActiveVoiceCount);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        director.SetMusic(AudioMusicTrack.Battle);
        await director.WaitForPendingLoadsAsync();
        Render(output, fadeSamples);
        Assert.Equal(1, director.Mixer.ActiveVoiceCount);
        Assert.Equal(2, provider.OpenCount(battlePath));

        director.Dispose();
        Assert.Equal(0, director.Mixer.ActiveVoiceCount);
    }

    [Fact]
    public async Task MusicAmbienceAndUiVoicesSurviveCombatContextRetirement()
    {
        var provider = CreateLongCueProvider();
        var output = new FakeAudioOutput();
        using var director = new GameAudioDirector(provider, output, clockMs: () => 0);
        await director.WaitForPendingLoadsAsync();

        director.SetMusic(AudioMusicTrack.Battle);
        director.SetAmbience(AudioAmbienceTrack.Battle);
        await director.WaitForPendingLoadsAsync();
        Render(output, 34000);
        Assert.Equal(2, director.Mixer.ActiveVoiceCount);
        Assert.True(LastLeft(Render(output, 5)) > 0);

        director.UpdatePlaybackContext(Battle(0, 1, AudioMatchPhase.InProgress));
        director.PlayUi(AudioUiCue.Click);
        director.PlayCombat(AudioCombatCue.HitLight);
        await director.WaitForPendingLoadsAsync();
        Assert.Equal(4, director.Mixer.ActiveVoiceCount);
        Assert.True(LastLeft(Render(output, 5)) > 0);

        director.UpdatePlaybackContext(Battle(0, 2, AudioMatchPhase.InProgress));
        Render(output, FadeFrames + 10);

        // Два цикла и ещё не завершившийся UI-сигнал остались, боевой эффект затух.
        Assert.Equal(3, director.Mixer.ActiveVoiceCount);
        Assert.True(LastLeft(Render(output, 5)) > 0);

        Render(output, 45000);
        Assert.Equal(2, director.Mixer.ActiveVoiceCount);
        Assert.True(LastLeft(Render(output, 5)) > 0);

        director.UpdatePlaybackContext(
            new AudioPlaybackContext(3, 3, IsBattleScreen: false, AudioMatchPhase.None));
        Render(output, 1000);
        Assert.Equal(2, director.Mixer.ActiveVoiceCount);
        Assert.True(LastLeft(Render(output, 5)) > 0);
    }

    [Fact]
    public async Task ReplayContextChangesFadeActiveCueAndResetCooldownPerGeneration()
    {
        var provider = CreateLongCueProvider();
        var output = new FakeAudioOutput();
        using var director = new GameAudioDirector(provider, output, clockMs: () => 0);
        await director.WaitForPendingLoadsAsync();

        static AudioPlaybackContext Replay(long generation, bool isReplay = true, long navigation = 1) =>
            new(
                NavigationGeneration: navigation,
                MatchGeneration: 1,
                IsBattleScreen: false,
                AudioMatchPhase.Finished,
                IsReplay: isReplay,
                ReplayGeneration: generation);

        director.UpdatePlaybackContext(Replay(1));
        director.PlayCombat(AudioCombatCue.HitLight);
        await director.WaitForPendingLoadsAsync();
        int full = LastLeft(Render(output, 5));
        Assert.True(full > 0);
        Assert.Equal(1, director.Mixer.ActiveVoiceCount);

        // Перемотка/пауза/перезапуск повтора меняют поколение и должны затушить голос.
        director.UpdatePlaybackContext(Replay(2));
        Assert.True(LastLeft(Render(output, 1)) > 0);
        var fade = Render(output, FadeFrames / 2);
        Assert.True(LastLeft(fade) > 0);
        Assert.True(LastLeft(fade) < full);
        Render(output, FadeFrames + 10);
        Assert.Equal(0, director.Mixer.ActiveVoiceCount);

        // Немедленное повторное воспроизведение того же эффекта в новом поколении
        // не должно отклоняться общим cooldown при неподвижных часах.
        director.PlayCombat(AudioCombatCue.HitLight);
        Assert.Equal(2, director.Mixer.StartedOneShotCount);
        Assert.Equal(1, director.Mixer.ActiveVoiceCount);
        Assert.True(LastLeft(Render(output, 5)) > 0);

        // Выход из повтора меняет режим и навигацию — активный эффект также затухает.
        director.UpdatePlaybackContext(Replay(2, isReplay: false, navigation: 2));
        Assert.True(LastLeft(Render(output, 1)) > 0);
        Render(output, FadeFrames + 10);
        Assert.Equal(0, director.Mixer.ActiveVoiceCount);

        // В живом матче тот же эффект снова актуален и немедленно запускается.
        director.UpdatePlaybackContext(Battle(2, 1, AudioMatchPhase.InProgress));
        director.PlayCombat(AudioCombatCue.HitLight);
        Assert.Equal(3, director.Mixer.StartedOneShotCount);
        Assert.True(LastLeft(Render(output, 5)) > 0);
    }

    private static AudioPlaybackContext Battle(
        long navigation,
        long match,
        AudioMatchPhase phase) =>
        new(navigation, match, IsBattleScreen: true, phase);
}
