using Kageyomi.App.Multiplayer;
using Kageyomi.App.ViewModels;
using Kageyomi.Core;
using Xunit;

namespace Kageyomi.App.Tests;

public sealed class ReplayViewModelTests
{
    private static Task SubmitWait(BattleViewModel battle)
    {
        battle.SelectAction(battle.ActionGroups.SelectMany(g => g.Options).Single(a => a.Key == "wait"));
        Assert.True(battle.CanLockIn);
        return battle.LockInAsync();
    }

    [Fact]
    public async Task FinishedMatchCanBeReplayedWithoutChangingBattle()
    {
        var battle = new BattleViewModel(
            () => new LocalMatchSession(timeLimitFrames: 4),
            () => new FramePlaybackController((_, _) => Task.CompletedTask));

        Assert.False(battle.CanWatchReplay);
        Assert.Null(battle.CreateReplay());

        await SubmitWait(battle);
        Assert.False(battle.CanWatchReplay);
        battle.AcceptHandoff();
        await SubmitWait(battle);

        Assert.True(battle.CanWatchReplay);
        var replay = Assert.IsType<ReplayViewModel>(battle.CreateReplay());
        Assert.Equal(0, replay.Frame);
        Assert.Equal(5, replay.FrameCount);
        Assert.Equal(4, battle.Frame);
        Assert.Equal("00:00", battle.Timer);

        replay.TogglePlayback();
        Assert.True(replay.IsPlaying);
        replay.SeekPosition = replay.SeekPosition; // Обратная связь привязки не останавливает повтор.
        Assert.True(replay.IsPlaying);
        replay.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal(4, replay.Frame);
        Assert.Equal("00:00", replay.Timer);
        Assert.False(replay.IsPlaying);
        Assert.False(replay.CanPlay);
        Assert.NotEmpty(replay.EventText);

        replay.SeekPosition = 1;
        Assert.Equal(1, replay.Frame);
        Assert.Equal(1, replay.VisualFrame.FrameIndex);
        Assert.Empty(replay.EventText);
        Assert.True(replay.CanPlay);
        Assert.False(replay.IsPlaying);

        replay.SpeedIndex = 2;
        replay.TogglePlayback();
        replay.Pause();
        replay.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(1, replay.Frame);
        replay.Restart();
        Assert.Equal(0, replay.Frame);
        Assert.Equal(2, replay.SpeedIndex);
        Assert.False(replay.IsPlaying);

        Assert.Equal(4, battle.Frame);
        Assert.True(battle.IsMatchFinished);
        var reopened = Assert.IsType<ReplayViewModel>(battle.CreateReplay());
        Assert.Equal(0, reopened.Frame);
        Assert.Equal(1, reopened.SpeedIndex);

        battle.RestartMatch();
        Assert.False(battle.CanWatchReplay);
        Assert.Null(battle.CreateReplay());
    }

    [Fact]
    public void SingleFrameReplayCannotAdvanceOrSeekOutsideRecord()
    {
        var engine = new SimulationEngine();
        var state = engine.CreateInitialState();
        var replay = new ReplayViewModel(new MatchRecord
        {
            InitialState = state,
            FrameSnapshots = new[] { engine.CreateSnapshot(state) }
        });

        Assert.False(replay.CanSeek);
        Assert.False(replay.CanPlay);
        replay.SeekPosition = 100;
        replay.TogglePlayback();
        replay.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(0, replay.Frame);
        Assert.False(replay.IsPlaying);
        replay.Restart();
        Assert.Equal(0, replay.Frame);
    }
}
