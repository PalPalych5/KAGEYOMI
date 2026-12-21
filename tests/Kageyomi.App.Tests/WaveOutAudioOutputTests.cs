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
        var api = new FakeWaveOutNativeApi();
        var output = CreateOutput(api);
        Assert.True(output.TryStart(new ZeroAudioSource(), Format));
        Assert.True(SpinWait.SpinUntil(() => api.WriteCalls >= 2, TimeSpan.FromSeconds(2)));

        output.Dispose();
        output.Dispose();

        Assert.Equal(1, api.CloseCalls);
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

            var disposeTask = Task.Run(output.Dispose);
            await Task.Delay(50);
            Assert.False(disposeTask.IsCompleted);

            source.Release();
            await disposeTask.WaitAsync(TimeSpan.FromSeconds(2));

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
            await Task.Run(output.Dispose).WaitAsync(TimeSpan.FromSeconds(2));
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
        var api = new FakeWaveOutNativeApi { ResetResult = 10 };
        var output = CreateOutput(api);

        Assert.True(output.TryStart(new ZeroAudioSource(), Format));
        Assert.True(SpinWait.SpinUntil(() => api.WriteCalls >= 2, TimeSpan.FromSeconds(2)));
        output.Dispose();
        output.Dispose();

        Assert.Equal(1, api.ResetCalls);
        Assert.Equal(0, api.UnprepareCalls);
        Assert.Equal(0, api.CloseCalls);
        Assert.False(output.IsRunning);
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
