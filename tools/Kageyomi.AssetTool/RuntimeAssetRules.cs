namespace Kageyomi.AssetTool;

internal sealed record ResizeRule(
    string Path,
    string Category,
    int? Width,
    int? Height,
    string Basis,
    ResampleMode Resample = ResampleMode.Premultiplied);

internal static class RuntimeAssetRules
{
    public static readonly IReadOnlyDictionary<string, string> KeepOriginal = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Deck/selected.png"] =
            "фон ToolTip до 310x80 логических px (UniformToFill); в плитке действия используется уменьшенная копия, но один файл обслуживает оба места"
    };

    public static readonly IReadOnlyList<ResizeRule> All = BuildRules();

    public static (int Width, int Height)? ComputeTargetSize(ResizeRule rule, int srcWidth, int srcHeight)
    {
        if (rule.Width is { } rw && rule.Height is { } rh)
        {
            if (rw >= srcWidth && rh >= srcHeight)
                return null;
            if (rw > srcWidth || rh > srcHeight)
                throw new InvalidDataException(
                    $"{rule.Path}: правило требует апскейла {srcWidth}x{srcHeight} -> {rw}x{rh}");
            return (rw, rh);
        }

        if (rule.Width is { } targetW)
        {
            if (srcWidth <= targetW)
                return null;
            return (targetW, Math.Max(1, (int)Math.Round(srcHeight * targetW / (double)srcWidth, MidpointRounding.ToEven)));
        }

        if (rule.Height is { } targetH)
        {
            if (srcHeight <= targetH)
                return null;
            return (Math.Max(1, (int)Math.Round(srcWidth * targetH / (double)srcHeight, MidpointRounding.ToEven)), targetH);
        }

        return null;
    }

    private static ResizeRule R(string path, string category, int? width, int? height, string basis) =>
        new(path, category, width, height, basis, ResampleMode.Premultiplied);

    private static ResizeRule Legacy(string path, string category, int? width, int? height, string basis) =>
        new(path, category, width, height, basis, ResampleMode.Straight);

    private static List<ResizeRule> BuildRules()
    {
        List<ResizeRule> rules =
        [
            // Слои боевой арены.
            Legacy("Arenas/Sakura/02_fuji.png", "arena", 2560, 853, "средний план, лимит 2560 px"),
            Legacy("Arenas/Sakura/03_hills.png", "arena", 2560, 853, "средний план, лимит 2560 px"),
            Legacy("Arenas/Sakura/04_cliffs_temples.png", "arena", 2560, 853, "средний план, лимит 2560 px"),
            Legacy("Arenas/Sakura/05_lake.png", "arena", 2560, 853, "средний план, лимит 2560 px"),

            // Меню: логотип, водопады, мазок, облака.
            Legacy("MainMenu/Interface/Logo/kageyomi_logo.png", "calligraphy", 1320, 390, "утверждённый логотип KAGEYOMI 660x195, без апскейла"),
            Legacy("MainMenu/Environment/Waterfalls/Loops/waterfall_foam_loop.png", "waterfalls", 256, 358, "петля водопада"),
            Legacy("MainMenu/Environment/Waterfalls/Loops/waterfall_soft_streaks_loop.png", "waterfalls", 256, 388, "петля водопада"),
            Legacy("MainMenu/Environment/Waterfalls/Loops/waterfall_fine_strands_loop.png", "waterfalls", 256, 416, "петля водопада"),
            Legacy("MainMenu/Interface/Brushes/hover_stroke.png", "icons", 1212, 211, "мазок 606x92 -> 2x"),
            Legacy("MainMenu/Environment/Clouds/cloud_01_stratus_violet.png", "clouds", 1194, 257, "облако"),
            Legacy("MainMenu/Environment/Clouds/cloud_02_stratus_glow.png", "clouds", 1185, 278, "облако"),
            Legacy("MainMenu/Environment/Clouds/cloud_04_cumulus_group.png", "clouds", 880, 112, "облако"),
            Legacy("MainMenu/Environment/Clouds/cloud_05_streak_pink.png", "clouds", 1080, 102, "облако"),
            Legacy("MainMenu/Environment/Clouds/cloud_06_wisps_lilac.png", "clouds", 1040, 151, "облако"),
        ];

        // Лепестки: 2x от максимального размера частицы (24 px).
        for (var i = 1; i <= 16; i++)
            rules.Add(Legacy($"MainMenu/Environment/Sakura/Petals/petal_{i:00}.png", "petals", null, 48, "лепесток 24 px -> 2x"));

        // HUD (ShadowInk/Hud/Washi).
        rules.AddRange(
        [
            R("ShadowInk/Hud/Washi/hb_empty.png", "hud", 630, null, "health bar 315x28 -> 2x"),
            R("ShadowInk/Hud/Washi/hb_blue.png", "hud", 630, null, "health bar 315x28 -> 2x"),
            R("ShadowInk/Hud/Washi/hb_red.png", "hud", 630, null, "health bar 315x28 -> 2x"),
            R("ShadowInk/Hud/Washi/hb_outline.png", "hud", 630, null, "health bar 315x28 -> 2x"),
            R("ShadowInk/Hud/Washi/super_matte_empty.png", "hud", 164, null, "super meter 82x12 -> 2x"),
            R("ShadowInk/Hud/Washi/super_matte_blue.png", "hud", 164, null, "super meter 82x12 -> 2x"),
            R("ShadowInk/Hud/Washi/super_matte_red.png", "hud", 164, null, "super meter 82x12 -> 2x"),
            R("ShadowInk/Hud/Washi/enso_classic.png", "hud", 196, 196, "таймер-энсо 98x98 -> 2x"),
            R("ShadowInk/Hud/Washi/btn_enso_clean.png", "hud", 84, 84, "кнопка HUD 42x42 -> 2x"),
            R("ShadowInk/Hud/Washi/ribbon_slim_blue.png", "hud", 496, null, "лента 248x42 -> 2x"),
            R("ShadowInk/Hud/Washi/ribbon_slim_red.png", "hud", 496, null, "лента 248x42 -> 2x"),

            // Deck и боевые элементы управления.
            Legacy("Deck/normal.png", "deck", 133, 200, "плитка действия 66x74, сохранение пропорций"),
            Legacy("Deck/disabled.png", "deck", 133, 200, "плитка действия 66x74, сохранение пропорций"),
            Legacy("Deck/hover.png", "deck", 133, 200, "плитка действия 66x74, сохранение пропорций"),
            R("Deck/paper.png", "deck", 368, 108, "кнопка подтверждения 184x54 -> 2x"),
            R("Deck/paper-hover.png", "deck", 368, 108, "кнопка подтверждения 184x54 -> 2x"),
            R("Deck/paper-disabled.png", "deck", 368, 108, "кнопка подтверждения 184x54 -> 2x"),
            R("Deck/attack-paper.png", "deck", 252, 64, "бумага категории 126x32 -> 2x"),
            R("Deck/defense-paper.png", "deck", 244, 64, "бумага категории 122x32 -> 2x"),
            R("Deck/move-paper.png", "deck", 316, 64, "бумага категории 158x32 -> 2x"),
            R("Deck/super-paper.png", "deck", 152, 64, "бумага категории 76x32 -> 2x"),
            R("Deck/Ink/camera.png", "icons", null, 36, "иконка 18 px -> 2x"),
            R("Deck/Ink/pause.png", "icons", null, 36, "иконка 18 px -> 2x"),
            R("Deck/Controls/compass.png", "icons", 128, 128, "компас 64x64 -> 2x"),
            R("Deck/Controls/arc.png", "icons", 150, 75, "дуга 75x37 -> 2x"),
            R("Deck/Controls/line.png", "icons", 632, null, "линия/разделитель до 316 px -> 2x"),
            R("Deck/Controls/dot.png", "icons", 26, 26, "точка 13 px -> 2x"),
            R("Deck/Controls/paper.png", "icons", 70, 64, "фон сегмента 35x32 -> 2x"),
            R("Deck/Controls/neutral.png", "icons", 34, 34, "маркер 17 px -> 2x"),
            R("Deck/Controls/distance-1.png", "icons", null, 44, "стрелка 13x22 -> 2x"),
            R("Deck/Controls/distance-2.png", "icons", null, 34, "маркер 17 px -> 2x"),
            R("Deck/Controls/distance-3.png", "icons", null, 34, "маркер 17 px -> 2x"),
        ]);

        return rules;
    }
}
