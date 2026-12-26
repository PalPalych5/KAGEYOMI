using Kageyomi.App.Models;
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
        await session.ResolveAsync(TestContext.Current.CancellationToken);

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

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task CombatChronicleDependsOnlyOnSelectedFrameAtEverySpeed(int speedIndex)
    {
        var record = await ReplayTestMatch.RecordContactAsync(120);
        var hit = record.FrameSnapshots.First(f => f.Events.Any(e => e.Type == CombatEventType.Hit));
        int afterHit = record.FrameSnapshots.First(f =>
            f.FrameIndex > hit.FrameIndex && f.Events.Count == 0).FrameIndex;

        var playback = new ReplayViewModel(record, "Blue", "Red");
        var seek = new ReplayViewModel(record, "Blue", "Red");

        void Verify(ReplayViewModel replay)
        {
            var expected = BattleHistoryFormatter.Format(record.FrameSnapshots.Take(replay.Frame + 1)
                .SelectMany(f => f.Events).ToArray(), "Blue", "Red");
            Assert.Equal(expected.ToArray(), replay.BattleHistory.ToArray());
            Assert.Equal(string.Join(" · ", expected.Select(e => $"{e.FrameIndex}: {e.PlainText}")),
                replay.EventText);
            Assert.All(replay.BattleHistory, entry => Assert.True(entry.FrameIndex <= replay.Frame));
        }

        seek.SeekPosition = afterHit;
        Assert.Contains(seek.BattleHistory, entry => entry.FrameIndex == hit.FrameIndex &&
            entry.Damage is > 0);
        Verify(seek);

        playback.SpeedIndex = speedIndex;
        playback.TogglePlayback();
        var tick = TimeSpan.FromTicks((TimeSpan.TicksPerSecond + SimulationConstants.FramesPerSecond - 1) /
            SimulationConstants.FramesPerSecond);
        for (int i = 0; playback.IsPlaying; i++)
        {
            Assert.True(i <= record.FrameSnapshots.Count * 2 + 2);
            playback.Advance(tick);
            seek.SeekPosition = playback.SeekPosition;
            Verify(playback);
            Assert.Equal(playback.BattleHistory.ToArray(), seek.BattleHistory.ToArray());
            Assert.Equal(playback.EventText, seek.EventText);
        }

        Assert.Equal(record.FrameSnapshots[^1].FrameIndex, playback.Frame);
        // Переход назад не оставляет событий финала и восстанавливает прежнюю хронику.
        playback.SeekPosition = afterHit;
        Verify(playback);
        Assert.DoesNotContain(playback.BattleHistory, e => e.FrameIndex > afterHit);
        playback.Restart();
        Verify(playback);
        Assert.Equal(0, playback.Frame);
        Assert.Empty(playback.BattleHistory);

        // Один большой tick может охватить много окон принятия решений.
        playback.TogglePlayback();
        playback.Advance(TimeSpan.FromSeconds(10));
        Verify(playback);
        Assert.Equal(record.FrameSnapshots[^1].FrameIndex, playback.Frame);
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
