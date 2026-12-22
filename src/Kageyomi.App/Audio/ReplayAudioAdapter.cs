using System;
using System.Collections.Generic;
using Kageyomi.App.Models.Replay;
using Kageyomi.App.ViewModels;
using Kageyomi.Core;

namespace Kageyomi.App.Audio;

/// <summary>
/// Подключает существующий <see cref="BattleAudioFeed"/> к экрану повтора.
/// Обрабатывает каждый продвинутый кадр последовательно на UI-потоке, дедуплицирует
/// события по логическому ключу кадра и при перемотке/перезапуске синхронизирует
/// детектор без воспроизведения пропущенного звукового ряда.
/// </summary>
internal sealed class ReplayAudioAdapter : IDisposable
{
    private readonly BattleAudioFeed _feed;
    private readonly ReplayViewModel _replay;
    private readonly HashSet<EventKey> _deliveredEvents = new();
    private bool _disposed;

    public ReplayAudioAdapter(IGameAudio audio, ReplayViewModel replay)
    {
        ArgumentNullException.ThrowIfNull(audio);
        ArgumentNullException.ThrowIfNull(replay);
        _feed = new BattleAudioFeed(audio);
        _replay = replay;
        SynchronizeTo(replay.CurrentPresentation);
        replay.FrameAdvanced += OnFrameAdvanced;
        replay.PositionReset += OnPositionReset;
    }

    private void OnFrameAdvanced(ReplayPresentationFrame frame)
    {
        if (_disposed)
            return;

        List<CombatEvent>? freshEvents = null;
        var events = frame.Events;
        for (int i = 0; i < events.Count; i++)
        {
            var combatEvent = events[i];
            if (combatEvent is null)
                continue;
            var key = new EventKey(frame.Snapshot.FrameIndex, i, combatEvent);
            if (_deliveredEvents.Add(key))
            {
                freshEvents ??= new List<CombatEvent>();
                freshEvents.Add(combatEvent);
            }
        }

        if (freshEvents is { Count: > 0 })
            _feed.OnCombatEvents(freshEvents);
        _feed.OnFrameDisplayed(frame.Snapshot);
    }

    private void OnPositionReset(ReplayPresentationFrame frame)
    {
        if (_disposed)
            return;
        SynchronizeTo(frame);
    }

    private void SynchronizeTo(ReplayPresentationFrame frame)
    {
        _deliveredEvents.Clear();
        _feed.Reset();
        _feed.SynchronizeFrame(frame.Snapshot);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _replay.FrameAdvanced -= OnFrameAdvanced;
        _replay.PositionReset -= OnPositionReset;
        _feed.Reset();
    }

    private readonly record struct EventKey(int FrameIndex, int EventIndex, CombatEvent Event);
}
