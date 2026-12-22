using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Kageyomi.App.Audio;
using Kageyomi.App.ViewModels;
using Kageyomi.Core;
using Xunit;

namespace Kageyomi.App.Tests;

public sealed class ReplayAudioRetirementTests
{
    private static readonly TimeSpan Tick =
        TimeSpan.FromTicks((TimeSpan.TicksPerSecond + SimulationConstants.FramesPerSecond - 1) /
                           SimulationConstants.FramesPerSecond);

    private static int FadeFrames =>
        Math.Max(1, AudioCatalog.ContextRetireFadeMs * AudioFormat.OutputSampleRate / 1000);

    private static TestAudioAssetProvider CreatePreloadProvider(short value = 10000)
    {
        var provider = new TestAudioAssetProvider();
        foreach (var path in AudioCatalog.PreloadPaths)
        {
            if (path.StartsWith("Music/", StringComparison.Ordinal) ||
                path.StartsWith("Ambience/", StringComparison.Ordinal))
                continue;
            provider.AddConstantWave(path, value, frames: 44100, sampleRate: 44100, channels: 1);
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

    [Fact]
    public void CoordinatorRetiresActiveReplayPcmOnPauseSeekRestartAndExitButKeepsNaturalEnd()
    {
        string directory = Path.Combine(
            Path.GetTempPath(),
            $"kageyomi-replay-retire-{Guid.NewGuid():N}");
        string settingsPath = Path.Combine(directory, "settings.json");
        UiTestThread.Run(async () =>
        {
            var provider = CreatePreloadProvider();
            var output = new FakeAudioOutput();
            using var director = new GameAudioDirector(provider, output, clockMs: () => 0);
            var model = new MainViewModel(settingsPath);
            try
            {
                model.AttachGameAudio(director);
                await director.WaitForPendingLoadsAsync();
                director.StartPreload();
                await director.WaitForPendingLoadsAsync();

                model.StartPreparedLocal(timeLimitFrames: 4);
                var battle = Assert.IsType<BattleViewModel>(model.Battle);
                await FinishQuickStrikeTurnAsync(battle);
                Assert.True(battle.IsMatchFinished);

                Assert.True(model.TryShowFinishedMatchResults());
                Assert.True(director.Mixer.ActiveVoiceCount > 0, "Outcome stinger was not started.");
                Assert.True(model.TryOpenReplay());
                await director.WaitForPendingLoadsAsync();
                var replay = Assert.IsType<ReplayViewModel>(model.Replay);
                Render(output, FadeFrames + 10);
                Assert.Equal(0, director.Mixer.ActiveVoiceCount);

                long baseline = director.Mixer.StartedOneShotCount;
                PlayUntilFirstCue(replay, director, baseline);
                await director.WaitForPendingLoadsAsync();
                Assert.True(director.Mixer.StartedOneShotCount > baseline, "Replay produced no combat cue.");
                Assert.True(director.Mixer.ActiveVoiceCount > 0);
                Assert.True(Peak(Render(output, 5)) > 0);

                // Естественное достижение последнего кадра не должно обрывать звук кадра.
                int guard = 0;
                while (replay.IsPlaying && guard++ < replay.FrameCount * 2 + 20)
                    replay.Advance(Tick);
                Assert.False(replay.IsPlaying);
                Assert.False(replay.CanPlay);
                Render(output, FadeFrames + 60);
                Assert.True(director.Mixer.ActiveVoiceCount > 0, "Natural replay end retired last-frame sound.");
                Assert.True(Peak(Render(output, 5)) > 0);

                // Рестарт обрывает звук последнего кадра прошлого просмотра и позволяет
                // немедленно снова воспроизвести событие (cooldown не наследуется).
                long beforeRestartReplay = director.Mixer.StartedOneShotCount;
                replay.Restart();
                Assert.True(Peak(Render(output, 1)) > 0);
                Render(output, FadeFrames + 10);
                Assert.Equal(0, director.Mixer.ActiveVoiceCount);
                PlayUntilFirstCue(replay, director, beforeRestartReplay);
                await director.WaitForPendingLoadsAsync();
                Assert.Equal(beforeRestartReplay + 1, director.Mixer.StartedOneShotCount);
                Assert.True(Peak(Render(output, 5)) > 0);

                // Пользовательская пауза повтора плавно убирает активный сигнал.
                replay.Pause();
                Assert.True(Peak(Render(output, 1)) > 0);
                Render(output, FadeFrames + 10);
                Assert.Equal(0, director.Mixer.ActiveVoiceCount);

                // Перемотка назад, перемотка вперёд и рестарт во время звука также затухают.
                replay.Restart();
                long beforeSeekReplay = director.Mixer.StartedOneShotCount;
                PlayUntilFirstCue(replay, director, beforeSeekReplay);
                await director.WaitForPendingLoadsAsync();
                Assert.Equal(beforeSeekReplay + 1, director.Mixer.StartedOneShotCount);
                replay.SeekPosition = 0;
                Assert.True(Peak(Render(output, 1)) > 0);
                Render(output, FadeFrames + 10);
                Assert.Equal(0, director.Mixer.ActiveVoiceCount);

                long beforeForwardSeekReplay = director.Mixer.StartedOneShotCount;
                PlayUntilFirstCue(replay, director, beforeForwardSeekReplay);
                await director.WaitForPendingLoadsAsync();
                Assert.Equal(beforeForwardSeekReplay + 1, director.Mixer.StartedOneShotCount);
                replay.SeekPosition = Math.Max(1, replay.LastPosition);
                Assert.True(Peak(Render(output, 1)) > 0);
                Render(output, FadeFrames + 10);
                Assert.Equal(0, director.Mixer.ActiveVoiceCount);

                long beforeExitReplay = director.Mixer.StartedOneShotCount;
                replay.Restart();
                PlayUntilFirstCue(replay, director, beforeExitReplay);
                await director.WaitForPendingLoadsAsync();
                Assert.Equal(beforeExitReplay + 1, director.Mixer.StartedOneShotCount);
                Assert.True(model.CloseReplay());
                Render(output, FadeFrames + 10);
                Assert.Equal(0, director.Mixer.ActiveVoiceCount);
                Assert.False(director.Mixer.IsPaused);
            }
            finally
            {
                model.Dispose();
            }
        });
        try
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public void CoordinatorRetiresOutcomeOnRematchAndActiveStingerOnExitBattle()
    {
        string directory = Path.Combine(
            Path.GetTempPath(),
            $"kageyomi-rematch-retire-{Guid.NewGuid():N}");
        string settingsPath = Path.Combine(directory, "settings.json");
        UiTestThread.Run(async () =>
        {
            var provider = CreatePreloadProvider();
            var output = new FakeAudioOutput();
            using var director = new GameAudioDirector(provider, output, clockMs: () => 0);
            var model = new MainViewModel(settingsPath);
            try
            {
                model.AttachGameAudio(director);
                await director.WaitForPendingLoadsAsync();
                director.StartPreload();
                await director.WaitForPendingLoadsAsync();

                model.StartPreparedLocal(timeLimitFrames: 4);
                var battle = Assert.IsType<BattleViewModel>(model.Battle);
                await FinishQuickStrikeTurnAsync(battle);
                Assert.True(battle.IsMatchFinished);
                Assert.True(model.TryShowFinishedMatchResults());
                Render(output, FadeFrames + 10);
                Assert.Equal(1, director.Mixer.ActiveVoiceCount);

                // Реванш: сигнал прошлого исхода затухает, новый старт матча звучит.
                long beforeRematch = director.Mixer.StartedOneShotCount;
                battle.RestartMatch();
                model.DismissResults();
                await director.WaitForPendingLoadsAsync();
                Assert.True(director.Mixer.StartedOneShotCount > beforeRematch);
                Render(output, FadeFrames + 10);
                Assert.Equal(1, director.Mixer.ActiveVoiceCount);

                // Выход из боя в меню прекращает уже звучащий сигнал старта.
                model.ReturnToMenu();
                Render(output, FadeFrames + 10);
                Assert.Equal(0, director.Mixer.ActiveVoiceCount);
                Assert.Null(model.Battle);
            }
            finally
            {
                model.Dispose();
            }
        });
        try
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public void ReplayEscapePlaysBackCueBeforeCloseWithoutDuplicatingButtonCue()
    {
        string root = FindRepoRoot();
        string code = File.ReadAllText(Path.Combine(
            root,
            "src",
            "Kageyomi.App",
            "Views",
            "MainWindow.axaml.cs"));
        int replayBranch = code.IndexOf(
            "CurrentScreen: AppScreen.Replay",
            StringComparison.Ordinal);
        Assert.True(replayBranch >= 0);
        int playBack = code.IndexOf("PlayUi(AudioUiCue.Back);", replayBranch, StringComparison.Ordinal);
        int close = code.IndexOf("OnReplayClose(this, e);", replayBranch, StringComparison.Ordinal);
        Assert.InRange(playBack, replayBranch, close - 1);

        int closeHandler = code.IndexOf("private void OnReplayClose", StringComparison.Ordinal);
        int nextMember = code.IndexOf("private void SyncContentScreen", closeHandler, StringComparison.Ordinal);
        Assert.True(closeHandler >= 0 && nextMember > closeHandler);
        Assert.DoesNotContain(
            "PlayUi",
            code.Substring(closeHandler, nextMember - closeHandler),
            StringComparison.Ordinal);
        Assert.Equal(AudioUiCue.Back, UiAudioCueResolver.Resolve("BackButton"));
    }

    private static async Task FinishQuickStrikeTurnAsync(BattleViewModel battle)
    {
        battle.SelectAction(battle.ActionGroups.SelectMany(group => group.Options)
            .Single(option => option.Key == "quick-strike"));
        Assert.True(battle.CanLockIn);
        await battle.LockInAsync();
        Assert.True(battle.IsHandoff);
        battle.AcceptHandoff();
        battle.SelectAction(battle.ActionGroups.SelectMany(group => group.Options)
            .Single(option => option.Key == "wait"));
        Assert.True(battle.CanLockIn);
        await battle.LockInAsync();
    }

    private static void PlayUntilFirstCue(
        ReplayViewModel replay,
        GameAudioDirector director,
        long baseline)
    {
        if (!replay.IsPlaying)
            replay.TogglePlayback();
        int guard = 0;
        while (replay.IsPlaying &&
               director.Mixer.StartedOneShotCount == baseline &&
               guard++ < replay.FrameCount * 3 + 20)
        {
            replay.Advance(Tick);
        }
    }

    private static string FindRepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null &&
               !File.Exists(Path.Combine(directory.FullName, "KAGEYOMI.slnx")))
        {
            directory = directory.Parent;
        }
        return directory?.FullName ?? throw new DirectoryNotFoundException("Repository root not found.");
    }
}
