using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Kageyomi.App.Models;
using Kageyomi.App.Multiplayer;
using Kageyomi.App.ViewModels;
using Kageyomi.Core;
using Xunit;

namespace Kageyomi.App.Tests;

/// <summary>
/// Сквозная проверка контекстного интерфейса в реальных матчах через
/// LocalMatchSession и BattleViewModel, без синтетических подмен состояния.
/// </summary>
public sealed class BattleContextUxTests
{
    private sealed class RealMatch
    {
        public LocalMatchSession Session { get; } = new(new SimulationEngine());

        public BattleViewModel Battle { get; }

        public RealMatch()
        {
            Battle = new BattleViewModel(
                () => Session,
                () => new FramePlaybackController((_, _) => Task.CompletedTask),
                "Ая",
                "Рэн");
        }

        public void AcceptHandoffIfNeeded()
        {
            if (Battle.IsHandoff)
                Battle.AcceptHandoff();
        }

        public ActionOption FindAction(string key) =>
            Battle.ActionGroups.SelectMany(group => group.Options).Single(option => option.Key == key);

        public PlayerId ActivePlayer => Battle.IsSecondPlayer ? PlayerId.Player2 : PlayerId.Player1;

        public IReadOnlyList<DecisionReason> ActiveReasons =>
            Session.CurrentWindow!.GetPrompt(ActivePlayer)!.Reasons;

        public async Task LockAsync()
        {
            Assert.True(Battle.CanLockIn, $"Выбор недоступен для подтверждения: {Battle.ConfirmationHelp}");
            await Battle.LockInAsync();
            Assert.Null(Battle.TurnError);
        }

        public void SelectMovement(string key, bool forward, int level)
        {
            Battle.SelectAction(FindAction(key));
            SelectPosition(forward, level);
        }

        public void SelectPosition(bool forward, int level)
        {
            bool pointsLeft = forward ? Battle.IsFacingLeft : !Battle.IsFacingLeft;
            Battle.SelectedPosition = Battle.MovementPositions.Single(position =>
                !position.IsNeutral &&
                position.PointsLeft == pointsLeft &&
                position.Intensity?.Level == level);
        }

        public async Task SubmitWaitAsync()
        {
            Battle.SelectAction(FindAction("wait"));
            await LockAsync();
        }

        public async Task PrepareCloseForP1Async()
        {
            for (int step = 0; step < 30; step++)
            {
                AcceptHandoffIfNeeded();
                Assert.True(Battle.CanEdit, "Нет активного окна при сближении P1.");
                var active = ActivePlayer;
                var reasons = ActiveReasons;
                int distance = Math.Abs(Session.Snapshot.Player2.Position.X - Session.Snapshot.Player1.Position.X);
                if (active == PlayerId.Player1 && reasons.Contains(DecisionReason.Ready) && distance <= 1300)
                    return;

                if (active == PlayerId.Player2)
                    await SubmitWaitAsync();
                else if (distance > 1300 && FindAction("dash").IsAvailable)
                {
                    SelectMovement("dash", forward: true, level: 3);
                    await LockAsync();
                }
                else
                    await SubmitWaitAsync();
            }
            throw new InvalidOperationException("P1 не сблизился за отведённые ходы.");
        }

        public async Task PrepareCloseForP2Async()
        {
            for (int step = 0; step < 30; step++)
            {
                AcceptHandoffIfNeeded();
                Assert.True(Battle.CanEdit, "Нет активного окна при сближении P2.");
                var active = ActivePlayer;
                var reasons = ActiveReasons;
                int distance = Math.Abs(Session.Snapshot.Player2.Position.X - Session.Snapshot.Player1.Position.X);
                if (active == PlayerId.Player2 && reasons.Contains(DecisionReason.Ready) && distance <= 1300)
                    return;

                if (active == PlayerId.Player1)
                    await SubmitWaitAsync();
                else if (distance > 1300 && FindAction("dash").IsAvailable)
                {
                    SelectMovement("dash", forward: true, level: 3);
                    await LockAsync();
                }
                else
                    await SubmitWaitAsync();
            }
            throw new InvalidOperationException("P2 не сблизился за отведённые ходы.");
        }

        public async Task AdvanceToP1ReadyAsync()
        {
            for (int step = 0; step < 40; step++)
            {
                AcceptHandoffIfNeeded();
                Assert.True(Battle.CanEdit, "Нет активного окна при ожидании готовности P1.");
                var active = ActivePlayer;
                var reasons = ActiveReasons;
                if (active == PlayerId.Player1 && reasons.Contains(DecisionReason.Ready))
                    return;

                if (active == PlayerId.Player2)
                {
                    Assert.True(FindAction("wait").IsAvailable || Battle.Hold.IsAvailable);
                    if (FindAction("wait").IsAvailable)
                        await SubmitWaitAsync();
                    else
                    {
                        Battle.SelectAction(Battle.Hold);
                        await LockAsync();
                    }
                }
                else if (reasons.Contains(DecisionReason.FreeCancelOpportunity) ||
                         reasons.Contains(DecisionReason.HitReaction) ||
                         reasons.Contains(DecisionReason.BurstOpportunity))
                {
                    Assert.True(Battle.Hold.IsAvailable);
                    Battle.SelectAction(Battle.Hold);
                    await LockAsync();
                }
                else
                {
                    await SubmitWaitAsync();
                }
            }
            throw new InvalidOperationException("P1 не перешёл в Ready.");
        }

        public async Task ReachP1FreeCancelAsync(bool stepForward, int level)
        {
            Battle.SelectAction(FindAction("step"));
            SelectPosition(stepForward, level);
            Assert.True(Battle.CanArmCancel);
            Battle.ArmCancel = true;
            await LockAsync();

            for (int step = 0; step < 30; step++)
            {
                AcceptHandoffIfNeeded();
                Assert.True(Battle.CanEdit, "Нет активного окна перед окном отмены.");
                var active = ActivePlayer;
                var reasons = ActiveReasons;
                if (active == PlayerId.Player1 && reasons.Contains(DecisionReason.FreeCancelOpportunity))
                    return;

                if (active == PlayerId.Player2)
                    await SubmitWaitAsync();
                else if (Battle.Hold.IsAvailable)
                {
                    Battle.SelectAction(Battle.Hold);
                    await LockAsync();
                }
                else
                    await SubmitWaitAsync();
            }
            throw new InvalidOperationException("Окно отмены P1 не открылось.");
        }

        public async Task CompleteSameWindowAsync()
        {
            var window = Session.CurrentWindow!;
            int turn = window.TurnIndex;
            int frame = window.FrameIndex;
            for (int step = 0; step < 4; step++)
            {
                var current = Session.CurrentWindow;
                if (current is null || current.TurnIndex != turn || current.FrameIndex != frame)
                    return;

                AcceptHandoffIfNeeded();
                Assert.True(Battle.CanEdit, "Ожидался ввод второго участника окна.");
                await SubmitWaitAsync();
            }
            throw new InvalidOperationException("Окно решений не завершилось.");
        }
    }

    [Fact]
    public async Task RealMatchFreeCancelUsesClearLabelsAndSpendsOnlyOnCancel()
    {
        var match = new RealMatch();
        try
        {
            await match.PrepareCloseForP1Async();
            await match.ReachP1FreeCancelAsync(stepForward: false, level: 3);

            var battle = match.Battle;
            Assert.Equal("Отмена приёма", battle.DecisionCardTitle);
            Assert.Equal("Выберите новый приём", battle.DecisionCardExplanation);
            Assert.Equal("Стоимость: 1 заряд", battle.DecisionCardCost);
            Assert.DoesNotContain(battle.ContextActions, action => action.Key == "free-cancel");
            Assert.Equal(5, battle.ContextActions.Count);
            Assert.True(battle.Hold.IsAvailable);
            Assert.Equal("Оставить приём", battle.Hold.Name);
            Assert.Contains("заряд отмены сохранится", battle.Hold.Description);
            Assert.False(battle.IsDiAvailable);
            Assert.Contains("только при самой отмене", battle.CancelMarkHelp);
            Assert.Contains("отметка «Отмена приёма» и «Оставить приём» заряд не тратят", battle.CancelMarkHelp);
            Assert.Equal("Выберите новый приём", battle.ConfirmationHelp);

            var step = match.FindAction("step");
            Assert.Equal(ChoiceKind.FreeCancel, step.CoreChoice!.Kind);
            Assert.Equal("Стоимость: 1 заряд", step.ResourceCost);

            // Отказ от отмены не тратит заряд.
            battle.SelectAction(battle.Hold);
            Assert.True(battle.CanLockIn);
            Assert.Equal("Без расхода зарядов", battle.DecisionCardCost);
            Assert.Equal("Подтвердить: оставить приём, без расхода зарядов.", battle.ConfirmationHelp);
            await match.LockAsync();
            await match.CompleteSameWindowAsync();
            Assert.Equal(2, match.Session.Snapshot.Player1.FreeCancelCharges);
            Assert.DoesNotContain(battle.BattleHistory, entry => entry.EventText == "Отмена приёма");

            await match.AdvanceToP1ReadyAsync();
            await match.ReachP1FreeCancelAsync(stepForward: true, level: 3);

            Assert.Equal("Отмена приёма", battle.DecisionCardTitle);
            Assert.Equal("Выберите новый приём", battle.DecisionCardExplanation);
            Assert.Equal("Стоимость: 1 заряд", battle.DecisionCardCost);
            Assert.Equal("Оставить приём", battle.Hold.Name);

            var dash = match.FindAction("dash");
            Assert.Equal(ChoiceKind.FreeCancel, dash.CoreChoice!.Kind);
            Assert.Equal("Стоимость: 1 заряд", dash.ResourceCost);
            var stepOption = match.FindAction("step");
            Assert.Equal("Стоимость: 1 заряд", stepOption.ResourceCost);

            battle.SelectAction(stepOption);
            match.SelectPosition(forward: true, level: 3);
            Assert.True(battle.ShowParameters);
            Assert.True(battle.CanLockIn);
            Assert.Equal("Стоимость: 1 заряд", battle.DecisionCardCost);
            Assert.Equal("Подтвердить отмену приёма: стоимость 1 заряд.", battle.ConfirmationHelp);
            Assert.StartsWith("Отмена приёма:", battle.DecisionSummary);
            Assert.Contains("1 заряд", battle.DecisionSummary);

            await match.LockAsync();
            await match.CompleteSameWindowAsync();

            Assert.Equal(1, match.Session.Snapshot.Player1.FreeCancelCharges);
            Assert.Equal(1, battle.BlueFighter.FreeCancels);
            Assert.Contains(battle.BattleHistory, entry => entry.EventText == "Отмена приёма");
        }
        finally
        {
            match.Battle.Stop();
        }
    }

    [Fact]
    public async Task RealMatchHitCancelAndBurstShowDistinctPaidAndFreeContexts()
    {
        var match = new RealMatch();
        try
        {
            await match.PrepareCloseForP1Async();
            match.Battle.SelectAction(match.FindAction("quick-strike"));
            await match.LockAsync();

            for (int step = 0; step < 20; step++)
            {
                match.AcceptHandoffIfNeeded();
                Assert.True(match.Battle.CanEdit, "Ожидалось окно после попадания.");
                if (match.ActivePlayer == PlayerId.Player1 &&
                    match.ActiveReasons.Contains(DecisionReason.HitCancelOpportunity))
                    break;
                if (match.ActivePlayer == PlayerId.Player2)
                    await match.SubmitWaitAsync();
                else
                    throw new InvalidOperationException("Неожиданное окно до попадания.");
            }

            var battle = match.Battle;
            Assert.Equal("Продолжение серии", battle.DecisionCardTitle);
            Assert.Equal("Выберите новый приём", battle.DecisionCardExplanation);
            Assert.Equal("Без расхода зарядов", battle.DecisionCardCost);
            Assert.Equal("Оставить приём", battle.Hold.Name);
            Assert.Contains("Не прерывать приём", battle.Hold.Description);
            Assert.DoesNotContain(battle.ContextActions, action => action.Key == "free-cancel");
            Assert.False(battle.IsDiAvailable);

            var quick = match.FindAction("quick-strike");
            Assert.True(quick.IsAvailable);
            Assert.Equal(ChoiceKind.StartMove, quick.CoreChoice!.Kind);
            battle.SelectAction(quick);
            Assert.True(battle.CanLockIn);
            Assert.Equal("Без расхода зарядов", battle.DecisionCardCost);
            Assert.Equal("Подтвердить: новый приём после попадания, без расхода зарядов.", battle.ConfirmationHelp);
            Assert.StartsWith("Продолжение серии:", battle.DecisionSummary);

            battle.SelectAction(battle.Hold);
            Assert.True(battle.CanLockIn);
            await match.LockAsync();
            match.AcceptHandoffIfNeeded();
            Assert.True(battle.IsSecondPlayer);

            Assert.Equal("Получен удар", battle.DecisionCardTitle);
            Assert.Equal("Выберите реакцию", battle.DecisionCardExplanation);
            Assert.Null(battle.DecisionCardCost);
            Assert.Equal("Продолжить", battle.Hold.Name);
            Assert.Equal("Продолжить восстановление без изменения отбрасывания и без Всплеска.", battle.Hold.Description);
            Assert.True(battle.Di.IsAvailable);
            Assert.True(battle.IsDiAvailable);
            Assert.True(battle.Burst.IsAvailable);
            Assert.Contains("Всплеск", battle.Burst.ResourceCost);

            battle.SelectAction(battle.Burst);
            Assert.True(battle.CanLockIn);
            Assert.Contains("Всплеск", battle.DecisionCardCost);
            Assert.Contains("вся шкала", battle.ConfirmationHelp);
            await match.LockAsync();

            match.AcceptHandoffIfNeeded();
            Assert.True(battle.IsBlueActive);
            Assert.Equal("Получен удар", battle.DecisionCardTitle);
            Assert.Equal("Выберите реакцию", battle.DecisionCardExplanation);
            Assert.True(battle.IsDiAvailable);
            Assert.True(battle.Burst.IsAvailable);
            Assert.Equal("Продолжить", battle.Hold.Name);
            Assert.Equal(0, match.Session.Snapshot.Player2.BurstMeter);
            Assert.Equal(0, battle.RedFighter.BurstPercent);
            Assert.Equal(SimulationConstants.MaxBurstMeter, match.Session.Snapshot.Player1.BurstMeter);
            Assert.True(match.Session.Snapshot.Player1.HitstunFrames > 0);
            Assert.Contains(battle.BattleHistory, entry => entry.EventText == "Всплеск");

            battle.SelectAction(battle.Hold);
            Assert.True(battle.CanLockIn);
            Assert.Equal("Подтвердить: продолжить восстановление.", battle.ConfirmationHelp);
            await match.LockAsync();
            Assert.Null(battle.TurnError);
        }
        finally
        {
            match.Battle.Stop();
        }
    }

    [Fact]
    public async Task RealMatchHitReactionAllowsDiSelectionAndUpdatesTooltip()
    {
        var match = new RealMatch();
        try
        {
            await match.PrepareCloseForP1Async();
            match.Battle.SelectAction(match.FindAction("quick-strike"));
            await match.LockAsync();

            for (int step = 0; step < 20; step++)
            {
                match.AcceptHandoffIfNeeded();
                if (match.ActivePlayer == PlayerId.Player1 &&
                    match.ActiveReasons.Contains(DecisionReason.HitCancelOpportunity))
                    break;
                if (match.ActivePlayer == PlayerId.Player2)
                    await match.SubmitWaitAsync();
            }

            var battle = match.Battle;
            battle.SelectAction(battle.Hold);
            await match.LockAsync();
            match.AcceptHandoffIfNeeded();
            Assert.True(battle.IsSecondPlayer);
            Assert.Equal("Получен удар", battle.DecisionCardTitle);
            Assert.Equal("Выберите реакцию", battle.DecisionCardExplanation);

            var upLeft = BattleParameters.Di.Single(option => option.Name == "Вверх-влево");
            battle.DiSelection = upLeft;
            Assert.Equal(upLeft, battle.DiSelection);
            Assert.True(battle.CanLockIn);
            Assert.Equal("Подтвердить влияние на отбрасывание.", battle.ConfirmationHelp);
            await match.LockAsync();

            Assert.Equal(DIDirection.UpLeft, match.Session.Snapshot.Player2.DISelection);
            Assert.Equal(DIDirection.UpLeft, battle.RedFighter.DiSelection);
            Assert.Contains("Влияние на отбрасывание: Вверх-влево", battle.RedFighter.StatusTooltip);
        }
        finally
        {
            match.Battle.Stop();
        }
    }

    [Fact]
    public async Task RealMatchWakeupHidesUnavailableContinueAndOffersGetupAndTechRoll()
    {
        var match = new RealMatch();
        try
        {
            await match.PrepareCloseForP1Async();
            match.Battle.SelectAction(match.FindAction("sweep"));
            await match.LockAsync();

            var battle = match.Battle;
            bool reachedWakeup = false;
            for (int step = 0; step < 50; step++)
            {
                match.AcceptHandoffIfNeeded();
                Assert.True(battle.CanEdit, "Нет активного окна в сценарии падения.");

                var active = match.ActivePlayer;
                var reasons = match.ActiveReasons;
                bool p2Wakeup = match.Session.CurrentWindow!.GetPrompt(PlayerId.Player2)?.Reasons
                    .Contains(DecisionReason.Wakeup) == true;
                if (p2Wakeup)
                {
                    if (!battle.IsSecondPlayer)
                    {
                        await match.SubmitWaitAsync();
                        continue;
                    }
                    reachedWakeup = true;
                    break;
                }

                if (active == PlayerId.Player2 && reasons.Contains(DecisionReason.HitReaction))
                {
                    Assert.Equal("Получен удар", battle.DecisionCardTitle);
                    Assert.Equal("Выберите реакцию", battle.DecisionCardExplanation);
                    Assert.Equal("Продолжить", battle.Hold.Name);
                    Assert.Contains("Продолжить восстановление", battle.Hold.Description);
                    battle.SelectAction(battle.Hold);
                    await match.LockAsync();
                }
                else if (active == PlayerId.Player1)
                {
                    await match.SubmitWaitAsync();
                }
                else if (active == PlayerId.Player2 && reasons.Contains(DecisionReason.Ready))
                {
                    await match.SubmitWaitAsync();
                }
                else
                {
                    throw new InvalidOperationException("Неожиданное окно в сценарии подсечки.");
                }
            }

            Assert.True(reachedWakeup);
            Assert.Equal("Восстановление", battle.DecisionCardTitle);
            Assert.Equal("Выберите способ подъёма", battle.DecisionCardExplanation);
            Assert.Null(battle.DecisionCardCost);
            Assert.DoesNotContain(battle.ContextActions, action => action.Key == "free-cancel");
            Assert.False(battle.Hold.IsAvailable);
            Assert.Equal("Продолжить", battle.Hold.Name);
            Assert.Equal("Во время подъёма выберите «Подъём» или «Перекат».", battle.Hold.AvailabilityText);
            Assert.False(battle.Di.IsAvailable);
            Assert.False(battle.IsDiAvailable);
            Assert.True(battle.Getup.IsAvailable);
            Assert.Equal("Подъём", battle.Getup.Name);
            Assert.True(battle.TechRoll.IsAvailable);
            Assert.Equal("Перекат", battle.TechRoll.Name);

            battle.SelectAction(battle.Hold);
            Assert.Null(battle.InspectedAction);
            Assert.False(battle.CanLockIn);

            battle.SelectAction(battle.Getup);
            Assert.Same(battle.Getup, battle.SelectedAction);
            Assert.True(battle.CanLockIn);
            Assert.Equal("Подтвердить подъём.", battle.ConfirmationHelp);
            await match.LockAsync();
            Assert.Null(battle.TurnError);
        }
        finally
        {
            match.Battle.Stop();
        }
    }

    [Fact]
    public async Task RealMatchSecondPlayerFreeCancelIsSymmetric()
    {
        var match = new RealMatch();
        try
        {
            await match.PrepareCloseForP2Async();
            match.Battle.SelectAction(match.FindAction("step"));
            match.SelectPosition(forward: false, level: 3);
            Assert.True(match.Battle.CanArmCancel);
            match.Battle.ArmCancel = true;
            await match.LockAsync();

            var battle = match.Battle;
            bool reached = false;
            for (int step = 0; step < 40; step++)
            {
                match.AcceptHandoffIfNeeded();
                Assert.True(battle.CanEdit, "Нет активного окна у P2.");
                bool p2FreeCancel = match.Session.CurrentWindow!.GetPrompt(PlayerId.Player2)?.Reasons
                    .Contains(DecisionReason.FreeCancelOpportunity) == true;
                if (p2FreeCancel)
                {
                    if (!battle.IsSecondPlayer)
                    {
                        await match.SubmitWaitAsync();
                        continue;
                    }
                    reached = true;
                    break;
                }

                await match.SubmitWaitAsync();
            }

            Assert.True(reached);
            Assert.Equal("Отмена приёма", battle.DecisionCardTitle);
            Assert.Equal("Выберите новый приём", battle.DecisionCardExplanation);
            Assert.Equal("Стоимость: 1 заряд", battle.DecisionCardCost);
            Assert.Equal("Оставить приём", battle.Hold.Name);
            Assert.Contains("заряд отмены сохранится", battle.Hold.Description);
            Assert.DoesNotContain(battle.ContextActions, action => action.Key == "free-cancel");
            Assert.False(battle.IsDiAvailable);

            var wait = match.FindAction("wait");
            Assert.Equal(ChoiceKind.FreeCancel, wait.CoreChoice!.Kind);
            Assert.Equal("Стоимость: 1 заряд", wait.ResourceCost);
            battle.SelectAction(wait);
            Assert.True(battle.CanLockIn);
            Assert.Equal("Стоимость: 1 заряд", battle.DecisionCardCost);
            await match.LockAsync();
            await match.CompleteSameWindowAsync();

            Assert.Equal(1, match.Session.Snapshot.Player2.FreeCancelCharges);
            Assert.Equal(1, battle.RedFighter.FreeCancels);
            Assert.Contains(battle.BattleHistory, entry => entry.EventText == "Отмена приёма");
        }
        finally
        {
            match.Battle.Stop();
        }
    }
}
