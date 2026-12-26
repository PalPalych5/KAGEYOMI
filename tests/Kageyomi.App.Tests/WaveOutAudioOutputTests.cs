using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Kageyomi.App.Audio;
using Xunit;

namespace Kageyomi.App.Tests;

public sealed class WaveOutAudioOutputTests
{
    private static readonly AudioFormat Format = new(8000, 1);

    private static WaveOutAudioOutput CreateOutput(
        FakeWaveOutNativeApi api,
        int bufferCount = 2,
        int shutdownTimeoutMilliseconds = 500) =>
        new(
            api,
            platformSupported: true,
            bufferCount: bufferCount,
            bufferMilliseconds: 5,
            waitTimeoutMilliseconds: 5,
            shutdownTimeoutMilliseconds: shutdownTimeoutMilliseconds);

    [Fact]
    public void ImmediateStartAndDisposeCanBeRepeatedWithoutCrashing()
    {
        for (int i = 0; i < 50; i++)
        {
            var api = new FakeWaveOutNativeApi();
            var source = new ZeroAudioSource();
            using var output = CreateOutput(api);
            bool started = output.TryStart(source, Format);
            output.Dispose();
            if (started)
            {
                Assert.Equal(api.OpenCalls, api.CloseCalls);
                Assert.Empty(api.Violations);
            }
            Assert.False(output.IsRunning);
        }
    }

    [Fact]
    public void ContinuousPlaybackContinuesBeyondInitialBufferFill()
    {
        var api = new FakeWaveOutNativeApi();
        var source = new ZeroAudioSource();
        using var output = CreateOutput(api, bufferCount: 3);

        Assert.True(output.TryStart(source, Format));
        Assert.True(
            SpinWait.SpinUntil(() => api.WriteCalls > 6, TimeSpan.FromSeconds(2)),
            $"Expected continuous writes, got {api.WriteCalls}.");
        Assert.True(output.IsRunning);
        Assert.Empty(api.Violations);

        output.Dispose();
        Assert.False(output.IsRunning);
        Assert.Equal(1, api.CloseCalls);
        Assert.Empty(api.Violations);
        var calls = api.CallsSnapshot();
        int reset = Array.IndexOf(calls, "reset");
        int close = Array.IndexOf(calls, "close");
        Assert.True(reset >= 0);
        Assert.True(close > reset);
        Assert.DoesNotContain("close", calls.Take(close));
    }

    [Fact]
    public void DisposeIsIdempotentAndReleasesBuffersAfterReset()
    {
        var api = new FakeWaveOutNativeApi { MarkDoneOnWrite = false };
        var output = CreateOutput(api, bufferCount: 2);
        Assert.True(output.TryStart(new ZeroAudioSource(), Format));
        Assert.True(SpinWait.SpinUntil(() => api.WriteCalls == 2, TimeSpan.FromSeconds(2)));
        Assert.Equal(0, api.UnprepareCalls);

        output.Dispose();
        output.Dispose();

        Assert.Equal(1, api.OpenCalls);
        Assert.Equal(1, api.CloseCalls);
        Assert.Equal(1, api.ResetCalls);
        Assert.Equal(2, api.UnprepareCalls);
        Assert.Equal(0, api.InQueueCount);
        Assert.Empty(api.Violations);
        var calls = api.CallsSnapshot();
        int reset = Array.LastIndexOf(calls, "reset");
        int close = Array.LastIndexOf(calls, "close");
        Assert.True(reset >= 0 && close > reset);
        Assert.All(
            calls.Select((call, index) => (call, index)).Where(item => item.call == "unprepare"),
            item => Assert.InRange(item.index, reset + 1, close - 1));
    }

    [Fact]
    public async Task DisposeDuringActiveRenderWaitsForRenderBeforeNativeCleanup()
    {
        var api = new FakeWaveOutNativeApi();
        var source = new BlockingAudioSource { BlockNextRender = true };
        bool resetWhileRendering = false;
        api.OnReset = () => resetWhileRendering |= source.IsRendering;
        var output = CreateOutput(api, shutdownTimeoutMilliseconds: 2000);

        try
        {
            Assert.True(output.TryStart(source, Format));
            Assert.True(source.WaitUntilEntered(TimeSpan.FromSeconds(2)));

            var disposeTask = Task.Run(output.Dispose, TestContext.Current.CancellationToken);
            await Task.Delay(50, TestContext.Current.CancellationToken);
            Assert.False(disposeTask.IsCompleted);

            source.Release();
            await disposeTask.WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);

            Assert.False(resetWhileRendering);
            Assert.Equal(1, api.CloseCalls);
            Assert.Empty(api.Violations);
            Assert.False(output.IsRunning);
        }
        finally
        {
            source.Release();
            output.Dispose();
        }
    }

    [Fact]
    public async Task ShutdownTimeoutReturnsWithoutUnsafeCleanupAndThreadCleansLater()
    {
        var api = new FakeWaveOutNativeApi();
        var source = new BlockingAudioSource { BlockNextRender = true };
        bool resetWhileRendering = false;
        api.OnReset = () => resetWhileRendering |= source.IsRendering;
        var output = CreateOutput(api, shutdownTimeoutMilliseconds: 60);

        try
        {
            Assert.True(output.TryStart(source, Format));
            Assert.True(source.WaitUntilEntered(TimeSpan.FromSeconds(2)));

            var watch = Stopwatch.StartNew();
            await Task.Run(output.Dispose, TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);
            watch.Stop();

            Assert.InRange(watch.ElapsedMilliseconds, 30, 1000);
            Assert.Equal(0, api.ResetCalls);
            Assert.Equal(0, api.CloseCalls);
            Assert.False(output.IsRunning);

            source.Release();
            Assert.True(
                SpinWait.SpinUntil(() => api.CloseCalls == 1, TimeSpan.FromSeconds(2)),
                "Render thread did not perform deferred cleanup.");
            Assert.False(resetWhileRendering);
            Assert.Empty(api.Violations);
            var calls = api.CallsSnapshot();
            int reset = Array.IndexOf(calls, "reset");
            int close = Array.IndexOf(calls, "close");
            Assert.True(reset >= 0 && close > reset);
        }
        finally
        {
            source.Release();
            output.Dispose();
        }
    }

    [Fact]
    public void StillPlayingUnprepareIsNotTreatedAsSuccess()
    {
        var api = new FakeWaveOutNativeApi
        {
            UnprepareStillPlayingRemaining = 1
        };
        var output = CreateOutput(api, bufferCount: 2);

        try
        {
            Assert.True(output.TryStart(new ZeroAudioSource(), Format));
            Assert.True(
                SpinWait.SpinUntil(() => api.CloseCalls == 1, TimeSpan.FromSeconds(2)),
                "Output did not stop safely after WAVERR_STILLPLAYING.");
            Assert.Equal(2, api.WriteCalls);
            Assert.Equal(1, api.ResetCalls);
            Assert.Equal(1, api.CloseCalls);
            Assert.Empty(api.Violations);
        }
        finally
        {
            output.Dispose();
        }
    }

    [Fact]
    public void StillPlayingAtCleanupRetainsBuffersAndDoesNotCloseDevice()
    {
        var api = new FakeWaveOutNativeApi
        {
            MarkDoneOnWrite = false,
            UnprepareStillPlayingRemaining = 1
        };
        var output = CreateOutput(api, bufferCount: 2);

        Assert.True(output.TryStart(new ZeroAudioSource(), Format));
        Assert.True(SpinWait.SpinUntil(() => api.WriteCalls == 2, TimeSpan.FromSeconds(2)));
        output.Dispose();

        Assert.Equal(1, api.ResetCalls);
        Assert.Equal(1, api.UnprepareCalls);
        Assert.Equal(0, api.CloseCalls);
        Assert.False(output.IsRunning);
        Assert.Empty(api.Violations);
    }

    [Fact]
    public void DisposeCalledFromRenderThreadDefersCleanupToThreadFinally()
    {
        var api = new FakeWaveOutNativeApi();
        var output = CreateOutput(api);
        var source = new DisposeOnRenderSource(output);

        Assert.True(output.TryStart(source, Format));
        Assert.True(
            SpinWait.SpinUntil(() => api.CloseCalls == 1, TimeSpan.FromSeconds(2)),
            "Render thread did not complete deferred cleanup.");
        output.Dispose();

        Assert.False(output.IsRunning);
        Assert.Equal(1, api.CloseCalls);
        Assert.Equal(1, api.ResetCalls);
        Assert.Empty(api.Violations);
    }

    [Theory]
    [InlineData(111)]
    public void OpenFailureDegradesWithoutCallingClose(uint openError)
    {
        var api = new FakeWaveOutNativeApi { OpenResult = openError };
        var output = CreateOutput(api);

        Assert.False(output.TryStart(new ZeroAudioSource(), Format));
        Assert.False(output.IsRunning);
        Assert.Equal(1, api.OpenCalls);
        Assert.Equal(0, api.PrepareCalls);
        Assert.Equal(0, api.WriteCalls);
        Assert.Equal(0, api.CloseCalls);
        output.Dispose();
        Assert.False(output.IsRunning);
    }

    [Fact]
    public void NativeOpenExceptionDegradesSafely()
    {
        var api = new FakeWaveOutNativeApi { ThrowOnOpen = true };
        using var output = CreateOutput(api);

        Assert.False(output.TryStart(new ZeroAudioSource(), Format));
        Assert.Equal(1, api.OpenCalls);
        Assert.Equal(0, api.CloseCalls);
    }

    [Fact]
    public void PrepareFailureStopsThreadAndCleansUp()
    {
        var api = new FakeWaveOutNativeApi { PrepareResult = 8 };
        using var output = CreateOutput(api);

        Assert.True(output.TryStart(new ZeroAudioSource(), Format));
        Assert.True(SpinWait.SpinUntil(() => api.CloseCalls == 1, TimeSpan.FromSeconds(2)));
        Assert.Equal(0, api.WriteCalls);
        Assert.Equal(1, api.ResetCalls);
        Assert.Empty(api.Violations);
    }

    [Fact]
    public void WriteFailureUnpreparesAndClosesPreparedBuffers()
    {
        var api = new FakeWaveOutNativeApi { WriteResult = 9 };
        using var output = CreateOutput(api);

        Assert.True(output.TryStart(new ZeroAudioSource(), Format));
        Assert.True(SpinWait.SpinUntil(() => api.CloseCalls == 1, TimeSpan.FromSeconds(2)));
        Assert.Equal(1, api.PrepareCalls);
        Assert.Equal(1, api.UnprepareCalls);
        var calls = api.CallsSnapshot();
        Assert.True(Array.IndexOf(calls, "reset") < Array.IndexOf(calls, "unprepare"));
        Assert.True(Array.IndexOf(calls, "unprepare") < Array.IndexOf(calls, "close"));
        Assert.Empty(api.Violations);
    }

    [Fact]
    public void ResetFailureRetainsNativeResourcesInsteadOfFreeingUnsafeBuffers()
    {
        var api = new FakeWaveOutNativeApi { MarkDoneOnWrite = false, ResetResult = 10 };
        var output = CreateOutput(api, bufferCount: 2);

        Assert.True(output.TryStart(new ZeroAudioSource(), Format));
        Assert.True(SpinWait.SpinUntil(() => api.WriteCalls == 2, TimeSpan.FromSeconds(2)));
        Assert.Equal(0, api.UnprepareCalls);
        output.Dispose();
        output.Dispose();

        Assert.Equal(1, api.OpenCalls);
        Assert.Equal(1, api.ResetCalls);
        Assert.Equal(0, api.UnprepareCalls);
        Assert.Equal(0, api.CloseCalls);
        Assert.Equal(2, api.InQueueCount);
        Assert.False(output.IsRunning);
        Assert.Empty(api.Violations);
    }

    [Fact]
    public void UnprepareFailureRetainsDeviceInsteadOfClosing()
    {
        var api = new FakeWaveOutNativeApi { UnprepareResult = 11 };
        var output = CreateOutput(api);

        Assert.True(output.TryStart(new ZeroAudioSource(), Format));
        Assert.True(SpinWait.SpinUntil(() => api.WriteCalls >= 2, TimeSpan.FromSeconds(2)));
        output.Dispose();

        Assert.Equal(1, api.ResetCalls);
        Assert.True(api.UnprepareCalls >= 1);
        Assert.Equal(0, api.CloseCalls);
        Assert.False(output.IsRunning);
    }

    [Fact]
    public void CloseFailureIsReportedWithoutThrowingOrDoubleClosing()
    {
        var api = new FakeWaveOutNativeApi { CloseResult = 12 };
        var output = CreateOutput(api);

        Assert.True(output.TryStart(new ZeroAudioSource(), Format));
        Assert.True(SpinWait.SpinUntil(() => api.WriteCalls >= 2, TimeSpan.FromSeconds(2)));
        output.Dispose();
        output.Dispose();

        Assert.Equal(1, api.ResetCalls);
        Assert.True(api.UnprepareCalls >= 1);
        Assert.Equal(1, api.CloseCalls);
        Assert.False(output.IsRunning);
    }

    [Fact]
    public void NativeExceptionsDuringCleanupAreContained()
    {
        var api = new FakeWaveOutNativeApi { ThrowOnReset = true };
        var output = CreateOutput(api);

        Assert.True(output.TryStart(new ZeroAudioSource(), Format));
        Assert.True(SpinWait.SpinUntil(() => api.WriteCalls >= 2, TimeSpan.FromSeconds(2)));
        output.Dispose();

        Assert.Equal(1, api.ResetCalls);
        Assert.Equal(0, api.CloseCalls);
        Assert.False(output.IsRunning);
    }

    [Fact]
    public void OpenPassesWaveFormatAndCallbackEventHandle()
    {
        var api = new FakeWaveOutNativeApi();
        using var output = CreateOutput(api);
        Assert.True(output.TryStart(new ZeroAudioSource(), new AudioFormat(8000, 1)));

        Assert.Equal(WaveOutNativeConstants.CallbackEvent, api.OpenFlags);
        Assert.NotEqual(IntPtr.Zero, api.CallbackHandle);
        var format = Assert.NotNull(api.LastFormat);
        Assert.Equal(1, format.FormatTag);
        Assert.Equal(1, format.Channels);
        Assert.Equal(8000u, format.SamplesPerSec);
        Assert.Equal(16000u, format.AvgBytesPerSec);
        Assert.Equal(2, format.BlockAlign);
        Assert.Equal(16, format.BitsPerSample);
        Assert.Equal(0, format.Size);
    }

    [Fact]
    public void CallbackEventSignalsManagedBufferCompletion()
    {
        var api = new FakeWaveOutNativeApi { MarkDoneOnWrite = false };
        using var output = new WaveOutAudioOutput(
            api,
            platformSupported: true,
            bufferCount: 2,
            bufferMilliseconds: 5,
            waitTimeoutMilliseconds: 1000,
            shutdownTimeoutMilliseconds: 1500);

        Assert.True(output.TryStart(new ZeroAudioSource(), Format));
        Assert.True(SpinWait.SpinUntil(() => api.WriteCalls == 2, TimeSpan.FromSeconds(2)));
        Assert.Equal(1, api.CompleteBuffers(1));
        Assert.Equal(1, api.CallbackSignals);

        var timeout = OperatingSystem.IsWindows()
            ? TimeSpan.FromMilliseconds(500)
            : TimeSpan.FromSeconds(3);
        Assert.True(
            SpinWait.SpinUntil(() => api.WriteCalls > 2, timeout),
            "Buffer reuse did not happen after completion signal.");
        Assert.Empty(api.Violations);
    }

    [Fact]
    public void PartialBufferCompletionReusesOnlyCompletedSlot()
    {
        var api = new FakeWaveOutNativeApi { MarkDoneOnWrite = false };
        using var output = new WaveOutAudioOutput(
            api,
            platformSupported: true,
            bufferCount: 3,
            bufferMilliseconds: 5,
            waitTimeoutMilliseconds: 5,
            shutdownTimeoutMilliseconds: 500);

        Assert.True(output.TryStart(new ZeroAudioSource(), Format));
        Assert.True(SpinWait.SpinUntil(() => api.WriteCalls == 3, TimeSpan.FromSeconds(2)));
        Assert.Equal(3, api.InQueueCount);

        Assert.Equal(1, api.CompleteBuffers(1));
        Assert.True(SpinWait.SpinUntil(() => api.WriteCalls == 4, TimeSpan.FromSeconds(2)));
        Assert.True(api.UnprepareCalls >= 1);
        Assert.Equal(3, api.InQueueCount);
        Assert.Empty(api.Violations);
    }

    [Fact]
    public async Task RepeatedTryStartCannotReinitializeDuringTeardown()
    {
        var api = new FakeWaveOutNativeApi { MarkDoneOnWrite = false };
        var output = CreateOutput(api, bufferCount: 2, shutdownTimeoutMilliseconds: 500);
        Assert.True(output.TryStart(new ZeroAudioSource(), Format));
        Assert.True(SpinWait.SpinUntil(() => api.WriteCalls == 2, TimeSpan.FromSeconds(2)));

        using var gate = new ManualResetEventSlim(false);
        var contenders = Enumerable.Range(0, 8)
            .Select(_ => Task.Run(() =>
            {
                gate.Wait();
                for (int i = 0; i < 20; i++)
                    output.TryStart(new ZeroAudioSource(), Format);
            }))
            .ToArray();
        gate.Set();
        output.Dispose();
        await Task.WhenAll(contenders).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.Equal(1, api.OpenCalls);
        Assert.InRange(api.CloseCalls, 0, 1);
        Assert.False(output.TryStart(new ZeroAudioSource(), Format));
        Assert.Equal(1, api.OpenCalls);
        Assert.Empty(api.Violations);
    }

    [Fact]
    public void TryStartAfterRenderFailureDoesNotReopenDevice()
    {
        var api = new FakeWaveOutNativeApi { WriteResult = 9 };
        using var output = CreateOutput(api);

        Assert.True(output.TryStart(new ZeroAudioSource(), Format));
        Assert.True(SpinWait.SpinUntil(() => api.CloseCalls == 1, TimeSpan.FromSeconds(2)));
        Assert.False(output.IsRunning);
        Assert.False(output.TryStart(new ZeroAudioSource(), Format));
        Assert.Equal(1, api.OpenCalls);
        Assert.Equal(1, api.CloseCalls);
    }

    [Fact]
    public async Task DisposeReturnsWithinTimeoutWhileOpenIsBlockedAndCleansUpAfterRelease()
    {
        var api = new FakeWaveOutNativeApi();
        using var blockedOpen = api.BlockCall("open");
        var output = CreateOutput(api, shutdownTimeoutMilliseconds: 60);

        try
        {
            var startTask = Task.Run(() => output.TryStart(new ZeroAudioSource(), Format));
            Assert.True(blockedOpen.WaitUntilEntered(TimeSpan.FromSeconds(2)));
            Assert.Equal(1, api.OpenCalls);

            var extraStarts = Enumerable.Range(0, 8)
                .Select(_ => Task.Run(() => output.TryStart(new ZeroAudioSource(), Format)))
                .ToArray();
            await Task.WhenAll(extraStarts).WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);
            Assert.All(extraStarts, task => Assert.False(task.Result));
            Assert.Equal(1, api.OpenCalls);

            var watch = Stopwatch.StartNew();
            output.Dispose();
            watch.Stop();

            Assert.True(watch.ElapsedMilliseconds < 1000, $"Dispose blocked for {watch.ElapsedMilliseconds} ms.");
            Assert.False(output.IsRunning);
            Assert.Equal(0, api.ResetCalls);
            Assert.Equal(0, api.CloseCalls);
            Assert.False(output.ResourcesReleased);

            blockedOpen.Release();
            Assert.False(await startTask.WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));
            Assert.True(
                SpinWait.SpinUntil(() => output.ResourcesReleased, TimeSpan.FromSeconds(2)),
                "Deferred cleanup did not finish after waveOutOpen returned.");
            Assert.Equal(1, api.OpenCalls);
            Assert.Equal(1, api.ResetCalls);
            Assert.Equal(1, api.CloseCalls);
            Assert.False(output.TryStart(new ZeroAudioSource(), Format));
            Assert.Equal(1, api.OpenCalls);
            output.Dispose();
            Assert.Equal(1, api.CloseCalls);
            Assert.Empty(api.Violations);
        }
        finally
        {
            blockedOpen.Release();
            output.Dispose();
        }
    }

    [Fact]
    public async Task DisposeReturnsWithinTimeoutWhilePrepareHeaderIsBlockedAndCleansUpAfterRelease()
    {
        var api = new FakeWaveOutNativeApi { MarkDoneOnWrite = false };
        using var blockedPrepare = api.BlockCall("prepare");
        var output = CreateOutput(api, bufferCount: 2, shutdownTimeoutMilliseconds: 60);

        try
        {
            Assert.True(output.TryStart(new ZeroAudioSource(), Format));
            Assert.True(blockedPrepare.WaitUntilEntered(TimeSpan.FromSeconds(2)));

            var watch = Stopwatch.StartNew();
            await Task.Run(output.Dispose, TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);
            watch.Stop();

            Assert.True(watch.ElapsedMilliseconds < 1000, $"Dispose blocked for {watch.ElapsedMilliseconds} ms.");
            Assert.False(output.IsRunning);
            Assert.Equal(1, api.PrepareCalls);
            Assert.Equal(0, api.ResetCalls);
            Assert.Equal(0, api.UnprepareCalls);
            Assert.Equal(0, api.CloseCalls);
            Assert.False(output.ResourcesReleased);

            blockedPrepare.Release();
            Assert.True(
                SpinWait.SpinUntil(() => output.ResourcesReleased, TimeSpan.FromSeconds(2)),
                "Deferred cleanup did not finish after waveOutPrepareHeader returned.");
            Assert.Equal(1, api.ResetCalls);
            Assert.Equal(1, api.UnprepareCalls);
            Assert.Equal(1, api.CloseCalls);
            Assert.Equal(0, api.WriteCalls);
            Assert.Empty(api.Violations);
        }
        finally
        {
            blockedPrepare.Release();
            output.Dispose();
        }
    }

    [Fact]
    public async Task DisposeReturnsWithinTimeoutWhileWriteIsBlockedAndCleansUpAfterRelease()
    {
        var api = new FakeWaveOutNativeApi { MarkDoneOnWrite = false };
        using var blockedWrite = api.BlockCall("write");
        var output = CreateOutput(api, bufferCount: 2, shutdownTimeoutMilliseconds: 60);

        try
        {
            Assert.True(output.TryStart(new ZeroAudioSource(), Format));
            Assert.True(blockedWrite.WaitUntilEntered(TimeSpan.FromSeconds(2)));

            var watch = Stopwatch.StartNew();
            await Task.Run(output.Dispose, TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);
            watch.Stop();

            Assert.True(watch.ElapsedMilliseconds < 1000, $"Dispose blocked for {watch.ElapsedMilliseconds} ms.");
            Assert.False(output.IsRunning);
            Assert.Equal(1, api.PrepareCalls);
            Assert.Equal(0, api.ResetCalls);
            Assert.Equal(0, api.UnprepareCalls);
            Assert.Equal(0, api.CloseCalls);
            Assert.False(output.ResourcesReleased);

            blockedWrite.Release();
            Assert.True(
                SpinWait.SpinUntil(() => output.ResourcesReleased, TimeSpan.FromSeconds(2)),
                "Deferred cleanup did not finish after waveOutWrite returned.");
            Assert.Equal(1, api.ResetCalls);
            Assert.Equal(1, api.UnprepareCalls);
            Assert.Equal(1, api.CloseCalls);
            Assert.Empty(api.Violations);
        }
        finally
        {
            blockedWrite.Release();
            output.Dispose();
        }
    }

    [Fact]
    public async Task DisposeReturnsWithinTimeoutWhileUnprepareHeaderIsBlockedAndCleansUpAfterRelease()
    {
        var api = new FakeWaveOutNativeApi { MarkDoneOnWrite = false };
        var output = CreateOutput(api, bufferCount: 2, shutdownTimeoutMilliseconds: 60);

        try
        {
            Assert.True(output.TryStart(new ZeroAudioSource(), Format));
            Assert.True(SpinWait.SpinUntil(() => api.WriteCalls == 2, TimeSpan.FromSeconds(2)));

            using var blockedUnprepare = api.BlockCall("unprepare");
            var watch = Stopwatch.StartNew();
            await Task.Run(output.Dispose, TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);
            watch.Stop();

            Assert.True(blockedUnprepare.WaitUntilEntered(TimeSpan.FromSeconds(1)));
            Assert.True(watch.ElapsedMilliseconds < 1000, $"Dispose blocked for {watch.ElapsedMilliseconds} ms.");
            Assert.False(output.IsRunning);
            Assert.Equal(1, api.ResetCalls);
            Assert.Equal(1, api.UnprepareCalls);
            Assert.Equal(0, api.CloseCalls);
            Assert.False(output.ResourcesReleased);

            blockedUnprepare.Release();
            Assert.True(
                SpinWait.SpinUntil(() => output.ResourcesReleased, TimeSpan.FromSeconds(2)),
                "Deferred cleanup did not finish after waveOutUnprepareHeader returned.");
            Assert.Equal(2, api.UnprepareCalls);
            Assert.Equal(1, api.CloseCalls);
            Assert.Empty(api.Violations);
        }
        finally
        {
            output.Dispose();
        }
    }

    [Fact]
    public async Task DisposeReturnsWithinTimeoutWhileResetIsBlockedAndCleansUpAfterRelease()
    {
        var api = new FakeWaveOutNativeApi { MarkDoneOnWrite = false };
        var output = CreateOutput(api, bufferCount: 2, shutdownTimeoutMilliseconds: 60);

        try
        {
            Assert.True(output.TryStart(new ZeroAudioSource(), Format));
            Assert.True(SpinWait.SpinUntil(() => api.WriteCalls == 2, TimeSpan.FromSeconds(2)));

            using var blockedReset = api.BlockCall("reset");
            var watch = Stopwatch.StartNew();
            await Task.Run(output.Dispose, TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);
            watch.Stop();

            Assert.True(blockedReset.WaitUntilEntered(TimeSpan.FromSeconds(1)));
            Assert.True(watch.ElapsedMilliseconds < 1000, $"Dispose blocked for {watch.ElapsedMilliseconds} ms.");
            Assert.False(output.IsRunning);
            Assert.Equal(1, api.ResetCalls);
            Assert.Equal(0, api.UnprepareCalls);
            Assert.Equal(0, api.CloseCalls);
            Assert.False(output.ResourcesReleased);

            blockedReset.Release();
            Assert.True(
                SpinWait.SpinUntil(() => output.ResourcesReleased, TimeSpan.FromSeconds(2)),
                "Deferred cleanup did not finish after waveOutReset returned.");
            Assert.Equal(2, api.UnprepareCalls);
            Assert.Equal(1, api.CloseCalls);
            var calls = api.CallsSnapshot();
            int reset = Array.IndexOf(calls, "reset");
            int close = Array.IndexOf(calls, "close");
            Assert.True(reset >= 0 && close > reset);
            Assert.Empty(api.Violations);
        }
        finally
        {
            output.Dispose();
        }
    }

    [Fact]
    public async Task DisposeReturnsWithinTimeoutWhileCloseIsBlockedAndReleasesResourcesAfterRelease()
    {
        var api = new FakeWaveOutNativeApi { MarkDoneOnWrite = false };
        var output = CreateOutput(api, bufferCount: 2, shutdownTimeoutMilliseconds: 60);

        try
        {
            Assert.True(output.TryStart(new ZeroAudioSource(), Format));
            Assert.True(SpinWait.SpinUntil(() => api.WriteCalls == 2, TimeSpan.FromSeconds(2)));

            using var blockedClose = api.BlockCall("close");
            var watch = Stopwatch.StartNew();
            await Task.Run(output.Dispose, TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);
            watch.Stop();

            Assert.True(blockedClose.WaitUntilEntered(TimeSpan.FromSeconds(1)));
            Assert.True(watch.ElapsedMilliseconds < 1000, $"Dispose blocked for {watch.ElapsedMilliseconds} ms.");
            Assert.False(output.IsRunning);
            Assert.Equal(1, api.ResetCalls);
            Assert.Equal(2, api.UnprepareCalls);
            Assert.Equal(1, api.CloseCalls);
            Assert.False(output.ResourcesReleased);

            blockedClose.Release();
            Assert.True(
                SpinWait.SpinUntil(() => output.ResourcesReleased, TimeSpan.FromSeconds(2)),
                "Deferred cleanup did not finish after waveOutClose returned.");
            output.Dispose();
            output.Dispose();
            Assert.Equal(1, api.CloseCalls);
            Assert.Equal(1, api.ResetCalls);
            Assert.Equal(2, api.UnprepareCalls);
            Assert.False(output.HasRetainedResources);
            Assert.Empty(api.Violations);
        }
        finally
        {
            output.Dispose();
        }
    }

    [Fact]
    public async Task ConcurrentDisposeCallsReturnBoundedAndPerformSingleDeferredCleanup()
    {
        var api = new FakeWaveOutNativeApi { MarkDoneOnWrite = false };
        using var blockedWrite = api.BlockCall("write");
        var output = CreateOutput(api, bufferCount: 2, shutdownTimeoutMilliseconds: 60);

        try
        {
            Assert.True(output.TryStart(new ZeroAudioSource(), Format));
            Assert.True(blockedWrite.WaitUntilEntered(TimeSpan.FromSeconds(2)));

            var watch = Stopwatch.StartNew();
            var disposals = Enumerable.Range(0, 4)
                .Select(_ => Task.Run(output.Dispose))
                .ToArray();
            await Task.WhenAll(disposals).WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);
            watch.Stop();

            Assert.True(watch.ElapsedMilliseconds < 1000, $"Concurrent Dispose blocked for {watch.ElapsedMilliseconds} ms.");
            Assert.False(output.IsRunning);
            Assert.Equal(0, api.ResetCalls);
            Assert.Equal(0, api.CloseCalls);
            Assert.False(output.ResourcesReleased);

            blockedWrite.Release();
            Assert.True(
                SpinWait.SpinUntil(() => output.ResourcesReleased, TimeSpan.FromSeconds(2)),
                "Deferred cleanup did not finish after blocking call returned.");
            for (int i = 0; i < 3; i++)
                output.Dispose();

            Assert.Equal(1, api.OpenCalls);
            Assert.Equal(1, api.ResetCalls);
            Assert.Equal(1, api.UnprepareCalls);
            Assert.Equal(1, api.CloseCalls);
            Assert.False(output.HasRetainedResources);
            Assert.Empty(api.Violations);
        }
        finally
        {
            blockedWrite.Release();
            output.Dispose();
        }
    }

    private sealed class ZeroAudioSource : IAudioSampleSource
    {
        public void Render(Span<short> destination) => destination.Clear();
    }

    private sealed class DisposeOnRenderSource : IAudioSampleSource
    {
        private readonly WaveOutAudioOutput _output;

        public DisposeOnRenderSource(WaveOutAudioOutput output) => _output = output;

        public void Render(Span<short> destination)
        {
            destination.Clear();
            _output.Dispose();
        }
    }
}
