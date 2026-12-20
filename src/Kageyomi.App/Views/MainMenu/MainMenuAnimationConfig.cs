namespace Kageyomi.App.Views.MainMenu;

/// <summary>
/// Централизованная конфигурация анимации природного окружения главного меню.
/// Позволяет независимо включать/выключать каждый эффект для диагностики и визуального подбора.
/// </summary>
public sealed class MainMenuAnimationConfig
{
    public bool AnimationsEnabled { get; init; } = true;

    public bool EnableClouds { get; init; } = true;
    public bool EnableWaterfalls { get; init; } = true;
    public bool EnableLake { get; init; } = true;
    public bool EnableSakuraPetals { get; init; } = true;

    // Лепестки сакуры (координаты в системе эталона 1672×941).
    public int PetalCount { get; init; } = 22;
    public double PetalMinSizePx { get; init; } = 11.0;
    public double PetalMaxSizePx { get; init; } = 24.0;
    public double PetalMinFallSpeed { get; init; } = 10.0;
    public double PetalMaxFallSpeed { get; init; } = 24.0;
    public double PetalMaxOpacity { get; init; } = 0.92;

    // Ветер (мягкий, для падающих лепестков сакуры).
    public double WindBaseSpeed { get; init; } = 5.5;
    public double WindGustAmplitude { get; init; } = 4.5;

    // Облака (px/s в системе 1672×941).
    public double CloudBaseSpeed { get; init; } = 2.4;
    public double CloudOpacityScale { get; init; } = 0.94;

    // Водопады (мягкие светлые струи для всех 6 каскадов).
    public double WaterfallOpacity { get; init; } = 0.44;
    public double WaterfallSpeedScale { get; init; } = 1.0;

    // Озеро (минималистичное искажение поверхности без искусственных бликов).
    public double LakeDistortionPx { get; init; } = 2.0;

    public static MainMenuAnimationConfig Default { get; } = new();

    public static MainMenuAnimationConfig Disabled { get; } = new()
    {
        AnimationsEnabled = false,
        EnableClouds = false,
        EnableWaterfalls = false,
        EnableLake = false,
        EnableSakuraPetals = false,
    };

    public static MainMenuAnimationConfig StaticOnly { get; } = new()
    {
        AnimationsEnabled = true,
        EnableClouds = false,
        EnableWaterfalls = false,
        EnableLake = false,
        EnableSakuraPetals = false,
    };

    public static MainMenuAnimationConfig PetalsOnly { get; } = new()
    {
        AnimationsEnabled = true,
        EnableClouds = false,
        EnableWaterfalls = false,
        EnableLake = false,
        EnableSakuraPetals = true,
    };

    public static MainMenuAnimationConfig CloudsOnly { get; } = new()
    {
        AnimationsEnabled = true,
        EnableClouds = true,
        EnableWaterfalls = false,
        EnableLake = false,
        EnableSakuraPetals = false,
    };

    public static MainMenuAnimationConfig WaterfallsOnly { get; } = new()
    {
        AnimationsEnabled = true,
        EnableClouds = false,
        EnableWaterfalls = true,
        EnableLake = false,
        EnableSakuraPetals = false,
    };

    public static MainMenuAnimationConfig LakeOnly { get; } = new()
    {
        AnimationsEnabled = true,
        EnableClouds = false,
        EnableWaterfalls = false,
        EnableLake = true,
        EnableSakuraPetals = false,
    };
}
