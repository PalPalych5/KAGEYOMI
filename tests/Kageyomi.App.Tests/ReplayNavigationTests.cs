using Kageyomi.App.ViewModels;
using Kageyomi.Core;
using Xunit;

namespace Kageyomi.App.Tests;

public sealed class ReplayNavigationTests
{
    [Fact]
    public async Task LocalResultsOpenPauseCloseAndReopenReplayWithoutChangingMatch()
    {
        var path = Path.Combine(Path.GetTempPath(), $"kageyomi-replay-{Guid.NewGuid():N}", "settings.json");
        try
        {
            using var model = new MainViewModel(path);
            model.StartPreparedLocal(timeLimitFrames: 4);
            var battle = Assert.IsType<BattleViewModel>(model.Battle);

            Assert.False(model.TryShowFinishedMatchResults());
            Assert.False(model.TryOpenReplay());
            await SubmitWait(battle);
            battle.AcceptHandoff();
            await SubmitWait(battle);

            Assert.True(battle.IsMatchFinished);
            var final = battle.Snapshot;
            Assert.True(model.TryShowFinishedMatchResults());
            var results = Assert.IsType<ResultsViewModel>(model.Results);
            Assert.True(results.CanReplay);
            Assert.Equal(AppScreen.Results, model.CurrentScreen);
            Assert.True(model.TryOpenReplay());
            Assert.Equal(AppScreen.Replay, model.CurrentScreen);
            Assert.True(model.IsContentScreenVisible);
            Assert.False(model.IsBattleVisible);
            Assert.False(model.TryOpenReplay());

            var replay = Assert.IsType<ReplayViewModel>(model.Replay);
            Assert.Equal(0, replay.Frame);
            Assert.Equal(5, replay.FrameCount);
            Assert.Equal(results.PlayerOneName, replay.BlueFighter.Name);

            replay.SpeedIndex = 2;
            replay.TogglePlayback();
            var shown = new List<int>();
            replay.Advance(TimeSpan.FromSeconds(1), frame => shown.Add(frame.FrameIndex));
            Assert.Equal(new[] { 1, 2, 3, 4 }, shown);
            Assert.Equal(4, replay.Frame);
            Assert.False(replay.IsPlaying);

            replay.Restart();
            replay.TogglePlayback();
            Assert.True(replay.IsPlaying);
            Assert.True(model.CloseReplay());
            Assert.False(replay.IsPlaying);
            Assert.Null(model.Replay);
            Assert.Equal(AppScreen.Results, model.CurrentScreen);
            Assert.Same(results, model.Results);
            Assert.Same(final, battle.Snapshot);

            Assert.True(model.TryOpenReplay());
            var reopened = Assert.IsType<ReplayViewModel>(model.Replay);
            Assert.NotSame(replay, reopened);
            Assert.Equal(0, reopened.Frame);
            Assert.Equal(1, reopened.SpeedIndex);
            Assert.True(model.CloseReplay());

            battle.RestartMatch();
            model.DismissResults();
            Assert.Equal(AppScreen.Battle, model.CurrentScreen);
            Assert.Null(model.Results);
            Assert.Null(model.Replay);
            Assert.False(model.TryOpenReplay());
            Assert.False(battle.IsMatchFinished);
            Assert.Equal(0, battle.Frame);

            model.ReturnToMenu();
            Assert.Equal(AppScreen.MainMenu, model.CurrentScreen);
            Assert.Null(model.Battle);
        }
        finally
        {
            var directory = Path.GetDirectoryName(path)!;
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    private static async Task SubmitWait(BattleViewModel battle)
    {
        battle.SelectAction(battle.ActionGroups.SelectMany(group => group.Options)
            .Single(option => option.Key == "wait"));
        Assert.True(battle.CanLockIn);
        await battle.LockInAsync();
    }
}
