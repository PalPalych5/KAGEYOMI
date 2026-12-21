using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace Kageyomi.App.Audio;

/// <summary>
/// Аудиовыход Windows через встроенный winmm waveOut (PCM 16-bit stereo).
/// Реализация не требует сторонних пакетов и нативных библиотек; ошибки устройства
/// (отсутствие звуковой карты, занятое устройство) переводят вывод в неактивное
/// состояние без исключений наружу.
/// </summary>
internal sealed class WaveOutAudioOutput : IAudioOutput
{
    private const uint WaveMapper = 0xFFFFFFFF;
    private const uint CallbackEvent = 0x00050000;
    private const uint WaveHdrDone = 0x00000001;
    private const uint MmSysErrNoError = 0;
    private const uint WaveErrStillPlaying = 33;
    private const int BufferCount = 3;
    private const int BufferMilliseconds = 15;
    private const int JoinTimeoutMilliseconds = 1000;

    private readonly object _deviceGate = new();
    private static readonly int WaveHeaderSize = Marshal.SizeOf<WaveHeader>();

    private IntPtr _deviceHandle;
    private AutoResetEvent? _bufferDone;
    private CancellationTokenSource? _cancellation;
    private Thread? _thread;
    private BufferSlot[]? _slots;
    private IAudioSampleSource? _source;
    private AudioFormat _format;
    private volatile bool _running;
    private bool _disposed;

    public bool IsRunning => _running && _thread is { IsAlive: true };

    public bool TryStart(IAudioSampleSource source, AudioFormat format)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (format.SampleRate <= 0 || format.Channels is not (1 or 2))
            return false;
        if (!OperatingSystem.IsWindows())
            return false;

        lock (_deviceGate)
        {
            if (_disposed)
                return false;
            if (IsRunning)
                return true;
        }

        try
        {
            if (!OpenDevice(source, format))
            {
                CleanupResources();
                return false;
            }

            return true;
        }
        catch (Exception error)
        {
            Trace.TraceWarning($"Audio output initialization failed: {error.Message}");
            CleanupResources();
            return false;
        }
    }

    private bool OpenDevice(IAudioSampleSource source, AudioFormat format)
    {
        _bufferDone = new AutoResetEvent(false);
        var waveFormat = new WaveFormatEx
        {
            FormatTag = 1,
            Channels = (ushort)format.Channels,
            SamplesPerSec = (uint)format.SampleRate,
            BitsPerSample = 16,
            BlockAlign = (ushort)(format.Channels * sizeof(short)),
            AvgBytesPerSec = (uint)(format.SampleRate * format.Channels * sizeof(short)),
            Size = 0
        };

        uint result = waveOutOpen(
            out var handle,
            WaveMapper,
            ref waveFormat,
            _bufferDone.SafeWaitHandle.DangerousGetHandle(),
            IntPtr.Zero,
            CallbackEvent);
        if (result != MmSysErrNoError || handle == IntPtr.Zero)
        {
            Trace.TraceWarning($"waveOutOpen failed with error {result}; audio disabled.");
            return false;
        }

        lock (_deviceGate)
            _deviceHandle = handle;

        int framesPerBuffer = Math.Max(64, format.SampleRate * BufferMilliseconds / 1000);
        int samplesPerBuffer = framesPerBuffer * format.Channels;
        var slots = new BufferSlot[BufferCount];
        for (int i = 0; i < slots.Length; i++)
        {
            var data = new short[samplesPerBuffer];
            var dataHandle = GCHandle.Alloc(data, GCHandleType.Pinned);
            var headerPtr = Marshal.AllocHGlobal(WaveHeaderSize);
            var slot = new BufferSlot(data, dataHandle, headerPtr);
            slots[i] = slot;
        }

        _slots = slots;
        _source = source;
        _format = format;
        _cancellation = new CancellationTokenSource();
        _running = true;
        _thread = new Thread(() => RenderLoop(_cancellation.Token))
        {
            IsBackground = true,
            Name = "Kageyomi.Audio"
        };
        _thread.Start();
        return true;
    }

    private void RenderLoop(CancellationToken token)
    {
        var slots = _slots;
        if (slots is null)
        {
            _running = false;
            return;
        }

        try
        {
            foreach (var slot in slots)
            {
                if (token.IsCancellationRequested)
                    return;
                if (!RenderAndQueue(slot))
                {
                    _running = false;
                    return;
                }
            }

            while (!token.IsCancellationRequested)
            {
                _bufferDone?.WaitOne(50);
                if (token.IsCancellationRequested)
                    break;

                bool queuedAny = false;
                foreach (var slot in slots)
                {
                    if (token.IsCancellationRequested)
                        break;
                    if (!slot.Queued)
                        continue;

                    WaveHeader header;
                    lock (_deviceGate)
                    {
                        if (_deviceHandle == IntPtr.Zero)
                            return;
                        header = Marshal.PtrToStructure<WaveHeader>(slot.HeaderPtr);
                    }

                    if ((header.dwFlags & WaveHdrDone) == 0)
                        continue;

                    if (!PrepareSlotForReuse(slot))
                    {
                        _running = false;
                        return;
                    }

                    if (!RenderAndQueue(slot))
                    {
                        _running = false;
                        return;
                    }

                    queuedAny = true;
                }

                if (!queuedAny && token.IsCancellationRequested)
                    break;
            }
        }
        catch (Exception error)
        {
            Trace.TraceWarning($"Audio output loop failed: {error.Message}");
        }
        finally
        {
            _running = false;
        }
    }

    private bool PrepareSlotForReuse(BufferSlot slot)
    {
        lock (_deviceGate)
        {
            if (_deviceHandle == IntPtr.Zero)
                return false;
            slot.Queued = false;
            if (!slot.Prepared)
                return true;
            uint result = waveOutUnprepareHeader(_deviceHandle, slot.HeaderPtr, (uint)WaveHeaderSize);
            slot.Prepared = false;
            if (result != MmSysErrNoError && result != WaveErrStillPlaying)
            {
                Trace.TraceWarning($"waveOutUnprepareHeader failed with error {result}.");
                return false;
            }
        }

        return true;
    }

    private bool RenderAndQueue(BufferSlot slot)
    {
        var source = _source;
        if (source is null)
            return false;

        source.Render(slot.Data.AsSpan());
        var header = new WaveHeader
        {
            lpData = slot.DataHandle.AddrOfPinnedObject(),
            dwBufferLength = (uint)(slot.Data.Length * sizeof(short)),
            dwBytesRecorded = 0,
            dwUser = IntPtr.Zero,
            dwFlags = 0,
            dwLoops = 0,
            lpNext = IntPtr.Zero,
            reserved = IntPtr.Zero
        };

        lock (_deviceGate)
        {
            if (_deviceHandle == IntPtr.Zero)
                return false;
            Marshal.StructureToPtr(header, slot.HeaderPtr, false);
            uint prepare = waveOutPrepareHeader(_deviceHandle, slot.HeaderPtr, (uint)WaveHeaderSize);
            if (prepare != MmSysErrNoError)
            {
                Trace.TraceWarning($"waveOutPrepareHeader failed with error {prepare}.");
                return false;
            }

            slot.Prepared = true;
            uint write = waveOutWrite(_deviceHandle, slot.HeaderPtr, (uint)WaveHeaderSize);
            if (write != MmSysErrNoError)
            {
                Trace.TraceWarning($"waveOutWrite failed with error {write}.");
                return false;
            }

            slot.Queued = true;
        }

        return true;
    }

    public void Dispose()
    {
        CancellationTokenSource? cancellation;
        Thread? thread;
        IntPtr handle;
        lock (_deviceGate)
        {
            if (_disposed)
                return;
            _disposed = true;
            cancellation = _cancellation;
            _cancellation = null;
            thread = _thread;
            _thread = null;
            handle = _deviceHandle;
        }

        _running = false;
        cancellation?.Cancel();

        if (handle != IntPtr.Zero)
        {
            try
            {
                lock (_deviceGate)
                    waveOutReset(handle);
            }
            catch (Exception error)
            {
                Trace.TraceWarning($"waveOutReset failed: {error.Message}");
            }
        }

        if (thread is not null && thread != Thread.CurrentThread)
        {
            try
            {
                thread.Join(JoinTimeoutMilliseconds);
            }
            catch (Exception)
            {
            }
        }

        CleanupResources();
        cancellation?.Dispose();
    }

    private void CleanupResources()
    {
        lock (_deviceGate)
        {
            var handle = _deviceHandle;
            if (handle != IntPtr.Zero && _slots is not null)
            {
                foreach (var slot in _slots)
                {
                    if (!slot.Prepared)
                        continue;
                    try
                    {
                        waveOutUnprepareHeader(handle, slot.HeaderPtr, (uint)WaveHeaderSize);
                    }
                    catch (Exception)
                    {
                    }
                    slot.Prepared = false;
                }
            }

            if (handle != IntPtr.Zero)
            {
                try
                {
                    waveOutClose(handle);
                }
                catch (Exception error)
                {
                    Trace.TraceWarning($"waveOutClose failed: {error.Message}");
                }
                _deviceHandle = IntPtr.Zero;
            }
        }

        if (_slots is not null)
        {
            foreach (var slot in _slots)
            {
                if (slot.HeaderPtr != IntPtr.Zero)
                    Marshal.FreeHGlobal(slot.HeaderPtr);
                if (slot.DataHandle.IsAllocated)
                    slot.DataHandle.Free();
            }
            _slots = null;
        }

        _bufferDone?.Dispose();
        _bufferDone = null;
        _source = null;
        _running = false;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct WaveFormatEx
    {
        public ushort FormatTag;
        public ushort Channels;
        public uint SamplesPerSec;
        public uint AvgBytesPerSec;
        public ushort BlockAlign;
        public ushort BitsPerSample;
        public ushort Size;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WaveHeader
    {
        public IntPtr lpData;
        public uint dwBufferLength;
        public uint dwBytesRecorded;
        public IntPtr dwUser;
        public uint dwFlags;
        public uint dwLoops;
        public IntPtr lpNext;
        public IntPtr reserved;
    }

    private sealed class BufferSlot
    {
        public BufferSlot(short[] data, GCHandle dataHandle, IntPtr headerPtr)
        {
            Data = data;
            DataHandle = dataHandle;
            HeaderPtr = headerPtr;
        }

        public short[] Data { get; }
        public GCHandle DataHandle { get; }
        public IntPtr HeaderPtr { get; }
        public bool Prepared;
        public bool Queued;
    }

    [DllImport("winmm.dll", EntryPoint = "waveOutOpen")]
    private static extern uint waveOutOpen(
        out IntPtr hWaveOut,
        uint uDeviceID,
        ref WaveFormatEx lpFormat,
        IntPtr dwCallback,
        IntPtr dwInstance,
        uint dwFlags);

    [DllImport("winmm.dll", EntryPoint = "waveOutClose")]
    private static extern uint waveOutClose(IntPtr hWaveOut);

    [DllImport("winmm.dll", EntryPoint = "waveOutPrepareHeader")]
    private static extern uint waveOutPrepareHeader(IntPtr hWaveOut, IntPtr lpWaveOutHdr, uint uSize);

    [DllImport("winmm.dll", EntryPoint = "waveOutUnprepareHeader")]
    private static extern uint waveOutUnprepareHeader(IntPtr hWaveOut, IntPtr lpWaveOutHdr, uint uSize);

    [DllImport("winmm.dll", EntryPoint = "waveOutWrite")]
    private static extern uint waveOutWrite(IntPtr hWaveOut, IntPtr lpWaveOutHdr, uint uSize);

    [DllImport("winmm.dll", EntryPoint = "waveOutReset")]
    private static extern uint waveOutReset(IntPtr hWaveOut);
}
