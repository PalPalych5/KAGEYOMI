using System;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;

namespace YomiLite.App.Views.MainMenu;

/// <summary>
/// Единый Skia-контрол живого природного окружения главного меню YOMI-Lite.
/// Все слои и маски рисуются в единой координатной системе 1672×941, синхронно трансформируемой
/// под <see cref="MainMenuLayout.Compute(Size).LandscapeRect"/>.
/// </summary>
public sealed class MainMenuSceneControl : Control
{
    public MainMenuAnimationConfig Config { get; set; } = MainMenuAnimationConfig.Default;
    public MainMenuAnimationClock Clock { get; } = new();

    internal Action<double>? FrameRendered;
    internal Action<double>? AnimationTicked;

    /// <summary>
    /// Количество активных запланированных циклов анимации (строго 0 или 1).
    /// </summary>
    internal int ActiveAnimationLoopCount => _frameScheduled ? 1 : 0;

    /// <summary>
    /// Среднее отклонение частиц лепестков — используется диагностикой для проверки реального движения.
    /// </summary>
    internal double PetalsPositionSignature => _petals is null ? 0.0 : ComputePetalsSignature();

    private readonly object _renderLock = new();
    private bool _disposed;
    private MainMenuSceneResources? _resources;
    private SakuraPetalSystem? _petals;
    private TopLevel? _topLevel;
    private Window? _window;
    private bool _frameScheduled;
    private long _loopGeneration;
    private bool _isAttached;
    private bool _isWindowMinimized;
    private bool _deterministicMode;
    private long _lastTimestamp;

    // Многоразовые Skia-кисти и опции с мипмапами (без пикселизации при уменьшении).
    private readonly SKPaint _paint = new() { IsAntialias = true };
    private readonly SKPaint _additivePaint = new() { IsAntialias = true, BlendMode = SKBlendMode.Screen };
    private readonly SKPaint _maskPaint = new() { IsAntialias = true, BlendMode = SKBlendMode.DstIn };
    private readonly SKSamplingOptions _linearSampling = new(SKFilterMode.Linear, SKMipmapMode.None);
    private readonly SKSamplingOptions _mipmapSampling = new(SKFilterMode.Linear, SKMipmapMode.Linear);

    // Кешированные SKRuntimeEffectChildren и буферы uniforms (без выделений памяти на кадр).
    private SKRuntimeEffectChildren? _lakeChildren;
    private SKRuntimeEffectChildren? _branchChildren;
    private SKRuntimeEffectChildren?[]? _wfChildren;
    private readonly float[] _uMaskOrigin = new float[2];
    private readonly float[] _uMaskSize = new float[2];
    private readonly float[] _uTexSize = new float[2];
    private readonly float[] _uBounds = new float[4];
    private readonly float[] _uCurve = new float[3];
    private readonly float[] _uYRange = new float[2];
    private readonly float[] _uOffset = new float[2];
    private readonly float[] _uSize = new float[2];

    // Непрерывная система из 12 облачных инстансов (на базе 6 утверждённых спрайтов),
    // равномерно распределённых по циклу 1480 px — без пустых пауз даже на 10 минутах.
    private static readonly (int idx, float phaseX, float y, float w, float h, float speedMul, float alpha)[] CloudLayers =
    [
        (0,   80f,  16f, 640f, 152f, 0.55f, 0.92f),
        (1,  280f,  72f, 680f, 185f, 0.82f, 0.96f),
        (2,  460f, 162f, 540f,  84f, 1.15f, 0.88f),
        (3,  620f, 128f, 440f, 120f, 0.72f, 0.84f),
        (4,  800f, 224f, 540f,  92f, 1.25f, 0.74f),
        (5,  960f,  46f, 520f, 108f, 0.64f, 0.68f),
        (0, 1140f,  34f, 560f, 134f, 0.60f, 0.82f),
        (1, 1300f,  96f, 600f, 160f, 0.88f, 0.86f),
        (2,  180f, 192f, 480f,  76f, 1.05f, 0.78f),
        (3,  720f,  58f, 400f, 106f, 0.76f, 0.76f),
        (4, 1060f, 180f, 500f,  86f, 1.18f, 0.72f),
        (5,  520f,  26f, 480f,  98f, 0.68f, 0.70f),
    ];

    // Параметры 6 слоёв атмосферной дымки (индекс текстуры, зона маски: 0=far,1=mid,2=base, x0, y, w, h, speedMul, alpha).
    private static readonly (int idx, int zone, float x0, float y, float w, float h, float speedMul, float alpha)[] MistLayers =
    [
        (0, 0, 480f, 355f, 660f, 118f, 0.55f, 0.42f),
        (1, 0, 740f, 392f, 620f, 126f, 0.42f, 0.36f),
        (2, 1, 520f, 468f, 700f, 132f, 0.68f, 0.38f),
        (3, 1, 690f, 515f, 590f, 120f, 0.50f, 0.34f),
        (4, 2, 760f, 592f, 560f, 116f, 0.82f, 0.44f),
        (5, 2, 540f, 645f, 680f,  98f, 0.60f, 0.30f),
    ];

    public MainMenuSceneControl()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
    }

    internal void EnsureInitialized()
    {
        lock (_renderLock)
        {
            if (_disposed || _resources is not null) return;
            _resources = new MainMenuSceneResources();
            _petals = new SakuraPetalSystem(Config);

            if (_resources.LakeEffect is not null)
            {
                _lakeChildren = new SKRuntimeEffectChildren(_resources.LakeEffect)
                {
                    ["uBase"] = _resources.BaseShader,
                    ["uMask"] = _resources.LakeMask.Shader,
                };
            }

            if (_resources.BranchEffect is not null)
            {
                _branchChildren = new SKRuntimeEffectChildren(_resources.BranchEffect)
                {
                    ["uBranches"] = _resources.BranchShader,
                    ["uDeformMask"] = _resources.BranchDeformMask.Shader,
                };
            }

            if (_resources.WaterfallEffect is not null)
            {
                _wfChildren = new SKRuntimeEffectChildren?[_resources.Waterfalls.Length];
                for (var i = 0; i < _resources.Waterfalls.Length; i++)
                {
                    var wf = _resources.Waterfalls[i];
                    _wfChildren[i] = new SKRuntimeEffectChildren(_resources.WaterfallEffect)
                    {
                        ["uFlowTex"] = _resources.WaterfallLoopShaders[wf.LoopIndex],
                        ["uMask"] = wf.Mask.Shader,
                    };
                }
            }
        }
    }

    internal void StepDeterministic(double dtSeconds)
    {
        EnsureInitialized();
        _deterministicMode = true;
        StopAnimationLoop();
        Clock.Resume();
        var applied = Clock.Advance(dtSeconds);
        if (Config.EnableSakuraPetals && applied > 0)
            _petals?.Update(applied, Clock.TotalSeconds);
        InvalidateVisual();
    }

    internal void ReleaseDeterministicMode()
    {
        _deterministicMode = false;
        _lastTimestamp = 0;
        SyncAnimationLoop();
    }

    internal (string backend, long cacheUsedBytes, long cacheLimitBytes) LastRenderBackendInfo { get; private set; }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        EnsureInitialized();
        _isAttached = true;
        _topLevel = TopLevel.GetTopLevel(this);
        _window = _topLevel as Window;
        if (_window is not null)
        {
            _isWindowMinimized = _window.WindowState == WindowState.Minimized;
            _window.PropertyChanged += OnWindowPropertyChanged;
        }
        SyncAnimationLoop();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _isAttached = false;
        StopAnimationLoop();
        if (_window is not null)
        {
            _window.PropertyChanged -= OnWindowPropertyChanged;
            _window = null;
        }
        _topLevel = null;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property != Window.WindowStateProperty || _window is null) return;
        _isWindowMinimized = _window.WindowState == WindowState.Minimized;
        SyncAnimationLoop();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty)
            SyncAnimationLoop();
    }

    private bool ShouldAnimate =>
        _isAttached
        && !_disposed
        && !_deterministicMode
        && Config.AnimationsEnabled
        && IsEffectivelyVisible
        && !_isWindowMinimized
        && _topLevel is not null;

    /// <summary>
    /// Идемпотентная синхронизация цикла анимации: гарантирует не более одного активного
    /// callback RequestAnimationFrame, безопасное возобновление после скрытия/боя и отсутствие
    /// скачка времени после долгой паузы.
    /// </summary>
    internal void SyncAnimationLoop()
    {
        if (!ShouldAnimate)
        {
            StopAnimationLoop();
            return;
        }

        if (_frameScheduled)
            return;

        var generation = ++_loopGeneration;
        _frameScheduled = true;
        _topLevel!.RequestAnimationFrame(_ => OnAnimationFrame(generation));
    }

    private void StopAnimationLoop()
    {
        _loopGeneration++;
        _frameScheduled = false;
        _lastTimestamp = 0;
    }

    private void OnAnimationFrame(long generation)
    {
        // Игнорируем устаревшие callback от прошлых поколений цикла.
        if (generation != _loopGeneration)
            return;

        _frameScheduled = false;
        if (!ShouldAnimate)
        {
            _lastTimestamp = 0;
            return;
        }

        var now = Stopwatch.GetTimestamp();
        var dt = _lastTimestamp == 0 ? 1.0 / 60.0 : (now - _lastTimestamp) / (double)Stopwatch.Frequency;
        _lastTimestamp = now;

        var applied = Clock.Advance(dt);
        if (Config.EnableSakuraPetals && applied > 0)
            _petals?.Update(applied, Clock.TotalSeconds);

        AnimationTicked?.Invoke(dt * 1000.0);
        InvalidateVisual();
        SyncAnimationLoop();
    }

    private double ComputePetalsSignature()
    {
        var sum = 0.0;
        var petals = _petals!.Petals;
        for (var i = 0; i < petals.Length; i++)
            sum += petals[i].X + petals[i].Y * 1.3;
        return sum;
    }

    public override void Render(DrawingContext context)
    {
        EnsureInitialized();
        // Страховка на случай изменения видимости любого предка без прямого события на самом контроле.
        if (ShouldAnimate && !_frameScheduled)
            SyncAnimationLoop();

        var bounds = new Rect(Bounds.Size);
        if (bounds.Width <= 0 || bounds.Height <= 0 || _resources is null) return;

        context.Custom(new SceneDrawOperation(this, bounds));
    }

    private void RenderSkia(SKCanvas canvas, Rect bounds, SKRect dstRect, double washiExtensionStrength)
    {
        lock (_renderLock)
        {
            if (_disposed) return;
            var r = _resources;
            if (r is null) return;

            var t0 = Stopwatch.GetTimestamp();
            var time = Clock.TotalSeconds;

            canvas.Save();
            canvas.ClipRect(new SKRect((float)bounds.Left, (float)bounds.Top, (float)bounds.Right, (float)bounds.Bottom));

            var sx = dstRect.Width / MainMenuSceneResources.CanvasWidth;
            var sy = dstRect.Height / MainMenuSceneResources.CanvasHeight;
            canvas.Translate(dstRect.Left, dstRect.Top);
            canvas.Scale(sx, sy);

            // 1. Композитная база.
            canvas.DrawImage(r.CompositeBase, 0, 0);

            // 2. Живые облака (отдельная маска CloudsVisibilityMask: жёстко исключает крышу и не заходит на бумагу васи).
            if (Config.EnableClouds)
                DrawClouds(canvas, r, time);

            // 3. Озеро.
            if (Config.EnableLake)
                DrawLake(canvas, r, time);

            // 4. Водопады.
            if (Config.EnableWaterfalls)
                DrawWaterfalls(canvas, r, time);

            // 5. Атмосферная дымка.
            if (Config.EnableMist)
                DrawMist(canvas, r, time);

            // 6. Свет фонаря.
            if (Config.EnableLantern)
                DrawLantern(canvas, r, time);

            // 7. Дальний план лепестков.
            if (Config.EnableSakuraPetals && _petals is not null)
                DrawPetals(canvas, r, farPlane: true);

            // 8. Мягкое художественное расширение бумаги васи на узких окнах (< 16:9),
            //    использующее оригинальную фактуру фона без непрозрачных прямоугольных подложек.
            if (washiExtensionStrength > 0.001)
                DrawResponsiveWashiFeather(canvas, r, washiExtensionStrength);

            // 9. Ветви сакуры (единое мягкое покачивание, неподвижный ствол).
            DrawSakuraBranches(canvas, r, time);

            // 10. Ближний план лепестков.
            if (Config.EnableSakuraPetals && _petals is not null)
                DrawPetals(canvas, r, farPlane: false);

            canvas.Restore();

            var elapsedMs = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
            FrameRendered?.Invoke(elapsedMs);
        }
    }

    private void DrawClouds(SKCanvas canvas, MainMenuSceneResources r, double time)
    {
        var mask = r.CloudsVisibilityMask;
        canvas.SaveLayer(mask.Bounds, _paint);
        canvas.ClipRect(MainMenuSceneResources.InnerMaskRect(mask.Bounds));

        const float span = 1480f;
        const float startX = 480f;
        for (var i = 0; i < CloudLayers.Length; i++)
        {
            var (idx, phaseX, y, w, h, speedMul, alpha) = CloudLayers[i];
            var img = r.Clouds[idx];
            var travel = (float)((time * Config.CloudBaseSpeed * speedMul) % span);
            var offset = (phaseX + travel) % span;
            var x = startX + offset;

            var norm = offset / span;
            var edgeFade = Math.Clamp(Math.Min(norm * 5.0f, (1f - norm) * 4.5f), 0f, 1f);
            var pulse = 0.92f + 0.08f * (float)Math.Sin(time * 0.14 + i * 1.4);
            var a = (byte)Math.Clamp(alpha * Config.CloudOpacityScale * edgeFade * pulse * 255f, 0f, 255f);
            if (a < 3) continue;

            _paint.Color = new SKColor(255, 255, 255, a);
            canvas.DrawImage(img, new SKRect(x - w * 0.35f, y, x + w * 0.65f, y + h), _linearSampling, _paint);
        }

        _paint.Color = SKColors.White;
        canvas.DrawImage(mask.Image, mask.Bounds, _linearSampling, _maskPaint);
        canvas.Restore();
    }

    private void DrawMist(SKCanvas canvas, MainMenuSceneResources r, double time)
    {
        var zoneMasks = r.MistZoneMasks;
        for (var z = 0; z < zoneMasks.Length; z++)
        {
            var mask = zoneMasks[z];
            if (mask.Bounds.IsEmpty) continue;
            canvas.SaveLayer(mask.Bounds, _paint);
            canvas.ClipRect(MainMenuSceneResources.InnerMaskRect(mask.Bounds));
            for (var i = 0; i < MistLayers.Length; i++)
            {
                var (idx, zone, x0, y, w, h, speedMul, alpha) = MistLayers[i];
                if (zone != z) continue;
                var img = r.Fogs[idx];
                var drift = (float)Math.Sin(time * 0.14 * (Config.MistBaseSpeed / 3.0) * speedMul + i * 1.7) * 64f;
                var x = x0 + drift;
                var pulse = 0.68f + 0.32f * (float)Math.Sin(time * 0.22 + i * 2.1);
                var a = (byte)Math.Clamp(alpha * Config.MistOpacityScale * pulse * 255f, 0f, 255f);
                if (a < 3) continue;

                _paint.Color = new SKColor(255, 255, 255, a);
                canvas.DrawImage(img, new SKRect(x, y, x + w, y + h), _linearSampling, _paint);
            }
            _paint.Color = SKColors.White;
            canvas.DrawImage(mask.Image, mask.Bounds, _linearSampling, _maskPaint);
            canvas.Restore();
        }
    }

    private void DrawWaterfalls(SKCanvas canvas, MainMenuSceneResources r, double time)
    {
        var effect = r.WaterfallEffect;
        if (effect is null || _wfChildren is null) return;

        for (var i = 0; i < r.Waterfalls.Length; i++)
        {
            var wf = r.Waterfalls[i];
            var children = _wfChildren[i];
            if (children is null) continue;
            var tex = r.WaterfallLoops[wf.LoopIndex];

            var topY = Math.Min(wf.TopY, wf.Mask.Bounds.Top);
            var bottomY = Math.Max(wf.BottomY, wf.Mask.Bounds.Bottom);
            var mistY = Math.Max(wf.MistTransitionY, topY + (bottomY - topY) * 0.72f);

            _uMaskOrigin[0] = wf.Mask.Bounds.Left; _uMaskOrigin[1] = wf.Mask.Bounds.Top;
            _uMaskSize[0] = wf.Mask.Bounds.Width; _uMaskSize[1] = wf.Mask.Bounds.Height;
            _uTexSize[0] = tex.Width; _uTexSize[1] = tex.Height;
            _uBounds[0] = wf.Bounds.Left; _uBounds[1] = wf.Bounds.Top; _uBounds[2] = wf.Bounds.Width; _uBounds[3] = wf.Bounds.Height;
            _uCurve[0] = wf.C2; _uCurve[1] = wf.C1; _uCurve[2] = wf.C0;
            _uYRange[0] = topY; _uYRange[1] = bottomY;

            using var uniforms = new SKRuntimeEffectUniforms(effect)
            {
                ["uMaskOrigin"] = _uMaskOrigin,
                ["uMaskSize"] = _uMaskSize,
                ["uTexSize"] = _uTexSize,
                ["uBounds"] = _uBounds,
                ["uCurve"] = _uCurve,
                ["uYRange"] = _uYRange,
                ["uMistY"] = mistY,
                ["uTime"] = (float)time,
                ["uSpeed"] = wf.Speed * (float)Config.WaterfallSpeedScale,
                ["uOpacity"] = (float)Math.Clamp(Config.WaterfallOpacity, 0.0, 1.0),
            };

            using var shader = effect.ToShader(uniforms, children);
            if (shader is null) continue;

            _paint.Shader = shader;
            _paint.Color = SKColors.White;
            canvas.DrawRect(wf.Mask.Bounds, _paint);
            _paint.Shader = null;
        }
    }

    private void DrawLake(SKCanvas canvas, MainMenuSceneResources r, double time)
    {
        if (r.LakeEffect is null || _lakeChildren is null || r.LakeMask.Bounds.IsEmpty) return;

        _uMaskOrigin[0] = r.LakeMask.Bounds.Left; _uMaskOrigin[1] = r.LakeMask.Bounds.Top;
        _uMaskSize[0] = r.LakeMask.Bounds.Width; _uMaskSize[1] = r.LakeMask.Bounds.Height;
        using var uniforms = new SKRuntimeEffectUniforms(r.LakeEffect)
        {
            ["uMaskOrigin"] = _uMaskOrigin,
            ["uMaskSize"] = _uMaskSize,
            ["uTime"] = (float)time,
            ["uDistortion"] = (float)Config.LakeDistortionPx,
        };
        using var shader = r.LakeEffect.ToShader(uniforms, _lakeChildren);
        if (shader is null) return;

        _paint.Shader = shader;
        _paint.Color = SKColors.White;
        canvas.DrawRect(r.LakeMask.Bounds, _paint);
        _paint.Shader = null;
    }

    private void DrawLantern(SKCanvas canvas, MainMenuSceneResources r, double time)
    {
        // Двусторонняя непериодическая модуляция пламени (-1..+1):
        // тёплое приглушение при delta < 0 и тёплое усиление при delta > 0.
        var delta = 0.50 * Math.Sin(time * 1.13)
            + 0.31 * Math.Sin(time * 2.47 + 0.9)
            + 0.19 * Math.Sin(time * 4.31 + 2.1);

        if (delta < 0.0)
        {
            var strength = -delta;
            var dimGlow = (byte)Math.Clamp(strength * Config.LanternDimAmplitude * 255.0, 0.0, 255.0);
            var dimArch = (byte)Math.Clamp(strength * Config.LanternArchDimAmplitude * 255.0, 0.0, 255.0);
            if (dimGlow > 1 && !r.LanternGlowMask.Bounds.IsEmpty)
            {
                _paint.Color = new SKColor(42, 20, 6, dimGlow);
                canvas.DrawImage(r.LanternGlowMask.Image, r.LanternGlowMask.Bounds, _linearSampling, _paint);
            }
            if (dimArch > 1 && !r.LanternArchMask.Bounds.IsEmpty)
            {
                _paint.Color = new SKColor(38, 18, 8, dimArch);
                canvas.DrawImage(r.LanternArchMask.Image, r.LanternArchMask.Bounds, _linearSampling, _paint);
            }
            _paint.Color = SKColors.White;
        }
        else if (delta > 0.0)
        {
            var glowAlpha = (byte)Math.Clamp(delta * Config.LanternGlowAmplitude * 255.0, 0.0, 255.0);
            var archAlpha = (byte)Math.Clamp(delta * Config.LanternArchAmplitude * 255.0, 0.0, 255.0);
            if (glowAlpha > 1 && !r.LanternGlowMask.Bounds.IsEmpty)
            {
                _additivePaint.Color = new SKColor(255, 212, 110, glowAlpha);
                canvas.DrawImage(r.LanternGlowMask.Image, r.LanternGlowMask.Bounds, _linearSampling, _additivePaint);
            }
            if (archAlpha > 1 && !r.LanternArchMask.Bounds.IsEmpty)
            {
                _additivePaint.Color = new SKColor(255, 185, 86, archAlpha);
                canvas.DrawImage(r.LanternArchMask.Image, r.LanternArchMask.Bounds, _linearSampling, _additivePaint);
            }
        }
    }

    private void DrawSakuraBranches(SKCanvas canvas, MainMenuSceneResources r, double time)
    {
        var bm = r.BranchMeta;
        if (!Config.EnableSakuraBranches || r.BranchEffect is null || _branchChildren is null)
        {
            canvas.DrawImage(r.BranchesForeground, bm.OffsetX, bm.OffsetY);
            return;
        }

        var sway = (float)MainMenuAnimationClock.EvaluateBranchSway(time);
        _uMaskOrigin[0] = r.BranchDeformMask.Bounds.Left; _uMaskOrigin[1] = r.BranchDeformMask.Bounds.Top;
        _uMaskSize[0] = r.BranchDeformMask.Bounds.Width; _uMaskSize[1] = r.BranchDeformMask.Bounds.Height;
        _uOffset[0] = bm.OffsetX; _uOffset[1] = bm.OffsetY;
        _uSize[0] = bm.Width; _uSize[1] = bm.Height;
        using var uniforms = new SKRuntimeEffectUniforms(r.BranchEffect)
        {
            ["uMaskOrigin"] = _uMaskOrigin,
            ["uMaskSize"] = _uMaskSize,
            ["uOffset"] = _uOffset,
            ["uSize"] = _uSize,
            ["uSway"] = sway,
            ["uAmplitude"] = (float)Config.BranchSwayAmplitudePx,
        };
        using var shader = r.BranchEffect.ToShader(uniforms, _branchChildren);
        if (shader is null)
        {
            canvas.DrawImage(r.BranchesForeground, bm.OffsetX, bm.OffsetY);
            return;
        }

        _paint.Shader = shader;
        _paint.Color = SKColors.White;
        canvas.DrawRect(new SKRect(bm.OffsetX - 8, bm.OffsetY - 8, bm.OffsetX + bm.Width + 8, bm.OffsetY + bm.Height + 8), _paint);
        _paint.Shader = null;
    }

    private void DrawResponsiveWashiFeather(SKCanvas canvas, MainMenuSceneResources r, double strength)
    {
        // Берём чистую левую часть фактуры бумаги васи из r.CompositeBase и мягко растягиваем
        // её вправо только для плавного перехода на узких окнах, исключая наплыв гор под подписи.
        var alpha = (byte)Math.Clamp(strength * 0.92 * 255.0, 0.0, 255.0);
        if (alpha < 4) return;

        var fadeStartX = 480f + (float)strength * 120f;
        var fadeEndX = 820f + (float)strength * 140f;
        using var paperShader = r.CompositeBase.ToShader(
            SKShaderTileMode.Clamp,
            SKShaderTileMode.Clamp,
            _linearSampling,
            SKMatrix.CreateScale(2.4f, 1.0f));
        using var grad = SKShader.CreateLinearGradient(
            new SKPoint(fadeStartX, 0f),
            new SKPoint(fadeEndX, 0f),
            [new SKColor(255, 255, 255, alpha), new SKColor(255, 255, 255, 0)],
            null,
            SKShaderTileMode.Clamp);
        using var composed = SKShader.CreateCompose(paperShader, grad, SKBlendMode.DstIn);
        _paint.Shader = composed;
        _paint.Color = SKColors.White;
        canvas.DrawRect(new SKRect(0f, 0f, fadeEndX, MainMenuSceneResources.CanvasHeight), _paint);
        _paint.Shader = null;
    }

    private void DrawPetals(SKCanvas canvas, MainMenuSceneResources r, bool farPlane)
    {
        var petals = _petals!.Petals;
        for (var i = 0; i < petals.Length; i++)
        {
            ref readonly var p = ref petals[i];
            var isFar = p.Depth < 0.5f;
            if (isFar != farPlane) continue;

            var alpha = SakuraPetalSystem.ComputeEdgeOpacity(p);
            if (alpha <= 0.02f) continue;

            var img = r.Petals[p.SpriteIndex];
            var pivot = r.PetalPivots[p.SpriteIndex];
            var scale = p.Size / Math.Max(img.Width, img.Height);
            var w = img.Width * scale;
            var h = img.Height * scale;

            canvas.Save();
            canvas.Translate(p.X, p.Y);
            canvas.RotateRadians(p.Angle);
            _paint.Color = new SKColor(255, 255, 255, (byte)Math.Clamp(alpha * 255f, 0f, 255f));
            // Мипмап-интерполяция исключает пикселизацию и мерцание мелких лепестков при движении.
            canvas.DrawImage(img, new SKRect(-w * pivot.X, -h * pivot.Y, w * (1f - pivot.X), h * (1f - pivot.Y)), _mipmapSampling, _paint);
            canvas.Restore();
        }
        _paint.Color = SKColors.White;
    }

    public void DisposeResources()
    {
        StopAnimationLoop();
        lock (_renderLock)
        {
            if (_disposed) return;
            _disposed = true;
            _lakeChildren?.Dispose();
            _lakeChildren = null;
            _branchChildren?.Dispose();
            _branchChildren = null;
            if (_wfChildren is not null)
            {
                foreach (var c in _wfChildren) c?.Dispose();
                _wfChildren = null;
            }
            _resources?.Dispose();
            _resources = null;
            _paint.Dispose();
            _additivePaint.Dispose();
            _maskPaint.Dispose();
        }
    }

    private sealed class SceneDrawOperation(MainMenuSceneControl owner, Rect bounds) : ICustomDrawOperation
    {
        public Rect Bounds => bounds;

        public void Dispose() { }

        public bool Equals(ICustomDrawOperation? other) => false;

        public bool HitTest(Point p) => false;

        public void Render(ImmediateDrawingContext context)
        {
            var leaseFeature = context.TryGetFeature(typeof(ISkiaSharpApiLeaseFeature)) as ISkiaSharpApiLeaseFeature;
            if (leaseFeature is null) return;

            using var lease = leaseFeature.Lease();
            var gr = lease.GrContext;
            if (gr is not null)
            {
                gr.GetResourceCacheUsage(out _, out var used);
                owner.LastRenderBackendInfo = (gr.Backend.ToString(), used, gr.GetResourceCacheLimit());
            }
            else
            {
                owner.LastRenderBackendInfo = ("Software (Skia CPU)", 0, 0);
            }

            var placement = MainMenuLayout.Compute(bounds.Size);
            var bg = placement.LandscapeRect;
            var dstRect = new SKRect((float)bg.Left, (float)bg.Top, (float)bg.Right, (float)bg.Bottom);
            owner.RenderSkia(lease.SkCanvas, bounds, dstRect, placement.WashiExtensionStrength);
        }
    }
}
