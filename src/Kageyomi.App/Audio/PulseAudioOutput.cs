using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace Kageyomi.App.Audio;

/// <summary>PulseAudio или PipeWire с поддержкой протокола PulseAudio.</summary>
internal sealed partial class PulseAudioOutput : IAudioOutput
{
    private const string Library = "libpulse-simple.so.0";
    private const int Frames = 441; // 10 мс при 44,1 кГц
    private readonly Lock _gate = new();
    private volatile bool _running;
    private bool _opening;
    private bool _disposed;

    public bool IsRunning => _running;

    public bool TryStart(IAudioSampleSource source, AudioFormat format)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!OperatingSystem.IsLinux() || format != AudioFormat.Output)
            return false;

        lock (_gate)
        {
            if (_disposed || _opening || _running)
                return false;
            _opening = true;
        }

        // pa_simple_new может блокироваться: Dispose должен уметь отменить запуск вне _gate.
        nint stream = 0;
        bool handedOff = false;
        try
        {
            // PA_SAMPLE_S16LE, PA_STREAM_PLAYBACK; остальные лимиты буфера — по умолчанию сервера.
            SampleSpec spec = new(3, AudioFormat.OutputSampleRate, AudioFormat.OutputChannels);
            BufferAttributes buffers = new(uint.MaxValue, Frames * 4 * 4, uint.MaxValue, Frames * 4, uint.MaxValue);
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

            lock (_gate)
            {
                if (_disposed)
                    return false;

                _running = true;
                new Thread(() => Pump(stream, source)) { IsBackground = true, Name = "KAGEYOMI PulseAudio" }.Start();
                handedOff = true;
                return true;
            }
        }
        finally
        {
            lock (_gate)
            {
                _opening = false;
                if (!handedOff)
                    _running = false;
            }

            if (stream != 0 && !handedOff)
                Free(stream);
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
        // Поток освобождает либо открывший вызов, либо рабочий поток; здесь I/O не ждём.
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
