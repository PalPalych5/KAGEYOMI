using System;
using System.Collections.Generic;
using Kageyomi.Core;

namespace Kageyomi.App.Audio;

/// <summary>
/// Приёмная часть боевого аудио: принимает кадры/события, подавляет звуки на паузе
/// и отдаёт семантические сигналы в <see cref="IGameAudio"/>.
/// Контракт потоковой принадлежности: поток-владелец фиксируется при создании; все методы
/// должны вызываться последовательно из этого потока (UI-поток приложения),
/// внутренней блокировки нет, вызов из чужого потока отклоняется.
/// </summary>
internal sealed class BattleAudioFeed
{
    private readonly IGameAudio _audio;
    private readonly BattleActionAudioDetector _detector = new();
    private readonly int _ownerThreadId;
    private volatile bool _paused;

    public BattleAudioFeed(IGameAudio audio)
    {
        ArgumentNullException.ThrowIfNull(audio);
        _audio = audio;
        _ownerThreadId = Environment.CurrentManagedThreadId;
    }

    public bool IsPaused => _paused;

    public void SetPaused(bool paused)
    {
        EnsureOwnerThread();
        _paused = paused;
    }

    public void Reset()
    {
        EnsureOwnerThread();
        _detector.Reset();
    }

    public void SynchronizeFrame(FrameSnapshot frame)
    {
        EnsureOwnerThread();
        _detector.Synchronize(frame);
    }

    public void OnFrameDisplayed(FrameSnapshot frame)
    {
        EnsureOwnerThread();
        if (_paused)
            return;
        foreach (var cue in _detector.Observe(frame))
            _audio.PlayCombat(cue);
    }

    public void OnCombatEvents(IReadOnlyList<CombatEvent> events)
    {
        EnsureOwnerThread();
        if (_paused || events.Count == 0)
            return;
        foreach (var cue in CombatAudioMapper.Map(events))
            _audio.PlayCombat(cue);
    }

    private void EnsureOwnerThread()
    {
        if (Environment.CurrentManagedThreadId != _ownerThreadId)
        {
            throw new InvalidOperationException(
                "BattleAudioFeed может использоваться только из потока-владельца.");
        }
    }
}
