using System;
using System.Runtime.InteropServices;

namespace Kageyomi.App.Audio;

/// <summary>Константы WinMM waveOut и флаги WAVEHDR.</summary>
internal static class WaveOutNativeConstants
{
    public const uint WaveMapper = 0xFFFFFFFF;
    public const uint CallbackEvent = 0x00050000;
    public const uint MmSysErrNoError = 0;
    public const uint WaveErrStillPlaying = 33;
    public const uint WaveHdrDone = 0x00000001;
    public const uint WaveHdrPrepared = 0x00000002;
    public const uint WaveHdrInQueue = 0x00000010;
}

[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal struct WaveOutFormat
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
internal struct WaveOutHeader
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

/// <summary>
/// Минимальный слой взаимодействия с WinMM waveOut. Позволяет подменять нативный API
/// в тестах и воспроизводить ошибки устройства/порядок вызовов без аудиооборудования.
/// </summary>
internal interface IWaveOutNativeApi
{
    uint WaveOutOpen(
        out IntPtr device,
        uint deviceId,
        ref WaveOutFormat format,
        IntPtr callback,
        IntPtr instance,
        uint flags);

    uint WaveOutClose(IntPtr device);
    uint WaveOutPrepareHeader(IntPtr device, IntPtr header, uint size);
    uint WaveOutUnprepareHeader(IntPtr device, IntPtr header, uint size);
    uint WaveOutWrite(IntPtr device, IntPtr header, uint size);
    uint WaveOutReset(IntPtr device);
}

internal sealed partial class WinMmWaveOutNativeApi : IWaveOutNativeApi
{
    public uint WaveOutOpen(
        out IntPtr device,
        uint deviceId,
        ref WaveOutFormat format,
        IntPtr callback,
        IntPtr instance,
        uint flags) =>
        NativeWaveOutOpen(out device, deviceId, ref format, callback, instance, flags);

    public uint WaveOutClose(IntPtr device) => NativeWaveOutClose(device);

    public uint WaveOutPrepareHeader(IntPtr device, IntPtr header, uint size) =>
        NativeWaveOutPrepareHeader(device, header, size);

    public uint WaveOutUnprepareHeader(IntPtr device, IntPtr header, uint size) =>
        NativeWaveOutUnprepareHeader(device, header, size);

    public uint WaveOutWrite(IntPtr device, IntPtr header, uint size) =>
        NativeWaveOutWrite(device, header, size);

    public uint WaveOutReset(IntPtr device) => NativeWaveOutReset(device);

    [LibraryImport("winmm.dll", EntryPoint = "waveOutOpen")]
    private static partial uint NativeWaveOutOpen(
        out IntPtr hWaveOut,
        uint uDeviceID,
        ref WaveOutFormat lpFormat,
        IntPtr dwCallback,
        IntPtr dwInstance,
        uint dwFlags);

    [LibraryImport("winmm.dll", EntryPoint = "waveOutClose")]
    private static partial uint NativeWaveOutClose(IntPtr hWaveOut);

    [LibraryImport("winmm.dll", EntryPoint = "waveOutPrepareHeader")]
    private static partial uint NativeWaveOutPrepareHeader(IntPtr hWaveOut, IntPtr lpWaveOutHdr, uint uSize);

    [LibraryImport("winmm.dll", EntryPoint = "waveOutUnprepareHeader")]
    private static partial uint NativeWaveOutUnprepareHeader(IntPtr hWaveOut, IntPtr lpWaveOutHdr, uint uSize);

    [LibraryImport("winmm.dll", EntryPoint = "waveOutWrite")]
    private static partial uint NativeWaveOutWrite(IntPtr hWaveOut, IntPtr lpWaveOutHdr, uint uSize);

    [LibraryImport("winmm.dll", EntryPoint = "waveOutReset")]
    private static partial uint NativeWaveOutReset(IntPtr hWaveOut);
}
