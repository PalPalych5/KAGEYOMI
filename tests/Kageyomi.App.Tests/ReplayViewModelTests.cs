using Kageyomi.App.Multiplayer;
using Kageyomi.App.ViewModels;
using Kageyomi.Core;
using Xunit;

namespace Kageyomi.App.Tests;

public sealed class ReplayViewModelTests
{
    [Fact]
    public async Task FinishedMatchCanBeReplayedWithoutChangingBattle()
    {
        var session = new LocalMatchSession(timeLimitFrames: 4);
        await using var adapter = new LocalBattleSessionAdapter(session);
        Assert.Null(adapter.GetMatchRecordCopy());

        var window = session.CurrentWindow!;
        Assert.True(session.SubmitChoice(window.TurnIndex, window.FrameIndex,
            PlayerId.Player1, DecisionChoice.StartMove("wait")).IsValid);
        Assert.True(session.AcceptHandoff());
        Assert.True(session.SubmitChoice(window.TurnIndex, window.FrameIndex,
            PlayerId.Player2, DecisionChoice.StartMove("wait")).IsValid);
        await session.ResolveAsync();

        var record = Assert.IsType<MatchRecord>(adapter.GetMatchRecordCopy());
        var final = session.Snapshot;
        var replay = new ReplayViewModel(record, "Blue", "Red");
        Assert.Equal(0, replay.Frame);
        Assert.Equal(5, replay.FrameCount);
        Assert.Equal("Blue", replay.BlueFighter.Name);
        Assert.Equal("Red", replay.RedFighter.Name);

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

        Assert.Same(final, session.Snapshot);
        Assert.True(session.IsFinished);
        var reopened = new ReplayViewModel(Assert.IsType<MatchRecord>(adapter.GetMatchRecordCopy()));
        Assert.Equal(0, reopened.Frame);
        Assert.Equal(1, reopened.SpeedIndex);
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
