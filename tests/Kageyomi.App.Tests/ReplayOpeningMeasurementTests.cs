using System.Diagnostics;
using Kageyomi.App.ViewModels;
using Kageyomi.Core;
using Xunit;
using Xunit.Abstractions;

namespace Kageyomi.App.Tests;

// Полные GC для оценки удерживаемой памяти не должны мешать другим тестам.
[CollectionDefinition("Replay opening measurement", DisableParallelization = true)]
public sealed class ReplayOpeningMeasurementCollection { }

[Collection("Replay opening measurement")]
public sealed class ReplayOpeningMeasurementTests(ITestOutputHelper output)
{
    [Fact]
    public async Task OpeningLongRecordedMatchReportsTimeAndMemory()
    {
        // Явный стресс-сценарий 45 секунд, сохраняется после изменения стандартного лимита.
        int limit = 45 * SimulationConstants.FramesPerSecond;
        var record = await ReplayTestMatch.RecordContactAsync(limit, moveUntilTimeout: true);
        Assert.Equal(limit + 1, record.FrameSnapshots.Count);
        Assert.Contains(record.CombatEvents, e => e.Type == CombatEventType.Hit);
        output.WriteLine($"Real match: {record.FrameSnapshots.Count:N0} frames; {record.CombatEvents.Count:N0} events.");

        // Сама симуляция уже завершена и не входит в замер. Отдельно измеряем
        // первый вызов и повторные открытия на потоке владельца.
        for (int attempt = 1; attempt <= 4; attempt++)
            MeasureOpening(record, attempt);

        GC.KeepAlive(record);
    }

    private void MeasureOpening(MatchRecord record, int attempt)
    {
        long beforeRetained = GC.GetTotalMemory(forceFullCollection: true);
        var clock = new Stopwatch();
        long beforeAllocated = GC.GetAllocatedBytesForCurrentThread();
        clock.Start();
        var replay = new ReplayViewModel(record, "Blue", "Red");
        clock.Stop();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - beforeAllocated;
        long retained = GC.GetTotalMemory(forceFullCollection: true) - beforeRetained;

        Assert.Equal(record.FrameSnapshots.Count, replay.FrameCount);
        Assert.Equal(0, replay.Frame);

        output.WriteLine($"Open {attempt}: {clock.Elapsed.TotalMilliseconds:F2} ms; " +
            $"allocated {allocated / 1048576d:F2} MiB; " +
            $"retained managed heap delta {retained / 1048576d:F2} MiB (estimate).");
        GC.KeepAlive(replay);
        GC.KeepAlive(record);
        // Никаких порогов времени: измерение не должно стать flaky CI-тестом.
    }
}
