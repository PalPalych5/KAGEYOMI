using Kageyomi.Core;

namespace Kageyomi.Rendering.Models;

/// <summary>
/// Неизменяемая последовательность визуальных кадров с произвольным доступом.
/// Не запускает симуляцию и не хранит изменяемое состояние бойцов.
/// Для Step сохраняются вычисленные опорные стопы каждого кадра.
/// </summary>
public sealed class RenderFrameTimeline
{
    private readonly RenderFrame[] _frames;

    private RenderFrameTimeline(RenderFrame[] frames) => _frames = frames;

    public int Count => _frames.Length;
    public int FirstFrameIndex => _frames[0].FrameIndex;
    public int LastFrameIndex => _frames[^1].FrameIndex;

    /// <summary>
    /// Полный повтор начинается с кадра 0. Для участка прогноза допускается
    /// точный предыдущий RenderFrame того же матча; он не включается в результат.
    /// Снимки должны идти без пропусков и дублей, включая границы окон решений.
    /// </summary>
    public static RenderFrameTimeline Build(IEnumerable<FrameSnapshot> snapshots, RenderFrame? previous = null)
    {
        ArgumentNullException.ThrowIfNull(snapshots);
        var frames = new List<RenderFrame>();
        foreach (var snapshot in snapshots)
        {
            ArgumentNullException.ThrowIfNull(snapshot);
            if (previous is { } p ? !RenderFrameAdapter.IsSuccessor(snapshot, p) : snapshot.FrameIndex != 0)
                throw new ArgumentException("Expected contiguous snapshots starting at frame zero or after the supplied visual frame.", nameof(snapshots));

            var frame = RenderFrameAdapter.FromSnapshot(snapshot, previous);
            frames.Add(frame);
            previous = frame;
        }
        if (frames.Count == 0)
            throw new ArgumentException("At least one snapshot is required.", nameof(snapshots));
        return new RenderFrameTimeline(frames.ToArray());
    }

    public RenderFrame GetFrame(int frameIndex)
    {
        long offset = (long)frameIndex - FirstFrameIndex;
        if (offset < 0 || offset >= Count)
            throw new ArgumentOutOfRangeException(nameof(frameIndex));
        return _frames[(int)offset];
    }
}
