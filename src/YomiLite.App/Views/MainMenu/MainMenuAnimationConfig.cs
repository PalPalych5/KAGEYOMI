namespace YomiLite.App.Views.MainMenu;

/// <summary>
/// Централизованная конфигурация анимации природного окружения главного меню.
/// Позволяет независимо включать/выключать каждый эффект для диагностики и визуального подбора.
/// </summary>
public sealed class MainMenuAnimationConfig
{
    public bool AnimationsEnabled { get; init; } = true;

    public bool EnableClouds { get; init; } = true;
    public bool EnableMist { get; init; } = true;
    public bool EnableWaterfalls { get; init; } = true;
    public bool EnableLake { get; init; } = true;
    public bool EnableLantern { get; init; } = true;
    public bool EnableSakuraBranches { get; init; } = true;
    public bool EnableSakuraPetals { get; init; } = true;

    // Лепестки сакуры (координаты в системе эталона 1672×941).
    public int PetalCount { get; init; } = 22;
    public double PetalMinSizePx { get; init; } = 11.0;
    public double PetalMaxSizePx { get; init; } = 24.0;
    public double PetalMinFallSpeed { get; init; } = 10.0;
    public double PetalMaxFallSpeed { get; init; } = 24.0;
    public double PetalMaxOpacity { get; init; } = 0.92;

    // Ветер (мягкий и общий для ветвей сакуры и лепестков).
    public double WindBaseSpeed { get; init; } = 5.5;
    public double WindGustAmplitude { get; init; } = 4.5;

    // Облака (px/s в системе 1672×941).
    public double CloudBaseSpeed { get; init; } = 2.4;
    public double CloudOpacityScale { get; init; } = 0.94;

    // Атмосферная дымка (заметное, но спокойное движение в течение 10–20 с).
    public double MistBaseSpeed { get; init; } = 3.8;
    public double MistOpacityScale { get; init; } = 0.62;

    // Водопады (мягкие светлые струи для всех 6 каскадов).
    public double WaterfallOpacity { get; init; } = 0.44;
    public double WaterfallSpeedScale { get; init; } = 1.0;

    // Озеро (минималистичное искажение поверхности без искусственных бликов).
    public double LakeDistortionPx { get; init; } = 2.0;

    // Свет фонаря (двусторонняя модуляция всей бумажной поверхности без дырки в центре).
    public double LanternDimAmplitude { get; init; } = 0.22;
    public double LanternArchDimAmplitude { get; init; } = 0.13;
    public double LanternGlowAmplitude { get; init; } = 0.16;
    public double LanternArchAmplitude { get; init; } = 0.14;

    // Ветви сакуры (деликатное локальное покачивание в пикселях эталона 1672×941).
    public double BranchSwayAmplitudePx { get; init; } = 3.0;

    public static MainMenuAnimationConfig Default { get; } = new();

    public static MainMenuAnimationConfig Disabled { get; } = new()
    {
        AnimationsEnabled = false,
        EnableClouds = false,
        EnableMist = false,
        EnableWaterfalls = false,
        EnableLake = false,
        EnableLantern = false,
        EnableSakuraBranches = false,
        EnableSakuraPetals = false,
    };

    public static MainMenuAnimationConfig StaticOnly { get; } = new()
    {
        AnimationsEnabled = true,
        EnableClouds = false,
        EnableMist = false,
        EnableWaterfalls = false,
        EnableLake = false,
        EnableLantern = false,
        EnableSakuraBranches = false,
        EnableSakuraPetals = false,
    };

    public static MainMenuAnimationConfig PetalsOnly { get; } = new()
    {
        AnimationsEnabled = true,
        EnableClouds = false,
        EnableMist = false,
        EnableWaterfalls = false,
        EnableLake = false,
        EnableLantern = false,
        EnableSakuraBranches = false,
        EnableSakuraPetals = true,
    };

    public static MainMenuAnimationConfig CloudsOnly { get; } = new()
    {
        AnimationsEnabled = true,
        EnableClouds = true,
        EnableMist = false,
        EnableWaterfalls = false,
        EnableLake = false,
        EnableLantern = false,
        EnableSakuraBranches = false,
        EnableSakuraPetals = false,
    };

    public static MainMenuAnimationConfig MistOnly { get; } = new()
    {
        AnimationsEnabled = true,
        EnableClouds = false,
        EnableMist = true,
        EnableWaterfalls = false,
        EnableLake = false,
        EnableLantern = false,
        EnableSakuraBranches = false,
        EnableSakuraPetals = false,
    };

    public static MainMenuAnimationConfig CloudsAndMistOnly { get; } = new()
    {
        AnimationsEnabled = true,
        EnableClouds = true,
        EnableMist = true,
        EnableWaterfalls = false,
        EnableLake = false,
        EnableLantern = false,
        EnableSakuraBranches = false,
        EnableSakuraPetals = false,
    };

    public static MainMenuAnimationConfig WaterfallsOnly { get; } = new()
    {
        AnimationsEnabled = true,
        EnableClouds = false,
        EnableMist = false,
        EnableWaterfalls = true,
        EnableLake = false,
        EnableLantern = false,
        EnableSakuraBranches = false,
        EnableSakuraPetals = false,
    };

    public static MainMenuAnimationConfig LakeOnly { get; } = new()
    {
        AnimationsEnabled = true,
        EnableClouds = false,
        EnableMist = false,
        EnableWaterfalls = false,
        EnableLake = true,
        EnableLantern = false,
        EnableSakuraBranches = false,
        EnableSakuraPetals = false,
    };

    public static MainMenuAnimationConfig BranchesOnly { get; } = new()
    {
        AnimationsEnabled = true,
        EnableClouds = false,
        EnableMist = false,
        EnableWaterfalls = false,
        EnableLake = false,
        EnableLantern = false,
        EnableSakuraBranches = true,
        EnableSakuraPetals = false,
    };

    public static MainMenuAnimationConfig LanternOnly { get; } = new()
    {
        AnimationsEnabled = true,
        EnableClouds = false,
        EnableMist = false,
        EnableWaterfalls = false,
        EnableLake = false,
        EnableLantern = true,
        EnableSakuraBranches = false,
        EnableSakuraPetals = false,
    };
}
