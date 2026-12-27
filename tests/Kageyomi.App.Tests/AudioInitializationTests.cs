using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Kageyomi.App.Audio;
using Kageyomi.App.Models;
using Xunit;

namespace Kageyomi.App.Tests;

public sealed class AudioInitializationTests
{
    [Fact]
    public async Task DirectorInitializationDoesNotBlockCallerAndAppliesQueuedState()
    {
        var provider = new TestAudioAssetProvider();
        provider.AddAllCatalogWaves();
        var output = new BlockingAudioOutput();
        int callerThreadId = Environment.CurrentManagedThreadId;
        var watch = Stopwatch.StartNew();
        var director = new GameAudioDirector(provider, output);
        watch.Stop();

        try
        {
            Assert.True(watch.ElapsedMilliseconds < 200, $"Director constructor blocked for {watch.ElapsedMilliseconds} ms.");
            Assert.True(output.Entered.Wait(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));
            Assert.NotEqual(callerThreadId, output.StartThreadId);

            director.Apply(new AudioSettings(80, 60, 50, 90, 40));
            director.SetPaused(true);
            director.SetPaused(false);
            director.SetMusic(AudioMusicTrack.Menu);
            director.SetMusic(AudioMusicTrack.Battle);
            director.SetAmbience(AudioAmbienceTrack.Menu);
            director.SetAmbience(AudioAmbienceTrack.Battle);
            director.PlayUi(AudioUiCue.Click);
            director.PlayCombat(AudioCombatCue.HitLight);
            director.StartPreload();

            Assert.False(director.IsAvailable);
            Assert.Equal(0, provider.OpenCount("Music/battle_theme.wav"));

            output.Release.Set();
            await director.WaitForPendingLoadsAsync();

            Assert.True(director.IsAvailable);
            Assert.Equal(1, output.StartCount);
            Assert.NotEqual(callerThreadId, output.StartThreadId);
            Assert.NotNull(output.Source);
            Assert.Equal(AudioFormat.Output, output.Format);
            Assert.Equal(AudioMusicTrack.Battle, director.CurrentMusic);
            Assert.Equal(AudioAmbienceTrack.Battle, director.CurrentAmbience);
            Assert.Equal(2, director.Mixer.ActiveVoiceCount);
            Assert.Equal(0, provider.OpenCount("Music/menu_theme.wav"));
            Assert.Equal(1, provider.OpenCount("Music/battle_theme.wav"));
            Assert.Equal(0, provider.OpenCount("Ambience/menu_garden.wav"));
            Assert.Equal(1, provider.OpenCount("Ambience/battle_waterfall.wav"));
            Assert.Equal(0, director.Mixer.StartedOneShotCount);
            foreach (var path in AudioCatalog.PreloadPaths)
                Assert.Equal(1, provider.OpenCount(path));
            Assert.Equal(0.48, director.Mixer.GetBusGain(AudioBus.Music), precision: 6);

            director.Dispose();
            Assert.Equal(1, output.DisposeCount);
            Assert.False(director.IsAvailable);
        }
        finally
        {
            output.Release.Set();
            director.Dispose();
        }
    }

    [Fact]
    public async Task DirectorDisposeDuringBlockedInitializationDoesNotBlockAndCleansUpLater()
    {
        var provider = new TestAudioAssetProvider();
        provider.AddAllCatalogWaves();
        var output = new BlockingAudioOutput();
        var director = new GameAudioDirector(provider, output);
        try
        {
            Assert.True(output.Entered.Wait(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));
            director.SetMusic(AudioMusicTrack.Menu);
            director.SetAmbience(AudioAmbienceTrack.Menu);
            director.StartPreload();

            var watch = Stopwatch.StartNew();
            director.Dispose();
            watch.Stop();

            Assert.True(watch.ElapsedMilliseconds < 250, $"Dispose blocked for {watch.ElapsedMilliseconds} ms.");
            Assert.Equal(0, output.DisposeCount);
            Assert.False(director.IsAvailable);

            output.Release.Set();
            await director.WaitForPendingLoadsAsync();

            Assert.Equal(1, output.DisposeCount);
            Assert.False(output.IsRunning);
            Assert.Equal(0, director.Mixer.ActiveVoiceCount);
            Assert.Equal(0, provider.OpenCount("Music/menu_theme.wav"));
            Assert.Equal(0, director.Mixer.StartedOneShotCount);
        }
        finally
        {
            output.Release.Set();
            director.Dispose();
        }
    }

    [Fact]
    public async Task InitializationFailureKeepsPendingRequestsSilent()
    {
        var provider = new TestAudioAssetProvider();
        provider.AddAllCatalogWaves();
        var failed = new FakeAudioOutput { StartResult = false };
        using (var director = new GameAudioDirector(provider, failed))
        {
            await director.WaitForPendingLoadsAsync();
            Assert.False(director.IsAvailable);
            Assert.Equal(1, failed.StartCount);

            director.SetMusic(AudioMusicTrack.Battle);
            director.SetAmbience(AudioAmbienceTrack.Battle);
            director.StartPreload();
            director.PlayUi(AudioUiCue.Click);
            director.PlayCombat(AudioCombatCue.HitLight);
            await director.WaitForPendingLoadsAsync();

            Assert.Equal(0, director.Mixer.ActiveVoiceCount);
            Assert.Equal(0, provider.OpenCount("Music/battle_theme.wav"));
            Assert.Equal(0, director.Mixer.StartedOneShotCount);
        }
        Assert.Equal(1, failed.DisposeCount);

        var throwing = new FakeAudioOutput { ThrowOnStart = true };
        using (var director = new GameAudioDirector(provider, throwing))
        {
            await director.WaitForPendingLoadsAsync();
            Assert.False(director.IsAvailable);
            Assert.Equal(1, throwing.StartCount);
            director.SetMusic(AudioMusicTrack.Menu);
            director.PlayCombat(AudioCombatCue.MatchStart);
            await director.WaitForPendingLoadsAsync();
            Assert.Equal(0, director.Mixer.ActiveVoiceCount);
        }
        Assert.Equal(1, throwing.DisposeCount);
    }

    [Fact]
    public async Task ImmediateDisposeDuringBackgroundInitializationAlwaysCleansUp()
    {
        for (int i = 0; i < 50; i++)
        {
            var provider = new TestAudioAssetProvider();
            provider.AddAllCatalogWaves();
            var output = new FakeAudioOutput();
            var director = new GameAudioDirector(provider, output);
            director.SetMusic(AudioMusicTrack.Menu);
            director.Dispose();

            await director.WaitForPendingLoadsAsync();
            Assert.Equal(1, output.DisposeCount);
            Assert.InRange(output.StartCount, 0, 1);
            Assert.Equal(0, director.Mixer.ActiveVoiceCount);
            Assert.Equal(0, director.Mixer.StartedOneShotCount);
            Assert.False(director.IsAvailable);
        }
    }
}
