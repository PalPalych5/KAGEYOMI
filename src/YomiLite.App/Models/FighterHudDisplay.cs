using System;
using System.Linq;
using YomiLite.App.Localization;
using System.Collections.Generic;

namespace YomiLite.App.Models;

public sealed record FighterHudDisplay(
    string Name, int Health, int MaxHealth, int BurstPercent, int SuperPercent, int AirOptions, int FreeCancels)
{
    public string HealthText => string.Format(BattleText.Health, Health, MaxHealth);
    public IEnumerable<int> AirCharges => Enumerable.Range(0, Math.Max(AirOptions, 0));
    public IEnumerable<int> CancelCharges => Enumerable.Range(0, Math.Max(FreeCancels, 0));
    public IEnumerable<int> BurstSegments => Enumerable.Range(0, 4)
        .Select(index => Math.Clamp(BurstPercent - index * 25, 0, 25));
}
