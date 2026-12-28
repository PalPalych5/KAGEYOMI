using System.Linq;
using System.Threading.Tasks;
using Kageyomi.App.Models;
using Kageyomi.App.Multiplayer;
using Kageyomi.App.ViewModels;
using Kageyomi.Core;
using Xunit;

namespace Kageyomi.App.Tests.Battle;

internal static class BattleTestFactory
{
    public static BattleViewModel Create(
        int timeLimit = SimulationConstants.DefaultMatchTimeLimitFrames,
        string? playerOneName = null,
        string? playerTwoName = null) =>
        new(
            () => new LocalMatchSession(timeLimitFrames: timeLimit),
            () => new FramePlaybackController((_, _) => Task.CompletedTask),
            playerOneName,
            playerTwoName);

    public static BattleViewModel Create(
        SimulationEngine engine,
        GameState? state = null,
        string? playerOneName = null,
        string? playerTwoName = null) =>
        new(
            () => state is null
                ? new LocalMatchSession(engine)
                : new LocalMatchSession(engine, state.Clone()),
            () => new FramePlaybackController((_, _) => Task.CompletedTask),
            playerOneName,
            playerTwoName);

    public static ActionOption FindAction(BattleViewModel battle, string key) =>
        battle.ActionGroups.SelectMany(group => group.Options).Single(option => option.Key == key);

    public static Task SubmitWaitAsync(BattleViewModel battle)
    {
        battle.SelectAction(FindAction(battle, "wait"));
        Assert.True(battle.CanLockIn);
        return battle.LockInAsync();
    }
}
