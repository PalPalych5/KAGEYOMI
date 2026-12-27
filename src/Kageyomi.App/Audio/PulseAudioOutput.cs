using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace Kageyomi.App.Audio;

/// <summary>PulseAudio или PipeWire с поддержкой протокола PulseAudio.</summary>
internal sealed partial class PulseAudioOutput : IAudioOutput
{
    private const string Library = "libpulse-simple.so.0";
    private const int Frames = 441; // 10 ms at 44.1 kHz
    private readonly Lock _gate = new();
    private volatile bool _running;
    private bool _disposed;

    public bool IsRunning => _running;

    public bool TryStart(IAudioSampleSource source, AudioFormat format)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!OperatingSystem.IsLinux() || format != AudioFormat.Output)
            return false;

        lock (_gate)
        {
            if (_disposed || _running)
                return false;

            // PA_SAMPLE_S16LE, PA_STREAM_PLAYBACK. Other buffer limits use server defaults.
            SampleSpec spec = new(3, AudioFormat.OutputSampleRate, AudioFormat.OutputChannels);
            BufferAttributes buffers = new(uint.MaxValue, Frames * 4 * 4, uint.MaxValue, Frames * 4, uint.MaxValue);
            nint stream;
            try
            {
                stream = Open(0, "KAGEYOMI", 1, 0, "Game", in spec, 0, in buffers, 0);
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
            {
                return false;
            }
            if (stream == 0)
                return false;

            try
            {
                _running = true;
                new Thread(() => Pump(stream, source)) { IsBackground = true, Name = "KAGEYOMI PulseAudio" }.Start();
                return true;
            }
            catch
            {
                _running = false;
                Free(stream);
                throw;
            }
        }
    }

    private unsafe void Pump(nint stream, IAudioSampleSource source)
    {
        try
        {
            short* samples = stackalloc short[Frames * AudioFormat.OutputChannels];
            Span<short> block = new(samples, Frames * AudioFormat.OutputChannels);
            while (_running)
            {
                source.Render(block);
                if (!_running || Write(stream, samples, (nuint)(block.Length * sizeof(short)), 0) < 0)
                    break;
            }
        }
        catch (Exception error)
        {
            System.Diagnostics.Trace.TraceError("PulseAudio: {0}", error);
        }
        finally
        {
            Free(stream);
            _running = false;
        }
    }

    public void Dispose()
    {
        // Only the writer releases the stream. Never wait for blocking native I/O on the UI thread.
        lock (_gate)
        {
            _disposed = true;
            _running = false;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct SampleSpec(int Format, uint Rate, byte Channels);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct BufferAttributes(uint MaxLength, uint TargetLength, uint PreBuffer, uint MinRequest, uint FragmentSize);

    [LibraryImport(Library, EntryPoint = "pa_simple_new", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint Open(nint server, string name, int direction, nint device, string description,
        in SampleSpec spec, nint channelMap, in BufferAttributes buffers, nint error);

    [LibraryImport(Library, EntryPoint = "pa_simple_write")]
    private static unsafe partial int Write(nint stream, short* samples, nuint bytes, nint error);

    [LibraryImport(Library, EntryPoint = "pa_simple_free")]
    private static partial void Free(nint stream);
}
