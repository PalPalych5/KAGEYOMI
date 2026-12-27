using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Kageyomi.App.Localization;
using Kageyomi.App.Models;
using Kageyomi.App.ViewModels;
using Xunit;

namespace Kageyomi.App.Tests.Navigation;

public sealed class GameScreensNavigationTests : IDisposable
{
    private readonly string _settingsPath =
        Path.Combine(Path.GetTempPath(), $"kageyomi-navigation-{Guid.NewGuid():N}.json");

    [Fact]
    public void MainMenuCanOpenAndLeaveLocalSetup()
    {
        var model = new MainViewModel(_settingsPath);

        Assert.Equal(AppScreen.MainMenu, model.CurrentScreen);
        Assert.True(model.IsMainMenuVisible);
        Assert.False(model.IsContentScreenVisible);
        Assert.False(model.HasBattle);

        Assert.True(model.OpenMatchSetup(training: false));
        Assert.Equal(AppScreen.LocalSetup, model.CurrentScreen);
        Assert.False(model.IsMainMenuVisible);
        Assert.True(model.IsContentScreenVisible);
        Assert.False(model.IsBattleVisible);
        Assert.False(model.MatchSetup.IsTraining);
        Assert.Equal("Подготовка к бою", model.MatchSetup.Title);
        Assert.Equal("Начать бой", model.MatchSetup.PrimaryActionLabel);

        model.NavigateToMainMenu();
        Assert.Equal(AppScreen.MainMenu, model.CurrentScreen);
        Assert.True(model.IsMainMenuVisible);
        Assert.False(model.IsContentScreenVisible);
    }

    [Fact]
    public void TrainingSetupUsesTrainingCopyAndKeepsParticipantNames()
    {
        var model = new MainViewModel(_settingsPath);
        Assert.True(model.OpenMatchSetup(training: true));
        Assert.Equal(AppScreen.TrainingSetup, model.CurrentScreen);
        Assert.True(model.MatchSetup.IsTraining);
        Assert.Equal("Тренировка", model.MatchSetup.Title);
        Assert.Equal("Начать тренировку", model.MatchSetup.PrimaryActionLabel);

        model.MatchSetup.PlayerOneName = "Ая";
        model.MatchSetup.PlayerTwoName = "Рэн";
        model.NavigateToMainMenu();
        Assert.True(model.OpenMatchSetup(training: false));
        Assert.Equal("Ая", model.MatchSetup.PlayerOneName);
        Assert.Equal("Рэн", model.MatchSetup.PlayerTwoName);
    }

    [Fact]
    public void StartPreparedLocalPassesNamesAndTrainingModeToBattle()
    {
        var model = new MainViewModel(_settingsPath);
        try
        {
            Assert.True(model.OpenMatchSetup(training: true));
            model.MatchSetup.PlayerOneName = "  Ая  ";
            model.MatchSetup.PlayerTwoName = "Рэн";
            var config = model.MatchSetup.BuildConfiguration();

            model.StartPreparedLocal(config);

            Assert.Equal(AppScreen.Battle, model.CurrentScreen);
            Assert.True(model.IsBattleVisible);
            Assert.False(model.IsContentScreenVisible);
            Assert.NotNull(model.Battle);
            Assert.True(model.Battle!.IsTraining);
            Assert.Equal("Ая", model.Battle.PlayerOneName);
            Assert.Equal("Рэн", model.Battle.PlayerTwoName);
        }
        finally
        {
            model.ReturnToMenu();
        }
    }

    [Fact]
    public void ReturnToMenuClearsBattleAndTransientOverlayState()
    {
        var model = new MainViewModel(_settingsPath);
        model.StartPreparedLocal();
        var battle = model.Battle!;
        model.IsBattleMenuOpen = true;
        model.IsConfirmVisible = true;
        Assert.True(model.IsPauseOverlayVisible);

        model.ReturnToMenu();

        Assert.Null(model.Battle);
        Assert.Equal(AppScreen.MainMenu, model.CurrentScreen);
        Assert.True(model.IsMainMenuVisible);
        Assert.False(model.IsBattleMenuOpen);
        Assert.False(model.IsConfirmVisible);
        Assert.False(model.IsPauseOverlayVisible);
        Assert.False(battle.CanEdit);
    }

    [Fact]
    public void SetupCannotReplaceAnActiveBattle()
    {
        var model = new MainViewModel(_settingsPath);
        try
        {
            model.StartPreparedLocal();
            Assert.False(model.OpenMatchSetup(training: false));
            Assert.False(model.OpenMatchSetup(training: true));
            Assert.Equal(AppScreen.Battle, model.CurrentScreen);
        }
        finally
        {
            model.ReturnToMenu();
        }
    }

    [Fact]
    public void DefaultSetupMatchesNormalizedParticipantNames()
    {
        var setup = new MatchSetupViewModel(MatchMode.Training)
        {
            PlayerOneName = "   ",
            PlayerTwoName = "  Самурай  "
        };

        var config = setup.BuildConfiguration();

        Assert.Equal(MatchMode.Training, config.Mode);
        Assert.True(config.IsTraining);
        Assert.Equal(BattleText.PlayerOne, config.PlayerOneName);
        Assert.Equal("Самурай", config.PlayerTwoName);
    }

    [Fact]
    public void SetupAcceptsLongNamesAndKeepsWholeValueInConfiguration()
    {
        var setup = new MatchSetupViewModel();
        var longFirst = new string('а', 80) + " Великий";
        var longSecond = "  " + new string('б', 64) + "  ";
        setup.PlayerOneName = longFirst;
        setup.PlayerTwoName = longSecond;

        Assert.Equal(longFirst, setup.PlayerOneName);
        Assert.Equal(longSecond, setup.PlayerTwoName);

        var config = setup.BuildConfiguration();
        Assert.Equal(longFirst, config.PlayerOneName);
        Assert.Equal(longSecond.Trim(), config.PlayerTwoName);
    }

    [Fact]
    public void HowToPlayAndLanScreensOpenFromMenuAndReturn()
    {
        var model = new MainViewModel(_settingsPath);

        Assert.True(model.OpenHowToPlay());
        Assert.Equal(AppScreen.HowToPlay, model.CurrentScreen);
        Assert.True(model.IsContentScreenVisible);
        Assert.Equal(6, model.HowToPlay.SectionCount);
        model.NavigateToMainMenu();

        Assert.True(model.OpenLanHost());
        Assert.Equal(AppScreen.LanHost, model.CurrentScreen);
        Assert.True(model.LanHostSetup.IsHost);
        Assert.True(model.LanHostSetup.CanStart);
        Assert.Equal(LanSetupPhase.Editing, model.LanHostSetup.Phase);
        model.NavigateToMainMenu();

        Assert.True(model.OpenLanJoin());
        Assert.Equal(AppScreen.LanJoin, model.CurrentScreen);
        Assert.True(model.LanJoinSetup.IsJoin);
        Assert.False(model.LanJoinSetup.CanStart);
        Assert.False(model.LanJoinSetup.ShowAddressError);
        model.LanJoinSetup.HostAddress = "127.0.0.1";
        Assert.True(model.LanJoinSetup.CanStart);
        model.LanJoinSetup.HostAddress = "999.1.1.1";
        Assert.False(model.LanJoinSetup.CanStart);
        Assert.True(model.LanJoinSetup.ShowAddressError);
        model.NavigateToMainMenu();

        Assert.True(model.OpenLanJoin());
        Assert.False(model.LanJoinSetup.ShowAddressError);
        Assert.Equal("999.1.1.1", model.LanJoinSetup.HostAddress);
        model.NavigateToMainMenu();

        Assert.Equal(AppScreen.MainMenu, model.CurrentScreen);
        Assert.True(model.IsMainMenuVisible);
    }

    [Fact]
    public async Task FinishedTrainingShowsResultsAndRematchReusesSession()
    {
        var model = new MainViewModel(_settingsPath);
        try
        {
            var config = MatchConfiguration.Create(MatchMode.Training, "Ая", "Рэн");
            model.StartPreparedLocal(config, timeLimitFrames: 6);
            var battle = model.Battle!;

            await SubmitWait(battle);
            await SubmitWait(battle);
            Assert.True(battle.IsMatchFinished);
            Assert.Equal(AppScreen.Battle, model.CurrentScreen);

            var results = new ResultsViewModel(battle.Snapshot, battle.PlayerOneName, battle.PlayerTwoName, battle.IsTraining);
            model.ShowResults(results);

            Assert.Equal(AppScreen.Results, model.CurrentScreen);
            Assert.Same(results, model.Results);
            Assert.False(model.IsBattleVisible);
            Assert.True(model.IsContentScreenVisible);
            Assert.False(model.IsPauseVisible);
            Assert.Same(battle, model.Battle);
            Assert.True(results.IsDraw);
            Assert.True(results.IsTraining);
            Assert.False(results.CanReplay);

            model.DismissResults();
            Assert.Equal(AppScreen.Battle, model.CurrentScreen);
            Assert.Null(model.Results);
            Assert.True(model.IsBattleVisible);
            Assert.Same(battle, model.Battle);

            battle.RestartMatch();
            Assert.False(battle.IsMatchFinished);
            Assert.Equal(0, battle.Frame);
            Assert.True(battle.IsTraining);
            Assert.Equal("Ая", battle.PlayerOneName);
            Assert.Equal("Рэн", battle.PlayerTwoName);

            // После реванша новый финал снова приводит к результатам, а не к старому экрану.
            await SubmitWait(battle);
            await SubmitWait(battle);
            Assert.True(battle.IsMatchFinished);
            var secondResults = new ResultsViewModel(
                battle.Snapshot, battle.PlayerOneName, battle.PlayerTwoName, battle.IsTraining);
            model.ShowResults(secondResults);
            Assert.Equal(AppScreen.Results, model.CurrentScreen);
            Assert.Same(secondResults, model.Results);
            Assert.True(model.Results!.IsDraw);
        }
        finally
        {
            model.ReturnToMenu();
        }
    }

    [Fact]
    public void MainMenuLanActions_OpenDistinctHostAndJoinScreens()
    {
        var model = new MainViewModel(_settingsPath);
        Assert.True(model.OpenLanHost());
        Assert.Equal(AppScreen.LanHost, model.CurrentScreen);
        Assert.True(model.LanHostSetup.IsHost);

        model.NavigateToMainMenu();
        Assert.True(model.OpenLanJoin());
        Assert.Equal(AppScreen.LanJoin, model.CurrentScreen);
        Assert.False(model.LanJoinSetup.IsHost);
    }

    [Fact]
    public void MainViewModel_OaphVisibilityProperties_VerifyInitialValuesOrderAndDisposal()
    {
        var model = new MainViewModel(_settingsPath);
        Assert.True(model.IsMainMenuVisible);
        Assert.False(model.IsPauseVisible);
        Assert.False(model.IsPauseOverlayVisible);

        var notifications = new List<string?>();
        model.PropertyChanged += (_, e) => notifications.Add(e.PropertyName);

        model.IsSettingsOpen = true;
        Assert.False(model.IsMainMenuVisible);
        Assert.Contains(nameof(MainViewModel.IsSettingsOpen), notifications);
        Assert.Contains(nameof(MainViewModel.IsMainMenuVisible), notifications);
        // ReactiveUI's WhenAnyValue subscription is registered inside the constructor,
        // before external PropertyChanged listeners, so the derived OAPH notification
        // fires synchronously during RaiseAndSetIfChanged ahead of later subscribers.
        Assert.True(notifications.IndexOf(nameof(MainViewModel.IsMainMenuVisible)) <
                    notifications.IndexOf(nameof(MainViewModel.IsSettingsOpen)));

        model.IsSettingsOpen = false;
        Assert.True(model.IsMainMenuVisible);

        Assert.True(model.OpenMatchSetup(training: false));
        model.StartPreparedLocal(model.MatchSetup.BuildConfiguration());
        notifications.Clear();
        Assert.False(model.IsMainMenuVisible);
        Assert.False(model.IsPauseVisible);
        Assert.False(model.IsPauseOverlayVisible);

        model.IsBattleMenuOpen = true;
        Assert.True(model.IsPauseVisible);
        Assert.True(model.IsPauseOverlayVisible);
        int pauseIdx = notifications.IndexOf(nameof(MainViewModel.IsPauseVisible));
        int overlayIdx = notifications.IndexOf(nameof(MainViewModel.IsPauseOverlayVisible));
        Assert.True(pauseIdx >= 0 && overlayIdx >= 0);

        model.Dispose();
        notifications.Clear();
        model.IsSettingsOpen = true;
        Assert.DoesNotContain(nameof(MainViewModel.IsMainMenuVisible), notifications);
        Assert.DoesNotContain(nameof(MainViewModel.IsPauseVisible), notifications);
        Assert.DoesNotContain(nameof(MainViewModel.IsPauseOverlayVisible), notifications);
    }

    [Fact]
    public async Task MainViewModel_SyncResultsNetworkState_NoOpsSafelyOnLocalAndUnsubscribesOnDispose()
    {
        using var model = new MainViewModel(_settingsPath, settingsSaveDebounceMs: 20);
        Assert.True(model.OpenMatchSetup(training: false));
        model.StartPreparedLocal(model.MatchSetup.BuildConfiguration());
        var battle = Assert.IsType<BattleViewModel>(model.Battle);

        // На локальном матче вызов не должен падать и не создаёт Results до финала.
        model.SyncResultsNetworkState();
        Assert.Null(model.Results);

        // После Dispose подписки на Battle сняты и повторные вызовы безопасны.
        model.Dispose();
        model.SyncResultsNetworkState();
        Assert.Null(model.Results);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task BattleViewModel_WhenAnyValueCommands_TrackLockInAndHandoffStateViaGeneratedBindings()
    {
        using var model = new MainViewModel(_settingsPath, settingsSaveDebounceMs: 20);
        Assert.True(model.OpenMatchSetup(training: false));
        model.StartPreparedLocal(model.MatchSetup.BuildConfiguration());
        var battle = Assert.IsType<BattleViewModel>(model.Battle);

        // ReactiveUI.Binding WhenAnyValue генерирует interceptors для CanLockIn и CanAcceptHandoff.
        var wait = battle.ActionGroups.SelectMany(g => g.Options).Single(o => o.Key == "wait");
        battle.SelectAction(wait);
        Assert.True(battle.CanLockIn);
        Assert.True(((System.Windows.Input.ICommand)battle.LockInCommand).CanExecute(null));
        Assert.False(((System.Windows.Input.ICommand)battle.AcceptHandoffCommand).CanExecute(null));

        await battle.LockInAsync();
        Assert.True(battle.CanAcceptHandoff);
        Assert.True(((System.Windows.Input.ICommand)battle.AcceptHandoffCommand).CanExecute(null));
        Assert.False(((System.Windows.Input.ICommand)battle.LockInCommand).CanExecute(null));

        battle.AcceptHandoff();
        Assert.False(battle.CanAcceptHandoff);
        Assert.False(((System.Windows.Input.ICommand)battle.AcceptHandoffCommand).CanExecute(null));

        battle.Dispose();
    }

    private static async Task SubmitWait(BattleViewModel battle)
    {
        var wait = battle.ActionGroups.SelectMany(group => group.Options).Single(option => option.Key == "wait");
        battle.SelectAction(wait);
        Assert.True(battle.CanLockIn);
        await battle.LockInAsync();
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "KAGEYOMI.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("Repository root not found.");
    }

    public void Dispose()
    {
        if (File.Exists(_settingsPath)) File.Delete(_settingsPath);
        if (File.Exists(_settingsPath + ".tmp")) File.Delete(_settingsPath + ".tmp");
    }
}
