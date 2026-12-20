using System;
using System.Collections.Generic;
using System.Linq;
using Kageyomi.Core;

namespace Kageyomi.App.Models;

public enum BattleHistoryTone
{
    Neutral,
    PlayerOne,
    PlayerTwo
}

public sealed record BattleHistoryEntry(
    int FrameIndex,
    string ActorName,
    BattleHistoryTone ActorTone,
    string EventText,
    int? Damage,
    string? Consequence,
    bool IsLatest = false)
{
    public string ActorLabel => string.IsNullOrWhiteSpace(ActorName) ? string.Empty : $"{ActorName}:";

    public string ConsequenceLabel => string.IsNullOrWhiteSpace(Consequence) ? string.Empty : $"\u00b7 {Consequence}";

    /// <summary>Приём и последствие для компактной строки хроники через пробел.</summary>
    public string CompactDetailText => string.Join(" ", new[]
    {
        EventText,
        ConsequenceLabel
    }.Where(part => !string.IsNullOrWhiteSpace(part)));

    public string DamageText => Damage is { } damage ? $"\u2212{damage}" : string.Empty;

    public string PlainText => string.Join(" ", new[]
    {
        ActorLabel,
        EventText,
        ConsequenceLabel,
        DamageText
    }.Where(part => !string.IsNullOrWhiteSpace(part)));
}

internal static class BattleHistoryFormatter
{
    public const int DefaultEntryLimit = 3;

    private readonly record struct HistoryCandidate(BattleHistoryEntry Entry, bool IsTechnical);

    public static IReadOnlyList<BattleHistoryEntry> Format(
        IReadOnlyList<CombatEvent> events,
        string playerOneName,
        string playerTwoName,
        int limit = DefaultEntryLimit)
    {
        if (events.Count == 0 || limit <= 0)
            return Array.Empty<BattleHistoryEntry>();

        var names = new Dictionary<PlayerId, string>
        {
            [PlayerId.Player1] = playerOneName,
            [PlayerId.Player2] = playerTwoName
        };

        var entries = new List<HistoryCandidate>();
        var lastBurstFrameByActor = new Dictionary<PlayerId, int>();
        int index = 0;
        while (index < events.Count)
        {
            int frameIndex = events[index].FrameIndex;
            var frame = new List<CombatEvent>();
            while (index < events.Count && events[index].FrameIndex == frameIndex)
            {
                frame.Add(events[index]);
                index++;
            }

            AppendFrameEntries(entries, frame, frameIndex, names, lastBurstFrameByActor);
        }

        if (entries.Count > limit)
            entries = SelectRecent(entries, limit);

        if (entries.Count == 0)
            return Array.Empty<BattleHistoryEntry>();

        var result = entries.Select(candidate => candidate.Entry).ToList();
        for (int i = 0; i < result.Count; i++)
            result[i] = result[i] with { IsLatest = i == result.Count - 1 };

        return result.AsReadOnly();
    }

    private static List<HistoryCandidate> SelectRecent(List<HistoryCandidate> candidates, int limit)
    {
        // Технические записи не должны вытеснять важные боевые события:
        // сначала оставляем последние значимые записи, затем добираем технические.
        var selectedIndices = new List<int>(limit);
        for (int i = candidates.Count - 1; i >= 0 && selectedIndices.Count < limit; i--)
        {
            if (!candidates[i].IsTechnical)
                selectedIndices.Add(i);
        }

        if (selectedIndices.Count < limit)
        {
            for (int i = candidates.Count - 1; i >= 0 && selectedIndices.Count < limit; i--)
            {
                if (candidates[i].IsTechnical)
                    selectedIndices.Add(i);
            }
        }

        selectedIndices.Sort();
        return selectedIndices.Select(index => candidates[index]).ToList();
    }

    private static void AppendFrameEntries(
        List<HistoryCandidate> entries,
        IReadOnlyList<CombatEvent> frame,
        int frameIndex,
        IReadOnlyDictionary<PlayerId, string> names,
        Dictionary<PlayerId, int> lastBurstFrameByActor)
    {
        const int burstHitWindowFrames = SimulationConstants.BurstStartupFrames + SimulationConstants.BurstActiveFrames;

        foreach (var combatEvent in frame)
        {
            if (combatEvent.Type == CombatEventType.Burst)
            {
                lastBurstFrameByActor[combatEvent.ActorId] = frameIndex;
            }
            else if (combatEvent.Type == CombatEventType.Hit &&
                     string.Equals(combatEvent.ActionId, "burst", StringComparison.Ordinal) &&
                     combatEvent.DamageDealt == 0 &&
                     lastBurstFrameByActor.TryGetValue(combatEvent.ActorId, out int burstFrame) &&
                     frameIndex >= burstFrame &&
                     frameIndex - burstFrame <= burstHitWindowFrames)
            {
                // Активация Burst и его контактный удар без урона в том же окне
                // формируются ядром как два разных события, но для игрока это одно действие.
                continue;
            }

            if (combatEvent.Type == CombatEventType.Knockdown &&
                combatEvent.TargetId is not null &&
                frame.Any(e =>
                    e.Type is CombatEventType.Hit or CombatEventType.Trade &&
                    HasSameCombatContext(e, combatEvent)))
            {
                continue;
            }

            bool isTechnical = combatEvent.Type is
                CombatEventType.ProjectileSpawned or CombatEventType.ProjectileExpired;
            BattleHistoryEntry? entry = combatEvent.Type switch
            {
                CombatEventType.Hit => FormatAttack(
                    frameIndex,
                    combatEvent,
                    HasKnockdownInFrame(frame, combatEvent) ? "нокдаун" : null,
                    names),
                CombatEventType.Trade => FormatAttack(
                    frameIndex,
                    combatEvent,
                    HasKnockdownInFrame(frame, combatEvent) ? "размен, нокдаун" : "размен",
                    names),
                CombatEventType.Block => FormatEvent(frameIndex, combatEvent, "Блок", null, names),
                CombatEventType.Parry => FormatEvent(frameIndex, combatEvent, "Парирование", null, names),
                CombatEventType.Clash => FormatEvent(frameIndex, combatEvent, "Столкновение", null, names),
                CombatEventType.Knockdown => FormatEvent(frameIndex, combatEvent, "Нокдаун", null, names),
                CombatEventType.Knockout => FormatEvent(frameIndex, combatEvent, "Нокаут", "победа", names),
                CombatEventType.Timeout => FormatEvent(frameIndex, combatEvent, "Тайм-аут", "победа", names),
                CombatEventType.Draw => FormatDraw(frameIndex, combatEvent),
                CombatEventType.Burst => FormatEvent(frameIndex, combatEvent, "Всплеск", null, names),
                CombatEventType.FreeCancel => FormatEvent(frameIndex, combatEvent, "Отмена приёма", null, names),
                CombatEventType.HitCancel => FormatEvent(frameIndex, combatEvent, "Продолжение серии", null, names),
                CombatEventType.ProjectileSpawned => FormatEvent(
                    frameIndex,
                    combatEvent,
                    string.IsNullOrWhiteSpace(combatEvent.ActionId) ? "Снаряд" : ActionName(combatEvent),
                    "запуск",
                    names),
                CombatEventType.ProjectileExpired => FormatEvent(
                    frameIndex,
                    combatEvent,
                    "Снаряд исчез",
                    null,
                    names),
                _ => null
            };

            if (entry is not null)
                entries.Add(new HistoryCandidate(entry, isTechnical));
        }
    }

    private static bool HasKnockdownInFrame(IReadOnlyList<CombatEvent> frame, CombatEvent attack) =>
        frame.Any(e =>
            e.Type == CombatEventType.Knockdown &&
            HasSameCombatContext(e, attack));

    private static bool HasSameCombatContext(CombatEvent first, CombatEvent second) =>
        first.ActorId == second.ActorId &&
        first.TargetId == second.TargetId &&
        string.Equals(first.ActionId, second.ActionId, StringComparison.Ordinal);

    private static BattleHistoryEntry FormatAttack(
        int frameIndex,
        CombatEvent combatEvent,
        string? consequence,
        IReadOnlyDictionary<PlayerId, string> names)
    {
        var (actorName, actorTone) = ResolveActor(combatEvent.ActorId, names);
        int? damage = combatEvent.DamageDealt > 0 ? combatEvent.DamageDealt : null;
        return new BattleHistoryEntry(
            frameIndex,
            actorName,
            actorTone,
            ActionName(combatEvent),
            damage,
            consequence);
    }

    private static BattleHistoryEntry FormatEvent(
        int frameIndex,
        CombatEvent combatEvent,
        string eventText,
        string? consequence,
        IReadOnlyDictionary<PlayerId, string> names)
    {
        var (actorName, actorTone) = ResolveActor(combatEvent.ActorId, names);
        return new BattleHistoryEntry(
            frameIndex,
            actorName,
            actorTone,
            eventText,
            null,
            consequence);
    }

    private static BattleHistoryEntry FormatDraw(int frameIndex, CombatEvent combatEvent)
    {
        bool doubleKnockout = combatEvent.Message?.Contains("Двойной", StringComparison.OrdinalIgnoreCase) == true;
        return new BattleHistoryEntry(
            frameIndex,
            string.Empty,
            BattleHistoryTone.Neutral,
            doubleKnockout ? "Двойной нокаут" : "Тайм-аут",
            null,
            "ничья");
    }

    private static (string Name, BattleHistoryTone Tone) ResolveActor(
        PlayerId? playerId,
        IReadOnlyDictionary<PlayerId, string> names)
    {
        if (playerId is not { } id || !names.TryGetValue(id, out string? name))
            return (string.Empty, BattleHistoryTone.Neutral);

        return (name, id == PlayerId.Player1 ? BattleHistoryTone.PlayerOne : BattleHistoryTone.PlayerTwo);
    }

    private static string ActionName(CombatEvent combatEvent) =>
        string.IsNullOrWhiteSpace(combatEvent.ActionId)
            ? "Приём"
            : BattleActionCatalog.GetActionDisplayName(combatEvent.ActionId);
}
