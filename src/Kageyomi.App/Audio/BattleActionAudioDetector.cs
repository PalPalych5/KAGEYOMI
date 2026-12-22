using System;
using System.Collections.Generic;
using Kageyomi.Core;

namespace Kageyomi.App.Audio;

/// <summary>
/// Определяет начало нового атакующего приёма по последовательности кадров симуляции.
/// Ключ запуска включает кадр начала действия, поэтому повторная публикация того же
/// кадра или перерисовка интерфейса не приводит к повторному звуку.
/// </summary>
internal sealed class BattleActionAudioDetector
{
    private readonly Dictionary<PlayerId, ActionKey> _lastAttackKeys = new();

    public IReadOnlyList<AudioCombatCue> Observe(FrameSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var cues = new List<AudioCombatCue>(2);
        ObserveFighter(snapshot, snapshot.Player1, cues);
        ObserveFighter(snapshot, snapshot.Player2, cues);
        return cues;
    }

    /// <summary>
    /// Запоминает текущие активные приёмы без воспроизведения звуков.
    /// Используется при перемотке повтора, чтобы не озвучивать уже начавшееся действие.
    /// </summary>
    public void Synchronize(FrameSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        _lastAttackKeys.Clear();
        RememberCurrent(snapshot, snapshot.Player1);
        RememberCurrent(snapshot, snapshot.Player2);
    }

    public void Reset() => _lastAttackKeys.Clear();

    private void ObserveFighter(
        FrameSnapshot snapshot,
        FighterSnapshot fighter,
        List<AudioCombatCue> cues)
    {
        if (!TryMapAction(fighter.CurrentActionId, out var cue))
            return;

        var key = CreateKey(snapshot, fighter);
        if (_lastAttackKeys.TryGetValue(fighter.Id, out var previous) && previous == key)
            return;

        _lastAttackKeys[fighter.Id] = key;
        cues.Add(cue);
    }

    private void RememberCurrent(FrameSnapshot snapshot, FighterSnapshot fighter)
    {
        if (!TryMapAction(fighter.CurrentActionId, out _))
            return;
        _lastAttackKeys[fighter.Id] = CreateKey(snapshot, fighter);
    }

    private static ActionKey CreateKey(FrameSnapshot snapshot, FighterSnapshot fighter) =>
        new(fighter.CurrentActionId!, snapshot.FrameIndex - fighter.MoveFrame);

    private static bool TryMapAction(string? actionId, out AudioCombatCue cue)
    {
        switch (actionId)
        {
            case "quick_strike":
            case "air_strike":
                cue = AudioCombatCue.AttackLight;
                return true;
            case "heavy_strike":
            case "sweep":
            case "uppercut":
            case "grab":
                cue = AudioCombatCue.AttackHeavy;
                return true;
            default:
                // energy_wave озвучивается событием ProjectileSpawned в момент вылета снаряда.
                cue = default;
                return false;
        }
    }

    private readonly record struct ActionKey(string ActionId, int StartFrame);
}
