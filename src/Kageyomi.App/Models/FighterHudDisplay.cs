using System;
using System.Collections.Generic;
using System.Linq;
using Kageyomi.App.Localization;

namespace Kageyomi.App.Models;

public sealed record FighterHudDisplay(
    string Name, int Health, int MaxHealth, int BurstPercent, int SuperPercent, int AirOptions, int FreeCancels,
    string StatusText = "", string StatusTooltip = "")
{
    /// <summary>
    /// Длинное имя в HUD получает чуть меньший кегль и всё ещё обрезается
    /// многоточием только на самом тесном размере; полное имя остаётся в ToolTip
    /// и AutomationProperties.Name.
    /// </summary>
    public bool HasLongName => Name.Length > 12;
    public string HealthText => string.Format(BattleText.Health, Health, MaxHealth);
    public IEnumerable<int> AirCharges => Enumerable.Range(0, Math.Max(AirOptions, 0));
    public IEnumerable<int> CancelCharges => Enumerable.Range(0, Math.Max(FreeCancels, 0));
    public IEnumerable<int> BurstSegments => Enumerable.Range(0, 4)
        .Select(index => Math.Clamp(BurstPercent - index * 25, 0, 25));
}
