using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Kageyomi.App.Audio;
using Kageyomi.App.Models;
using Xunit;

namespace Kageyomi.App.Tests;

public sealed class AudioLoadingTests
{
    [Fact]
    public void WavDecoderReadsPcmDataInBulkInsteadOfPerSample()
    {
        const int frames = 20000;
        var samples = new short[frames];
        for (int i = 0; i < samples.Length; i++)
            samples[i] = (short)(i % 1000);
        byte[] bytes = AudioTestWav.CreatePcm16(samples, 44100, channels: 1);
        using var stream = new CountingReadStream(new MemoryStream(bytes));
        var clip = WavPcmDecoder.Decode(stream, "bulk");

        Assert.Equal(samples, clip.Samples);
        Assert.InRange(stream.ReadCalls, 1, 12);
        Assert.True(stream.BytesRead >= 12 + 8 + 16 + 8 + frames * 2);
    }

    [Fact]
    public async Task RepositorySharesConcurrentDecodeAndCachesResult()
    {
        const string path = "Ui/ui_click.wav";
        var provider = new TestAudioAssetProvider();
        provider.AddConstantWave(path, 12345, frames: 100, sampleRate: 8000);
        using var entered = new ManualResetEventSlim(false);
        using var release = new ManualResetEventSlim(false);
        provider.BeforeOpen = _ =>
        {
            entered.Set();
            release.Wait(TimeSpan.FromSeconds(5));
        };
        var repository = new AudioClipRepository(provider);
        try
        {
            var tasks = Enumerable.Range(0, 6)
                .Select(_ => repository.LoadAsync(path, TestContext.Current.CancellationToken))
                .ToArray();

            Assert.True(entered.Wait(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));
            Assert.Equal(1, provider.OpenCount(path));

            release.Set();
            var results = await Task.WhenAll(tasks);
            Assert.All(results, clip => Assert.NotNull(clip));
            Assert.Same(results[0], results[1]);
            Assert.Equal(1, provider.OpenCount(path));

            var cached = await repository.LoadAsync(path, TestContext.Current.CancellationToken);
            Assert.Same(results[0], cached);
            Assert.Equal(1, provider.OpenCount(path));
        }
        finally
        {
            release.Set();
            repository.Dispose();
        }
    }

    [Fact]
    public async Task RepositoryRetriesAfterTransientFailureWithoutCachingFailure()
    {
        const string path = "Ui/ui_click.wav";
        var provider = new TestAudioAssetProvider();
        provider.AddConstantWave(path, 1000, frames: 50, sampleRate: 8000);
        provider.FailNextOpens(path, 1);
        long now = 0;
        using var repository = new AudioClipRepository(provider, () => now);

        Assert.Null(await repository.LoadAsync(path, TestContext.Current.CancellationToken));
        Assert.Equal(1, provider.OpenCount(path));

        now += AudioClipRepository.BaseRetryDelayMs;
        var clip = await repository.LoadAsync(path, TestContext.Current.CancellationToken);
        Assert.NotNull(clip);
        Assert.Equal(2, provider.OpenCount(path));

        Assert.Same(clip, await repository.LoadAsync(path, TestContext.Current.CancellationToken));
        Assert.Equal(2, provider.OpenCount(path));
    }

    [Fact]
    public async Task RepositoryAppliesBoundedBackoffAndRecoversAfterClockAdvance()
    {
        const string path = "Ui/ui_click.wav";
        var provider = new TestAudioAssetProvider();
        provider.AddConstantWave(path, 1000, frames: 50, sampleRate: 8000);
        provider.FailNextOpens(path, 2);
        long now = 0;
        using var repository = new AudioClipRepository(provider, () => now);

        Assert.Null(await repository.LoadAsync(path, TestContext.Current.CancellationToken));
        Assert.Equal(1, provider.OpenCount(path));

        Assert.Null(await repository.LoadAsync(path, TestContext.Current.CancellationToken));
        Assert.Equal(1, provider.OpenCount(path));

        now += AudioClipRepository.BaseRetryDelayMs - 1;
        Assert.Null(await repository.LoadAsync(path, TestContext.Current.CancellationToken));
        Assert.Equal(1, provider.OpenCount(path));

        now += 1;
        Assert.Null(await repository.LoadAsync(path, TestContext.Current.CancellationToken));
        Assert.Equal(2, provider.OpenCount(path));

        now += AudioClipRepository.BaseRetryDelayMs;
        Assert.Null(await repository.LoadAsync(path, TestContext.Current.CancellationToken));
        Assert.Equal(2, provider.OpenCount(path));

        now += AudioClipRepository.BaseRetryDelayMs;
        var clip = await repository.LoadAsync(path, TestContext.Current.CancellationToken);
        Assert.NotNull(clip);
        Assert.Equal(3, provider.OpenCount(path));
        Assert.Same(clip, await repository.LoadAsync(path, TestContext.Current.CancellationToken));
        Assert.Equal(3, provider.OpenCount(path));
    }

    [Fact]
    public void RepositoryRetryDelayIsBounded()
    {
        Assert.Equal(500, AudioClipRepository.RetryDelayMs(1));
        Assert.Equal(1000, AudioClipRepository.RetryDelayMs(2));
        Assert.Equal(2000, AudioClipRepository.RetryDelayMs(3));
        Assert.Equal(4000, AudioClipRepository.RetryDelayMs(4));
        Assert.Equal(8000, AudioClipRepository.RetryDelayMs(5));
        Assert.Equal(8000, AudioClipRepository.RetryDelayMs(50));
    }

    [Fact]
    public async Task CancelledWaiterDoesNotCancelSharedLoad()
    {
        const string path = "Ui/ui_click.wav";
        var provider = new TestAudioAssetProvider();
        provider.AddConstantWave(path, 1000, frames: 50, sampleRate: 8000);
        using var entered = new ManualResetEventSlim(false);
        using var release = new ManualResetEventSlim(false);
        provider.BeforeOpen = _ =>
        {
            entered.Set();
            release.Wait(TimeSpan.FromSeconds(5));
        };
        using var repository = new AudioClipRepository(provider);
        try
        {
            var shared = repository.LoadAsync(path, TestContext.Current.CancellationToken);
            Assert.True(entered.Wait(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));

            using var cancellation = new CancellationTokenSource();
            var waiter = repository.LoadAsync(path, cancellation.Token);
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiter);

            release.Set();
            var clip = await shared;
            Assert.NotNull(clip);
            Assert.Equal(1, provider.OpenCount(path));
        }
        finally
        {
            release.Set();
        }
    }

    [Fact]
    public async Task RepositoryDoesNotCacheResultIfDisposedDuringDecode()
    {
        const string path = "Ui/ui_click.wav";
        var provider = new TestAudioAssetProvider();
        provider.AddConstantWave(path, 1000, frames: 50, sampleRate: 8000);
        using var entered = new ManualResetEventSlim(false);
        using var release = new ManualResetEventSlim(false);
        provider.BeforeOpen = _ =>
        {
            entered.Set();
            release.Wait(TimeSpan.FromSeconds(5));
        };
        var repository = new AudioClipRepository(provider);
        try
        {
            var loadTask = repository.LoadAsync(path, TestContext.Current.CancellationToken);
            Assert.True(entered.Wait(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));

            repository.Dispose();
            release.Set();

            Assert.Null(await loadTask);
            Assert.Null(await repository.LoadAsync(path, TestContext.Current.CancellationToken));
        }
        finally
        {
            release.Set();
            repository.Dispose();
        }
    }

    [Fact]
    public async Task RepositoryAllowsAddingMissingFileBetweenAttempts()
    {
        const string path = "Ui/ui_click.wav";
        var provider = new TestAudioAssetProvider();
        long now = 0;
        using var repository = new AudioClipRepository(provider, () => now);

        Assert.Null(await repository.LoadAsync(path, TestContext.Current.CancellationToken));

        provider.AddConstantWave(path, 1000, frames: 50, sampleRate: 8000);
        now += AudioClipRepository.BaseRetryDelayMs;
        Assert.NotNull(await repository.LoadAsync(path, TestContext.Current.CancellationToken));
        Assert.Equal(2, provider.OpenCount(path));
    }

    [Fact]
    public async Task MusicRequestDoesNotBlockCallerAndDecodesOffCallerThread()
    {
        const string path = "Music/menu_theme.wav";
        var provider = new TestAudioAssetProvider();
        provider.AddConstantWave(path, 5000, frames: 2205, sampleRate: 22050, channels: 2);
        using var entered = new ManualResetEventSlim(false);
        using var release = new ManualResetEventSlim(false);
        int openThreadId = 0;
        provider.BeforeOpen = _ =>
        {
            openThreadId = Environment.CurrentManagedThreadId;
            entered.Set();
            release.Wait(TimeSpan.FromSeconds(5));
        };
        var output = new FakeAudioOutput();
        using var director = new GameAudioDirector(provider, output);
        try
        {
            await director.WaitForPendingLoadsAsync();
            var watch = System.Diagnostics.Stopwatch.StartNew();
            director.SetMusic(AudioMusicTrack.Menu);
            watch.Stop();

            Assert.True(entered.Wait(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));
            Assert.True(watch.ElapsedMilliseconds < 200, $"SetMusic blocked for {watch.ElapsedMilliseconds} ms.");
            Assert.NotEqual(Environment.CurrentManagedThreadId, openThreadId);
            Assert.Equal(0, director.Mixer.ActiveVoiceCount);

            release.Set();
            await director.WaitForPendingLoadsAsync();
            Assert.Equal(1, director.Mixer.ActiveVoiceCount);
            Assert.Equal(AudioMusicTrack.Menu, director.CurrentMusic);
        }
        finally
        {
            release.Set();
        }
    }

    [Fact]
    public async Task RapidTrackSwitchAppliesLatestTrackAndIgnoresStaleLoad()
    {
        var provider = new TestAudioAssetProvider();
        provider.AddConstantWave("Music/menu_theme.wav", 2000, frames: 22050, sampleRate: 22050, channels: 2);
        provider.AddConstantWave("Music/battle_theme.wav", 8000, frames: 22050, sampleRate: 22050, channels: 2);
        using var menuEntered = new ManualResetEventSlim(false);
        using var menuRelease = new ManualResetEventSlim(false);
        using var battleEntered = new ManualResetEventSlim(false);
        using var battleRelease = new ManualResetEventSlim(false);
        provider.BeforeOpen = path =>
        {
            if (path == "Music/menu_theme.wav")
            {
                menuEntered.Set();
                menuRelease.Wait(TimeSpan.FromSeconds(5));
            }
            else if (path == "Music/battle_theme.wav")
            {
                battleEntered.Set();
                battleRelease.Wait(TimeSpan.FromSeconds(5));
            }
        };
        var output = new FakeAudioOutput();
        using var director = new GameAudioDirector(provider, output);
        try
        {
            await director.WaitForPendingLoadsAsync();
            director.Apply(new AudioSettings(100, 100, 100, 100, 100));
            director.SetMusic(AudioMusicTrack.Menu);
            Assert.True(menuEntered.Wait(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));

            director.SetMusic(AudioMusicTrack.Battle);
            Assert.True(battleEntered.Wait(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));
            battleRelease.Set();
            Assert.True(
                SpinWait.SpinUntil(() => director.Mixer.ActiveVoiceCount == 1, TimeSpan.FromSeconds(2)),
                "Battle track was not applied.");

            var buffer = new short[44100 * 2];
            output.Source!.Render(buffer);
            int expected = (int)Math.Round(8000 * AudioCatalog.GetMusic(AudioMusicTrack.Battle)!.Gain);
            Assert.InRange(buffer[^2], expected - 100, expected + 100);

            menuRelease.Set();
            await director.WaitForPendingLoadsAsync();
            output.Source.Render(buffer);
            Assert.InRange(buffer[^2], expected - 100, expected + 100);
            Assert.Equal(AudioMusicTrack.Battle, director.CurrentMusic);
        }
        finally
        {
            menuRelease.Set();
            battleRelease.Set();
        }
    }

    [Fact]
    public async Task RapidAmbienceSwitchAppliesLatestTrackAndIgnoresStaleLoad()
    {
        var provider = new TestAudioAssetProvider();
        provider.AddConstantWave("Ambience/menu_garden.wav", 2000, frames: 22050, sampleRate: 22050, channels: 2);
        provider.AddConstantWave("Ambience/battle_waterfall.wav", 8000, frames: 22050, sampleRate: 22050, channels: 2);
        using var menuEntered = new ManualResetEventSlim(false);
        using var menuRelease = new ManualResetEventSlim(false);
        using var battleEntered = new ManualResetEventSlim(false);
        using var battleRelease = new ManualResetEventSlim(false);
        provider.BeforeOpen = path =>
        {
            if (path == "Ambience/menu_garden.wav")
            {
                menuEntered.Set();
                menuRelease.Wait(TimeSpan.FromSeconds(5));
            }
            else if (path == "Ambience/battle_waterfall.wav")
            {
                battleEntered.Set();
                battleRelease.Wait(TimeSpan.FromSeconds(5));
            }
        };
        var output = new FakeAudioOutput();
        using var director = new GameAudioDirector(provider, output);
        try
        {
            await director.WaitForPendingLoadsAsync();
            director.Apply(new AudioSettings(100, 100, 100, 100, 100));
            director.SetAmbience(AudioAmbienceTrack.Menu);
            Assert.True(menuEntered.Wait(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));

            director.SetAmbience(AudioAmbienceTrack.Battle);
            Assert.True(battleEntered.Wait(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));
            battleRelease.Set();
            Assert.True(
                SpinWait.SpinUntil(() => director.Mixer.ActiveVoiceCount == 1, TimeSpan.FromSeconds(2)),
                "Battle ambience was not applied.");

            var buffer = new short[44100 * 2];
            output.Source!.Render(buffer);
            int expected = (int)Math.Round(8000 * AudioCatalog.GetAmbience(AudioAmbienceTrack.Battle)!.Gain);
            Assert.InRange(buffer[^2], expected - 100, expected + 100);

            menuRelease.Set();
            await director.WaitForPendingLoadsAsync();
            output.Source.Render(buffer);
            Assert.InRange(buffer[^2], expected - 100, expected + 100);
            Assert.Equal(AudioAmbienceTrack.Battle, director.CurrentAmbience);
        }
        finally
        {
            menuRelease.Set();
            battleRelease.Set();
        }
    }

    [Fact]
    public async Task CueRequestedBeforePreloadPlaysAfterBackgroundLoadWithoutBlockingCaller()
    {
        const string path = "Ui/ui_click.wav";
        const string combatPath = "Combat/hit_light.wav";
        var provider = new TestAudioAssetProvider();
        provider.AddConstantWave(path, 1234, frames: 441, sampleRate: 44100);
        provider.AddConstantWave(combatPath, 1234, frames: 441, sampleRate: 44100);
        using var entered = new ManualResetEventSlim(false);
        using var release = new ManualResetEventSlim(false);
        provider.BeforeOpen = _ =>
        {
            entered.Set();
            release.Wait(TimeSpan.FromSeconds(5));
        };
        var output = new FakeAudioOutput();
        using var director = new GameAudioDirector(provider, output);
        try
        {
            await director.WaitForPendingLoadsAsync();
            var watch = System.Diagnostics.Stopwatch.StartNew();
            director.PlayUi(AudioUiCue.Click);
            director.PlayCombat(AudioCombatCue.HitLight);
            watch.Stop();

            Assert.True(entered.Wait(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));
            Assert.True(watch.ElapsedMilliseconds < 200, $"Cue request blocked for {watch.ElapsedMilliseconds} ms.");
            Assert.Equal(0, director.Mixer.ActiveVoiceCount);

            release.Set();
            await director.WaitForPendingLoadsAsync();
            Assert.Equal(2, director.Mixer.ActiveVoiceCount);
        }
        finally
        {
            release.Set();
        }
    }

    [Fact]
    public async Task RepeatedCombatEventsDuringFailureBackoffDoNotStartLoads()
    {
        const string path = "Combat/hit_light.wav";
        var provider = new TestAudioAssetProvider();
        provider.AddConstantWave(path, 1234, frames: 441, sampleRate: 44100);
        provider.FailNextOpens(path, 2);
        long now = 0;
        var output = new FakeAudioOutput();
        using var director = new GameAudioDirector(provider, output, () => now);
        await director.WaitForPendingLoadsAsync();

        director.PlayCombat(AudioCombatCue.HitLight);
        await director.WaitForPendingLoadsAsync();
        Assert.Equal(1, provider.OpenCount(path));
        Assert.Equal(0, director.Mixer.StartedOneShotCount);

        for (int i = 0; i < 10; i++)
        {
            director.PlayCombat(AudioCombatCue.HitLight);
            await director.WaitForPendingLoadsAsync();
        }
        Assert.Equal(1, provider.OpenCount(path));
        Assert.Equal(0, director.Mixer.StartedOneShotCount);

        now += AudioClipRepository.BaseRetryDelayMs;
        director.PlayCombat(AudioCombatCue.HitLight);
        await director.WaitForPendingLoadsAsync();
        Assert.Equal(2, provider.OpenCount(path));
        Assert.Equal(0, director.Mixer.StartedOneShotCount);

        for (int i = 0; i < 10; i++)
        {
            director.PlayCombat(AudioCombatCue.HitLight);
            await director.WaitForPendingLoadsAsync();
        }
        Assert.Equal(2, provider.OpenCount(path));
        Assert.Equal(0, director.Mixer.StartedOneShotCount);

        now += AudioClipRepository.BaseRetryDelayMs * 2;
        director.PlayCombat(AudioCombatCue.HitLight);
        await director.WaitForPendingLoadsAsync();
        Assert.Equal(3, provider.OpenCount(path));
        Assert.Equal(1, director.Mixer.StartedOneShotCount);
    }

    [Fact]
    public async Task FailedMusicLoadCanBeRetriedAfterBackoffByNextRequest()
    {
        const string path = "Music/menu_theme.wav";
        var provider = new TestAudioAssetProvider();
        provider.AddAllCatalogWaves();
        provider.FailNextOpens(path, 1);
        var output = new FakeAudioOutput();
        long now = 0;
        using var director = new GameAudioDirector(provider, output, () => now);

        director.SetMusic(AudioMusicTrack.Menu);
        await director.WaitForPendingLoadsAsync();
        Assert.Equal(0, director.Mixer.ActiveVoiceCount);
        Assert.Equal(1, provider.OpenCount(path));

        now += AudioClipRepository.BaseRetryDelayMs;
        director.SetMusic(AudioMusicTrack.Menu);
        await director.WaitForPendingLoadsAsync();
        Assert.Equal(1, director.Mixer.ActiveVoiceCount);
        Assert.Equal(2, provider.OpenCount(path));
    }

    [Fact]
    public async Task StartPreloadLoadsShortCuesOnceAndDoesNotDecodeMusicLoops()
    {
        var provider = new TestAudioAssetProvider();
        provider.AddAllCatalogWaves();
        var output = new FakeAudioOutput();
        using var director = new GameAudioDirector(provider, output);

        director.StartPreload();
        await director.WaitForPendingLoadsAsync();
        director.StartPreload();
        await director.WaitForPendingLoadsAsync();

        foreach (var path in AudioCatalog.PreloadPaths)
            Assert.Equal(1, provider.OpenCount(path));
        foreach (var path in AudioCatalog.AllRelativePaths.Except(AudioCatalog.PreloadPaths))
            Assert.Equal(0, provider.OpenCount(path));

        director.PlayUi(AudioUiCue.Click);
        Assert.Equal(1, director.Mixer.ActiveVoiceCount);
    }

    [Fact]
    public async Task DisposeDuringBackgroundLoadDiscardsResultsWithoutThrowing()
    {
        const string path = "Music/menu_theme.wav";
        var provider = new TestAudioAssetProvider();
        provider.AddConstantWave(path, 5000, frames: 2205, sampleRate: 22050, channels: 2);
        using var entered = new ManualResetEventSlim(false);
        using var release = new ManualResetEventSlim(false);
        provider.BeforeOpen = _ =>
        {
            entered.Set();
            release.Wait(TimeSpan.FromSeconds(5));
        };
        var output = new FakeAudioOutput();
        var director = new GameAudioDirector(provider, output);
        try
        {
            director.SetMusic(AudioMusicTrack.Menu);
            Assert.True(entered.Wait(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));

            director.Dispose();
            release.Set();
            await director.WaitForPendingLoadsAsync();

            Assert.Equal(0, director.Mixer.ActiveVoiceCount);
            Assert.Equal(1, output.DisposeCount);
            Assert.False(director.IsAvailable);
        }
        finally
        {
            release.Set();
            director.Dispose();
        }
    }

    private sealed class CountingReadStream : Stream
    {
        private readonly MemoryStream _inner;

        public CountingReadStream(MemoryStream inner) => _inner = inner;

        public int ReadCalls { get; private set; }
        public long BytesRead { get; private set; }

        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => _inner.Length;
        public override long Position
        {
            get => _inner.Position;
            set => _inner.Position = value;
        }

        public override int Read(Span<byte> buffer)
        {
            int read = _inner.Read(buffer);
            ReadCalls++;
            BytesRead += read;
            return read;
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            int read = _inner.Read(buffer, offset, count);
            ReadCalls++;
            BytesRead += read;
            return read;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => _inner.Seek(offset, origin);
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    [Fact]
    public void WavPcmDecoder_DecodesNonSeekableStreamWithChunkedReads()
    {
        byte[] wav = AudioTestWav.CreatePcm16(new short[128 * 2], 44100, 2);
        using var stream = new NonSeekableStream(wav, maxChunkSize: 3);

        var clip = WavPcmDecoder.Decode(stream, "non-seek");

        Assert.Equal(44100, clip.SampleRate);
        Assert.Equal(2, clip.Channels);
        Assert.Equal(128 * 2, clip.Samples.Length);
    }

    [Fact]
    public void WavPcmDecoder_RejectsHugeChunkSizeBeforeAllocation()
    {
        byte[] wav = AudioTestWav.CreatePcm16(new short[16 * 2], 44100, 2);
        // Set data chunk size to 400 MB on a tiny seekable stream (must fail immediately without OOM).
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(wav.AsSpan(40, 4), 400u * 1024u * 1024u);
        using var stream = new MemoryStream(wav);

        Assert.Throws<InvalidDataException>(() => WavPcmDecoder.Decode(stream, "huge-chunk"));
    }

    [Fact]
    public void WavPcmDecoder_RejectsHugeChunkSizeOnNonSeekableStreamBeforeAllocation()
    {
        byte[] wav = AudioTestWav.CreatePcm16(new short[16 * 2], 44100, 2);
        // Set data chunk size to 400 MB on a tiny non-seekable stream (must fail immediately at EOF without 400 MB allocation).
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(wav.AsSpan(40, 4), 400u * 1024u * 1024u);
        using var stream = new NonSeekableStream(wav, maxChunkSize: 64);

        Assert.Throws<InvalidDataException>(() => WavPcmDecoder.Decode(stream, "huge-non-seek"));
    }

    [Fact]
    public void WavPcmDecoder_DecodesSeekableStreamWithoutSpanOverrideIdenticallyWithoutLargeTempBuffer()
    {
        var samples = new short[512 * 1024]; // 1 MiB PCM (> 64 KiB chunk size)
        for (int i = 0; i < samples.Length; i++)
            samples[i] = unchecked((short)((i * 37) ^ (i >> 3)));

        byte[] wav = AudioTestWav.CreatePcm16(samples, 44100, 2);
        using var directStream = new MemoryStream(wav);
        var expected = WavPcmDecoder.Decode(directStream, "direct");

        // Прогреваем пул перед замером, чтобы проверить отсутствие аренды буфера полного размера.
        using (var warmup = new SeekableNoSpanStream(wav))
            _ = WavPcmDecoder.Decode(warmup, "warmup");

        using var stream = new SeekableNoSpanStream(wav);
        long beforeAlloc = GC.GetAllocatedBytesForCurrentThread();
        var actual = WavPcmDecoder.Decode(stream, "seek-no-span");
        long allocated = GC.GetAllocatedBytesForCurrentThread() - beforeAlloc;

        Assert.Equal(expected.SampleRate, actual.SampleRate);
        Assert.Equal(expected.Channels, actual.Channels);
        Assert.Equal(expected.Samples, actual.Samples);
        long pcmBytes = samples.Length * sizeof(short);
        Assert.True(allocated < pcmBytes + 128 * 1024,
            $"Expected allocations close to PCM size ({pcmBytes} B), got {allocated} B.");
    }

    [Fact]
    public void WavPcmDecoder_RejectsTruncatedSeekableStream()
    {
        byte[] wav = AudioTestWav.CreatePcm16(new short[256 * 2], 44100, 2);
        using var stream = new TruncatedReadSeekableStream(wav, maxReadableBytes: 100);

        Assert.Throws<InvalidDataException>(() => WavPcmDecoder.Decode(stream, "truncated-seek"));
    }

    [Fact]
    public void WavPcmDecoder_RejectsDuplicateDataChunk()
    {
        byte[] baseWav = AudioTestWav.CreatePcm16(new short[8 * 2], 44100, 2);
        byte[] dup = new byte[baseWav.Length + 8 + 32];
        Array.Copy(baseWav, dup, baseWav.Length);
        Array.Copy(baseWav, 36, dup, baseWav.Length, 8 + 32);
        using var stream = new MemoryStream(dup);

        Assert.Throws<InvalidDataException>(() => WavPcmDecoder.Decode(stream, "dup-data"));
    }

    private sealed class NonSeekableStream(byte[] data, int maxChunkSize) : Stream
    {
        private int _pos;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            int step = Math.Min(Math.Min(count, maxChunkSize), data.Length - _pos);
            if (step <= 0) return 0;
            Array.Copy(data, _pos, buffer, offset, step);
            _pos += step;
            return step;
        }

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class SeekableNoSpanStream(byte[] data) : Stream
    {
        private readonly MemoryStream _inner = new(data, writable: false);

        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => _inner.Length;
        public override long Position
        {
            get => _inner.Position;
            set => _inner.Position = value;
        }

        public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => _inner.Seek(offset, origin);
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class TruncatedReadSeekableStream(byte[] data, int maxReadableBytes) : Stream
    {
        private readonly MemoryStream _inner = new(data, writable: false);

        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => _inner.Length;
        public override long Position
        {
            get => _inner.Position;
            set => _inner.Position = value;
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            long remaining = maxReadableBytes - _inner.Position;
            if (remaining <= 0) return 0;
            return _inner.Read(buffer, offset, (int)Math.Min(count, remaining));
        }

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => _inner.Seek(offset, origin);
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
