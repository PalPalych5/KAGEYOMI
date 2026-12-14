using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Avalonia.Platform;
using SkiaSharp;

namespace YomiLite.App.Views.MainMenu;

/// <summary>
/// Обрезанная по фактическому ненулевому bounding-box одноканальная маска (1 байт/пиксель Alpha8).
/// </summary>
internal sealed class CroppedMask : IDisposable
{
    public SKImage Image { get; }
    public SKRect Bounds { get; }
    public SKShader? Shader { get; }

    public CroppedMask(SKImage image, SKRect bounds, SKShader? shader)
    {
        Image = image;
        Bounds = bounds;
        Shader = shader;
    }

    public void Dispose()
    {
        Shader?.Dispose();
        Image.Dispose();
    }
}

internal sealed record WaterfallFlowSpec(
    string Name,
    SKRect Bounds,
    float C2,
    float C1,
    float C0,
    float TopY,
    float BottomY,
    float MistTransitionY,
    float Speed,
    int LoopIndex,
    CroppedMask Mask);

internal sealed record SakuraBranchMetadata(
    float OffsetX,
    float OffsetY,
    float Width,
    float Height);

/// <summary>
/// Загружает, оптимизирует и кеширует Skia-ресурсы и SkSL-шейдеры главного меню.
/// Все растры хранятся как неизменяемые <see cref="SKImage"/> (без двойных копий SKBitmap),
/// а маски обрезаются по фактическому bbox и переводятся в компактный формат <see cref="SKColorType.Alpha8"/>.
/// </summary>
internal sealed class MainMenuSceneResources : IDisposable
{
    public const int CanvasWidth = 1672;
    public const int CanvasHeight = 941;
    private const string Root = "avares://YomiLite.App/Assets/MainMenu/";
    private static readonly SKSamplingOptions LinearSampling = new(SKFilterMode.Linear, SKMipmapMode.None);
    private static readonly SKSamplingOptions MipmapSampling = new(SKFilterMode.Linear, SKMipmapMode.Linear);

    // --- Скомпилированные SkSL-эффекты ---
    public SKRuntimeEffect? WaterfallEffect { get; }
    public SKRuntimeEffect? LakeEffect { get; }
    public SKRuntimeEffect? BranchEffect { get; }

    // --- Композитная база и ветви (immutable SKImage) ---
    public SKImage CompositeBase { get; }
    public SKImage BranchesForeground { get; }
    public SakuraBranchMetadata BranchMeta { get; }

    // --- Компактные обрезанные маски Alpha8 ---
    public CroppedMask CloudsVisibilityMask { get; }
    public CroppedMask LakeMask { get; }
    public CroppedMask MistFarMask { get; }
    public CroppedMask MistMidMask { get; }
    public CroppedMask MistBaseMask { get; }
    public CroppedMask[] MistZoneMasks { get; }
    public CroppedMask LanternGlowMask { get; }
    public CroppedMask LanternArchMask { get; }
    public CroppedMask BranchDeformMask { get; }

    // --- Спрайты и зацикленные текстуры ---
    public SKImage[] Clouds { get; }
    public SKImage[] Fogs { get; }
    public SKImage[] WaterfallLoops { get; }
    public SKImage[] Petals { get; }
    public SKPoint[] PetalPivots { get; }
    public WaterfallFlowSpec[] Waterfalls { get; }

    public SKRuntimeEffectChildren? LakeChildren { get; }
    public SKRuntimeEffectChildren? BranchChildren { get; }
    public SKRuntimeEffectChildren[]? WaterfallChildren { get; }

    private readonly List<IDisposable> _disposables = [];

    // Мягкие светлые струи без тёмных полос для всех шести каскадов.
    private static readonly string WaterfallSksl = """
        uniform shader uFlowTex;
        uniform shader uMask;
        uniform float2 uMaskOrigin;
        uniform float2 uMaskSize;
        uniform float2 uTexSize;
        uniform float4 uBounds;
        uniform float3 uCurve;
        uniform float2 uYRange;
        uniform float uMistY;
        uniform float uTime;
        uniform float uSpeed;
        uniform float uOpacity;

        half4 main(float2 coord) {
            float2 mc = coord - uMaskOrigin;
            if (mc.x < 0.0 || mc.y < 0.0 || mc.x >= uMaskSize.x || mc.y >= uMaskSize.y) return half4(0.0);
            float maskA = uMask.eval(mc).a;
            if (maskA < 0.01) return half4(0.0);

            float y = coord.y;
            float spanY = max(uYRange.y - uYRange.x, 1.0);
            float centerX = (uCurve.x * y + uCurve.y) * y + uCurve.z;
            float relX = (coord.x - centerX) / max(uBounds.z, 1.0) + 0.5;
            float relY = (y - uYRange.x) / spanY;

            // Два несовпадающих слоя только светлых струй (без тёмных полос).
            float v1 = fract(relY * 1.1 - uTime * uSpeed * 0.85);
            float v2 = fract(relY * 1.5 - uTime * uSpeed * 1.25 + 0.37);
            half4 t1 = uFlowTex.eval(float2(fract(relX * 1.05) * uTexSize.x, v1 * uTexSize.y));
            half4 t2 = uFlowTex.eval(float2(fract(relX * 1.25 + 0.23) * uTexSize.x, v2 * uTexSize.y));
            float l1 = dot(t1.rgb, float3(0.299, 0.587, 0.114)) * t1.a;
            float l2 = dot(t2.rgb, float3(0.299, 0.587, 0.114)) * t2.a;
            float highlight = smoothstep(0.58, 0.96, l1) * 0.65 + smoothstep(0.62, 0.98, l2) * 0.45;

            float topFade = smoothstep(uYRange.x - 1.0, uYRange.x + min(8.0, spanY * 0.25), y);
            float fadeStart = clamp(uMistY, uYRange.x + spanY * 0.55, uYRange.y - 4.0);
            float mistFade = 1.0 - smoothstep(fadeStart, uYRange.y + 2.0, y);

            float alpha = maskA * uOpacity * highlight * topFade * mistFade;
            return half4(float3(0.98, 0.99, 1.0) * alpha, alpha);
        }
        """;

    // Мягкое искажение отражения озера без искусственных бликов и повторяющейся ряби.
    private static readonly string LakeSksl = """
        uniform shader uBase;
        uniform shader uMask;
        uniform float2 uMaskOrigin;
        uniform float2 uMaskSize;
        uniform float uTime;
        uniform float uDistortion;

        half4 main(float2 coord) {
            float2 mc = coord - uMaskOrigin;
            if (mc.x < 0.0 || mc.y < 0.0 || mc.x >= uMaskSize.x || mc.y >= uMaskSize.y) return half4(0.0);
            float m = uMask.eval(mc).a;
            if (m < 0.01) return half4(0.0);

            float wave1 = sin(coord.y * 0.24 - uTime * 1.15 + coord.x * 0.018);
            float wave2 = sin(coord.y * 0.43 + uTime * 0.82 - coord.x * 0.031);
            float dx = (wave1 * 0.65 + wave2 * 0.35) * uDistortion * m;
            float dy = sin(coord.x * 0.05 + uTime * 0.7) * 0.45 * m;

            half4 warped = uBase.eval(coord + float2(dx, dy));
            return half4(warped.rgb * m, m);
        }
        """;

    // Единое мягкое угловое покачивание тонких ветвей без бегущей синусоидальной волны.
    private static readonly string BranchSksl = """
        uniform shader uBranches;
        uniform shader uDeformMask;
        uniform float2 uMaskOrigin;
        uniform float2 uMaskSize;
        uniform float2 uOffset;
        uniform float2 uSize;
        uniform float uSway;        // единое отклонение кроны (-1..+1) от модели ветра
        uniform float uAmplitude;

        half4 main(float2 coord) {
            float2 mc = coord - uMaskOrigin;
            float w = 0.0;
            if (mc.x >= 0.0 && mc.y >= 0.0 && mc.x < uMaskSize.x && mc.y < uMaskSize.y)
                w = uDeformMask.eval(mc).a;

            // Ствол и основания крупных ветвей (w == 0) полностью неподвижны.
            // Плавный изгиб (pow 1.25) делает покачивание тонких ветвей различимым без волны.
            float bend = pow(max(w, 0.0), 1.25);
            float shiftX = uSway * uAmplitude * bend;
            float shiftY = uSway * uAmplitude * 0.30 * bend;

            float2 local = coord - uOffset - float2(shiftX, shiftY);
            if (local.x < 0.0 || local.y < 0.0 || local.x >= uSize.x || local.y >= uSize.y)
                return half4(0.0);

            return uBranches.eval(local);
        }
        """;

    public SKPaint Paint { get; }
    public SKPaint AdditivePaint { get; }
    public SKPaint MaskPaint { get; }

    public MainMenuSceneResources()
    {
        try
        {
            Paint = Track(new SKPaint { IsAntialias = true });
            AdditivePaint = Track(new SKPaint { IsAntialias = true, BlendMode = SKBlendMode.Screen });
            MaskPaint = Track(new SKPaint { IsAntialias = true, BlendMode = SKBlendMode.DstIn });

            WaterfallEffect = CompileEffect(WaterfallSksl);
            LakeEffect = CompileEffect(LakeSksl);
            BranchEffect = CompileEffect(BranchSksl);

            BranchesForeground = Track(LoadImage("Environment/Sakura/branches_foreground.png"));

            CloudsVisibilityMask = Track(LoadCroppedMask("Masks/clouds_visibility.png", createShader: false));
            LakeMask = Track(LoadCroppedMask("Masks/lake.png", createShader: true));
            MistFarMask = Track(LoadCroppedMask("Masks/mist_far_ridges.png", createShader: false));
            MistMidMask = Track(LoadCroppedMask("Masks/mist_mid_valley.png", createShader: false));
            MistBaseMask = Track(LoadCroppedMask("Masks/mist_waterfall_base.png", createShader: false));
            MistZoneMasks = [MistFarMask, MistMidMask, MistBaseMask];
            LanternGlowMask = Track(LoadCroppedMask("Masks/lantern_glow.png", createShader: false));
            LanternArchMask = Track(LoadCroppedMask("Masks/lantern_lit_architecture.png", createShader: false));
            BranchDeformMask = Track(LoadCroppedMask("Masks/branch_deform.png", createShader: true));

            Clouds =
            [
                Track(LoadImage("Environment/Clouds/cloud_01_stratus_violet.png")),
                Track(LoadImage("Environment/Clouds/cloud_02_stratus_glow.png")),
                Track(LoadImage("Environment/Clouds/cloud_03_streak_sunset.png")),
                Track(LoadImage("Environment/Clouds/cloud_04_cumulus_group.png")),
                Track(LoadImage("Environment/Clouds/cloud_05_streak_pink.png")),
                Track(LoadImage("Environment/Clouds/cloud_06_wisps_lilac.png")),
            ];

            Fogs =
            [
                Track(LoadImage("Environment/Fog/fog_01_ridge_warm.png")),
                Track(LoadImage("Environment/Fog/fog_02_bank_soft.png")),
                Track(LoadImage("Environment/Fog/fog_03_ridge_cool.png")),
                Track(LoadImage("Environment/Fog/fog_04_ridge_sunset.png")),
                Track(LoadImage("Environment/Fog/fog_05_bank_heavy.png")),
                Track(LoadImage("Environment/Fog/fog_06_veil_low.png")),
            ];

            WaterfallLoops =
            [
                Track(LoadImage("Environment/Waterfalls/Loops/waterfall_soft_streaks_loop.png")),
                Track(LoadImage("Environment/Waterfalls/Loops/waterfall_foam_loop.png")),
                Track(LoadImage("Environment/Waterfalls/Loops/waterfall_fine_strands_loop.png")),
            ];

            Petals = new SKImage[SakuraPetalSystem.SpriteCount];
            for (var i = 0; i < Petals.Length; i++)
                Petals[i] = Track(LoadImage($"Environment/Sakura/Petals/petal_{i + 1:00}.png"));

            var (branchMeta, pivots, waterfalls) = LoadLayoutMetadata();
            BranchMeta = branchMeta;
            PetalPivots = pivots;
            Waterfalls = waterfalls;

            CompositeBase = Track(LoadCompositeBase());

            // Регистрируем владельцев до заполнения индексаторов, которые могут выбросить исключение.
            if (LakeEffect is not null)
            {
                var shader = Track(CompositeBase.ToShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp, LinearSampling));
                LakeChildren = Track(new SKRuntimeEffectChildren(LakeEffect));
                LakeChildren["uBase"] = shader;
                LakeChildren["uMask"] = LakeMask.Shader;
            }

            if (BranchEffect is not null)
            {
                var shader = Track(BranchesForeground.ToShader(SKShaderTileMode.Decal, SKShaderTileMode.Decal, MipmapSampling));
                BranchChildren = Track(new SKRuntimeEffectChildren(BranchEffect));
                BranchChildren["uBranches"] = shader;
                BranchChildren["uDeformMask"] = BranchDeformMask.Shader;
            }

            if (WaterfallEffect is not null)
            {
                var loops = new SKShader[WaterfallLoops.Length];
                for (var i = 0; i < loops.Length; i++)
                    loops[i] = Track(WaterfallLoops[i].ToShader(SKShaderTileMode.Repeat, SKShaderTileMode.Repeat, LinearSampling));

                WaterfallChildren = new SKRuntimeEffectChildren[Waterfalls.Length];
                for (var i = 0; i < Waterfalls.Length; i++)
                {
                    var wf = Waterfalls[i];
                    var children = Track(new SKRuntimeEffectChildren(WaterfallEffect));
                    children["uFlowTex"] = loops[wf.LoopIndex];
                    children["uMask"] = wf.Mask.Shader;
                    WaterfallChildren[i] = children;
                }
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private static SKImage LoadCompositeBase()
    {
        using var reference = DecodeBitmap("Background/menu_landscape.png");
        using var cloudless = DecodeBitmap("Background/landscape_cloudless_aligned.png");
        using var restored = DecodeBitmap("Background/landscape_restored_aligned.png");
        using var skyMask = LoadCroppedMask("Masks/sky.png", createShader: false);
        using var branchCompositeMask = LoadCroppedMask("Masks/branch_composite_mask.png", createShader: false);
        return BuildCompositeBase(reference, cloudless, restored, skyMask, branchCompositeMask);
    }

    private static SKImage BuildCompositeBase(
        SKBitmap reference,
        SKBitmap cloudless,
        SKBitmap restored,
        CroppedMask skyMask,
        CroppedMask branchCompositeMask)
    {
        var info = new SKImageInfo(CanvasWidth, CanvasHeight, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var surface = SKSurface.Create(info);
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);

        // 1. Оригинальный эталон (бумага васи слева остаётся 100% нетронутой).
        canvas.DrawBitmap(reference, 0, 0);

        // 2. Безоблачное закатное небо строго в пределах skyMask.Bounds.
        if (!skyMask.Bounds.IsEmpty)
        {
            using var layerPaint = new SKPaint();
            canvas.SaveLayer(skyMask.Bounds, layerPaint);
            canvas.ClipRect(MainMenuSceneResources.InnerMaskRect(skyMask.Bounds));
            canvas.DrawBitmap(cloudless, 0, 0);
            using var maskPaint = new SKPaint { BlendMode = SKBlendMode.DstIn };
            canvas.DrawImage(skyMask.Image, skyMask.Bounds, LinearSampling, maskPaint);
            canvas.Restore();
        }

        // 3. Локальная подложка из восстановленного фона строго в пределах branchCompositeMask.Bounds
        //    (внутренний clip + прозрачная рамка в CroppedMask исключают 1px-шов при дробном масштабировании).
        if (!branchCompositeMask.Bounds.IsEmpty)
        {
            using var layerPaint = new SKPaint();
            canvas.SaveLayer(branchCompositeMask.Bounds, layerPaint);
            canvas.ClipRect(MainMenuSceneResources.InnerMaskRect(branchCompositeMask.Bounds));
            canvas.DrawBitmap(restored, 0, 0);
            using var maskPaint = new SKPaint { BlendMode = SKBlendMode.DstIn };
            canvas.DrawImage(branchCompositeMask.Image, branchCompositeMask.Bounds, LinearSampling, maskPaint);
            canvas.Restore();
        }

        canvas.Flush();
        return surface.Snapshot();
    }

    internal static void SaveCompositeSteps(string outputDir)
    {
        Directory.CreateDirectory(outputDir);
        using var reference = DecodeBitmap("Background/menu_landscape.png");
        using var cloudless = DecodeBitmap("Background/landscape_cloudless_aligned.png");
        using var restored = DecodeBitmap("Background/landscape_restored_aligned.png");
        using var branches = LoadImage("Environment/Sakura/branches_foreground.png");
        using var skyMask = LoadCroppedMask("Masks/sky.png", createShader: false);
        using var brComp = LoadCroppedMask("Masks/branch_composite_mask.png", createShader: false);

        var info = new SKImageInfo(CanvasWidth, CanvasHeight, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var surface = SKSurface.Create(info);
        var canvas = surface.Canvas;

        // Шаг 1: чистый эталон
        canvas.Clear(SKColors.Transparent);
        canvas.DrawBitmap(reference, 0, 0);
        SaveSnap(surface, Path.Combine(outputDir, "step1_reference.png"));

        // Шаг 2: после подстановки безоблачного неба
        using (var lp = new SKPaint())
        {
            canvas.SaveLayer(skyMask.Bounds, lp);
            canvas.ClipRect(InnerMaskRect(skyMask.Bounds));
            canvas.DrawBitmap(cloudless, 0, 0);
            using var mp = new SKPaint { BlendMode = SKBlendMode.DstIn };
            canvas.DrawImage(skyMask.Image, skyMask.Bounds, LinearSampling, mp);
            canvas.Restore();
        }
        SaveSnap(surface, Path.Combine(outputDir, "step2_after_sky.png"));

        // Шаг 3: после локальной подложки под ветвями
        using (var lp = new SKPaint())
        {
            canvas.SaveLayer(brComp.Bounds, lp);
            canvas.ClipRect(InnerMaskRect(brComp.Bounds));
            canvas.DrawBitmap(restored, 0, 0);
            using var mp = new SKPaint { BlendMode = SKBlendMode.DstIn };
            canvas.DrawImage(brComp.Image, brComp.Bounds, LinearSampling, mp);
            canvas.Restore();
        }
        SaveSnap(surface, Path.Combine(outputDir, "step3_after_branches_underlay.png"));

        // Шаг 4: готовая статическая композиция со слоем ветвей
        canvas.DrawImage(branches, 0, 0);
        SaveSnap(surface, Path.Combine(outputDir, "step4_static_composite_with_branches.png"));
    }

    private static void SaveSnap(SKSurface surface, string path)
    {
        surface.Canvas.Flush();
        using var snap = surface.Snapshot();
        using var data = snap.Encode(SKEncodedImageFormat.Png, 100);
        using var fs = File.Create(path);
        data.SaveTo(fs);
    }

    private (SakuraBranchMetadata, SKPoint[], WaterfallFlowSpec[]) LoadLayoutMetadata()
    {
        using var stream = AssetLoader.Open(new Uri(Root + "mainmenu_layout.json"));
        using var doc = JsonDocument.Parse(stream);
        var root = doc.RootElement;

        var br = root.GetProperty("sakura_branches");
        var off = br.GetProperty("offset_px");
        var sz = br.GetProperty("size_px");
        var branchMeta = new SakuraBranchMetadata(
            off[0].GetSingle(), off[1].GetSingle(),
            sz[0].GetSingle(), sz[1].GetSingle());

        var pivots = new SKPoint[SakuraPetalSystem.SpriteCount];
        var petalsJson = root.GetProperty("environment").GetProperty("petals");
        for (var i = 0; i < Math.Min(pivots.Length, petalsJson.GetArrayLength()); i++)
        {
            var pv = petalsJson[i].GetProperty("pivot");
            pivots[i] = new SKPoint(pv[0].GetSingle(), pv[1].GetSingle());
        }

        var list = new List<WaterfallFlowSpec>();
        // Распределение зацикленных струйчатых текстур (0=soft_streaks, 1=foam, 2=fine_strands).
        var speeds = new Dictionary<string, (float speed, int loop)>
        {
            ["waterfall_1_upper_center"] = (0.38f, 0),
            ["waterfall_2_upper_right"] = (0.33f, 1),
            ["waterfall_3_lower_right"] = (0.44f, 2),
            ["waterfall_4_lower_center"] = (0.40f, 0),
            ["waterfall_5_lower_cascade"] = (0.47f, 1),
            ["waterfall_6_lower_left"] = (0.42f, 2),
        };

        var wfJson = root.GetProperty("waterfall_flow");
        foreach (var prop in wfJson.EnumerateObject())
        {
            var name = prop.Name;
            var v = prop.Value;
            var bbox = v.GetProperty("bbox");
            var curve = v.GetProperty("centerline_x_of_y");
            var top = v.GetProperty("top");
            var bottom = v.GetProperty("bottom");
            var mistY = v.GetProperty("mist_transition_y").GetSingle();
            var (speed, loopIdx) = speeds.TryGetValue(name, out var sp) ? sp : (0.34f, 0);
            var mask = Track(LoadCroppedMask($"Masks/{name}.png", createShader: true));

            list.Add(new WaterfallFlowSpec(
                name,
                new SKRect(bbox[0].GetSingle(), bbox[1].GetSingle(),
                           bbox[0].GetSingle() + bbox[2].GetSingle(),
                           bbox[1].GetSingle() + bbox[3].GetSingle()),
                curve[0].GetSingle(), curve[1].GetSingle(), curve[2].GetSingle(),
                top[1].GetSingle(), bottom[1].GetSingle(), mistY,
                speed, loopIdx, mask));
        }

        return (branchMeta, pivots, list.ToArray());
    }

    /// <summary>
    /// Возвращает внутренний прямоугольник для ClipRect внутри SaveLayer, отсекая 1 px на внутренних
    /// границах маски. Исключает появление 1 px вертикальных линий при дробном масштабировании окна.
    /// </summary>
    internal static SKRect InnerMaskRect(SKRect bounds)
    {
        var l = bounds.Left > 0f ? bounds.Left + 1f : bounds.Left;
        var t = bounds.Top > 0f ? bounds.Top + 1f : bounds.Top;
        var r = bounds.Right < CanvasWidth ? bounds.Right - 1f : bounds.Right;
        var b = bounds.Bottom < CanvasHeight ? bounds.Bottom - 1f : bounds.Bottom;
        return new SKRect(l, t, Math.Max(l, r), Math.Max(t, b));
    }

    private static CroppedMask LoadCroppedMask(string relativePath, bool createShader)
    {
        using var src = DecodeBitmap(relativePath);
        var w = src.Width;
        var h = src.Height;
        var px = src.Pixels;

        int minX = w, minY = h, maxX = -1, maxY = -1;
        for (var y = 0; y < h; y++)
        {
            var row = y * w;
            for (var x = 0; x < w; x++)
            {
                if (px[row + x].Red > 1)
                {
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
            }
        }

        if (maxX < minX || maxY < minY)
        {
            using var empty = new SKBitmap(new SKImageInfo(1, 1, SKColorType.Alpha8, SKAlphaType.Premul));
            empty.Erase(SKColors.Transparent);
            var eImg = SKImage.FromBitmap(empty);
            return CreateMask(eImg, SKRect.Empty, createShader);
        }

        // Добавляем прозрачный отступ 2 px на внутренних сторонах bbox, чтобы края
        // Alpha8-текстуры не оставляли полупрозрачный срез при дробном масштабировании.
        const int pad = 2;
        var padL = minX > 0 ? Math.Min(pad, minX) : 0;
        var padT = minY > 0 ? Math.Min(pad, minY) : 0;
        var padR = maxX < w - 1 ? Math.Min(pad, w - 1 - maxX) : 0;
        var padB = maxY < h - 1 ? Math.Min(pad, h - 1 - maxY) : 0;

        var cropX = minX - padL;
        var cropY = minY - padT;
        var cw = (maxX + padR) - cropX + 1;
        var ch = (maxY + padB) - cropY + 1;
        var alphaBytes = new byte[cw * ch];
        for (var y = 0; y < ch; y++)
        {
            var sy = cropY + y;
            var srcRow = sy * w + cropX;
            var dstRow = y * cw;
            var onInnerY = (padT > 0 && y < padT) || (padB > 0 && y >= ch - padB);
            if (onInnerY) continue;
            for (var x = 0; x < cw; x++)
            {
                var onInnerX = (padL > 0 && x < padL) || (padR > 0 && x >= cw - padR);
                if (!onInnerX)
                    alphaBytes[dstRow + x] = px[srcRow + x].Red;
            }
        }

        var alphaInfo = new SKImageInfo(cw, ch, SKColorType.Alpha8, SKAlphaType.Premul);
        using var data = SKData.CreateCopy(alphaBytes);
        var image = SKImage.FromPixels(alphaInfo, data, cw)
            ?? throw new InvalidOperationException($"Не удалось создать Alpha8-маску {relativePath}");
        var bounds = new SKRect(cropX, cropY, cropX + cw, cropY + ch);
        return CreateMask(image, bounds, createShader);
    }

    private static CroppedMask CreateMask(SKImage image, SKRect bounds, bool createShader)
    {
        try
        {
            var shader = createShader ? image.ToShader(SKShaderTileMode.Decal, SKShaderTileMode.Decal, LinearSampling) : null;
            return new CroppedMask(image, bounds, shader);
        }
        catch
        {
            image.Dispose();
            throw;
        }
    }

    private SKRuntimeEffect? CompileEffect(string sksl)
    {
        var effect = SKRuntimeEffect.CreateShader(sksl, out var errors);
        if (effect is null && !string.IsNullOrWhiteSpace(errors))
            System.Diagnostics.Debug.WriteLine($"SkSL compile error: {errors}");
        return effect is null ? null : Track(effect);
    }

    private static SKImage LoadImage(string relativePath)
    {
        using var stream = AssetLoader.Open(new Uri(Root + relativePath));
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        memory.Position = 0;
        using var data = SKData.Create(memory);
        return SKImage.FromEncodedData(data)
            ?? throw new InvalidOperationException($"Не удалось декодировать SKImage {relativePath}");
    }

    private static SKBitmap DecodeBitmap(string relativePath)
    {
        using var stream = AssetLoader.Open(new Uri(Root + relativePath));
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        memory.Position = 0;
        return SKBitmap.Decode(memory)
            ?? throw new InvalidOperationException($"Не удалось декодировать SKBitmap {relativePath}");
    }

    private T Track<T>(T resource) where T : IDisposable
    {
        _disposables.Add(resource);
        return resource;
    }

    public void Dispose()
    {
        for (var i = _disposables.Count - 1; i >= 0; i--)
            _disposables[i].Dispose();
        _disposables.Clear();
    }
}
