using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Kageyomi.App.Audio;
using Kageyomi.App.Models;
using Kageyomi.Core;

namespace Kageyomi.App.Tests.Audio;

internal sealed class RecordingGameAudio : IGameAudio
{
    public List<AudioSettings> AppliedSettings { get; } = [];
    public List<AudioMusicTrack> Music { get; } = [];
    public List<AudioAmbienceTrack> Ambience { get; } = [];
    public List<AudioUiCue> UiCues { get; } = [];
    public List<AudioCombatCue> CombatCues { get; } = [];
    public List<int> CombatThreadIds { get; } = [];
    public List<bool> PauseStates { get; } = [];
    public List<AudioPlaybackContext> PlaybackContexts { get; } = [];
    public int DisposeCount { get; private set; }
    public bool IsDisposed => DisposeCount > 0;

    public void Apply(AudioSettings settings) => AppliedSettings.Add(settings);
    public void UpdatePlaybackContext(AudioPlaybackContext context) => PlaybackContexts.Add(context);
    public void SetMusic(AudioMusicTrack track) => Music.Add(track);
    public void SetAmbience(AudioAmbienceTrack track) => Ambience.Add(track);
    public void PlayUi(AudioUiCue cue) => UiCues.Add(cue);
    public void PlayCombat(AudioCombatCue cue)
    {
        CombatCues.Add(cue);
        CombatThreadIds.Add(Environment.CurrentManagedThreadId);
    }
    public void SetPaused(bool paused) => PauseStates.Add(paused);
    public void Dispose() => DisposeCount++;
}

internal sealed class FakeAudioOutput : IAudioOutput
{
    public bool StartResult { get; set; } = true;
    public bool ThrowOnStart { get; set; }
    public bool ThrowOnDispose { get; set; }
    public IAudioSampleSource? Source { get; private set; }
    public AudioFormat Format { get; private set; }
    public bool IsRunning { get; private set; }
    public int StartCount { get; private set; }
    public int DisposeCount { get; private set; }
    public int StartThreadId { get; private set; }
    private bool _disposed;

    public bool TryStart(IAudioSampleSource source, AudioFormat format)
    {
        StartCount++;
        StartThreadId = Environment.CurrentManagedThreadId;
        if (_disposed)
            return false;
        if (ThrowOnStart)
            throw new InvalidOperationException("No audio device.");

        Source = source;
        Format = format;
        IsRunning = StartResult;
        return StartResult;
    }

    public void Dispose()
    {
        DisposeCount++;
        _disposed = true;
        IsRunning = false;
        if (ThrowOnDispose)
            throw new InvalidOperationException("Simulated output shutdown failure.");
    }
}

internal sealed class BlockingAudioOutput : IAudioOutput, IDisposable
{
    private readonly Lock _gate = new();
    private bool _disposed;
    private bool _running;

    public ManualResetEventSlim Entered { get; } = new(false);
    public ManualResetEventSlim Release { get; } = new(false);
    public bool StartResult { get; set; } = true;
    public bool ThrowOnStart { get; set; }
    public bool ThrowOnDispose { get; set; }
    public IAudioSampleSource? Source { get; private set; }
    public AudioFormat Format { get; private set; }
    public bool IsRunning { get { lock (_gate) return _running; } }
    public int StartCount { get; private set; }
    public int DisposeCount { get; private set; }
    public int StartThreadId { get; private set; }

    public bool TryStart(IAudioSampleSource source, AudioFormat format)
    {
        StartCount++;
        StartThreadId = Environment.CurrentManagedThreadId;
        Entered.Set();
        Release.Wait(TimeSpan.FromSeconds(10));
        if (ThrowOnStart)
            throw new InvalidOperationException("No audio device.");

        lock (_gate)
        {
            if (_disposed)
                return false;
            Source = source;
            Format = format;
            _running = StartResult;
            return StartResult;
        }
    }

    public void Dispose()
    {
        DisposeCount++;
        lock (_gate)
        {
            _disposed = true;
            _running = false;
        }
        if (ThrowOnDispose)
            throw new InvalidOperationException("Simulated output shutdown failure.");
    }
}

internal sealed class TestAudioAssetProvider : IAudioAssetProvider
{
    private readonly Dictionary<string, byte[]> _files = [with(StringComparer.Ordinal)];
    private readonly Dictionary<string, int> _openCounts = [with(StringComparer.Ordinal)];
    private readonly Dictionary<string, int> _remainingFailures = [with(StringComparer.Ordinal)];

    public bool ThrowForAll { get; set; }
    public Func<string, Stream>? OpenHandler { get; set; }
    public Action<string>? BeforeOpen { get; set; }

    public int OpenCount(string relativePath)
    {
        lock (_openCounts)
            return _openCounts.TryGetValue(relativePath, out var count) ? count : 0;
    }

    public void FailNextOpens(string relativePath, int count)
    {
        lock (_remainingFailures)
            _remainingFailures[relativePath] = count;
    }

    public void AddWave(string relativePath, short[] samples, int sampleRate = 1000, int channels = 1)
    {
        _files[relativePath] = AudioTestWav.CreatePcm16(samples, sampleRate, channels);
    }

    public void AddConstantWave(
        string relativePath,
        short value,
        int frames = 100,
        int sampleRate = 1000,
        int channels = 1)
    {
        var samples = new short[frames * channels];
        Array.Fill(samples, value);
        AddWave(relativePath, samples, sampleRate, channels);
    }

    public void AddAllCatalogWaves(short value = 5000)
    {
        foreach (var path in AudioCatalog.AllRelativePaths)
        {
            if (path.StartsWith("Music/", StringComparison.Ordinal) ||
                path.StartsWith("Ambience/", StringComparison.Ordinal))
            {
                AddConstantWave(path, value, frames: 2205, sampleRate: 22050, channels: 2);
            }
            else
            {
                AddConstantWave(path, value, frames: 441, sampleRate: 44100);
            }
        }
    }

    public void AddRaw(string relativePath, byte[] bytes) => _files[relativePath] = bytes;

    public Stream Open(string relativePath)
    {
        lock (_openCounts)
            _openCounts[relativePath] = _openCounts.TryGetValue(relativePath, out var count) ? count + 1 : 1;

        BeforeOpen?.Invoke(relativePath);
        if (OpenHandler is not null)
            return OpenHandler(relativePath);
        if (ThrowForAll)
            throw new FileNotFoundException("Simulated missing asset.", relativePath);

        lock (_remainingFailures)
        {
            if (_remainingFailures.TryGetValue(relativePath, out var failures) && failures > 0)
            {
                _remainingFailures[relativePath] = failures - 1;
                throw new IOException("Simulated temporary read failure.");
            }
        }

        if (!_files.TryGetValue(relativePath, out var bytes))
            throw new FileNotFoundException("Missing test asset.", relativePath);
        return new MemoryStream(bytes, writable: false);
    }
}

internal static class AudioTestWav
{
    public static byte[] CreatePcm16(
        short[] samples,
        int sampleRate,
        int channels,
        string? extraChunkId = null,
        byte[]? extraChunkData = null)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true);
        writer.Write("RIFF"u8);
        writer.Write(0u); // заглушка размера RIFF, заполняется ниже
        writer.Write("WAVE"u8);

        if (extraChunkId is not null)
        {
            WriteChunk(writer, extraChunkId, extraChunkData ?? []);
        }

        using (var fmt = new MemoryStream())
        using (var fmtWriter = new BinaryWriter(fmt, Encoding.ASCII, leaveOpen: true))
        {
            fmtWriter.Write((ushort)1);
            fmtWriter.Write((ushort)channels);
            fmtWriter.Write((uint)sampleRate);
            fmtWriter.Write((uint)(sampleRate * channels * 2));
            fmtWriter.Write((ushort)(channels * 2));
            fmtWriter.Write((ushort)16);
            WriteChunk(writer, "fmt ", fmt.ToArray());
        }

        using (var data = new MemoryStream())
        using (var dataWriter = new BinaryWriter(data, Encoding.ASCII, leaveOpen: true))
        {
            foreach (var sample in samples)
                dataWriter.Write(sample);
            WriteChunk(writer, "data", data.ToArray());
        }

        writer.Flush();
        byte[] bytes = stream.ToArray();
        BitConverter.TryWriteBytes(bytes.AsSpan(4, 4), (uint)(bytes.Length - 8));
        return bytes;
    }

    private static void WriteChunk(BinaryWriter writer, string id, byte[] data)
    {
        writer.Write(Encoding.ASCII.GetBytes(id));
        writer.Write((uint)data.Length);
        writer.Write(data);
        if ((data.Length & 1) != 0)
            writer.Write((byte)0);
    }
}

internal static class AudioTestData
{
    public static PcmClip ConstantClip(
        string id,
        short value,
        int frames = 1000,
        int sampleRate = 1000,
        int channels = 1)
    {
        var samples = new short[frames * channels];
        Array.Fill(samples, value);
        return new PcmClip(id, samples, sampleRate, channels);
    }

    public static PcmClip StereoConstantClip(string id, short left, short right, int frames = 100, int sampleRate = 1000)
    {
        var samples = new short[frames * 2];
        for (int i = 0; i < frames; i++)
        {
            samples[i * 2] = left;
            samples[i * 2 + 1] = right;
        }
        return new PcmClip(id, samples, sampleRate, 2);
    }

    public static CombatEvent Event(
        CombatEventType type,
        PlayerId actor = PlayerId.Player1,
        PlayerId? target = PlayerId.Player2,
        string? actionId = "quick_strike",
        int damage = 0,
        int frame = 1,
        IntVector2? position = null) =>
        new()
        {
            FrameIndex = frame,
            Type = type,
            ActorId = actor,
            TargetId = target,
            ActionId = actionId,
            DamageDealt = damage,
            Position = position
        };

    public static FrameSnapshot Frame(
        int frameIndex,
        string? player1Action = null,
        int player1MoveFrame = 0,
        string? player2Action = null,
        int player2MoveFrame = 0)
    {
        return new FrameSnapshot
        {
            FrameIndex = frameIndex,
            MatchStatus = MatchStatus.Planning,
            Player1 = new FighterSnapshot
            {
                Id = PlayerId.Player1,
                CurrentActionId = player1Action,
                MoveFrame = player1MoveFrame
            },
            Player2 = new FighterSnapshot
            {
                Id = PlayerId.Player2,
                CurrentActionId = player2Action,
                MoveFrame = player2MoveFrame
            }
        };
    }

    public static RenderSample[] Render(AudioMixer mixer, int frames)
    {
        var buffer = new short[frames * 2];
        mixer.Render(buffer);
        return [.. Enumerable.Range(0, frames).Select(i => new RenderSample(buffer[i * 2], buffer[i * 2 + 1]))];
    }

    public static async Task<bool> WaitUntilAsync(
        Func<bool> condition,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (!condition())
        {
            if (DateTime.UtcNow >= deadline)
                return false;
            await Task.Delay(10, cancellationToken).ConfigureAwait(false);
        }
        return true;
    }
}

internal sealed class AsyncAudioGate : IDisposable
{
    private readonly TaskCompletionSource<int> _entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly ManualResetEventSlim _release = new(false);

    public int EnteredThreadId => _entered.Task.IsCompletedSuccessfully ? _entered.Task.Result : 0;

    public void EnterAndWait(TimeSpan maxWait)
    {
        _entered.TrySetResult(Environment.CurrentManagedThreadId);
        _release.Wait(maxWait);
    }

    public async Task<bool> WaitEnteredAsync(TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        try
        {
            await _entered.Task.WaitAsync(timeout, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
    }

    public void Release() => _release.Set();

    public void Dispose()
    {
        _release.Set();
        _release.Dispose();
    }
}

internal readonly record struct RenderSample(short Left, short Right);
