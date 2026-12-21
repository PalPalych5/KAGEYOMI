using System;
using System.Collections.Generic;
using Kageyomi.Core;

namespace Kageyomi.App.Audio;

/// <summary>
/// Потокобезопасная приёмная часть боевого аудио: принимает кадры/события,
/// подавляет звуки на паузе и отдаёт семантические сигналы в <see cref="IGameAudio"/>.
/// Может быть переиспользована воспроизведением повтора матча.
/// </summary>
internal sealed class BattleAudioFeed
{
    private readonly IGameAudio _audio;
    private readonly BattleActionAudioDetector _detector = new();
    private volatile bool _paused;

    public BattleAudioFeed(IGameAudio audio)
    {
        ArgumentNullException.ThrowIfNull(audio);
        _audio = audio;
    }

    public bool IsPaused => _paused;

    public void SetPaused(bool paused) => _paused = paused;

    public void Reset() => _detector.Reset();

    public void SynchronizeFrame(FrameSnapshot frame) => _detector.Synchronize(frame);

    public void OnFrameDisplayed(FrameSnapshot frame)
    {
        if (_paused)
            return;
        foreach (var cue in _detector.Observe(frame))
            _audio.PlayCombat(cue);
    }

    public void OnCombatEvents(IReadOnlyList<CombatEvent> events)
    {
        if (_paused || events.Count == 0)
            return;
        foreach (var cue in CombatAudioMapper.Map(events))
            _audio.PlayCombat(cue);
    }
}
