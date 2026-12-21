using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using Kageyomi.App.Audio;

namespace Kageyomi.App.Tests;

/// <summary>
/// Управляемая подмена WinMM waveOut: записывает порядок вызовов, проверяет
/// состояние WAVEHDR, поддерживает управляемое асинхронное завершение буферов
/// и позволяет воспроизводить ошибки без реального устройства.
/// </summary>
internal sealed class FakeWaveOutNativeApi : IWaveOutNativeApi
{
    private readonly object _gate = new();
    private readonly List<string> _calls = new();
    private readonly List<IntPtr> _headers = new();
    private readonly HashSet<IntPtr> _prepared = new();
    private readonly List<IntPtr> _queue = new();
    private int _callbackSignals;

    public uint OpenResult { get; set; }
    public uint PrepareResult { get; set; }
    public uint WriteResult { get; set; }
    public uint ResetResult { get; set; }
    public uint UnprepareResult { get; set; } = 0;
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
    public List<string> Violations { get; } = new();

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
            return _calls.ToArray();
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

    public uint WaveOutOpen(
        out IntPtr device,
        uint deviceId,
        ref WaveOutFormat format,
        IntPtr callback,
        IntPtr instance,
        uint flags)
    {
        lock (_gate)
        {
            _calls.Add("open");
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
        lock (_gate)
        {
            _calls.Add("close");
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
        lock (_gate)
        {
            _calls.Add("prepare");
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
        lock (_gate)
        {
            _calls.Add("unprepare");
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
        lock (_gate)
        {
            _calls.Add("write");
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
        lock (_gate)
        {
            _calls.Add("reset");
            OnReset?.Invoke();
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

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetEvent(IntPtr hEvent);
}

internal sealed class BlockingAudioSource : IAudioSampleSource
{
    private readonly ManualResetEventSlim _entered = new(false);
    private readonly ManualResetEventSlim _release = new(false);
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
}
