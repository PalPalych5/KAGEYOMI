using System.Linq;
using Kageyomi.App.Models;
using Kageyomi.Core;
using Xunit;

namespace Kageyomi.App.Tests;

public sealed class BattleHistoryTests
{
    private static CombatEvent Event(
        int frame,
        CombatEventType type,
        PlayerId actor,
        PlayerId? target,
        string? actionId = null,
        int damage = 0,
        string? message = null) => new()
    {
        FrameIndex = frame,
        Type = type,
        ActorId = actor,
        TargetId = target,
        ActionId = actionId,
        DamageDealt = damage,
        Message = message
    };

    [Fact]
    public void FormatsHitAsStructuredSingleLineFields()
    {
        var events = new[]
        {
            Event(10, CombatEventType.Hit, PlayerId.Player1, PlayerId.Player2,
                "quick_strike", 6, "Попадание: Быстрый удар (6 урона).")
        };

        var entry = Assert.Single(BattleHistoryFormatter.Format(events, "Ая", "Рэн"));

        Assert.True(entry.IsLatest);
        Assert.Equal("Ая", entry.ActorName);
        Assert.Equal("Ая:", entry.ActorLabel);
        Assert.Equal(BattleHistoryTone.PlayerOne, entry.ActorTone);
        Assert.Equal("Быстрый удар", entry.EventText);
        Assert.Equal(6, entry.Damage);
        Assert.Equal("−6", entry.DamageText);
        Assert.Null(entry.Consequence);
        Assert.Equal(string.Empty, entry.ConsequenceLabel);
        Assert.Equal("Ая: Быстрый удар −6", entry.PlainText);
        Assert.Equal("Быстрый удар", entry.CompactDetailText);
        Assert.DoesNotContain("Рэн", entry.PlainText);
        Assert.DoesNotContain("HP", entry.PlainText);
        Assert.DoesNotContain("«", entry.PlainText);
        Assert.DoesNotContain("»", entry.PlainText);
        Assert.DoesNotContain("→", entry.PlainText);
        Assert.DoesNotContain("Попадание", entry.PlainText);
        Assert.DoesNotContain("quick_strike", entry.PlainText);
        Assert.DoesNotContain("применяет", entry.PlainText);
        Assert.DoesNotContain("урона", entry.PlainText);
    }

    [Fact]
    public void KeepsLongParticipantNamesWholeForViewTruncation()
    {
        const string longOne = "Очень длинное имя первого";
        const string longTwo = "Очень длинное имя второго";
        var events = new[]
        {
            Event(10, CombatEventType.Hit, PlayerId.Player1, PlayerId.Player2,
                "quick_strike", 6, "Попадание: Быстрый удар (6 урона).")
        };

        var entry = Assert.Single(BattleHistoryFormatter.Format(events, longOne, longTwo));

        Assert.Equal(longOne, entry.ActorName);
        Assert.Equal($"{longOne}:", entry.ActorLabel);
        Assert.Equal(BattleHistoryTone.PlayerOne, entry.ActorTone);
        Assert.Equal("Быстрый удар", entry.EventText);
        Assert.Equal(6, entry.Damage);
        Assert.Equal("−6", entry.DamageText);
        Assert.DoesNotContain(longTwo, entry.PlainText);
        Assert.DoesNotContain("…", entry.PlainText);
    }

    [Fact]
    public void KeepsLongNamesAndActionNamesWholeInModel()
    {
        const string longOne = "Очень длинное имя первого";
        const string longTwo = "Очень длинное имя второго";
        var events = new[]
        {
            Event(10, CombatEventType.Hit, PlayerId.Player1, PlayerId.Player2,
                "energy-wave", 10, "Попадание: Энергетическая волна (10 урона).")
        };

        var entry = Assert.Single(BattleHistoryFormatter.Format(events, longOne, longTwo));

        Assert.Equal(longOne, entry.ActorName);
        Assert.Equal("Энергетическая волна", entry.EventText);
        Assert.Equal(10, entry.Damage);
        Assert.Equal("−10", entry.DamageText);
        Assert.Equal($"{longOne}: Энергетическая волна −10", entry.PlainText);
        Assert.DoesNotContain(longTwo, entry.PlainText);
        Assert.DoesNotContain("«", entry.PlainText);
        Assert.DoesNotContain("»", entry.PlainText);
        Assert.DoesNotContain("→", entry.PlainText);
        Assert.DoesNotContain("HP", entry.PlainText);
    }

    [Fact]
    public void FormatsDamageAsNegativeNumberWithoutHp()
    {
        var events = new[]
        {
            Event(10, CombatEventType.Hit, PlayerId.Player2, PlayerId.Player1,
                "heavy_strike", 10, "Попадание: Сильный удар (10 урона).")
        };

        var entry = Assert.Single(BattleHistoryFormatter.Format(events, "Ая", "Рэн"));

        Assert.Equal("Рэн", entry.ActorName);
        Assert.Equal(BattleHistoryTone.PlayerTwo, entry.ActorTone);
        Assert.Equal("Сильный удар", entry.EventText);
        Assert.Equal(10, entry.Damage);
        Assert.Equal("−10", entry.DamageText);
        Assert.Equal("Рэн: Сильный удар −10", entry.PlainText);
        Assert.DoesNotContain("HP", entry.PlainText);
    }

    [Fact]
    public void FormatsStandaloneKnockdownAsStructuredEvent()
    {
        var events = new[]
        {
            Event(12, CombatEventType.Knockdown, PlayerId.Player2, PlayerId.Player1,
                null, 0, "Цель сбита с ног.")
        };

        var entry = Assert.Single(BattleHistoryFormatter.Format(events, "Ая", "Рэн"));

        AssertEntry(entry, "Рэн", BattleHistoryTone.PlayerTwo, "Нокдаун", null, null);
        Assert.Equal("Рэн: Нокдаун", entry.PlainText);
    }

    [Fact]
    public void FormatsDefenseClashTradeKnockoutTimeoutAndDrawAsStructuredFields()
    {
        var events = new[]
        {
            Event(1, CombatEventType.Block, PlayerId.Player2, PlayerId.Player1,
                "quick_strike", 0, "Блокирование атаки 'Быстрый удар'."),
            Event(2, CombatEventType.Parry, PlayerId.Player2, PlayerId.Player1,
                "heavy_strike", 0, "Парирование (Parry) атаки 'Сильный удар'."),
            Event(3, CombatEventType.Clash, PlayerId.Player1, PlayerId.Player2,
                "quick_strike", 0, "Столкновение атак (Быстрый удар vs Сильный удар)."),
            Event(4, CombatEventType.Hit, PlayerId.Player1, PlayerId.Player2,
                "sweep", 8, "Попадание: Подсечка (8 урона)."),
            Event(4, CombatEventType.Knockdown, PlayerId.Player1, PlayerId.Player2,
                "sweep", 0, "Цель сбита с ног (Knockdown)."),
            Event(5, CombatEventType.Trade, PlayerId.Player1, PlayerId.Player2,
                "quick_strike", 6, "Взаимное попадание (Trade): Быстрый удар (6 урона)."),
            Event(5, CombatEventType.Trade, PlayerId.Player2, PlayerId.Player1,
                "quick_strike", 6, "Взаимное попадание (Trade): Быстрый удар (6 урона)."),
            Event(6, CombatEventType.Knockout, PlayerId.Player1, PlayerId.Player2,
                null, 0, "Нокаут: победа Player1."),
            Event(7, CombatEventType.Timeout, PlayerId.Player2, PlayerId.Player1,
                null, 0, "Время матча истекло: победа Player2 по очкам здоровья."),
            Event(8, CombatEventType.Draw, PlayerId.Player1, PlayerId.Player2,
                null, 0, "Двойной нокаут: ничья.")
        };

        var entries = BattleHistoryFormatter.Format(events, "Ая", "Рэн", limit: 20);

        Assert.Equal(9, entries.Count);
        AssertEntry(entries[0], "Рэн", BattleHistoryTone.PlayerTwo, "Блок", null, null);
        AssertEntry(entries[1], "Рэн", BattleHistoryTone.PlayerTwo, "Парирование", null, null);
        AssertEntry(entries[2], "Ая", BattleHistoryTone.PlayerOne, "Столкновение", null, null);
        AssertEntry(entries[3], "Ая", BattleHistoryTone.PlayerOne, "Подсечка", 8, "нокдаун");
        Assert.Equal("Подсечка · нокдаун", entries[3].CompactDetailText);
        AssertEntry(entries[4], "Ая", BattleHistoryTone.PlayerOne, "Быстрый удар", 6, "размен");
        AssertEntry(entries[5], "Рэн", BattleHistoryTone.PlayerTwo, "Быстрый удар", 6, "размен");
        AssertEntry(entries[6], "Ая", BattleHistoryTone.PlayerOne, "Нокаут", null, "победа");
        AssertEntry(entries[7], "Рэн", BattleHistoryTone.PlayerTwo, "Тайм-аут", null, "победа");
        AssertEntry(entries[8], string.Empty, BattleHistoryTone.Neutral, "Двойной нокаут", null, "ничья");
        Assert.Equal("Ая: Подсечка · нокдаун −8", entries[3].PlainText);
        Assert.Equal("Ая: Нокаут · победа", entries[6].PlainText);
        Assert.Equal("Двойной нокаут · ничья", entries[8].PlainText);

        foreach (var entry in entries)
        {
            Assert.DoesNotContain("Knockdown", entry.PlainText);
            Assert.DoesNotContain("Trade", entry.PlainText);
            Assert.DoesNotContain("Clash", entry.PlainText);
            Assert.DoesNotContain("Player1", entry.PlainText);
            Assert.DoesNotContain("Player2", entry.PlainText);
            Assert.DoesNotContain("Parry", entry.PlainText);
            Assert.DoesNotContain("«", entry.PlainText);
            Assert.DoesNotContain("»", entry.PlainText);
            Assert.DoesNotContain("→", entry.PlainText);
            Assert.DoesNotContain("урона", entry.PlainText);
        }
    }

    [Fact]
    public void SimultaneousGrabAndEnergyWaveAttributesKnockdownOnlyToGrab()
    {
        var events = new[]
        {
            Event(10, CombatEventType.Hit, PlayerId.Player1, PlayerId.Player2,
                "grab", 10, "Попадание: Захват (10 урона)."),
            Event(10, CombatEventType.Knockdown, PlayerId.Player1, PlayerId.Player2,
                "grab", 0, "Цель сбита с ног (Knockdown)."),
            Event(10, CombatEventType.Hit, PlayerId.Player1, PlayerId.Player2,
                "energy_wave", 10, "Попадание: Энергетическая волна (10 урона).")
        };

        var entries = BattleHistoryFormatter.Format(events, "Ая", "Рэн", limit: 10);

        Assert.Equal(2, entries.Count);
        AssertEntry(entries[0], "Ая", BattleHistoryTone.PlayerOne, "Захват", 10, "нокдаун");
        AssertEntry(entries[1], "Ая", BattleHistoryTone.PlayerOne, "Энергетическая волна", 10, null);
    }

    [Fact]
    public void FormatsSimpleActionsAndSingleTradeAsStructuredFields()
    {
        var events = new[]
        {
            Event(1, CombatEventType.Burst, PlayerId.Player1, PlayerId.Player2),
            Event(2, CombatEventType.FreeCancel, PlayerId.Player1, PlayerId.Player2),
            Event(3, CombatEventType.HitCancel, PlayerId.Player2, PlayerId.Player1),
            Event(4, CombatEventType.Trade, PlayerId.Player1, PlayerId.Player2,
                "quick_strike", 6, "Взаимное попадание (Trade): Быстрый удар (6 урона).")
        };

        var entries = BattleHistoryFormatter.Format(events, "Ая", "Рэн", limit: 10);

        Assert.Equal(4, entries.Count);
        AssertEntry(entries[0], "Ая", BattleHistoryTone.PlayerOne, "Всплеск", null, null);
        AssertEntry(entries[1], "Ая", BattleHistoryTone.PlayerOne, "Отмена приёма", null, null);
        AssertEntry(entries[2], "Рэн", BattleHistoryTone.PlayerTwo, "Продолжение серии", null, null);
        AssertEntry(entries[3], "Ая", BattleHistoryTone.PlayerOne, "Быстрый удар", 6, "размен");
    }

    private static readonly int[] expected = new[] { 4, 5, 6 };
    private static readonly bool[] expectedArray = new[] { false, false, true };

    [Fact]
    public void KeepsOnlyNewestThreeEntriesAndMarksLatest()
    {
        var events = Enumerable.Range(1, 6)
            .Select(frame => Event(
                frame,
                CombatEventType.Hit,
                PlayerId.Player1,
                PlayerId.Player2,
                "quick_strike",
                6,
                "Попадание"))
            .ToArray();

        var entries = BattleHistoryFormatter.Format(events, "Ая", "Рэн");

        Assert.Equal(3, BattleHistoryFormatter.DefaultEntryLimit);
        Assert.Equal(3, entries.Count);
        Assert.Equal(expected, entries.Select(e => e.FrameIndex).ToArray());
        Assert.Equal(expectedArray, entries.Select(e => e.IsLatest).ToArray());
    }

    [Fact]
    public void FormatsProjectileSpawnAndExpirationAsCompactEntries()
    {
        var events = new[]
        {
            Event(10, CombatEventType.ProjectileSpawned, PlayerId.Player1, null,
                "energy_wave", 0, "Выпущен снаряд Energy Wave."),
            Event(25, CombatEventType.ProjectileExpired, PlayerId.Player1, null,
                "energy_wave", 0, "Снаряд Energy Wave исчез.")
        };

        var entries = BattleHistoryFormatter.Format(events, "Ая", "Рэн", limit: 10);

        Assert.Equal(2, entries.Count);
        Assert.Equal("Энергетическая волна", entries[0].EventText);
        Assert.Equal("запуск", entries[0].Consequence);
        Assert.Equal("Ая: Энергетическая волна · запуск", entries[0].PlainText);
        Assert.Equal("Снаряд исчез", entries[1].EventText);
        Assert.Null(entries[1].Consequence);
        Assert.Equal("Ая: Снаряд исчез", entries[1].PlainText);
    }

    private static readonly int[] expectedArray0 = new[] { 1, 3, 4 };

    [Fact]
    public void TechnicalProjectileEventsDoNotDisplaceCombatEvents()
    {
        var events = new[]
        {
            Event(1, CombatEventType.Hit, PlayerId.Player1, PlayerId.Player2,
                "quick_strike", 6, "Попадание: Быстрый удар (6 урона)."),
            Event(2, CombatEventType.ProjectileSpawned, PlayerId.Player1, null,
                "energy_wave"),
            Event(3, CombatEventType.Block, PlayerId.Player2, PlayerId.Player1,
                "quick_strike"),
            Event(4, CombatEventType.ProjectileExpired, PlayerId.Player1, null,
                "energy_wave")
        };

        var entries = BattleHistoryFormatter.Format(events, "Ая", "Рэн");

        // Важные события важнее технических, даже если техническая запись новее.
        Assert.Equal(3, entries.Count);
        Assert.Contains(entries, entry => entry.FrameIndex == 1 && entry.EventText == "Быстрый удар");
        Assert.Contains(entries, entry => entry.FrameIndex == 3 && entry.EventText == "Блок");
        // Свободный слот добирается самой свежей технической записью.
        Assert.Contains(entries, entry => entry.FrameIndex == 4 && entry.EventText == "Снаряд исчез");
        Assert.DoesNotContain(entries, entry => entry.FrameIndex == 2);
        Assert.Equal(expectedArray0, entries.Select(entry => entry.FrameIndex).ToArray());
        Assert.True(entries[^1].IsLatest);
    }

    [Fact]
    public void CollapsesBurstHitWithinActivationWindowIntoSingleEntry()
    {
        var events = new[]
        {
            Event(10, CombatEventType.Burst, PlayerId.Player1, null, "burst", 0, "Активирован Burst."),
            Event(14, CombatEventType.Hit, PlayerId.Player1, PlayerId.Player2, "burst", 0, "Попадание: Burst (0 урона).")
        };

        var entries = BattleHistoryFormatter.Format(events, "Ая", "Рэн", limit: 10);

        var entry = Assert.Single(entries);
        AssertEntry(entry, "Ая", BattleHistoryTone.PlayerOne, "Всплеск", null, null);
    }

    private static readonly int[] expectedArray1 = new[] { 10, 120 };

    [Fact]
    public void KeepsTwoDistinctBurstActivationsAsSeparateEntries()
    {
        var events = new[]
        {
            Event(10, CombatEventType.Burst, PlayerId.Player1, null, "burst", 0, "Активирован Burst."),
            Event(14, CombatEventType.Hit, PlayerId.Player1, PlayerId.Player2, "burst", 0),
            Event(120, CombatEventType.Burst, PlayerId.Player1, null, "burst", 0, "Активирован Burst."),
            Event(124, CombatEventType.Hit, PlayerId.Player1, PlayerId.Player2, "burst", 0)
        };

        var entries = BattleHistoryFormatter.Format(events, "Ая", "Рэн", limit: 10);

        Assert.Equal(2, entries.Count);
        Assert.Equal(expectedArray1, entries.Select(e => e.FrameIndex).ToArray());
        Assert.All(entries, e => Assert.Equal("Всплеск", e.EventText));
    }

    [Fact]
    public void KeepsBurstActivationAndOpponentBlockOrParry()
    {
        var events = new[]
        {
            Event(10, CombatEventType.Burst, PlayerId.Player1, null, "burst", 0),
            Event(14, CombatEventType.Block, PlayerId.Player2, PlayerId.Player1, "burst", 0)
        };

        var entries = BattleHistoryFormatter.Format(events, "Ая", "Рэн", limit: 10);

        Assert.Equal(2, entries.Count);
        AssertEntry(entries[0], "Ая", BattleHistoryTone.PlayerOne, "Всплеск", null, null);
        AssertEntry(entries[1], "Рэн", BattleHistoryTone.PlayerTwo, "Блок", null, null);
    }

    private static void AssertEntry(
        BattleHistoryEntry entry,
        string actorName,
        BattleHistoryTone actorTone,
        string eventText,
        int? damage,
        string? consequence)
    {
        Assert.Equal(actorName, entry.ActorName);
        Assert.Equal(string.IsNullOrWhiteSpace(actorName) ? string.Empty : $"{actorName}:", entry.ActorLabel);
        Assert.Equal(actorTone, entry.ActorTone);
        Assert.Equal(eventText, entry.EventText);
        Assert.Equal(damage, entry.Damage);
        Assert.Equal(damage is { } value ? $"\u2212{value}" : string.Empty, entry.DamageText);
        Assert.Equal(consequence, entry.Consequence);
        Assert.Equal(string.IsNullOrWhiteSpace(consequence) ? string.Empty : $"\u00b7 {consequence}", entry.ConsequenceLabel);
    }
}
