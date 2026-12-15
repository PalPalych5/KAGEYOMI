using System;
using System.Collections.Generic;
using Kageyomi.App.Localization;
using Kageyomi.App.ViewModels;

namespace Kageyomi.App.Models;

public static class BattleParameters
{
    public static IReadOnlyList<SpatialOption> Jump { get; } =
    [
        new("Высоко назад", 0, 0), new("Вертикально · высоко", 1, 0), new("Высоко вперёд", 2, 0),
        new("Низко назад", 0, 1), new("Вертикально · низко", 1, 1), new("Низко вперёд", 2, 1)
    ];

    public static IReadOnlyList<SpatialOption> Di { get; } =
    [
        new("Вверх-влево", 0, 0), new("Вверх", 1, 0), new("Вверх-вправо", 2, 0),
        new("Влево", 0, 1), new("Нейтраль", 1, 1), new("Вправо", 2, 1),
        new("Вниз-влево", 0, 2), new("Вниз", 1, 2), new("Вниз-вправо", 2, 2)
    ];

    public static IReadOnlyList<DirectionOption> Directions { get; } =
        Array.AsReadOnly(new DirectionOption[] { new(BattleText.Forward), new(BattleText.Backward) });
    public static IReadOnlyList<IntensityOption> Intensities { get; } =
        Array.AsReadOnly(new IntensityOption[] { new(BattleText.Low, 1), new(BattleText.Medium, 2), new(BattleText.High, 3) });

    public static IReadOnlyList<MovementPosition> MovementPositions(bool facesRight)
    {
        var left = Directions[facesRight ? 1 : 0];
        var right = Directions[facesRight ? 0 : 1];
        return Array.AsReadOnly(new MovementPosition[]
        {
            new(left, Intensities[2], PointsLeft: true),
            new(left, Intensities[1], PointsLeft: true),
            new(left, Intensities[0], PointsLeft: true),
            new(null, null),
            new(right, Intensities[0]),
            new(right, Intensities[1]),
            new(right, Intensities[2])
        });
    }
}

public sealed record SpatialOption(string Name, int X, int Y);
