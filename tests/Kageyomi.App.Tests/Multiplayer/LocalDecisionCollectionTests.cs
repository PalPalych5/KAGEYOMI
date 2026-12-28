using Kageyomi.App.Multiplayer;
using Xunit;

namespace Kageyomi.App.Tests.Multiplayer;

public sealed class LocalDecisionCollectionTests
{
    [Fact]
    public void TwoPlayersRequireHandoffAndKeepChoicesPrivateUntilCompletion()
    {
        var window = new LocalDecisionCollection<string, string>(["blue", "red"]);

        Assert.True(window.TryGetActivePlayer(out var active));
        Assert.Equal("blue", active);
        Assert.False(window.TryGetNextPlayer(out _));
        Assert.False(window.AcceptHandoff());
        Assert.False(window.TrySubmit("red", "jump"));
        Assert.False(window.TryGetCompletedDecisions(out var decisions));
        Assert.Null(decisions);

        Assert.True(window.TrySubmit("blue", "wait"));
        Assert.True(window.IsHandoff);
        Assert.False(window.CanSubmit);
        Assert.False(window.TryGetActivePlayer(out _));
        Assert.True(window.TryGetNextPlayer(out var next));
        Assert.Equal("red", next);
        Assert.False(window.TrySubmit("red", "jump"));
        Assert.False(window.TryGetCompletedDecisions(out decisions));
        Assert.Null(decisions);

        Assert.True(window.AcceptHandoff());
        Assert.False(window.AcceptHandoff());
        Assert.False(window.TryGetNextPlayer(out _));
        Assert.True(window.TryGetActivePlayer(out active));
        Assert.Equal("red", active);
        Assert.False(window.TrySubmit("blue", "step"));
        Assert.False(window.TryGetCompletedDecisions(out decisions));
        Assert.Null(decisions);
        Assert.True(window.TrySubmit("red", "jump"));

        Assert.True(window.IsComplete);
        Assert.False(window.IsHandoff);
        Assert.False(window.CanSubmit);
        Assert.False(window.TryGetActivePlayer(out _));
        Assert.False(window.TryGetNextPlayer(out _));
        Assert.False(window.TrySubmit("red", "wait"));
        Assert.True(window.TryGetCompletedDecisions(out decisions));
        Assert.Equal(2, decisions.Count);
        Assert.Equal("wait", decisions["blue"]);
        Assert.Equal("jump", decisions["red"]);
        var dictionary = Assert.IsType<IDictionary<string, string>>(decisions, exactMatch: false);
        Assert.Throws<NotSupportedException>(() => dictionary["blue"] = "step");
        Assert.Equal("wait", decisions["blue"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SingleRequiredPlayerCompletesWithoutHandoff(bool duplicateParticipant)
    {
        var window = new LocalDecisionCollection<int, string>(duplicateParticipant ? [0, 0] : [0]);

        Assert.True(window.TryGetActivePlayer(out var player));
        Assert.Equal(0, player);
        Assert.True(window.TrySubmit(player, "wait"));
        Assert.False(window.IsHandoff);
        Assert.False(window.AcceptHandoff());
        Assert.True(window.TryGetCompletedDecisions(out var decisions));
        Assert.Equal(new KeyValuePair<int, string>(0, "wait"), Assert.Single(decisions));
    }

    [Fact]
    public void EmptyWindowIsCompleteWithNoPlayerOrDecisions()
    {
        var window = new LocalDecisionCollection<int, string>([]);

        Assert.True(window.IsComplete);
        Assert.False(window.CanSubmit);
        Assert.False(window.IsHandoff);
        Assert.False(window.TryGetActivePlayer(out _));
        Assert.False(window.TryGetNextPlayer(out _));
        Assert.False(window.TrySubmit(0, "wait"));
        Assert.False(window.AcceptHandoff());
        Assert.True(window.TryGetCompletedDecisions(out var decisions));
        Assert.Empty(decisions);
    }
}
