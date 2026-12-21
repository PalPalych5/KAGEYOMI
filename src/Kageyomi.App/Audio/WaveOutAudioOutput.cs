using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace Kageyomi.App.Audio;

/// <summary>
/// Аудиовыход Windows через встроенный winmm waveOut (PCM 16-bit stereo).
/// Поток-владелец рендерит буферы и освобождает нативные ресурсы только после остановки
/// цикла; Dispose ограниченно ждёт завершения потока и при таймауте не освобождает
/// память, которой ещё может пользоваться драйвер/поток.
/// </summary>
internal sealed class WaveOutAudioOutput : IAudioOutput
{
    private const int DefaultBufferCount = 3;
    private const int DefaultBufferMilliseconds = 15;
    private const int DefaultWaitTimeoutMilliseconds = 25;
    private const int DefaultShutdownTimeoutMilliseconds = 1000;

    private readonly IWaveOutNativeApi _native;
    private readonly bool _platformSupported;
    private readonly int _bufferCount;
    private readonly int _bufferMilliseconds;
    private readonly int _waitTimeoutMilliseconds;
    private readonly int _shutdownTimeoutMilliseconds;
    private readonly object _deviceGate = new();
    private static readonly int WaveHeaderSize = Marshal.SizeOf<WaveOutHeader>();

    private enum LifecycleState
    {
        Created,
        Running,
        Stopped,
        Disposed
    }

    private IntPtr _deviceHandle;
    private AutoResetEvent? _bufferDone;
    private CancellationTokenSource? _cancellation;
    private Thread? _thread;
    private BufferSlot?[]? _slots;
    private IAudioSampleSource? _source;
    private volatile bool _running;
    private LifecycleState _state = LifecycleState.Created;
    private bool _cleanupCompleted;

    public WaveOutAudioOutput()
        : this(
            new WinMmWaveOutNativeApi(),
            platformSupported: OperatingSystem.IsWindows(),
            bufferCount: DefaultBufferCount,
            bufferMilliseconds: DefaultBufferMilliseconds,
            waitTimeoutMilliseconds: DefaultWaitTimeoutMilliseconds,
            shutdownTimeoutMilliseconds: DefaultShutdownTimeoutMilliseconds)
    {
    }

    internal WaveOutAudioOutput(
        IWaveOutNativeApi native,
        bool platformSupported = true,
        int bufferCount = DefaultBufferCount,
        int bufferMilliseconds = DefaultBufferMilliseconds,
        int waitTimeoutMilliseconds = DefaultWaitTimeoutMilliseconds,
        int shutdownTimeoutMilliseconds = DefaultShutdownTimeoutMilliseconds)
    {
        ArgumentNullException.ThrowIfNull(native);
        if (bufferCount <= 0)
            throw new ArgumentOutOfRangeException(nameof(bufferCount));
        if (bufferMilliseconds <= 0)
            throw new ArgumentOutOfRangeException(nameof(bufferMilliseconds));
        if (waitTimeoutMilliseconds <= 0)
            throw new ArgumentOutOfRangeException(nameof(waitTimeoutMilliseconds));
        if (shutdownTimeoutMilliseconds <= 0)
            throw new ArgumentOutOfRangeException(nameof(shutdownTimeoutMilliseconds));

        _native = native;
        _platformSupported = platformSupported;
        _bufferCount = bufferCount;
        _bufferMilliseconds = bufferMilliseconds;
        _waitTimeoutMilliseconds = waitTimeoutMilliseconds;
        _shutdownTimeoutMilliseconds = shutdownTimeoutMilliseconds;
    }

    public bool IsRunning => _running && _thread is { IsAlive: true };

    public bool TryStart(IAudioSampleSource source, AudioFormat format)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (format.SampleRate <= 0 || format.Channels is not (1 or 2))
            return false;
        if (!_platformSupported)
            return false;

        lock (_deviceGate)
        {
            switch (_state)
            {
                case LifecycleState.Disposed:
                case LifecycleState.Stopped:
                    return false;
                case LifecycleState.Running:
                    return IsRunning;
            }

            try
            {
                bool opened = OpenDeviceLocked(source, format);
                if (!opened)
                {
                    _state = LifecycleState.Stopped;
                    CleanupResourcesLocked();
                    return false;
                }

                _state = LifecycleState.Running;
                return true;
            }
            catch (Exception error)
            {
                Trace.TraceWarning($"Audio output initialization failed: {error.Message}");
                var cancellation = _cancellation;
                _cancellation = null;
                _thread = null;
                _state = LifecycleState.Stopped;
                CleanupResourcesLocked();
                cancellation?.Dispose();
                return false;
            }
        }
    }

    private bool OpenDeviceLocked(IAudioSampleSource source, AudioFormat format)
    {
        var bufferDone = new AutoResetEvent(false);
        _bufferDone = bufferDone;

        var waveFormat = new WaveOutFormat
        {
            FormatTag = 1,
            Channels = (ushort)format.Channels,
            SamplesPerSec = (uint)format.SampleRate,
            BitsPerSample = 16,
            BlockAlign = (ushort)(format.Channels * sizeof(short)),
            AvgBytesPerSec = (uint)(format.SampleRate * format.Channels * sizeof(short)),
            Size = 0
        };

        uint result;
        IntPtr handle;
        try
        {
            result = _native.WaveOutOpen(
                out handle,
                WaveOutNativeConstants.WaveMapper,
                ref waveFormat,
                bufferDone.SafeWaitHandle.DangerousGetHandle(),
                IntPtr.Zero,
                WaveOutNativeConstants.CallbackEvent);
        }
        catch (Exception error)
        {
            Trace.TraceWarning($"waveOutOpen failed: {error.Message}");
            return false;
        }

        if (result != WaveOutNativeConstants.MmSysErrNoError || handle == IntPtr.Zero)
        {
            Trace.TraceWarning($"waveOutOpen failed with error {result}; audio disabled.");
            return false;
        }

        _deviceHandle = handle;

        int framesPerBuffer = Math.Max(64, format.SampleRate * _bufferMilliseconds / 1000);
        int samplesPerBuffer = framesPerBuffer * format.Channels;
        var slots = new BufferSlot?[_bufferCount];
        try
        {
            for (int i = 0; i < slots.Length; i++)
            {
                var data = new short[samplesPerBuffer];
                var dataHandle = GCHandle.Alloc(data, GCHandleType.Pinned);
                var headerPtr = Marshal.AllocHGlobal(WaveHeaderSize);
                slots[i] = new BufferSlot(data, dataHandle, headerPtr);
            }
        }
        catch
        {
            foreach (var slot in slots)
                slot?.Dispose();
            throw;
        }

        _slots = slots;
        _source = source;

        var cancellation = new CancellationTokenSource();
        _cancellation = cancellation;
        var thread = new Thread(() => RenderLoop(cancellation))
        {
            IsBackground = true,
            Name = "Kageyomi.Audio"
        };
        _thread = thread;
        _running = true;
        try
        {
            thread.Start();
        }
        catch
        {
            _running = false;
            _thread = null;
            _cancellation = null;
            cancellation.Dispose();
            throw;
        }

        return true;
    }

    private void RenderLoop(CancellationTokenSource cancellation)
    {
        var token = cancellation.Token;
        try
        {
            var slots = _slots;
            if (slots is null)
                return;

            foreach (var slot in slots)
            {
                if (token.IsCancellationRequested)
                    return;
                if (slot is null || !RenderAndQueue(slot, token))
                {
                    _running = false;
                    return;
                }
            }

            while (!token.IsCancellationRequested)
            {
                try
                {
                    _bufferDone?.WaitOne(_waitTimeoutMilliseconds);
                }
                catch (ObjectDisposedException)
                {
                    return;
                }

                if (token.IsCancellationRequested)
                    break;

                foreach (var slot in slots)
                {
                    if (token.IsCancellationRequested)
                        break;
                    if (slot is null || !slot.Queued)
                        continue;

                    WaveOutHeader header;
                    lock (_deviceGate)
                    {
                        if (_deviceHandle == IntPtr.Zero)
                            return;
                        header = Marshal.PtrToStructure<WaveOutHeader>(slot.HeaderPtr);
                    }

                    if ((header.dwFlags & WaveOutNativeConstants.WaveHdrDone) == 0)
                        continue;

                    if (!PrepareSlotForReuse(slot))
                    {
                        _running = false;
                        return;
                    }

                    if (!RenderAndQueue(slot, token))
                    {
                        _running = false;
                        return;
                    }
                }
            }
        }
        catch (Exception error)
        {
            Trace.TraceWarning($"Audio output loop failed: {error.Message}");
        }
        finally
        {
            lock (_deviceGate)
            {
                _running = false;
                if (ReferenceEquals(_cancellation, cancellation))
                    _cancellation = null;
                if (_state == LifecycleState.Running)
                    _state = LifecycleState.Stopped;
                CleanupResourcesLocked();
            }
            cancellation.Dispose();
        }
    }

    private bool PrepareSlotForReuse(BufferSlot slot)
    {
        lock (_deviceGate)
        {
            if (_deviceHandle == IntPtr.Zero)
                return false;

            uint result;
            try
            {
                result = _native.WaveOutUnprepareHeader(
                    _deviceHandle,
                    slot.HeaderPtr,
                    (uint)WaveHeaderSize);
            }
            catch (Exception error)
            {
                Trace.TraceWarning($"waveOutUnprepareHeader failed: {error.Message}");
                return false;
            }

            if (result != WaveOutNativeConstants.MmSysErrNoError)
            {
                Trace.TraceWarning($"waveOutUnprepareHeader failed with error {result}.");
                return false;
            }

            slot.Prepared = false;
            slot.Queued = false;
            return true;
        }
    }

    private bool RenderAndQueue(BufferSlot slot, CancellationToken token)
    {
        var source = _source;
        if (source is null)
            return false;

        source.Render(slot.Data.AsSpan());
        if (token.IsCancellationRequested)
            return false;

        var header = new WaveOutHeader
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

            uint prepare;
            try
            {
                prepare = _native.WaveOutPrepareHeader(
                    _deviceHandle,
                    slot.HeaderPtr,
                    (uint)WaveHeaderSize);
            }
            catch (Exception error)
            {
                Trace.TraceWarning($"waveOutPrepareHeader failed: {error.Message}");
                return false;
            }

            if (prepare != WaveOutNativeConstants.MmSysErrNoError)
            {
                Trace.TraceWarning($"waveOutPrepareHeader failed with error {prepare}.");
                return false;
            }

            slot.Prepared = true;

            uint write;
            try
            {
                write = _native.WaveOutWrite(
                    _deviceHandle,
                    slot.HeaderPtr,
                    (uint)WaveHeaderSize);
            }
            catch (Exception error)
            {
                Trace.TraceWarning($"waveOutWrite failed: {error.Message}");
                return false;
            }

            if (write != WaveOutNativeConstants.MmSysErrNoError)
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
        lock (_deviceGate)
        {
            if (_state == LifecycleState.Disposed)
                return;
            _state = LifecycleState.Disposed;
            cancellation = _cancellation;
            _cancellation = null;
            thread = _thread;
            _thread = null;
            _running = false;
        }

        CancelQuietly(cancellation);

        if (thread is not null)
        {
            if (thread == Thread.CurrentThread)
            {
                // Dispose вызван из потока рендера: очистку выполнит его finally.
                return;
            }

            bool exited;
            try
            {
                exited = thread.Join(_shutdownTimeoutMilliseconds);
            }
            catch (Exception)
            {
                exited = false;
            }

            if (!exited)
            {
                // Поток ещё использует буферы/заголовки. Не освобождаем нативные ресурсы,
                // пока он не завершит рендер и не выполнит очистку в своём finally.
                Trace.TraceWarning(
                    "Audio output thread did not stop within shutdown timeout; cleanup deferred.");
                return;
            }
        }

        lock (_deviceGate)
            CleanupResourcesLocked();
    }

    private static void CancelQuietly(CancellationTokenSource? cancellation)
    {
        if (cancellation is null)
            return;
        try
        {
            cancellation.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Поток рендера уже завершился и освободил источник отмены.
        }
    }

    private void CleanupResourcesLocked()
    {
        if (_cleanupCompleted)
            return;
        _cleanupCompleted = true;

        var handle = _deviceHandle;
        var slots = _slots;
        bool canFreeBuffers = true;

        if (handle != IntPtr.Zero)
        {
            uint reset = InvokeNative("waveOutReset", () => _native.WaveOutReset(handle));
            if (reset != WaveOutNativeConstants.MmSysErrNoError)
            {
                Trace.TraceWarning(
                    $"waveOutReset failed with error {reset}; native buffers are retained.");
                canFreeBuffers = false;
            }

            if (canFreeBuffers && slots is not null)
            {
                foreach (var slot in slots)
                {
                    if (slot is null || !slot.Prepared)
                        continue;

                    uint unprepare = InvokeNative(
                        "waveOutUnprepareHeader",
                        () => _native.WaveOutUnprepareHeader(handle, slot.HeaderPtr, (uint)WaveHeaderSize));
                    if (unprepare != WaveOutNativeConstants.MmSysErrNoError)
                    {
                        Trace.TraceWarning(
                            $"waveOutUnprepareHeader failed with error {unprepare}; native buffers are retained.");
                        canFreeBuffers = false;
                        break;
                    }

                    slot.Prepared = false;
                    slot.Queued = false;
                }
            }

            if (canFreeBuffers)
            {
                uint close = InvokeNative("waveOutClose", () => _native.WaveOutClose(handle));
                if (close != WaveOutNativeConstants.MmSysErrNoError)
                {
                    Trace.TraceWarning(
                        $"waveOutClose failed with error {close}; native buffers are retained.");
                    canFreeBuffers = false;
                }
                else
                {
                    _deviceHandle = IntPtr.Zero;
                }
            }
        }

        if (canFreeBuffers)
        {
            if (slots is not null)
            {
                foreach (var slot in slots)
                    slot?.Dispose();
                _slots = null;
            }

            _bufferDone?.Dispose();
            _bufferDone = null;
            _source = null;
        }
    }

    private static uint InvokeNative(string operation, Func<uint> call)
    {
        try
        {
            return call();
        }
        catch (Exception error)
        {
            Trace.TraceWarning($"{operation} failed: {error.Message}");
            return uint.MaxValue;
        }
    }

    private sealed class BufferSlot : IDisposable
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

        public void Dispose()
        {
            if (HeaderPtr != IntPtr.Zero)
                Marshal.FreeHGlobal(HeaderPtr);
            if (DataHandle.IsAllocated)
                DataHandle.Free();
        }
    }
}
