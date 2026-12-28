using Kageyomi.App.Models.Replay;
using Kageyomi.Core;
using Xunit;

namespace Kageyomi.App.Tests.Replay;

public sealed class ReplayControllerTests
{
    private static FrameSnapshot Frame(int frameIndex) => new()
    {
        FrameIndex = frameIndex,
        Player1 = new FighterSnapshot { Id = PlayerId.Player1 },
        Player2 = new FighterSnapshot { Id = PlayerId.Player2 }
    };

    private static MatchRecord Record(params int[] indices) => new()
    {
        InitialState = new GameState { FrameIndex = 10 },
        FrameSnapshots = [.. indices.Select(Frame)]
    };

    private static ReplayController Controller() =>
        new(Record(10, 11, 12, 13, 14), framesPerSecond: 20);

    [Fact]
    public void StartsPausedAtInitialFrame()
    {
        var replay = Controller();
        Assert.False(replay.IsPlaying);
        Assert.Equal(0, replay.Position);
        Assert.Equal(10, replay.CurrentFrame.FrameIndex);
        Assert.Empty(replay.Advance(TimeSpan.FromSeconds(1)));
    }

    [Theory]
    [InlineData(0.5, 1)]
    [InlineData(1.0, 2)]
    [InlineData(2.0, 4)]
    public void SpeedControlsProgressWithoutDroppingFrames(double speed, int expected)
    {
        var replay = Controller();
        replay.SetSpeed(speed);
        replay.Play();

        var frames = replay.Advance(TimeSpan.FromMilliseconds(100));

        Assert.Equal(expected, replay.Position);
        Assert.Equal(Enumerable.Range(11, expected), frames.Select(frame => frame.FrameIndex));
        for (int i = 0; i < expected; i++)
            Assert.Same(replay.Frames[i + 1], frames[i]);
    }

    [Fact]
    public void FractionalProgressSurvivesPauseAndSpeedChange()
    {
        var replay = Controller();
        replay.Play();
        Assert.Empty(replay.Advance(TimeSpan.FromMilliseconds(25)));
        replay.Pause();
        Assert.Empty(replay.Advance(TimeSpan.FromSeconds(5)));

        replay.SetSpeed(0.5);
        replay.Play();
        Assert.Single(replay.Advance(TimeSpan.FromMilliseconds(50)));
        Assert.Equal(11, replay.CurrentFrame.FrameIndex);
    }

    [Fact]
    public void SeekPausesAndClearsFractionalProgress()
    {
        var replay = Controller();
        replay.Play();
        replay.Advance(TimeSpan.FromMilliseconds(25));
        replay.Seek(2);

        Assert.False(replay.IsPlaying);
        Assert.Equal(12, replay.CurrentFrame.FrameIndex);
        replay.Play();
        Assert.Empty(replay.Advance(TimeSpan.FromMilliseconds(25)));
        Assert.Single(replay.Advance(TimeSpan.FromMilliseconds(25)));

        replay.Restart();
        Assert.False(replay.IsPlaying);
        Assert.Equal(10, replay.CurrentFrame.FrameIndex);
    }

    [Fact]
    public void EndStopsPlaybackAndRestartAllowsPlayingAgain()
    {
        var replay = Controller();
        replay.Play();
        Assert.Equal(4, replay.Advance(TimeSpan.FromSeconds(5)).Count);
        Assert.True(replay.IsAtEnd);
        Assert.False(replay.IsPlaying);
        replay.Play();
        Assert.False(replay.IsPlaying);
        Assert.Empty(replay.Advance(TimeSpan.FromSeconds(1)));

        replay.Restart();
        replay.Play();
        Assert.True(replay.IsPlaying);
        Assert.Single(replay.Advance(TimeSpan.FromMilliseconds(50)));
    }

    [Fact]
    public void SingleFrameRecordIsAlreadyAtEnd()
    {
        var replay = new ReplayController(Record(10), 20);
        replay.Play();
        Assert.True(replay.IsAtEnd);
        Assert.False(replay.IsPlaying);
        Assert.Equal(10, replay.CurrentFrame.FrameIndex);
    }

    [Fact]
    public void InvalidRecordsAndArgumentsAreRejected()
    {
        Assert.Throws<ArgumentException>(() => new ReplayController(Record(), 20));
        Assert.Throws<ArgumentException>(() => new ReplayController(Record(11), 20));
        Assert.Throws<ArgumentException>(() => new ReplayController(Record(10, 12), 20));
        Assert.Throws<ArgumentException>(() => new ReplayController(Record(10, 10), 20));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ReplayController(Record(10), 0));

        var replay = Controller();
        Assert.Throws<ArgumentOutOfRangeException>(() => replay.Seek(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => replay.Seek(replay.FrameCount));
        Assert.Throws<ArgumentOutOfRangeException>(() => replay.SetSpeed(double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => replay.SetSpeed(1.5));
        Assert.Throws<ArgumentOutOfRangeException>(() => replay.Advance(TimeSpan.FromTicks(-1)));
        Assert.Equal(0, replay.Position);
    }
}
