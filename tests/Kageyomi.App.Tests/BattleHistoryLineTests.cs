using System.Linq;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Kageyomi.App.Models;
using Kageyomi.App.Views.Ui;
using Xunit;

namespace Kageyomi.App.Tests;

[Collection(AvaloniaUiTestCollection.Name)]
public sealed class BattleHistoryLineTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InlineDamageModePlacesDamageRightAfterEventWithoutSeparator(bool compact)
    {
        var entry = new BattleHistoryEntry(
            FrameIndex: 25,
            ActorName: "Игрок 1",
            ActorTone: BattleHistoryTone.PlayerOne,
            EventText: "Быстрый удар",
            Damage: 6,
            Consequence: null,
            IsLatest: true);

        var line = new BattleHistoryLine(compact, inlineDamage: true)
        {
            Entry = entry,
            ShowSeparator = false
        };

        // В режиме повтора нет разделителя — единственным дочерним элементом остаётся TextBlock.
        var text = Assert.IsType<TextBlock>(Assert.Single(line.Children));
        Assert.DoesNotContain(line.Children, child => child is Image);
        Assert.Single(line.RowDefinitions);

        var runs = text.Inlines!.OfType<Run>().Select(run => run.Text ?? string.Empty).ToArray();
        Assert.Equal(["Игрок 1:", " Быстрый удар", "\u00A0\u00A0\u22126"], runs);
    }

    [Fact]
    public void InlineDamageModeOmitsEmptyRunsWhenDamageAndConsequenceAreAbsent()
    {
        var entry = new BattleHistoryEntry(
            FrameIndex: 900,
            ActorName: "Игрок 1",
            ActorTone: BattleHistoryTone.PlayerOne,
            EventText: "Тайм-аут",
            Damage: null,
            Consequence: "победа",
            IsLatest: true);

        var line = new BattleHistoryLine(compact: false, inlineDamage: true)
        {
            Entry = entry
        };

        var text = Assert.IsType<TextBlock>(Assert.Single(line.Children));
        var runs = text.Inlines!.OfType<Run>().Select(run => run.Text ?? string.Empty).ToArray();
        Assert.Equal(["Игрок 1:", " Тайм-аут", " \u00b7 победа"], runs);
        Assert.DoesNotContain(runs, value => string.IsNullOrEmpty(value));
    }

    [Fact]
    public void DefaultBattleModeSourcePreservesTwoColumnLayoutAndSeparator()
    {
        var source = System.IO.File.ReadAllText(System.IO.Path.GetFullPath(
            System.IO.Path.Combine(System.AppContext.BaseDirectory, "..", "..", "..", "..", "..",
                "src", "Kageyomi.App", "Views", "Ui", "BattleHistoryLine.cs")));

        Assert.Contains("public BattleHistoryLine(bool compact) : this(compact, inlineDamage: false)", source);
        Assert.Contains("ColumnDefinitions = new ColumnDefinitions(\"*,34\");", source);
        Assert.Contains("RowDefinitions = new RowDefinitions(\"18,2\");", source);
        Assert.Contains("Children.Add(_separator);", source);
    }
}
