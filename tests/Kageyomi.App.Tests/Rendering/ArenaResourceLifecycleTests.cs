using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Media;
using Kageyomi.App.Views;
using Kageyomi.Rendering.Models;
using Xunit;

namespace Kageyomi.App.Tests.Rendering;

/// <summary>
/// Регрессии жизненного цикла ленивой загрузки растров арены: однократная подготовка,
/// отмена, повтор после ошибки, освобождение при закрытии окна.
/// </summary>
[Collection("SakuraArena")]
public sealed class ArenaResourceLifecycleTests : IDisposable
{
    public void Dispose()
    {
        SakuraArena.DisposeLoaded();
        SakuraArena.LoadOverrideForTests = null;
    }

    [Fact]
    public void ArenaIsNotPreparedUntilFirstRequest()
    {
        Assert.False(SakuraArena.IsPrepared);
        Assert.Throws<InvalidOperationException>(() => SakuraArena.Layers);
    }

    [Fact]
    public async Task RepeatedPrepareRequestsShareOneLoad()
    {
        var calls = 0;
        IReadOnlyList<ArenaPlane>? loaded = null;
        IReadOnlyList<FakeImage> images = [];
        SakuraArena.LoadOverrideForTests = _ =>
        {
            Interlocked.Increment(ref calls);
            loaded = MakeLayers(2, out images);
            return loaded;
        };

        var first = await SakuraArena.PrepareAsync(CancellationToken.None);
        var second = await SakuraArena.PrepareAsync(CancellationToken.None);

        Assert.Equal(1, calls);
        Assert.Same(loaded, first);
        Assert.Same(first, second);
        Assert.Same(first, SakuraArena.Layers);
        Assert.True(SakuraArena.IsPrepared);
        Assert.All(images, image => Assert.Equal(0, image.DisposeCount));
    }

    [Fact]
    public async Task ConcurrentPrepareRequestsDoNotDuplicateWork()
    {
        using var start = new ManualResetEventSlim(false);
        var calls = 0;
        SakuraArena.LoadOverrideForTests = token =>
        {
            Interlocked.Increment(ref calls);
            Assert.True(start.Wait(TimeSpan.FromSeconds(5), token));
            return MakeLayers(1, out _);
        };

        var requests = Enumerable.Range(0, 8).Select(_ => SakuraArena.PrepareAsync(CancellationToken.None)).ToArray();
        Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref calls) == 1, TimeSpan.FromSeconds(5)));
        start.Set();

        var results = await Task.WhenAll(requests);

        Assert.Equal(1, calls);
        Assert.All(results, result => Assert.Same(results[0], result));
        Assert.True(SakuraArena.IsPrepared);
    }

    [Fact]
    public async Task CancellingOneWaiterDoesNotCancelSharedLoad()
    {
        using var start = new ManualResetEventSlim(false);
        var calls = 0;
        SakuraArena.LoadOverrideForTests = token =>
        {
            Interlocked.Increment(ref calls);
            Assert.True(start.Wait(TimeSpan.FromSeconds(5), token));
            return MakeLayers(1, out _);
        };

        using var waiting = new CancellationTokenSource();
        var cancelled = SakuraArena.PrepareAsync(waiting.Token);
        Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref calls) == 1, TimeSpan.FromSeconds(5)));
        waiting.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled);

        start.Set();
        var result = await SakuraArena.PrepareAsync(CancellationToken.None);

        Assert.Equal(1, calls);
        Assert.Same(result, SakuraArena.Layers);
    }

    [Fact]
    public async Task FailedLoadIsRetriedOnNextEntry()
    {
        var calls = 0;
        SakuraArena.LoadOverrideForTests = token =>
        {
            Assert.False(token.IsCancellationRequested);
            if (Interlocked.Increment(ref calls) == 1)
                throw new InvalidOperationException("decode failed");
            return MakeLayers(1, out _);
        };

        await Assert.ThrowsAsync<InvalidOperationException>(() => SakuraArena.PrepareAsync(CancellationToken.None));
        Assert.False(SakuraArena.IsPrepared);

        var result = await SakuraArena.PrepareAsync(CancellationToken.None);

        Assert.Equal(2, calls);
        Assert.Same(result, SakuraArena.Layers);
        Assert.True(SakuraArena.IsPrepared);
    }

    [Fact]
    public async Task CancellingPendingLoadAllowsANewAttempt()
    {
        using var started = new ManualResetEventSlim(false);
        var calls = 0;
        SakuraArena.LoadOverrideForTests = token =>
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                started.Set();
                SpinWait.SpinUntil(() => token.IsCancellationRequested, TimeSpan.FromSeconds(5));
                token.ThrowIfCancellationRequested();
            }

            return MakeLayers(1, out _);
        };

        var first = SakuraArena.PrepareAsync(CancellationToken.None);
        Assert.True(started.Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));

        SakuraArena.CancelPendingLoad();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        Assert.False(SakuraArena.IsPrepared);

        var result = await SakuraArena.PrepareAsync(CancellationToken.None);
        Assert.Equal(2, calls);
        Assert.Same(result, SakuraArena.Layers);
    }

    [Fact]
    public async Task SupersededLoadDisposesItsLayersAndDoesNotReplaceNewerOnes()
    {
        using var releaseFirst = new ManualResetEventSlim(false);
        using var firstStarted = new ManualResetEventSlim(false);
        var calls = 0;
        IReadOnlyList<FakeImage> firstImages = [];
        IReadOnlyList<FakeImage> secondImages = [];
        SakuraArena.LoadOverrideForTests = _ =>
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                firstStarted.Set();
                Assert.True(releaseFirst.Wait(TimeSpan.FromSeconds(5), CancellationToken.None));
                return MakeLayers(3, out firstImages);
            }

            return MakeLayers(1, out secondImages);
        };

        var superseded = SakuraArena.PrepareAsync(CancellationToken.None);
        Assert.True(firstStarted.Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));

        SakuraArena.CancelPendingLoad();
        var current = await SakuraArena.PrepareAsync(CancellationToken.None);
        releaseFirst.Set();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => superseded);
        Assert.Same(current, SakuraArena.Layers);
        Assert.Equal(2, calls);
        Assert.All(firstImages, image => Assert.Equal(1, image.DisposeCount));
        Assert.All(secondImages, image => Assert.Equal(0, image.DisposeCount));
    }

    [Fact]
    public async Task CancellingPreparationAfterPublicationKeepsSharedLayersUsable()
    {
        var layers = MakeLayers(2, out var images);
        SakuraArena.LoadOverrideForTests = _ => layers;
        await SakuraArena.PrepareAsync(TestContext.Current.CancellationToken);

        // Арена уже готова, пока параллельная загрузка HUD ещё может быть отменена.
        SakuraArena.CancelPendingLoad();

        Assert.Same(layers, await SakuraArena.PrepareAsync(TestContext.Current.CancellationToken));
        Assert.All(images, image => Assert.Equal(0, image.DisposeCount));
    }

    [Fact]
    public async Task DisposeLoadedReleasesLayersOnceAndAllowsReload()
    {
        var calls = 0;
        IReadOnlyList<FakeImage> images = [];
        SakuraArena.LoadOverrideForTests = _ =>
        {
            Interlocked.Increment(ref calls);
            return MakeLayers(2, out images);
        };

        await SakuraArena.PrepareAsync(CancellationToken.None);
        SakuraArena.DisposeLoaded();
        SakuraArena.DisposeLoaded();

        Assert.False(SakuraArena.IsPrepared);
        Assert.All(images, image => Assert.Equal(1, image.DisposeCount));

        var reloaded = await SakuraArena.PrepareAsync(CancellationToken.None);
        Assert.Equal(2, calls);
        Assert.Same(reloaded, SakuraArena.Layers);
    }

    [Fact]
    public async Task DisposeDuringLoadDiscardsLateResult()
    {
        using var release = new ManualResetEventSlim(false);
        using var started = new ManualResetEventSlim(false);
        IReadOnlyList<FakeImage> images = [];
        SakuraArena.LoadOverrideForTests = _ =>
        {
            started.Set();
            Assert.True(release.Wait(TimeSpan.FromSeconds(5), CancellationToken.None));
            return MakeLayers(2, out images);
        };

        var loading = SakuraArena.PrepareAsync(CancellationToken.None);
        Assert.True(started.Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));

        SakuraArena.DisposeLoaded();
        release.Set();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => loading);
        Assert.False(SakuraArena.IsPrepared);
        Assert.All(images, image => Assert.Equal(1, image.DisposeCount));
    }

    private static System.Collections.ObjectModel.ReadOnlyCollection<ArenaPlane> MakeLayers(int count, out IReadOnlyList<FakeImage> images)
    {
        var created = new List<FakeImage>(count);
        var planes = new List<ArenaPlane>(count);
        for (var i = 0; i < count; i++)
        {
            var image = new FakeImage();
            created.Add(image);
            planes.Add(new ArenaPlane(image, new PlaneLayout(new Point(.5, .5), 1, 0, 0, 0)));
        }

        images = created;
        return planes.AsReadOnly();
    }

    private sealed class FakeImage : IImage, IDisposable
    {
        public int DisposeCount { get; private set; }

        public Size Size => new(16, 16);

        public void Draw(DrawingContext context, Rect sourceRect, Rect destRect)
        {
        }

        public void Dispose() => DisposeCount++;
    }
}
