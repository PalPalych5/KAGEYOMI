using System;
using System.Threading;
using Xunit;

namespace Kageyomi.App.Tests.Infrastructure;

public sealed class UiTestThreadTests
{
    [Fact]
    public void SynchronizationContext_AfterRunCompletes_IgnoresPostAndRejectsSend()
    {
        SynchronizationContext? captured = null;
        UiTestThread.Run(() => captured = SynchronizationContext.Current);

        Assert.NotNull(captured);

        bool executed = false;
        captured.Post(_ => executed = true, null);
        Assert.False(executed);

        Assert.Throws<InvalidOperationException>(() => captured.Send(_ => { }, null));
    }
}
