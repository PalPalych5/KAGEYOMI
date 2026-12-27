using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using Kageyomi.App.Audio;

namespace Kageyomi.App.Tests.Audio;

internal sealed class BlockingNativeCall(string operation) : IDisposable
{
    private readonly ManualResetEventSlim _entered = new(false);
    private readonly ManualResetEventSlim _released = new(false);

    public string Operation { get; } = operation;
    public bool HasEntered => _entered.IsSet;
    public bool WaitUntilEntered(TimeSpan timeout) => _entered.Wait(timeout);
    public void Release() => _released.Set();

    internal void Enter()
    {
        try
        {
            _entered.Set();
            _released.Wait(TimeSpan.FromSeconds(30));
        }
        catch (ObjectDisposedException)
        {
            // Тест уже завершился и освободил управляющую синхронизацию.
        }
    }

    public void Dispose()
    {
        _released.Set();
        _entered.Dispose();
        _released.Dispose();
    }
}

/// <summary>
/// Управляемая подмена WinMM waveOut: записывает порядок вызовов, проверяет
/// состояние WAVEHDR, поддерживает управляемое асинхронное завершение буферов,
/// блокирование отдельных нативных вызовов и позволяет воспроизводить ошибки
/// без реального устройства.
/// </summary>
internal sealed partial class FakeWaveOutNativeApi : IWaveOutNativeApi
{
    private readonly Lock _gate = new();
    private readonly List<string> _calls = [];
    private readonly Dictionary<string, int> _callCounts = [with(StringComparer.Ordinal)];
    private readonly List<BlockedCallRegistration> _blockers = [];
    private readonly List<IntPtr> _headers = [];
    private readonly HashSet<IntPtr> _prepared = [];
    private readonly List<IntPtr> _queue = [];
    private int _callbackSignals;

    public uint OpenResult { get; set; }
    public uint PrepareResult { get; set; }
    public uint WriteResult { get; set; }
    public uint ResetResult { get; set; }
    public uint UnprepareResult { get; set; }
    public int UnprepareStillPlayingRemaining { get; set; }
    public uint CloseResult { get; set; }
    public bool MarkDoneOnWrite { get; set; } = true;
    public bool ThrowOnOpen { get; set; }
    public bool ThrowOnClose { get; set; }
    public bool ThrowOnReset { get; set; }
    public Action? OnReset { get; set; }
    public IntPtr DeviceHandle { get; set; } = new(0x1234);
    public WaveOutFormat? LastFormat { get; private set; }
    public IntPtr CallbackHandle { get; private set; }
    public uint OpenFlags { get; private set; }
    public List<string> Violations { get; } = [];

    public int OpenCalls => Count("open");
    public int CloseCalls => Count("close");
    public int PrepareCalls => Count("prepare");
    public int WriteCalls => Count("write");
    public int ResetCalls => Count("reset");
    public int UnprepareCalls => Count("unprepare");
    public int CallbackSignals
    {
        get
        {
            lock (_gate)
                return _callbackSignals;
        }
    }

    public int InQueueCount
    {
        get
        {
            lock (_gate)
                return _queue.Count;
        }
    }

    public string[] CallsSnapshot()
    {
        lock (_gate)
            return [.. _calls];
    }

    public int CompleteBuffers(int count = int.MaxValue)
    {
        IntPtr callback;
        int completed = 0;
        lock (_gate)
        {
            callback = CallbackHandle;
            while (completed < count && _queue.Count > 0)
            {
                var header = _queue[0];
                _queue.RemoveAt(0);
                var value = Marshal.PtrToStructure<WaveOutHeader>(header);
                value.dwFlags &= ~WaveOutNativeConstants.WaveHdrInQueue;
                value.dwFlags |= WaveOutNativeConstants.WaveHdrDone;
                Marshal.StructureToPtr(value, header, false);
                completed++;
            }

            if (completed > 0)
                _callbackSignals++;
        }

        if (completed > 0 && callback != IntPtr.Zero)
            SignalNativeEvent(callback);
        return completed;
    }

    private static void SignalNativeEvent(IntPtr handle)
    {
        if (!OperatingSystem.IsWindows())
            return;
        try
        {
            SetEvent(handle);
        }
        catch
        {
            // Тестовая сигнализация не должна ронять тест на платформах без kernel32.
        }
    }

    public BlockingNativeCall BlockCall(string operation, int occurrence = 1)
    {
        var blocker = new BlockingNativeCall(operation);
        lock (_gate)
            _blockers.Add(new BlockedCallRegistration(operation, occurrence, blocker));
        return blocker;
    }

    private void EnterNativeCall(string operation)
    {
        BlockingNativeCall? blocker = null;
        lock (_gate)
        {
            _calls.Add(operation);
            int occurrence = (_callCounts.TryGetValue(operation, out var count) ? count : 0) + 1;
            _callCounts[operation] = occurrence;
            for (int i = 0; i < _blockers.Count; i++)
            {
                var registration = _blockers[i];
                if (registration.Operation == operation && registration.Occurrence == occurrence)
                {
                    blocker = registration.Call;
                    _blockers.RemoveAt(i);
                    break;
                }
            }
        }

        blocker?.Enter();
    }

    public uint WaveOutOpen(
        out IntPtr device,
        uint deviceId,
        ref WaveOutFormat format,
        IntPtr callback,
        IntPtr instance,
        uint flags)
    {
        EnterNativeCall("open");
        lock (_gate)
        {
            if (ThrowOnOpen)
                throw new DllNotFoundException("Simulated missing winmm.dll.");
            LastFormat = format;
            CallbackHandle = callback;
            OpenFlags = flags;
            if (OpenResult != 0)
            {
                device = IntPtr.Zero;
                return OpenResult;
            }
            device = DeviceHandle;
            return 0;
        }
    }

    public uint WaveOutClose(IntPtr device)
    {
        EnterNativeCall("close");
        lock (_gate)
        {
            if (ThrowOnClose)
                throw new InvalidOperationException("Simulated close failure.");
            if (CloseResult != 0)
                return CloseResult;
            if (_queue.Count > 0)
                Violations.Add("close while buffers are queued");
            return 0;
        }
    }

    public uint WaveOutPrepareHeader(IntPtr device, IntPtr header, uint size)
    {
        EnterNativeCall("prepare");
        lock (_gate)
        {
            if (!_headers.Contains(header))
                _headers.Add(header);
            if (PrepareResult != 0)
                return PrepareResult;

            var value = Marshal.PtrToStructure<WaveOutHeader>(header);
            if ((value.dwFlags & WaveOutNativeConstants.WaveHdrPrepared) != 0)
                Violations.Add("prepare on already-prepared header");
            value.dwFlags |= WaveOutNativeConstants.WaveHdrPrepared;
            Marshal.StructureToPtr(value, header, false);
            _prepared.Add(header);
            return 0;
        }
    }

    public uint WaveOutUnprepareHeader(IntPtr device, IntPtr header, uint size)
    {
        EnterNativeCall("unprepare");
        lock (_gate)
        {
            if (UnprepareStillPlayingRemaining > 0)
            {
                UnprepareStillPlayingRemaining--;
                return WaveOutNativeConstants.WaveErrStillPlaying;
            }
            if (UnprepareResult != 0)
                return UnprepareResult;
            if (_queue.Contains(header))
            {
                Violations.Add("unprepare while buffer is queued");
                return WaveOutNativeConstants.WaveErrStillPlaying;
            }
            if (!_prepared.Remove(header))
            {
                Violations.Add("unprepare on unprepared header");
                return 0;
            }

            var value = Marshal.PtrToStructure<WaveOutHeader>(header);
            value.dwFlags &= ~(WaveOutNativeConstants.WaveHdrPrepared | WaveOutNativeConstants.WaveHdrDone);
            Marshal.StructureToPtr(value, header, false);
            return 0;
        }
    }

    public uint WaveOutWrite(IntPtr device, IntPtr header, uint size)
    {
        EnterNativeCall("write");
        lock (_gate)
        {
            if (WriteResult != 0)
                return WriteResult;
            if (!_prepared.Contains(header))
                Violations.Add("write on unprepared header");
            if (_queue.Contains(header))
                Violations.Add("write on header already in queue");

            var value = Marshal.PtrToStructure<WaveOutHeader>(header);
            if ((value.dwFlags & WaveOutNativeConstants.WaveHdrPrepared) == 0)
                Violations.Add("write header without prepared flag");
            value.dwFlags |= WaveOutNativeConstants.WaveHdrInQueue;
            if (MarkDoneOnWrite)
            {
                value.dwFlags &= ~WaveOutNativeConstants.WaveHdrInQueue;
                value.dwFlags |= WaveOutNativeConstants.WaveHdrDone;
            }
            else
            {
                _queue.Add(header);
            }
            Marshal.StructureToPtr(value, header, false);
            return 0;
        }
    }

    public uint WaveOutReset(IntPtr device)
    {
        EnterNativeCall("reset");
        OnReset?.Invoke();
        lock (_gate)
        {
            if (ThrowOnReset)
                throw new InvalidOperationException("Simulated reset failure.");
            if (ResetResult != 0)
                return ResetResult;
            foreach (var header in _headers)
            {
                var value = Marshal.PtrToStructure<WaveOutHeader>(header);
                if ((value.dwFlags & WaveOutNativeConstants.WaveHdrPrepared) == 0)
                    continue;
                value.dwFlags &= ~WaveOutNativeConstants.WaveHdrInQueue;
                value.dwFlags |= WaveOutNativeConstants.WaveHdrDone;
                Marshal.StructureToPtr(value, header, false);
            }
            _queue.Clear();
            return 0;
        }
    }

    private readonly record struct BlockedCallRegistration(
        string Operation,
        int Occurrence,
        BlockingNativeCall Call);

    private int Count(string operation)
    {
        lock (_gate)
        {
            int count = 0;
            foreach (var call in _calls)
            {
                if (string.Equals(call, operation, StringComparison.Ordinal))
                    count++;
            }
            return count;
        }
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetEvent(IntPtr hEvent);
}

internal sealed class BlockingAudioSource : IAudioSampleSource, IDisposable
{
    private readonly ManualResetEventSlim _entered = new(false);
    private readonly ManualResetEventSlim _release = new(false);
    private int _disposed;
    private int _renderCalls;
    private volatile bool _rendering;
    private volatile bool _block;

    public bool BlockNextRender
    {
        set => _block = value;
    }

    public bool IsRendering => _rendering;
    public int RenderCalls => Volatile.Read(ref _renderCalls);
    public bool WaitUntilEntered(TimeSpan timeout) => _entered.Wait(timeout);
    public void Release() => _release.Set();

    public void Render(Span<short> destination)
    {
        _rendering = true;
        Interlocked.Increment(ref _renderCalls);
        destination.Clear();
        _entered.Set();
        if (_block)
            _release.Wait(TimeSpan.FromSeconds(10));
        _rendering = false;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        _entered.Dispose();
        _release.Dispose();
    }
}
