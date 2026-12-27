using System;
using System.Threading;
using System.Threading.Tasks;
using Kageyomi.App.Audio;
using Xunit;

namespace Kageyomi.App.Tests.Audio;

public sealed class PulseAudioOutputTests
{
    [Fact]
    public void InvalidFormatAndDisposedOutputNeverStart()
    {
        using var output = new PulseAudioOutput();
        var source = new Probe();
        Assert.False(output.TryStart(source, new AudioFormat(8000, 1)));
        output.Dispose();
        Assert.False(output.TryStart(source, AudioFormat.Output));
        Assert.False(output.IsRunning);
    }

    [Fact]
    public async Task LinuxOutputRendersBeyondInitialBufferWhenDeviceRequired()
    {
        if (!OperatingSystem.IsLinux())
            return;

        using var output = AudioOutputFactory.CreateDefault();
        Assert.IsType<PulseAudioOutput>(output);
        var source = new Probe();
        if (!output.TryStart(source, AudioFormat.Output))
        {
            Assert.NotEqual("1", Environment.GetEnvironmentVariable("KAGEYOMI_REQUIRE_AUDIO_DEVICE"));
            Assert.False(output.IsRunning);
            return;
        }

        Assert.False(output.TryStart(source, AudioFormat.Output));
        var token = TestContext.Current.CancellationToken;
        var writer = await source.Ready.Task.WaitAsync(TimeSpan.FromSeconds(5), token);
        Assert.True(output.IsRunning);
        output.Dispose();
        Assert.False(output.IsRunning);
        Assert.True(await Task.Run(() => writer.Join(TimeSpan.FromSeconds(5)), token));
    }

    [Fact]
    public async Task RenderFailureStopsWriterAndReleasesDevice()
    {
        if (!OperatingSystem.IsLinux())
            return;

        using var output = new PulseAudioOutput();
        var source = new Probe(fail: true);
        if (!output.TryStart(source, AudioFormat.Output))
        {
            Assert.NotEqual("1", Environment.GetEnvironmentVariable("KAGEYOMI_REQUIRE_AUDIO_DEVICE"));
            return;
        }

        var token = TestContext.Current.CancellationToken;
        var writer = await source.Ready.Task.WaitAsync(TimeSpan.FromSeconds(5), token);
        Assert.True(await Task.Run(() => writer.Join(TimeSpan.FromSeconds(5)), token));
        Assert.False(output.IsRunning);
        Assert.True(output.TryStart(new Probe(), AudioFormat.Output));
    }

    private sealed class Probe(bool fail = false) : IAudioSampleSource
    {
        private int _samples;
        public TaskCompletionSource<Thread> Ready { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Render(Span<short> destination)
        {
            destination.Clear();
            _samples += destination.Length;
            if (fail || _samples >= AudioFormat.OutputSampleRate / 2)
            {
                Ready.TrySetResult(Thread.CurrentThread);
                if (fail)
                    throw new InvalidOperationException("Simulated render failure.");
            }
        }
    }
}
