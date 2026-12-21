using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Kageyomi.App.Audio;
using Kageyomi.App.Models;
using Kageyomi.App.Multiplayer;
using Kageyomi.App.ViewModels;
using Kageyomi.Core;
using Xunit;

namespace Kageyomi.App.Tests;

public sealed class AudioIntegrationTests : IDisposable
{
    private readonly List<string> _paths = new();

    private string CreateSettingsPath()
    {
        string path = Path.Combine(Path.GetTempPath(), $"kageyomi-audio-it-{Guid.NewGuid():N}.json");
        _paths.Add(path);
        return path;
    }

    [Fact]
    public void CoordinatorFollowsNavigationPauseAndLocalRestart()
    {
        var model = new MainViewModel(CreateSettingsPath());
        var audio = new RecordingGameAudio();
        try
        {
            model.AttachGameAudio(audio);
            Assert.Equal(new[] { AudioMusicTrack.Menu }, audio.Music);
            Assert.Equal(new[] { AudioAmbienceTrack.Menu }, audio.Ambience);
            Assert.Single(audio.AppliedSettings);
            Assert.Equal(AudioSettings.Default, audio.AppliedSettings[0]);

            Assert.True(model.OpenMatchSetup(training: false));
            Assert.All(audio.Music, track => Assert.Equal(AudioMusicTrack.Menu, track));
            Assert.All(audio.Ambience, track => Assert.Equal(AudioAmbienceTrack.Menu, track));

            model.StartPreparedLocal(timeLimitFrames: 1);
            Assert.Equal(AppScreen.Battle, model.CurrentScreen);
            Assert.Equal(AudioMusicTrack.Battle, audio.Music[^1]);
            Assert.Equal(AudioAmbienceTrack.Battle, audio.Ambience[^1]);
            Assert.Equal(1, audio.CombatCues.Count(cue => cue == AudioCombatCue.MatchStart));

            model.IsBattleMenuOpen = true;
            Assert.True(audio.PauseStates[^1]);
            model.Battle!.RestartMatch();
            Assert.Equal(1, audio.CombatCues.Count(cue => cue == AudioCombatCue.MatchStart));

            model.IsBattleMenuOpen = false;
            Assert.False(audio.PauseStates[^1]);
            Assert.Equal(2, audio.CombatCues.Count(cue => cue == AudioCombatCue.MatchStart));

            model.IsBattleMenuOpen = true;
            model.ReturnToMenu();
            Assert.Equal(AppScreen.MainMenu, model.CurrentScreen);
            Assert.Equal(AudioMusicTrack.Menu, audio.Music[^1]);
            Assert.Equal(AudioAmbienceTrack.Menu, audio.Ambience[^1]);
            Assert.False(audio.PauseStates[^1]);
            Assert.Null(model.Battle);
        }
        finally
        {
            model.Dispose();
        }
        Assert.True(audio.IsDisposed);
    }

    [Fact]
    public async Task FinishedMatchAndRematchTriggerOutcomeAndStartOnce()
    {
        var model = new MainViewModel(CreateSettingsPath());
        var audio = new RecordingGameAudio();
        try
        {
            model.AttachGameAudio(audio);
            model.StartPreparedLocal(timeLimitFrames: 1);
            var battle = model.Battle!;
            Assert.Equal(1, audio.CombatCues.Count(cue => cue == AudioCombatCue.MatchStart));

            await CompleteWaitTurnAsync(battle);
            Assert.True(battle.IsMatchFinished);
            Assert.Equal(1, audio.CombatCues.Count(cue => cue == AudioCombatCue.MatchDraw));

            // Повторная публикация финального снимка (переименование) не повторяет стингер.
            battle.PlayerOneName = "Новое имя";
            Assert.Equal(1, audio.CombatCues.Count(cue => cue == AudioCombatCue.MatchDraw));

            var results = new ResultsViewModel(
                battle.Snapshot,
                battle.PlayerOneName,
                battle.PlayerTwoName);
            model.ShowResults(results);
            Assert.Equal(AppScreen.Results, model.CurrentScreen);
            Assert.Equal(AudioMusicTrack.Menu, audio.Music[^1]);
            Assert.Equal(AudioAmbienceTrack.Menu, audio.Ambience[^1]);

            battle.RestartMatch();
            Assert.Equal(1, audio.CombatCues.Count(cue => cue == AudioCombatCue.MatchStart));
            model.DismissResults();
            Assert.Equal(AppScreen.Battle, model.CurrentScreen);
            Assert.Equal(AudioMusicTrack.Battle, audio.Music[^1]);
            Assert.Equal(2, audio.CombatCues.Count(cue => cue == AudioCombatCue.MatchStart));
        }
        finally
        {
            model.Dispose();
        }
    }

    [Fact]
    public void AttachedAudioReceivesVolumeUpdatesAndSettingsSurviveRestart()
    {
        string settingsPath = CreateSettingsPath();
        var first = new RecordingGameAudio();
        var model = new MainViewModel(settingsPath);
        model.AttachGameAudio(first);
        try
        {
            Assert.Single(first.AppliedSettings);
            Assert.Equal(AudioSettings.Default, first.AppliedSettings[0]);

            model.Settings.MusicVolume = 33;
            model.Settings.CombatSfxVolume = 44;
            model.Settings.UiSfxVolume = 55;
            Assert.Equal(4, first.AppliedSettings.Count);
            Assert.Equal(33, first.AppliedSettings[^1].MusicVolume);
            Assert.Equal(44, first.AppliedSettings[^1].CombatSfxVolume);
            Assert.Equal(55, first.AppliedSettings[^1].UiSfxVolume);
            model.FlushPendingSettingsSave();
        }
        finally
        {
            model.Dispose();
        }

        var second = new RecordingGameAudio();
        using (var reloaded = new MainViewModel(settingsPath))
        {
            reloaded.AttachGameAudio(second);
            Assert.Equal(33, second.AppliedSettings[0].MusicVolume);
            Assert.Equal(44, second.AppliedSettings[0].CombatSfxVolume);
            Assert.Equal(55, second.AppliedSettings[0].UiSfxVolume);
        }
    }

    [Fact]
    public async Task BattleViewModelPublishesEachCombatEventAndFrameOnlyOnce()
    {
        var engine = new SimulationEngine();
        var state = engine.CreateInitialState();
        state.Player1.Position = new IntVector2(-600, state.Arena.FloorY);
        state.Player2.Position = new IntVector2(600, state.Arena.FloorY);
        state.Player1.Facing = FacingDirection.Right;
        state.Player2.Facing = FacingDirection.Left;
        var battle = new BattleViewModel(
            () => new LocalMatchSession(engine, state.Clone()),
            () => new FramePlaybackController((_, _) => Task.CompletedTask));

        var frameIndices = new List<int>();
        var events = new List<CombatEvent>();
        battle.FrameDisplayed += frame => frameIndices.Add(frame.FrameIndex);
        battle.CombatEventsPublished += published => events.AddRange(published);
        try
        {
            battle.SelectAction(FindAction(battle, "quick-strike"));
            await battle.LockInAsync();
            Assert.True(battle.IsHandoff);
            battle.AcceptHandoff();
            battle.SelectAction(FindAction(battle, "wait"));
            await battle.LockInAsync();

            Assert.Contains(events, combatEvent => combatEvent.Type == CombatEventType.Hit);
            int frameCount = frameIndices.Count;
            int eventCount = events.Count;

            battle.PlayerOneName = "Переименован";
            Assert.Equal(frameCount, frameIndices.Count);
            Assert.Equal(eventCount, events.Count);
            Assert.Equal(events.Count, events.Distinct().Count());
        }
        finally
        {
            battle.Stop();
        }
    }

    [Fact]
    public void InputRejectionIsForwardedAsDeniedUiCue()
    {
        var model = new MainViewModel(CreateSettingsPath());
        var audio = new RecordingGameAudio();
        try
        {
            model.AttachGameAudio(audio);
            model.StartPreparedLocal(timeLimitFrames: 1);
            var battle = model.Battle!;
            battle.SelectAction(FindAction(battle, "quick-strike"));
            // Намеренно ломаем параметры команды: выбор без подтверждения не проходит,
            // а отклонённая сессией команда должна дать звук отказа.
            battle.SelectAction(null);
            Assert.False(battle.CanLockIn);
            battle.RaiseInputRejectedForTests();
            Assert.Contains(AudioUiCue.Denied, audio.UiCues);
        }
        finally
        {
            model.Dispose();
        }
    }

    [Fact]
    public void AppAndWindowWireAudioSubsystemAndUiEvents()
    {
        string root = FindRepoRoot();
        string app = File.ReadAllText(Path.Combine(root, "src", "Kageyomi.App", "App.axaml.cs"));
        string window = File.ReadAllText(Path.Combine(root, "src", "Kageyomi.App", "Views", "MainWindow.axaml.cs"));
        string battleView = File.ReadAllText(Path.Combine(root, "src", "Kageyomi.App", "Views", "BattleView.axaml.cs"));
        string settingsView = File.ReadAllText(Path.Combine(root, "src", "Kageyomi.App", "Views", "Screens", "SettingsView.axaml.cs"));

        Assert.Contains("model.AttachGameAudio(GameAudioDirector.CreateDefault())", app);
        Assert.Contains("AddHandler(Button.ClickEvent, OnGlobalUiButtonClick", window);
        Assert.Contains("AddHandler(UiAudio.RequestedEvent, OnUiAudioRequested", window);
        Assert.Contains("UiAudio.Request(this, AudioUiCue.Confirm)", battleView);
        Assert.Contains("UiAudio.Request(this, AudioUiCue.Adjust)", settingsView);
    }

    [Fact]
    public void RecordingGameAudioNullImplementationIsSafe()
    {
        var audio = NullGameAudio.Instance;
        audio.Apply(AudioSettings.Default);
        audio.SetMusic(AudioMusicTrack.Menu);
        audio.SetAmbience(AudioAmbienceTrack.Battle);
        audio.PlayUi(AudioUiCue.Click);
        audio.PlayCombat(AudioCombatCue.HitLight);
        audio.SetPaused(true);
        audio.Dispose();
    }

    private static ActionOption FindAction(BattleViewModel battle, string key) =>
        battle.ActionGroups.SelectMany(group => group.Options).Single(option => option.Key == key);

    private static async Task CompleteWaitTurnAsync(BattleViewModel battle)
    {
        battle.SelectAction(FindAction(battle, "wait"));
        await battle.LockInAsync();
        Assert.True(battle.IsHandoff);
        battle.AcceptHandoff();
        battle.SelectAction(FindAction(battle, "wait"));
        await battle.LockInAsync();
    }

    private static string FindRepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "KAGEYOMI.slnx")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new DirectoryNotFoundException("Repository root not found.");
    }

    public void Dispose()
    {
        foreach (var path in _paths)
        {
            TryDelete(path);
            TryDelete(path + ".tmp");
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
