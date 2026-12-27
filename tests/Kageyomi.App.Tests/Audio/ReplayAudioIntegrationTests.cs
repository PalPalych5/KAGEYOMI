using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Kageyomi.App.Audio;
using Kageyomi.App.Models;
using Kageyomi.App.Models.Replay;
using Kageyomi.App.ViewModels;
using Kageyomi.Core;
using Xunit;

namespace Kageyomi.App.Tests;

public sealed class ReplayAudioIntegrationTests
{
    private static readonly TimeSpan Tick =
        TimeSpan.FromTicks((TimeSpan.TicksPerSecond + SimulationConstants.FramesPerSecond - 1) /
                           SimulationConstants.FramesPerSecond);

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task ReplayForwardsEveryAdvancedFrameInOrderAtEverySpeed(int speedIndex)
    {
        var record = await ReplayTestMatch.RecordContactAsync(120);
        var expected = ExpectedCues(record);
        Assert.Contains(AudioCombatCue.AttackLight, expected);
        Assert.Contains(AudioCombatCue.HitLight, expected);

        var audio = new RecordingGameAudio();
        var replay = new ReplayViewModel(record, "Blue", "Red");
        using var adapter = new ReplayAudioAdapter(audio, replay);
        Assert.Empty(audio.CombatCues);

        replay.SpeedIndex = speedIndex;
        replay.TogglePlayback();
        int guard = 0;
        while (replay.IsPlaying && guard++ < replay.FrameCount * 3 + 20)
            replay.Advance(Tick);

        Assert.False(replay.IsPlaying);
        Assert.Equal(expected, audio.CombatCues);
    }

    [Fact]
    public async Task ReplaySpeedChangeMidPlaybackDoesNotDropOrDuplicateFrames()
    {
        var record = await ReplayTestMatch.RecordContactAsync(120);
        var expected = ExpectedCues(record);
        var audio = new RecordingGameAudio();
        var replay = new ReplayViewModel(record, "Blue", "Red");
        using var adapter = new ReplayAudioAdapter(audio, replay);

        replay.SpeedIndex = 2;
        replay.TogglePlayback();
        replay.Advance(Tick);
        replay.SpeedIndex = 0;
        replay.Advance(Tick);
        replay.SpeedIndex = 2;
        int guard = 0;
        while (replay.IsPlaying && guard++ < replay.FrameCount * 3 + 20)
            replay.Advance(Tick);

        Assert.False(replay.IsPlaying);
        Assert.Equal(expected, audio.CombatCues);
    }

    [Fact]
    public async Task ReplayPauseSeekRestartAndRewatchPreserveSemantics()
    {
        var record = await ReplayTestMatch.RecordContactAsync(120);
        var expected = ExpectedCues(record);
        int hitPosition = FindHitPosition(record);

        var audio = new RecordingGameAudio();
        var replay = new ReplayViewModel(record, "Blue", "Red");
        using var adapter = new ReplayAudioAdapter(audio, replay);

        replay.TogglePlayback();
        int guard = 0;
        while (replay.IsPlaying && (int)replay.SeekPosition < hitPosition &&
               guard++ < replay.FrameCount * 2 + 10)
        {
            replay.Advance(Tick);
        }
        Assert.Contains(AudioCombatCue.HitLight, audio.CombatCues);
        int afterHit = audio.CombatCues.Count;

        replay.TogglePlayback();
        Assert.False(replay.IsPlaying);
        replay.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal(afterHit, audio.CombatCues.Count);

        // Перемотка на кадр попадания: без проигрывания пропущенного ряда и без
        // повторного ложного звука уже активной атаки.
        replay.SeekPosition = hitPosition;
        Assert.Equal(afterHit, audio.CombatCues.Count);
        var expectedTail = ExpectedCues(record, hitPosition);
        replay.TogglePlayback();
        guard = 0;
        while (replay.IsPlaying && guard++ < replay.FrameCount * 2 + 10)
            replay.Advance(Tick);
        Assert.Equal(expectedTail, audio.CombatCues.Skip(afterHit).ToList());
        int afterSeekTail = audio.CombatCues.Count;

        // Перезапуск и повторный просмотр: событие снова звучит после явного Restart.
        replay.Restart();
        Assert.Equal(afterSeekTail, audio.CombatCues.Count);
        replay.TogglePlayback();
        guard = 0;
        while (replay.IsPlaying && guard++ < replay.FrameCount * 2 + 10)
            replay.Advance(Tick);
        Assert.Equal(expected, audio.CombatCues.Skip(afterSeekTail).ToList());
    }

    [Fact]
    public async Task ReplaySeekForwardDoesNotPlayBacklog()
    {
        var record = await ReplayTestMatch.RecordContactAsync(120);
        int hitPosition = FindHitPosition(record);
        var audio = new RecordingGameAudio();
        var replay = new ReplayViewModel(record, "Blue", "Red");
        using var adapter = new ReplayAudioAdapter(audio, replay);

        replay.SeekPosition = hitPosition;
        Assert.Empty(audio.CombatCues);

        replay.SeekPosition = hitPosition - 1;
        Assert.Empty(audio.CombatCues);

        replay.SeekPosition = 0;
        Assert.Empty(audio.CombatCues);

        // Пошаговое перемещение по кадрам (шкала с шагом 1) не воспроизводит backlog.
        int last = (int)replay.LastPosition;
        for (int position = 1; position <= last; position++)
        {
            replay.SeekPosition = position;
            Assert.Empty(audio.CombatCues);
        }

        replay.SeekPosition = hitPosition;
        replay.TogglePlayback();
        int guard = 0;
        while (replay.IsPlaying && guard++ < replay.FrameCount * 2 + 10)
            replay.Advance(Tick);
        Assert.Equal(ExpectedCues(record, hitPosition), audio.CombatCues);
    }

    [Fact]
    public async Task ReplaySequentialRecordsDoNotLeakSubscriptionsOrState()
    {
        var firstRecord = await ReplayTestMatch.RecordContactAsync(120);
        var secondRecord = await ReplayTestMatch.RecordContactAsync(120, defenderAction: "high_block");
        var expectedFirst = ExpectedCues(firstRecord);
        var expectedSecond = ExpectedCues(secondRecord);

        var audio = new RecordingGameAudio();
        var firstReplay = new ReplayViewModel(firstRecord, "Blue", "Red");
        using (var firstAdapter = new ReplayAudioAdapter(audio, firstReplay))
        {
            PlayToEnd(firstReplay);
        }
        Assert.Equal(expectedFirst, audio.CombatCues);

        // После Dispose адаптер отписан: действия со старым ReplayViewModel не звучат.
        int afterFirst = audio.CombatCues.Count;
        firstReplay.SeekPosition = 0;
        firstReplay.TogglePlayback();
        firstReplay.Advance(TimeSpan.FromSeconds(10));
        Assert.Equal(afterFirst, audio.CombatCues.Count);

        var secondReplay = new ReplayViewModel(secondRecord, "Blue", "Red");
        using (var secondAdapter = new ReplayAudioAdapter(audio, secondReplay))
        {
            PlayToEnd(secondReplay);
        }
        Assert.Equal(expectedSecond, audio.CombatCues.Skip(afterFirst).ToList());
        Assert.Contains(AudioCombatCue.AttackLight, audio.CombatCues.Skip(afterFirst));
    }

    [Fact]
    public async Task ReplayExitDuringAsyncLoadDropsStaleCueAndReleasesSubscription()
    {
        var record = await ReplayTestMatch.RecordContactAsync(120);
        int hitPosition = FindHitPosition(record);
        var provider = new TestAudioAssetProvider();
        provider.AddAllCatalogWaves();
        using var entered = new ManualResetEventSlim(false);
        using var release = new ManualResetEventSlim(false);
        provider.BeforeOpen = path =>
        {
            if (path != "Combat/hit_light.wav")
                return;
            entered.Set();
            release.Wait(TimeSpan.FromSeconds(5));
        };

        var output = new FakeAudioOutput();
        var director = new GameAudioDirector(provider, output);
        var replay = new ReplayViewModel(record, "Blue", "Red");
        ReplayAudioAdapter? adapter = null;
        try
        {
            await director.WaitForPendingLoadsAsync();
            director.UpdatePlaybackContext(new AudioPlaybackContext(
                NavigationGeneration: 1,
                MatchGeneration: 1,
                IsBattleScreen: false,
                AudioMatchPhase.Finished,
                IsReplay: true,
                ReplayGeneration: 1));

            adapter = new ReplayAudioAdapter(director, replay);
            replay.SeekPosition = hitPosition - 1;
            replay.TogglePlayback();
            int guard = 0;
            while (replay.IsPlaying && (int)replay.SeekPosition < hitPosition &&
                   guard++ < replay.FrameCount * 2 + 10)
            {
                replay.Advance(Tick);
            }

            Assert.True(entered.Wait(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));
            long baseline = director.Mixer.StartedOneShotCount;

            adapter.Dispose();
            adapter = null;
            director.UpdatePlaybackContext(new AudioPlaybackContext(
                NavigationGeneration: 2,
                MatchGeneration: 1,
                IsBattleScreen: false,
                AudioMatchPhase.Finished,
                IsReplay: false,
                ReplayGeneration: 2));

            release.Set();
            await director.WaitForPendingLoadsAsync();
            Assert.Equal(baseline, director.Mixer.StartedOneShotCount);

            // Старый экземпляр повтора после выхода не должен порождать новые звуки.
            AdvanceOldReplay(replay);
            await director.WaitForPendingLoadsAsync();
            Assert.Equal(baseline, director.Mixer.StartedOneShotCount);
            Assert.Equal(1, provider.OpenCount("Combat/hit_light.wav"));
        }
        finally
        {
            release.Set();
            adapter?.Dispose();
            await director.WaitForPendingLoadsAsync();
            director.Dispose();
        }

        static void AdvanceOldReplay(ReplayViewModel replay)
        {
            replay.SeekPosition = 0;
            replay.TogglePlayback();
            replay.Advance(TimeSpan.FromSeconds(10));
        }
    }

    [Fact]
    public async Task MainViewModelReplayUsesBattleMusicAndPreservesVolumeSettings()
    {
        string directory = Path.Combine(Path.GetTempPath(), $"kageyomi-replay-audio-{Guid.NewGuid():N}");
        string settingsPath = Path.Combine(directory, "settings.json");
        UiTestThread.Run(async () =>
        {
            var provider = new TestAudioAssetProvider();
            provider.AddAllCatalogWaves();
            var output = new FakeAudioOutput();
            var director = new GameAudioDirector(provider, output);
            var model = new MainViewModel(settingsPath);
            try
            {
                model.AttachGameAudio(director);
                await director.WaitForPendingLoadsAsync();
                model.Settings.MusicVolume = 33;
                model.Settings.AmbienceVolume = 44;
                model.FlushPendingSettingsSave();
                var settings = model.Settings.AudioSettings;
                Assert.Equal(settings.EffectiveMusicGain, director.Mixer.GetBusGain(AudioBus.Music), 6);

                await FinishLocalWaitMatchAsync(model);
                Assert.True(model.TryShowFinishedMatchResults());
                Assert.True(model.TryOpenReplay());
                Assert.Equal(AppScreen.Replay, model.CurrentScreen);
                await director.WaitForPendingLoadsAsync();

                Assert.Equal(AudioMusicTrack.Battle, director.CurrentMusic);
                Assert.Equal(AudioAmbienceTrack.Battle, director.CurrentAmbience);
                Assert.Equal(settings.EffectiveMusicGain, director.Mixer.GetBusGain(AudioBus.Music), 6);
                Assert.Equal(settings.EffectiveAmbienceGain, director.Mixer.GetBusGain(AudioBus.Ambience), 6);
                Assert.Equal(settings, model.Settings.AudioSettings);

                Assert.True(model.CloseReplay());
                Assert.Equal(AppScreen.Results, model.CurrentScreen);
                await director.WaitForPendingLoadsAsync();
                Assert.Equal(AudioMusicTrack.Menu, director.CurrentMusic);
                Assert.Equal(AudioAmbienceTrack.Menu, director.CurrentAmbience);
                Assert.Equal(settings.EffectiveMusicGain, director.Mixer.GetBusGain(AudioBus.Music), 6);
                Assert.Equal(settings, model.Settings.AudioSettings);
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
    public void MainViewModelReplayPublishesReplayContextAndReleasesAdapter()
    {
        string directory = Path.Combine(Path.GetTempPath(), $"kageyomi-replay-context-{Guid.NewGuid():N}");
        string settingsPath = Path.Combine(directory, "settings.json");
        UiTestThread.Run(async () =>
        {
            var model = new MainViewModel(settingsPath);
            var audio = new RecordingGameAudio();
            try
            {
                model.AttachGameAudio(audio);
                model.Settings.CombatSfxVolume = 77;
                model.FlushPendingSettingsSave();
                var appliedSettings = audio.AppliedSettings[^1];

                await FinishLocalWaitMatchAsync(model);
                Assert.True(model.TryShowFinishedMatchResults());
                int appliedCount = audio.AppliedSettings.Count;
                Assert.True(model.TryOpenReplay());
                var replay = Assert.IsType<ReplayViewModel>(model.Replay);
                Assert.Equal(AudioMusicTrack.Battle, audio.Music[^1]);
                Assert.Equal(AudioAmbienceTrack.Battle, audio.Ambience[^1]);
                var context = audio.PlaybackContexts[^1];
                Assert.True(context.IsReplay);
                Assert.False(context.IsBattleScreen);
                long replayGeneration = context.ReplayGeneration;

                replay.TogglePlayback();
                Assert.True(audio.PlaybackContexts[^1].ReplayGeneration > replayGeneration);
                long playingGeneration = audio.PlaybackContexts[^1].ReplayGeneration;
                replay.Pause();
                Assert.True(audio.PlaybackContexts[^1].ReplayGeneration > playingGeneration);

                long beforeSeek = audio.PlaybackContexts[^1].ReplayGeneration;
                replay.SeekPosition = Math.Min(1, replay.LastPosition);
                Assert.True(audio.PlaybackContexts[^1].ReplayGeneration > beforeSeek);
                long beforeRestart = audio.PlaybackContexts[^1].ReplayGeneration;
                replay.Restart();
                Assert.True(audio.PlaybackContexts[^1].ReplayGeneration > beforeRestart);

                // Естественное достижение последнего кадра не меняет поколение повтора:
                // звуки последнего кадра не должны отбрасываться как устаревшие.
                replay.TogglePlayback();
                long atNaturalEnd = audio.PlaybackContexts[^1].ReplayGeneration;
                replay.Advance(TimeSpan.FromSeconds(10));
                Assert.False(replay.IsPlaying);
                Assert.False(replay.CanPlay);
                Assert.Equal(atNaturalEnd, audio.PlaybackContexts[^1].ReplayGeneration);

                Assert.True(model.CloseReplay());
                Assert.Null(model.Replay);
                Assert.Equal(AudioMusicTrack.Menu, audio.Music[^1]);
                Assert.Equal(AudioAmbienceTrack.Menu, audio.Ambience[^1]);
                Assert.False(audio.PlaybackContexts[^1].IsReplay);
                Assert.Equal(appliedSettings, audio.AppliedSettings[^1]);
                Assert.Equal(appliedCount, audio.AppliedSettings.Count);

                Assert.True(model.TryOpenReplay());
                Assert.NotSame(replay, model.Replay);
                Assert.True(audio.PlaybackContexts[^1].IsReplay);
                Assert.Equal(AudioMusicTrack.Battle, audio.Music[^1]);
                Assert.True(model.CloseReplay());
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
    public void FastReplayRespectsMixerCooldownAndPolyphony() => UiTestThread.Run(async () =>
    {
        var record = await ReplayTestMatch.RecordContactAsync(120);
        var baseFrame = record.FrameSnapshots[0];
        var frames = new List<FrameSnapshot>
        {
            baseFrame with { Events = Array.Empty<CombatEvent>() }
        };
        for (int i = 1; i <= 200; i++)
        {
            frames.Add(baseFrame with
            {
                FrameIndex = i,
                Events = new[]
                {
                    new CombatEvent
                    {
                        FrameIndex = i,
                        Type = CombatEventType.Hit,
                        ActorId = PlayerId.Player1,
                        TargetId = PlayerId.Player2,
                        ActionId = "quick_strike",
                        DamageDealt = 6
                    }
                }
            });
        }
        var stressRecord = record with { FrameSnapshots = frames };

        var provider = new TestAudioAssetProvider();
        provider.AddAllCatalogWaves();
        var output = new FakeAudioOutput();
        using var director = new GameAudioDirector(provider, output, clockMs: () => 0);
        await director.WaitForPendingLoadsAsync();
        director.UpdatePlaybackContext(new AudioPlaybackContext(
            1, 1, IsBattleScreen: false, AudioMatchPhase.Finished,
            IsReplay: true, ReplayGeneration: 1));

        var replay = new ReplayViewModel(stressRecord, "Blue", "Red")
        {
            SpeedIndex = 2
        };
        using var adapter = new ReplayAudioAdapter(director, replay);
        replay.TogglePlayback();
        replay.Advance(TimeSpan.FromSeconds(10));
        await director.WaitForPendingLoadsAsync();

        Assert.False(replay.IsPlaying);
        Assert.Equal(1, director.Mixer.StartedOneShotCount);
        Assert.True(director.Mixer.ActiveVoiceCount <= AudioMixer.MaxVoices);
    });

    private static void PlayToEnd(ReplayViewModel replay)
    {
        replay.TogglePlayback();
        int guard = 0;
        while (replay.IsPlaying && guard++ < replay.FrameCount * 3 + 20)
            replay.Advance(Tick);
        Assert.False(replay.IsPlaying);
    }

    private static async Task FinishLocalWaitMatchAsync(MainViewModel model)
    {
        model.StartPreparedLocal(timeLimitFrames: 4);
        var battle = Assert.IsType<BattleViewModel>(model.Battle);
        await SubmitWait(battle);
        battle.AcceptHandoff();
        await SubmitWait(battle);
        Assert.True(battle.IsMatchFinished);
    }

    private static async Task SubmitWait(BattleViewModel battle)
    {
        battle.SelectAction(battle.ActionGroups.SelectMany(group => group.Options)
            .Single(option => option.Key == "wait"));
        Assert.True(battle.CanLockIn);
        await battle.LockInAsync();
    }

    private static int FindHitPosition(MatchRecord record)
    {
        for (int i = 1; i < record.FrameSnapshots.Count; i++)
        {
            if (record.FrameSnapshots[i].Events.Any(e => e.Type == CombatEventType.Hit))
                return i;
        }
        throw new InvalidOperationException("Запись не содержит попадания.");
    }

    private static List<AudioCombatCue> ExpectedCues(MatchRecord record, int fromPosition = 0)
    {
        var detector = new BattleActionAudioDetector();
        detector.Synchronize(record.FrameSnapshots[fromPosition]);
        var cues = new List<AudioCombatCue>();
        for (int i = fromPosition + 1; i < record.FrameSnapshots.Count; i++)
        {
            cues.AddRange(CombatAudioMapper.Map(record.FrameSnapshots[i].Events));
            cues.AddRange(detector.Observe(record.FrameSnapshots[i]));
        }
        return cues;
    }
}
