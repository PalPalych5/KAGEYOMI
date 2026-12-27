using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Kageyomi.App.Audio;
using Kageyomi.App.Models;
using Kageyomi.App.ViewModels;
using Kageyomi.Core;
using Xunit;

namespace Kageyomi.App.Tests.Audio;

public sealed class AudioFreshnessTests
{
    private static readonly AudioPlaybackContext BattleInProgress =
        new(0, 1, IsBattleScreen: true, AudioMatchPhase.InProgress);

    private static TestAudioAssetProvider CreateBlockingProvider(
        string blockedPath,
        ManualResetEventSlim entered,
        ManualResetEventSlim release)
    {
        var provider = new TestAudioAssetProvider();
        provider.AddConstantWave(blockedPath, 1234, frames: 441, sampleRate: 44100);
        provider.BeforeOpen = path =>
        {
            if (path != blockedPath)
                return;
            entered.Set();
            release.Wait(TimeSpan.FromSeconds(5));
        };
        return provider;
    }

    private static async Task<(GameAudioDirector Director, FakeAudioOutput Output)> CreateReadyDirectorAsync(
        TestAudioAssetProvider provider)
    {
        var output = new FakeAudioOutput();
        var director = new GameAudioDirector(provider, output);
        await director.WaitForPendingLoadsAsync();
        return (director, output);
    }

    [Fact]
    public async Task CombatCueIsDroppedAfterNavigationToAnotherScreen()
    {
        using var entered = new ManualResetEventSlim(false);
        using var release = new ManualResetEventSlim(false);
        var provider = CreateBlockingProvider("Combat/hit_light.wav", entered, release);
        var (director, _) = await CreateReadyDirectorAsync(provider);
        try
        {
            director.UpdatePlaybackContext(BattleInProgress);
            director.PlayCombat(AudioCombatCue.HitLight);
            Assert.True(entered.Wait(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));

            director.UpdatePlaybackContext(new AudioPlaybackContext(
                NavigationGeneration: 1,
                MatchGeneration: 1,
                IsBattleScreen: false,
                AudioMatchPhase.InProgress));

            release.Set();
            await director.WaitForPendingLoadsAsync();
            Assert.Equal(0, director.Mixer.StartedOneShotCount);
        }
        finally
        {
            release.Set();
            director.Dispose();
        }
    }

    [Fact]
    public async Task CombatCueIsDroppedAfterMatchFinishedOrRestarted()
    {
        using (var entered = new ManualResetEventSlim(false))
        using (var release = new ManualResetEventSlim(false))
        {
            var provider = CreateBlockingProvider("Combat/hit_light.wav", entered, release);
            var (director, _) = await CreateReadyDirectorAsync(provider);
            try
            {
                director.UpdatePlaybackContext(BattleInProgress);
                director.PlayCombat(AudioCombatCue.HitLight);
                Assert.True(entered.Wait(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));

                director.UpdatePlaybackContext(new AudioPlaybackContext(0, 2, true, AudioMatchPhase.Finished));
                release.Set();
                await director.WaitForPendingLoadsAsync();
                Assert.Equal(0, director.Mixer.StartedOneShotCount);
            }
            finally
            {
                release.Set();
                director.Dispose();
            }
        }

        using (var entered = new ManualResetEventSlim(false))
        using (var release = new ManualResetEventSlim(false))
        {
            var provider = CreateBlockingProvider("Combat/hit_light.wav", entered, release);
            var (director, _) = await CreateReadyDirectorAsync(provider);
            try
            {
                director.UpdatePlaybackContext(BattleInProgress);
                director.PlayCombat(AudioCombatCue.HitLight);
                Assert.True(entered.Wait(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));

                director.UpdatePlaybackContext(new AudioPlaybackContext(0, 2, true, AudioMatchPhase.InProgress));
                release.Set();
                await director.WaitForPendingLoadsAsync();
                Assert.Equal(0, director.Mixer.StartedOneShotCount);
            }
            finally
            {
                release.Set();
                director.Dispose();
            }
        }
    }

    [Fact]
    public async Task CombatCueStartedBeforePauseIsDroppedAfterUnpauseEvenIfLoadCompletesLater()
    {
        using var entered = new ManualResetEventSlim(false);
        using var release = new ManualResetEventSlim(false);
        var provider = CreateBlockingProvider("Combat/hit_light.wav", entered, release);
        var (director, _) = await CreateReadyDirectorAsync(provider);
        try
        {
            director.UpdatePlaybackContext(BattleInProgress);
            director.PlayCombat(AudioCombatCue.HitLight);
            Assert.True(entered.Wait(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));

            director.SetPaused(true);
            director.SetPaused(false);
            release.Set();
            await director.WaitForPendingLoadsAsync();
            Assert.Equal(0, director.Mixer.StartedOneShotCount);
        }
        finally
        {
            release.Set();
            director.Dispose();
        }
    }

    [Fact]
    public async Task CombatCueCompletingWhilePausedIsNotReplayedAfterUnpause()
    {
        using var entered = new ManualResetEventSlim(false);
        using var release = new ManualResetEventSlim(false);
        var provider = CreateBlockingProvider("Combat/hit_light.wav", entered, release);
        var (director, _) = await CreateReadyDirectorAsync(provider);
        try
        {
            director.UpdatePlaybackContext(BattleInProgress);
            director.PlayCombat(AudioCombatCue.HitLight);
            Assert.True(entered.Wait(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));

            director.SetPaused(true);
            release.Set();
            await director.WaitForPendingLoadsAsync();
            Assert.Equal(0, director.Mixer.StartedOneShotCount);

            director.SetPaused(false);
            Assert.Equal(0, director.Mixer.StartedOneShotCount);
        }
        finally
        {
            release.Set();
            director.Dispose();
        }
    }

    [Fact]
    public async Task CombatCueIsDroppedAfterAudioDispose()
    {
        using var entered = new ManualResetEventSlim(false);
        using var release = new ManualResetEventSlim(false);
        var provider = CreateBlockingProvider("Combat/hit_light.wav", entered, release);
        var (director, output) = await CreateReadyDirectorAsync(provider);
        try
        {
            director.UpdatePlaybackContext(BattleInProgress);
            director.PlayCombat(AudioCombatCue.HitLight);
            Assert.True(entered.Wait(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));

            director.Dispose();
            release.Set();
            await director.WaitForPendingLoadsAsync();
            Assert.Equal(0, director.Mixer.StartedOneShotCount);
            Assert.Equal(1, output.DisposeCount);
        }
        finally
        {
            release.Set();
            director.Dispose();
        }
    }

    [Fact]
    public async Task UiCueSurvivesPauseToggleButIsDroppedAfterNavigation()
    {
        using (var entered = new ManualResetEventSlim(false))
        using (var release = new ManualResetEventSlim(false))
        {
            var provider = CreateBlockingProvider("Ui/ui_click.wav", entered, release);
            var (director, _) = await CreateReadyDirectorAsync(provider);
            try
            {
                director.UpdatePlaybackContext(BattleInProgress);
                director.PlayUi(AudioUiCue.Click);
                Assert.True(entered.Wait(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));

                director.SetPaused(true);
                director.SetPaused(false);
                release.Set();
                await director.WaitForPendingLoadsAsync();
                Assert.Equal(1, director.Mixer.StartedOneShotCount);
            }
            finally
            {
                release.Set();
                director.Dispose();
            }
        }

        using (var entered = new ManualResetEventSlim(false))
        using (var release = new ManualResetEventSlim(false))
        {
            var provider = CreateBlockingProvider("Ui/ui_click.wav", entered, release);
            var (director, _) = await CreateReadyDirectorAsync(provider);
            try
            {
                director.UpdatePlaybackContext(BattleInProgress);
                director.PlayUi(AudioUiCue.Click);
                Assert.True(entered.Wait(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));

                director.UpdatePlaybackContext(new AudioPlaybackContext(1, 1, false, AudioMatchPhase.InProgress));
                release.Set();
                await director.WaitForPendingLoadsAsync();
                Assert.Equal(0, director.Mixer.StartedOneShotCount);
            }
            finally
            {
                release.Set();
                director.Dispose();
            }
        }
    }

    [Fact]
    public async Task OutcomeStingerSurvivesResultsNavigationAndPauseAndPlaysAfterUnpause()
    {
        using var entered = new ManualResetEventSlim(false);
        using var release = new ManualResetEventSlim(false);
        var provider = CreateBlockingProvider("Stingers/match_draw.wav", entered, release);
        var (director, _) = await CreateReadyDirectorAsync(provider);
        try
        {
            director.UpdatePlaybackContext(new AudioPlaybackContext(0, 1, true, AudioMatchPhase.Finished));
            director.PlayCombat(AudioCombatCue.MatchDraw);
            Assert.True(entered.Wait(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));

            director.UpdatePlaybackContext(new AudioPlaybackContext(1, 1, false, AudioMatchPhase.Finished));
            director.SetPaused(true);
            release.Set();
            await director.WaitForPendingLoadsAsync();
            Assert.Equal(0, director.Mixer.StartedOneShotCount);

            director.SetPaused(false);
            Assert.Equal(1, director.Mixer.StartedOneShotCount);
        }
        finally
        {
            release.Set();
            director.Dispose();
        }
    }

    [Fact]
    public async Task MatchStartStingerSurvivesPauseSpanningLoad()
    {
        using var entered = new ManualResetEventSlim(false);
        using var release = new ManualResetEventSlim(false);
        var provider = CreateBlockingProvider("Stingers/match_start.wav", entered, release);
        var (director, _) = await CreateReadyDirectorAsync(provider);
        try
        {
            director.UpdatePlaybackContext(BattleInProgress);
            director.PlayCombat(AudioCombatCue.MatchStart);
            Assert.True(entered.Wait(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));

            director.SetPaused(true);
            director.SetPaused(false);
            release.Set();
            await director.WaitForPendingLoadsAsync();
            Assert.Equal(1, director.Mixer.StartedOneShotCount);
        }
        finally
        {
            release.Set();
            director.Dispose();
        }
    }

    [Fact]
    public async Task OutcomeStingerIsDroppedWhenMatchIsReplaced()
    {
        using var entered = new ManualResetEventSlim(false);
        using var release = new ManualResetEventSlim(false);
        var provider = CreateBlockingProvider("Stingers/match_victory.wav", entered, release);
        var (director, _) = await CreateReadyDirectorAsync(provider);
        try
        {
            director.UpdatePlaybackContext(new AudioPlaybackContext(0, 1, true, AudioMatchPhase.Finished));
            director.PlayCombat(AudioCombatCue.MatchVictory);
            Assert.True(entered.Wait(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));

            director.UpdatePlaybackContext(new AudioPlaybackContext(0, 2, true, AudioMatchPhase.InProgress));
            release.Set();
            await director.WaitForPendingLoadsAsync();
            Assert.Equal(0, director.Mixer.StartedOneShotCount);
        }
        finally
        {
            release.Set();
            director.Dispose();
        }
    }

    [Fact]
    public async Task SharedLoadDropsStaleRequesterAndPlaysCurrentRequesterOnce()
    {
        using var entered = new ManualResetEventSlim(false);
        using var release = new ManualResetEventSlim(false);
        var provider = CreateBlockingProvider("Combat/hit_light.wav", entered, release);
        var (director, _) = await CreateReadyDirectorAsync(provider);
        try
        {
            director.UpdatePlaybackContext(BattleInProgress);
            director.PlayCombat(AudioCombatCue.HitLight);
            Assert.True(entered.Wait(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));

            director.UpdatePlaybackContext(new AudioPlaybackContext(0, 2, true, AudioMatchPhase.InProgress));
            director.PlayCombat(AudioCombatCue.HitLight);
            release.Set();
            await director.WaitForPendingLoadsAsync();

            Assert.Equal(1, provider.OpenCount("Combat/hit_light.wav"));
            Assert.Equal(1, director.Mixer.StartedOneShotCount);
        }
        finally
        {
            release.Set();
            director.Dispose();
        }
    }

    [Fact]
    public void CoordinatorPublishesPlaybackContextAcrossNavigationAndMatchLifecycle()
    {
        string settingsPath = Path.Combine(
            Path.GetTempPath(),
            $"kageyomi-audio-context-{Guid.NewGuid():N}.json");
        var model = new MainViewModel(settingsPath);
        var audio = new RecordingGameAudio();
        try
        {
            model.AttachGameAudio(audio);
            var initial = audio.PlaybackContexts[^1];
            Assert.False(initial.IsBattleScreen);
            Assert.Equal(AudioMatchPhase.None, initial.MatchPhase);

            model.StartPreparedLocal(timeLimitFrames: 1);
            var started = audio.PlaybackContexts[^1];
            Assert.True(started.IsBattleScreen);
            Assert.Equal(AudioMatchPhase.InProgress, started.MatchPhase);
            long matchGeneration = started.MatchGeneration;

            model.Battle!.RestartMatch();
            var restarted = audio.PlaybackContexts[^1];
            Assert.True(restarted.MatchGeneration > matchGeneration);
            Assert.Equal(AudioMatchPhase.InProgress, restarted.MatchPhase);

            var engine = new SimulationEngine();
            var finishedState = engine.CreateInitialState();
            finishedState.FrameIndex = 1;
            finishedState.MatchStatus = MatchStatus.Finished;
            finishedState.Outcome = MatchOutcome.Knockout(PlayerId.Player1);
            finishedState.PendingDecisionWindow = null;
            var finishedSnapshot = SnapshotMapper.CreateSnapshot(finishedState);
            model.ShowResults(new ResultsViewModel(
                finishedSnapshot,
                model.Battle.PlayerOneName,
                model.Battle.PlayerTwoName));
            var results = audio.PlaybackContexts[^1];
            Assert.False(results.IsBattleScreen);
            Assert.Equal(restarted.MatchGeneration, results.MatchGeneration);

            model.ReturnToMenu();
            var menu = audio.PlaybackContexts[^1];
            Assert.False(menu.IsBattleScreen);
            Assert.Equal(AudioMatchPhase.None, menu.MatchPhase);
            Assert.True(menu.MatchGeneration > results.MatchGeneration);
        }
        finally
        {
            model.Dispose();
            TryDelete(settingsPath);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (IOException)
        {
        }
    }
}
