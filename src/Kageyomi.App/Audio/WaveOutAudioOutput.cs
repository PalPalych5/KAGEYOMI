using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace Kageyomi.App.Audio;

/// <summary>
/// Аудиовыход Windows через встроенный winmm waveOut (PCM 16-bit stereo).
/// Поток-владелец рендерит буферы и освобождает нативные ресурсы только после остановки
/// цикла. Смена жизненного цикла и ограниченное ожидание потока не зависят от блокировки
/// нативных вызовов: если драйвер завис, Dispose возвращается по тайм-ауту, а безопасная
/// очистка выполняется отложенно после возвращения вызова.
/// </summary>
internal class WaveOutAudioOutput : IAudioOutput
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
    private readonly object _stateGate = new();
    private readonly object _nativeGate = new();
    private static readonly int WaveHeaderSize = Marshal.SizeOf<WaveOutHeader>();

    private enum LifecycleState
    {
        Created,
        Starting,
        Running,
        Stopped,
        Disposed
    }

    private DeviceSession? _session;
    private DeviceSession? _retainedSession;
    private bool _resourcesReleased;
    private volatile bool _disposed;
    private LifecycleState _state = LifecycleState.Created;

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

    public bool IsRunning
    {
        get
        {
            lock (_stateGate)
            {
                return _state == LifecycleState.Running &&
                       _session is { Running: true, Thread: { IsAlive: true } };
            }
        }
    }

    public bool TryStart(IAudioSampleSource source, AudioFormat format)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (format.SampleRate <= 0 || format.Channels is not (1 or 2))
            return false;
        if (!_platformSupported)
            return false;

        lock (_stateGate)
        {
            switch (_state)
            {
                case LifecycleState.Disposed:
                case LifecycleState.Stopped:
                case LifecycleState.Starting:
                    return false;
                case LifecycleState.Running:
                    return IsRunningLocked();
            }

            _state = LifecycleState.Starting;
        }

        var session = TryOpenSession(source, format);
        if (session is null)
        {
            lock (_stateGate)
            {
                if (_state == LifecycleState.Starting)
                    _state = LifecycleState.Stopped;
            }
            return false;
        }

        bool abandoned = false;
        bool startFailed = false;
        lock (_stateGate)
        {
            if (_state != LifecycleState.Starting)
            {
                abandoned = true;
            }
            else
            {
                _session = session;
                session.Running = true;
                try
                {
                    session.Thread!.Start();
                    _state = LifecycleState.Running;
                }
                catch (Exception error)
                {
                    Trace.TraceWarning($"Audio output initialization failed: {error.Message}");
                    _session = null;
                    session.Running = false;
                    _state = LifecycleState.Stopped;
                    startFailed = true;
                }
            }
        }

        if (abandoned || startFailed)
        {
            CleanupUnpublishedSession(session);
            return false;
        }

        return true;
    }

    private bool IsRunningLocked() =>
        _state == LifecycleState.Running &&
        _session is { Running: true, Thread: { IsAlive: true } };

    private DeviceSession? TryOpenSession(IAudioSampleSource source, AudioFormat format)
    {
        var session = new DeviceSession(source);
        var bufferDone = session.BufferDone!;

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
        IntPtr handle = IntPtr.Zero;
        bool handleRefAdded = false;
        try
        {
            // Удерживаем refcount SafeWaitHandle на всё время жизни нативной сессии waveOut,
            // чтобы нативный драйвер не получил освобождённый дескриптор события.
            bufferDone.SafeWaitHandle.DangerousAddRef(ref handleRefAdded);
            session.BufferDoneHandleRefAdded = handleRefAdded;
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
            ReleaseOpenFailure(session);
            return null;
        }

        if (result != WaveOutNativeConstants.MmSysErrNoError || handle == IntPtr.Zero)
        {
            Trace.TraceWarning($"waveOutOpen failed with error {result}; audio disabled.");
            ReleaseOpenFailure(session);
            return null;
        }

        session.DeviceHandle = handle;

        int framesPerBuffer = Math.Max(64, format.SampleRate * _bufferMilliseconds / 1000);
        int samplesPerBuffer = framesPerBuffer * format.Channels;
        var slots = new BufferSlot?[_bufferCount];
        try
        {
            for (int i = 0; i < slots.Length; i++)
            {
                var data = new short[samplesPerBuffer];
                var dataHandle = GCHandle.Alloc(data, GCHandleType.Pinned);
                IntPtr headerPtr;
                try
                {
                    headerPtr = Marshal.AllocHGlobal(WaveHeaderSize);
                }
                catch
                {
                    dataHandle.Free();
                    throw;
                }
                slots[i] = new BufferSlot(data, dataHandle, headerPtr);
            }
        }
        catch (Exception error)
        {
            Trace.TraceWarning($"Audio output initialization failed: {error.Message}");
            foreach (var slot in slots)
                slot?.Dispose();
            bool released = CleanupSession(session);
            lock (_stateGate)
            {
                _resourcesReleased = released;
                if (!released)
                    _retainedSession = session;
            }
            session.Cancellation.Dispose();
            return null;
        }

        session.Slots = slots;
        session.Thread = new Thread(() => RenderLoop(session))
        {
            IsBackground = true,
            Name = "Kageyomi.Audio"
        };
        return session;
    }

    private void ReleaseOpenFailure(DeviceSession session)
    {
        if (session.BufferDoneHandleRefAdded && session.BufferDone is not null)
        {
            session.BufferDoneHandleRefAdded = false;
            session.BufferDone.SafeWaitHandle.DangerousRelease();
        }
        session.BufferDone?.Dispose();
        session.BufferDone = null;
        session.Source = null;
        session.Cancellation.Dispose();
        if (Interlocked.Exchange(ref session.CleanupClaimed, 1) == 0)
        {
            session.CleanupReleased = true;
            lock (_stateGate)
                _resourcesReleased = true;
        }
    }

    private void CleanupUnpublishedSession(DeviceSession session)
    {
        bool released;
        try
        {
            released = CleanupSession(session);
        }
        finally
        {
            session.Cancellation.Dispose();
        }

        lock (_stateGate)
        {
            _resourcesReleased = released;
            if (!released)
                _retainedSession = session;
        }
    }

    private void RenderLoop(DeviceSession session)
    {
        var token = session.Cancellation.Token;
        try
        {
            var slots = session.Slots;
            if (slots is null)
                return;

            foreach (var slot in slots)
            {
                if (IsStopping(session, token))
                    return;
                if (slot is null || !RenderAndQueue(session, slot, token))
                {
                    session.Running = false;
                    return;
                }
            }

            while (!IsStopping(session, token))
            {
                try
                {
                    session.BufferDone?.WaitOne(_waitTimeoutMilliseconds);
                }
                catch (ObjectDisposedException)
                {
                    return;
                }

                if (IsStopping(session, token))
                    break;

                foreach (var slot in slots)
                {
                    if (IsStopping(session, token))
                        break;
                    if (slot is null || !slot.Queued)
                        continue;

                    WaveOutHeader header;
                    lock (_nativeGate)
                    {
                        if (session.DeviceHandle == IntPtr.Zero)
                            return;
                        header = Marshal.PtrToStructure<WaveOutHeader>(slot.HeaderPtr);
                    }

                    if ((header.dwFlags & WaveOutNativeConstants.WaveHdrDone) == 0)
                        continue;

                    if (!PrepareSlotForReuse(session, slot, token))
                    {
                        session.Running = false;
                        return;
                    }

                    if (IsStopping(session, token))
                        return;

                    if (!RenderAndQueue(session, slot, token))
                    {
                        session.Running = false;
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
            session.Running = false;
            lock (_stateGate)
            {
                if (_state == LifecycleState.Running)
                    _state = LifecycleState.Stopped;
            }

            bool released = CleanupSession(session);
            try
            {
                session.Cancellation.Dispose();
            }
            catch (ObjectDisposedException)
            {
            }

            lock (_stateGate)
            {
                if (ReferenceEquals(_session, session))
                    _session = null;
                _resourcesReleased = released;
                if (!released)
                    _retainedSession = session;
            }
        }
    }

    private bool IsStopping(DeviceSession session, CancellationToken token) =>
        token.IsCancellationRequested || _disposed || !session.Running;

    private bool PrepareSlotForReuse(DeviceSession session, BufferSlot slot, CancellationToken token)
    {
        lock (_nativeGate)
        {
            if (session.DeviceHandle == IntPtr.Zero)
                return false;
            if (IsStopping(session, token))
                return false;

            uint result;
            try
            {
                result = _native.WaveOutUnprepareHeader(
                    session.DeviceHandle,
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

    private bool RenderAndQueue(DeviceSession session, BufferSlot slot, CancellationToken token)
    {
        var source = session.Source;
        if (source is null)
            return false;

        source.Render(slot.Data.AsSpan());
        if (IsStopping(session, token))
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

        lock (_nativeGate)
        {
            if (session.DeviceHandle == IntPtr.Zero || IsStopping(session, token))
                return false;
            Marshal.StructureToPtr(header, slot.HeaderPtr, false);

            uint prepare;
            try
            {
                prepare = _native.WaveOutPrepareHeader(
                    session.DeviceHandle,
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
            if (IsStopping(session, token))
                return false;

            uint write;
            try
            {
                write = _native.WaveOutWrite(
                    session.DeviceHandle,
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

    internal bool HasRetainedResources
    {
        get
        {
            lock (_stateGate)
                return _retainedSession is not null;
        }
    }

    internal bool ResourcesReleased
    {
        get
        {
            lock (_stateGate)
                return _resourcesReleased;
        }
    }

    public void Dispose()
    {
        DeviceSession? session;
        lock (_stateGate)
        {
            bool alreadyDisposed = _state == LifecycleState.Disposed;
            if (!alreadyDisposed)
            {
                _state = LifecycleState.Disposed;
                _disposed = true;
            }
            session = _session;
            if (session is not null)
                session.Running = false;
            if (alreadyDisposed && session is null)
                return;
        }

        if (session is null)
            return;

        CancelQuietly(session.Cancellation);

        var thread = session.Thread;
        if (thread is null || thread == Thread.CurrentThread)
        {
            // Поток рендера сам выполнит безопасную очистку в finally.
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
            // Поток ещё использует буферы/заголовки или ждёт драйвер. Не освобождаем
            // нативные ресурсы; очистка произойдёт после возвращения нативного вызова.
            Trace.TraceWarning(
                "Audio output thread did not stop within shutdown timeout; cleanup deferred.");
        }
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

    private bool CleanupSession(DeviceSession session)
    {
        if (Interlocked.Exchange(ref session.CleanupClaimed, 1) != 0)
            return session.CleanupReleased;

        bool released;
        lock (_nativeGate)
        {
            var handle = session.DeviceHandle;
            var slots = session.Slots;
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
                        session.DeviceHandle = IntPtr.Zero;
                    }
                }
            }

            if (canFreeBuffers)
            {
                if (slots is not null)
                {
                    foreach (var slot in slots)
                        slot?.Dispose();
                    session.Slots = null;
                }

                if (session.BufferDoneHandleRefAdded && session.BufferDone is not null)
                {
                    session.BufferDoneHandleRefAdded = false;
                    session.BufferDone.SafeWaitHandle.DangerousRelease();
                }

                session.BufferDone?.Dispose();
                session.BufferDone = null;
                session.Source = null;
            }

            released = canFreeBuffers;
        }

        session.CleanupReleased = released;
        return released;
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

    private sealed class DeviceSession
    {
        public DeviceSession(IAudioSampleSource source)
        {
            Source = source;
            BufferDone = new AutoResetEvent(false);
            Cancellation = new CancellationTokenSource();
        }

        public IAudioSampleSource? Source;
        public AutoResetEvent? BufferDone;
        public bool BufferDoneHandleRefAdded;
        public CancellationTokenSource Cancellation;
        public IntPtr DeviceHandle;
        public BufferSlot?[]? Slots;
        public Thread? Thread;
        public volatile bool Running;
        public int CleanupClaimed;
        public volatile bool CleanupReleased;
    }

    private sealed class BufferSlot : IDisposable
    {
        private IntPtr _headerPtr;
        private int _disposed;

        public BufferSlot(short[] data, GCHandle dataHandle, IntPtr headerPtr)
        {
            Data = data;
            DataHandle = dataHandle;
            _headerPtr = headerPtr;
        }

        public short[] Data { get; }
        public GCHandle DataHandle { get; }
        public IntPtr HeaderPtr => Volatile.Read(ref _headerPtr);
        public bool Prepared;
        public bool Queued;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;

            var ptr = Interlocked.Exchange(ref _headerPtr, IntPtr.Zero);
            if (ptr != IntPtr.Zero)
                Marshal.FreeHGlobal(ptr);
            if (DataHandle.IsAllocated)
                DataHandle.Free();
        }
    }
}
