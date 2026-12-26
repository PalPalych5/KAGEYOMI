using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Kageyomi.App.Localization;
using Kageyomi.App.Models;
using Kageyomi.App.ViewModels;
using Xunit;

namespace Kageyomi.App.Tests;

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
    public void AllSixMainMenuEntriesAreEnabledAndWiredToNavigationHandlers()
    {
        var root = FindRepoRoot();
        var xaml = File.ReadAllText(Path.Combine(root, "src", "Kageyomi.App", "Views", "MainMenu", "MainMenuView.axaml"));
        var code = File.ReadAllText(Path.Combine(root, "src", "Kageyomi.App", "Views", "MainMenu", "MainMenuView.axaml.cs"));
        var window = File.ReadAllText(Path.Combine(root, "src", "Kageyomi.App", "Views", "MainWindow.axaml"));

        Assert.DoesNotContain("IsEnabled=\"False\"", xaml);
        foreach (var name in new[] { "LocalMatch", "HostMatchButton", "JoinMatchButton", "HowToPlayButton", "SettingsButton", "ExitButton" })
            Assert.Contains($"x:Name=\"{name}\"", xaml);

        foreach (var handler in new[]
                 {
                     "StartLocalRequested", "HostMatchRequested", "JoinMatchRequested",
                     "HowToPlayRequested", "SettingsRequested", "ExitRequested"
                 })
        {
            Assert.Contains(handler, code);
            Assert.Contains(handler + "=", window);
        }

        Assert.Contains("_enabledItems =", code);
        Assert.Contains("HostMatchButton, JoinMatchButton, HowToPlayButton", code);
        Assert.Equal(6, Kageyomi.App.Views.MainMenu.MainMenuLayout.ItemCount);
    }

    [Fact]
    public void TrainingIsExcludedFromUserNavigationButInfrastructureRemains()
    {
        var root = FindRepoRoot();
        var menuXaml = File.ReadAllText(Path.Combine(root, "src", "Kageyomi.App", "Views", "MainMenu", "MainMenuView.axaml"));
        var menuCode = File.ReadAllText(Path.Combine(root, "src", "Kageyomi.App", "Views", "MainMenu", "MainMenuView.axaml.cs"));
        var windowXaml = File.ReadAllText(Path.Combine(root, "src", "Kageyomi.App", "Views", "MainWindow.axaml"));
        var windowCode = File.ReadAllText(Path.Combine(root, "src", "Kageyomi.App", "Views", "MainWindow.axaml.cs"));

        Assert.DoesNotContain("TrainingButton", menuXaml);
        Assert.DoesNotContain("TrainingRequested", menuCode);
        Assert.DoesNotContain("TrainingRequested", windowXaml);
        Assert.DoesNotContain("OnOpenTraining", windowCode);
        Assert.Equal(6, Kageyomi.App.Views.MainMenu.MainMenuLayout.ItemCount);

        // Техническая инфраструктура тренировки сохранена для будущего полноценного режима.
        var model = new MainViewModel(_settingsPath);
        Assert.True(model.OpenMatchSetup(training: true));
        Assert.Equal(AppScreen.TrainingSetup, model.CurrentScreen);
        Assert.True(model.MatchSetup.IsTraining);
        var config = model.MatchSetup.BuildConfiguration();
        Assert.True(config.IsTraining);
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
