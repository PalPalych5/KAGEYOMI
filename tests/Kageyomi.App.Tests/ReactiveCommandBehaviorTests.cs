using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using Kageyomi.App.Models;
using Kageyomi.App.Multiplayer;
using Kageyomi.App.ViewModels;
using ReactiveUI;
using ReactiveUI.Binding;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Concurrency;
using Xunit;

namespace Kageyomi.App.Tests;

public sealed class ReactiveCommandBehaviorTests
{
    private static BattleViewModel CreateBattle() => new(
        () => new LocalMatchSession(),
        () => new FramePlaybackController((_, _) => Task.CompletedTask),
        "Синий", "Красный");

    private static ActionOption FindAction(BattleViewModel battle, string key) =>
        battle.ActionGroups.SelectMany(g => g.Options).Single(o => o.Key == key);

    [Fact]
    public void BattleCommands_ExecuteViaSubscribeSafe_AndUpdateCanExecuteViaWhenAnyValue()
    {
        var battle = CreateBattle();
        try
        {
            var canLockInHistory = new List<bool>();
            using var canLockInSub = battle.WhenAnyValue(vm => vm.CanLockIn)
                .SubscribeSafe(canLockInHistory.Add);

            Assert.False(battle.CanLockIn);

            var wait = FindAction(battle, "wait");
            battle.SelectActionCommand.Execute(wait).SubscribeSafe(_ => { }, _ => { });

            Assert.Equal("wait", battle.SelectedAction?.Key);
            Assert.True(battle.CanLockIn);
            Assert.Contains(true, canLockInHistory);

            battle.LockInCommand.Execute().SubscribeSafe(_ => { }, _ => { });
            Assert.True(battle.IsHandoff || battle.IsRedActive);

            battle.RestartMatchCommand.Execute().SubscribeSafe(_ => { }, _ => { });
            Assert.True(battle.IsBlueActive);
            Assert.Null(battle.SelectedAction);
            Assert.False(battle.CanLockIn);
        }
        finally
        {
            battle.Stop();
        }
    }

    [Fact]
    public void SubscribeSafe_Disposal_StopsSubsequentWhenAnyValueNotifications()
    {
        var battle = CreateBattle();
        try
        {
            var values = new List<bool>();
            var sub = battle.WhenAnyValue(vm => vm.CanLockIn)
                .SubscribeSafe(values.Add);

            int countBeforeDispose = values.Count;
            Assert.True(countBeforeDispose >= 1);

            sub.Dispose();

            battle.SelectAction(FindAction(battle, "wait"));
            Assert.True(battle.CanLockIn);
            Assert.Equal(countBeforeDispose, values.Count);
        }
        finally
        {
            battle.Stop();
        }
    }

    [Fact]
    public void ReactiveCommand_Exception_IsRoutedToThrownExceptions_WhenInvokedViaSubscribeSafe()
    {
        var caught = new List<Exception>();
        var command = ReactiveCommand.Create<RxVoid, RxVoid>(
            _ => throw new InvalidOperationException("boom"),
            outputScheduler: ImmediateSequencer.Instance);

        using var errorSub = command.ThrownExceptions.SubscribeSafe(caught.Add);
        using var execSub = command.Execute(RxVoid.Default).SubscribeSafe(_ => { }, _ => { });

        // Passing an onError handler prevents SubscribeSafe from rethrowing the execution stream's
        // OnError back into StartSignal.Run, so ReactiveCommand delivers the error to
        // ThrownExceptions exactly once without masking it.
        var ex = Assert.Single(caught);
        Assert.IsType<InvalidOperationException>(ex);
        Assert.Equal("boom", ex.Message);
    }

    [Fact]
    public void ReactiveCommand_Exception_ViaICommandExecute_IsDeliveredOnceToThrownExceptions()
    {
        var caught = new List<Exception>();
        var command = ReactiveCommand.Create<RxVoid, RxVoid>(
            _ => throw new InvalidOperationException("icmd-boom"),
            outputScheduler: ImmediateSequencer.Instance);

        using var errorSub = command.ThrownExceptions.SubscribeSafe(caught.Add);
        ((ICommand)command).Execute(null);

        var ex = Assert.Single(caught);
        Assert.IsType<InvalidOperationException>(ex);
        Assert.Equal("icmd-boom", ex.Message);
    }

    [Fact]
    public void ReactiveCommand_Execute_CompletesOnceWithoutLeakingSubscription()
    {
        var executed = 0;
        var completed = 0;
        var command = ReactiveCommand.Create<RxVoid, RxVoid>(
            _ =>
            {
                executed++;
                return RxVoid.Default;
            },
            outputScheduler: ImmediateSequencer.Instance);

        using var sub = command.Execute(RxVoid.Default)
            .SubscribeSafe(_ => { }, _ => { }, () => completed++);

        Assert.Equal(1, executed);
        Assert.Equal(1, completed);
    }

    [Fact]
    public void SubscribeSafe_WithoutErrorHandler_RethrowsOnErrorFromPlainObservable()
    {
        var observable = new FailingObservable<int>(new InvalidOperationException("plain-boom"));

        var ex = Assert.Throws<InvalidOperationException>(() =>
            observable.SubscribeSafe(_ => { }));

        Assert.Equal("plain-boom", ex.Message);
    }

    private sealed class FailingObservable<T>(Exception error) : IObservable<T>
    {
        public IDisposable Subscribe(IObserver<T> observer)
        {
            observer.OnError(error);
            return EmptyDisposable.Instance;
        }
    }

    private sealed class EmptyDisposable : IDisposable
    {
        public static readonly EmptyDisposable Instance = new();
        public void Dispose() { }
    }
}
