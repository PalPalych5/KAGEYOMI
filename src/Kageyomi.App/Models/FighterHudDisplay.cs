using Kageyomi.App.Localization;
using Kageyomi.Core;

namespace Kageyomi.App.Models;

public sealed record FighterHudDisplay(
    string Name, int Health, int MaxHealth, int BurstPercent, int SuperPercent, int AirOptions, int FreeCancels,
    string StatusText = "", string StatusTooltip = "", int ComboHitCount = 0, DIDirection DiSelection = DIDirection.Neutral)
{
    /// <summary>
    /// Длинное имя в HUD получает чуть меньший кегль и всё ещё обрезается
    /// многоточием только на самом тесном размере; полное имя остаётся в ToolTip
    /// и AutomationProperties.Name.
    /// </summary>
    public bool HasLongName => Name.Length > 12;
    public string HealthText => string.Format(BattleText.Health, Health, MaxHealth);
    public string DiDirectionName => BattleParameters.GetDiDirectionName(DiSelection);
}
