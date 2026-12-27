using Kageyomi.App.Multiplayer;
using Kageyomi.Core;
using Xunit;

namespace Kageyomi.App.Tests.Replay;

/// <summary>Подготовка повтора через настоящую локальную сессию и авторитетные кадры Core.</summary>
internal static class ReplayTestMatch
{
    internal static async Task<MatchRecord> RecordContactAsync(int timeLimitFrames,
        string defenderAction = "wait", bool moveUntilTimeout = false)
    {
        var session = new LocalMatchSession(timeLimitFrames: timeLimitFrames);
        var step = DecisionChoice.StartMove("step", MoveDirection.Forward, MoveIntensity.High);
        await PlayWindow(session, step, step);
        await PlayWindow(session, DecisionChoice.StartMove("quick_strike"),
            DecisionChoice.StartMove(defenderAction));

        bool firstForward = false, secondForward = false;
        while (!session.IsFinished)
        {
            var window = session.CurrentWindow!;
            var firstReady = window.GetPrompt(PlayerId.Player1)?.Reasons.Contains(DecisionReason.Ready) == true;
            var secondReady = window.GetPrompt(PlayerId.Player2)?.Reasons.Contains(DecisionReason.Ready) == true;
            DecisionChoice first = firstReady ? DecisionChoice.StartMove("wait") : DecisionChoice.Continue();
            DecisionChoice second = secondReady ? DecisionChoice.StartMove("wait") : DecisionChoice.Continue();

            // В длинном тестовом матче чередуем движение в обе стороны после контакта,
            // чтобы измерять также последовательную проекцию шага, а не только Idle.
            if (moveUntilTimeout && firstReady && session.Snapshot.Player1.Grounded)
            {
                first = DecisionChoice.StartMove("step",
                    firstForward ? MoveDirection.Forward : MoveDirection.Backward, MoveIntensity.High);
                firstForward = !firstForward;
            }
            if (moveUntilTimeout && secondReady && session.Snapshot.Player2.Grounded)
            {
                second = DecisionChoice.StartMove("step",
                    secondForward ? MoveDirection.Forward : MoveDirection.Backward, MoveIntensity.High);
                secondForward = !secondForward;
            }

            var before = session.Snapshot.FrameIndex;
            await PlayWindow(session, first, second);
            Assert.True(session.Snapshot.FrameIndex > before);
        }

        var record = Assert.IsType<MatchRecord>(session.CompletedRecord);
        Assert.Same(record.FrameSnapshots[^1], session.Snapshot);
        return record;
    }

    private static async Task PlayWindow(LocalMatchSession session, DecisionChoice first, DecisionChoice second)
    {
        var window = session.CurrentWindow!;
        while (!session.CanResolve)
        {
            if (session.IsHandoff)
            {
                Assert.True(session.AcceptHandoff());
                continue;
            }

            var player = session.ActivePlayer!.Value;
            Assert.True(session.SubmitChoice(window.TurnIndex, window.FrameIndex, player,
                player == PlayerId.Player1 ? first : second).IsValid);
        }
        await session.ResolveAsync();
    }
}
