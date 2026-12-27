using Kageyomi.App.Multiplayer;
using Kageyomi.Core;
using Xunit;

namespace Kageyomi.App.Tests.Multiplayer;

public sealed class FramePlaybackControllerTests
{
    private static IReadOnlyList<FrameSnapshot> CreateFrames()
    {
        var engine = new SimulationEngine();
        var initial = engine.CreateInitialState();
        return engine.ApplyChoicesAndSimulate(initial,
        [
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("wait")),
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
        ]).FrameSnapshots;
    }

    [Fact]
    public async Task PublishesEveryRealCoreFrameInOrder()
    {
        var frames = CreateFrames();
        var delays = new List<TimeSpan>();
        var published = new List<FrameSnapshot>();
        var player = new FramePlaybackController((duration, token) =>
        {
            token.ThrowIfCancellationRequested();
            delays.Add(duration);
            return Task.CompletedTask;
        });

        await player.PlayAsync(frames, published.Add, TestContext.Current.CancellationToken);

        Assert.Equal(6, frames.Count);
        Assert.Equal(frames.Count, delays.Count);
        Assert.All(delays, delay => Assert.True(delay > TimeSpan.Zero));
        Assert.Equal(frames.ToArray(), published.ToArray());
        Assert.Equal(Enumerable.Range(1, 6), published.Select(f => f.FrameIndex));
        Assert.False(player.IsPlaying);
    }

    [Fact]
    public async Task PausedPlaybackWaitsForResume()
    {
        var frames = CreateFrames();
        var published = new List<FrameSnapshot>();
        var player = new FramePlaybackController((_, _) => Task.CompletedTask);
        player.SetPaused(true);

        var playback = player.PlayAsync(frames, published.Add, TestContext.Current.CancellationToken);
        Assert.True(player.IsPlaying);
        Assert.False(playback.IsCompleted);
        Assert.Empty(published);

        player.SetPaused(false);
        await playback.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.Equal(frames.ToArray(), published.ToArray());
        Assert.False(player.IsPaused);
        Assert.False(player.IsPlaying);
    }

    [Fact]
    public async Task PauseDuringFrameDelayPreventsPublication()
    {
        var frames = CreateFrames();
        FramePlaybackController? player = null;
        bool firstDelay = true;
        player = new FramePlaybackController((_, _) =>
        {
            if (firstDelay)
            {
                firstDelay = false;
                player!.SetPaused(true);
            }
            return Task.CompletedTask;
        });

        var published = new List<FrameSnapshot>();
        var playback = player.PlayAsync(frames, published.Add, TestContext.Current.CancellationToken);
        Assert.True(player.IsPaused);
        Assert.Empty(published);
        Assert.False(playback.IsCompleted);

        player.SetPaused(false);
        await playback.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(frames.ToArray(), published.ToArray());
    }

    [Fact]
    public async Task CancellationWhilePausedReleasesPlayback()
    {
        var player = new FramePlaybackController((_, _) => Task.CompletedTask);
        using var cancellation = new CancellationTokenSource();
        player.SetPaused(true);
        var published = new List<FrameSnapshot>();
        var playback = player.PlayAsync(CreateFrames(), published.Add, cancellation.Token);

        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => playback);

        Assert.Empty(published);
        Assert.False(player.IsPlaying);
    }

    [Fact]
    public async Task CancellationDuringPlaybackPreventsLaterFrames()
    {
        var frames = CreateFrames();
        var player = new FramePlaybackController((_, _) => Task.CompletedTask);
        using var cancellation = new CancellationTokenSource();
        var published = new List<FrameSnapshot>();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            player.PlayAsync(frames, frame =>
            {
                published.Add(frame);
                cancellation.Cancel();
            }, cancellation.Token));

        Assert.Same(frames[0], Assert.Single(published));
        Assert.False(player.IsPlaying);
    }

    [Fact]
    public async Task ConcurrentPlaybackIsRejected()
    {
        var player = new FramePlaybackController((_, _) => Task.CompletedTask);
        var frames = CreateFrames();
        player.SetPaused(true);
        using var cancellation = new CancellationTokenSource();
        var first = player.PlayAsync(frames, _ => { }, cancellation.Token);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            player.PlayAsync(frames, _ => { }, TestContext.Current.CancellationToken));
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        Assert.False(player.IsPlaying);
    }

    [Fact]
    public async Task RealSessionAndPlaybackPreserveAsymmetricWindows()
    {
        var session = new LocalMatchSession();
        var player = new FramePlaybackController((_, _) => Task.CompletedTask);
        var frames = new List<FrameSnapshot>();
        var window = session.CurrentWindow!;

        Assert.True(session.SubmitChoice(window.TurnIndex, window.FrameIndex,
            PlayerId.Player1, DecisionChoice.StartMove("step", MoveDirection.Forward)).IsValid);
        Assert.True(session.AcceptHandoff());
        Assert.True(session.SubmitChoice(window.TurnIndex, window.FrameIndex,
            PlayerId.Player2, DecisionChoice.StartMove("wait")).IsValid);

        var first = await session.ResolveAsync(TestContext.Current.CancellationToken);
        await player.PlayAsync(first.FrameSnapshots, frames.Add, TestContext.Current.CancellationToken);
        Assert.Same(session.Snapshot, frames[^1]);
        Assert.Equal(6, frames[^1].FrameIndex);
        Assert.Equal(PlayerId.Player2, session.ActivePlayer);

        window = session.CurrentWindow!;
        Assert.True(session.SubmitChoice(window.TurnIndex, window.FrameIndex,
            PlayerId.Player2, DecisionChoice.StartMove("wait")).IsValid);
        var second = await session.ResolveAsync(TestContext.Current.CancellationToken);
        await player.PlayAsync(second.FrameSnapshots, frames.Add, TestContext.Current.CancellationToken);

        Assert.Equal(Enumerable.Range(1, 10), frames.Select(f => f.FrameIndex));
        Assert.Same(session.Snapshot, frames[^1]);
        Assert.True(session.IsHandoff);
        Assert.False(session.CanSubmit);
        Assert.Null(session.ActivePlayer);
        Assert.Equal(PlayerId.Player1, session.NextPlayer);

        Assert.True(session.AcceptHandoff());
        Assert.False(session.IsHandoff);
        Assert.True(session.CanSubmit);
        Assert.Equal(PlayerId.Player1, session.ActivePlayer);
    }
}
