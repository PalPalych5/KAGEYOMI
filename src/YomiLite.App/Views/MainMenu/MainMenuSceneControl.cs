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

    // Подписчики только записывают замеры, без ожидания UI. Снятие подписки
    // дожидается последней записи, прежде чем диагностика начнет читать список.
    private readonly object _diagnosticsLock = new();
    private Action<double>? _frameRendered;
    internal Action<double>? FrameRendered
    {
        get { lock (_diagnosticsLock) return _frameRendered; }
        set { lock (_diagnosticsLock) _frameRendered = value; }
    }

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

    private readonly SKSamplingOptions _linearSampling = new(SKFilterMode.Linear, SKMipmapMode.None);
    private readonly SKSamplingOptions _mipmapSampling = new(SKFilterMode.Linear, SKMipmapMode.Linear);

    // Буферы параметров шейдеров используются только под _renderLock.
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
        VerifyAccess();
        // Жизненным циклом управляет UI. Готовый кадр не должен ждать предыдущего рендера.
        if (_disposed || _resources is not null) return;
        lock (_renderLock)
        {
            _petals ??= new SakuraPetalSystem(Config);
            _resources = new MainMenuSceneResources();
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

    private (string backend, long cacheUsedBytes, long cacheLimitBytes) _backendInfo;
    internal (string backend, long cacheUsedBytes, long cacheLimitBytes) LastRenderBackendInfo
    {
        get { lock (_diagnosticsLock) return _backendInfo; }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        EnsureInitialized();
        if (_disposed) return;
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
        DetachScene();
        base.OnDetachedFromVisualTree(e);
    }

    private void DetachScene()
    {
        _isAttached = false;
        StopAnimationLoop();
        if (_window is not null)
        {
            _window.PropertyChanged -= OnWindowPropertyChanged;
            _window = null;
        }
        _topLevel = null;
        ReleaseSceneResources();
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

        // Только UI обращается к часам и симуляции. Оба плана и все эффекты
        // отложенной операции используют один и тот же момент времени.
        var frame = new MainMenuFrame(Clock.TotalSeconds, Config, _petals!);
        context.Custom(new SceneDrawOperation(this, bounds, _resources, frame));
    }

    private void RenderSkia(SKCanvas canvas, Rect bounds, SKRect dstRect, double washiExtensionStrength,
        MainMenuSceneResources r, MainMenuFrame frame, (string, long, long) backend)
    {
        double elapsedMs;
        lock (_renderLock)
        {
            // Операция из предыдущего подключения может пережить detach и reattach.
            if (!ReferenceEquals(r, _resources)) return;

            var t0 = Stopwatch.GetTimestamp();
            var time = frame.Time;
            var config = frame.Config;

            canvas.Save();
            canvas.ClipRect(new SKRect((float)bounds.Left, (float)bounds.Top, (float)bounds.Right, (float)bounds.Bottom));

            var sx = dstRect.Width / MainMenuSceneResources.CanvasWidth;
            var sy = dstRect.Height / MainMenuSceneResources.CanvasHeight;
            canvas.Translate(dstRect.Left, dstRect.Top);
            canvas.Scale(sx, sy);

            // 1. Композитная база.
            canvas.DrawImage(r.CompositeBase, 0, 0);

            // 2. Живые облака (отдельная маска CloudsVisibilityMask: жёстко исключает крышу и не заходит на бумагу васи).
            if (config.EnableClouds)
                DrawClouds(canvas, r, time, config);

            // 3. Озеро.
            if (config.EnableLake)
                DrawLake(canvas, r, time, config);

            // 4. Водопады.
            if (config.EnableWaterfalls)
                DrawWaterfalls(canvas, r, time, config);

            // 5. Атмосферная дымка.
            if (config.EnableMist)
                DrawMist(canvas, r, time, config);

            // 6. Свет фонаря.
            if (config.EnableLantern)
                DrawLantern(canvas, r, time, config);

            // 7. Дальний план лепестков.
            if (config.EnableSakuraPetals)
                DrawPetals(canvas, r, frame.Petals, farPlane: true);

            // 8. Мягкое художественное расширение бумаги васи на узких окнах (< 16:9),
            //    использующее оригинальную фактуру фона без непрозрачных прямоугольных подложек.
            if (washiExtensionStrength > 0.001)
                DrawResponsiveWashiFeather(canvas, r, washiExtensionStrength);

            // 9. Ветви сакуры (единое мягкое покачивание, неподвижный ствол).
            DrawSakuraBranches(canvas, r, time, config);

            // 10. Ближний план лепестков.
            if (config.EnableSakuraPetals)
                DrawPetals(canvas, r, frame.Petals, farPlane: false);

            canvas.Restore();

            elapsedMs = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
        }

        lock (_diagnosticsLock)
        {
            _backendInfo = backend;
            _frameRendered?.Invoke(elapsedMs);
        }
    }

    private void DrawClouds(SKCanvas canvas, MainMenuSceneResources r, double time, MainMenuAnimationConfig config)
    {
        var mask = r.CloudsVisibilityMask;
        canvas.SaveLayer(mask.Bounds, r.Paint);
        canvas.ClipRect(MainMenuSceneResources.InnerMaskRect(mask.Bounds));

        const float span = 1480f;
        const float startX = 480f;
        for (var i = 0; i < CloudLayers.Length; i++)
        {
            var (idx, phaseX, y, w, h, speedMul, alpha) = CloudLayers[i];
            var img = r.Clouds[idx];
            var travel = (float)((time * config.CloudBaseSpeed * speedMul) % span);
            var offset = (phaseX + travel) % span;
            var x = startX + offset;

            var norm = offset / span;
            var edgeFade = Math.Clamp(Math.Min(norm * 5.0f, (1f - norm) * 4.5f), 0f, 1f);
            var pulse = 0.92f + 0.08f * (float)Math.Sin(time * 0.14 + i * 1.4);
            var a = (byte)Math.Clamp(alpha * config.CloudOpacityScale * edgeFade * pulse * 255f, 0f, 255f);
            if (a < 3) continue;

            r.Paint.Color = new SKColor(255, 255, 255, a);
            canvas.DrawImage(img, new SKRect(x - w * 0.35f, y, x + w * 0.65f, y + h), _linearSampling, r.Paint);
        }

        r.Paint.Color = SKColors.White;
        canvas.DrawImage(mask.Image, mask.Bounds, _linearSampling, r.MaskPaint);
        canvas.Restore();
    }

    private void DrawMist(SKCanvas canvas, MainMenuSceneResources r, double time, MainMenuAnimationConfig config)
    {
        var zoneMasks = r.MistZoneMasks;
        for (var z = 0; z < zoneMasks.Length; z++)
        {
            var mask = zoneMasks[z];
            if (mask.Bounds.IsEmpty) continue;
            canvas.SaveLayer(mask.Bounds, r.Paint);
            canvas.ClipRect(MainMenuSceneResources.InnerMaskRect(mask.Bounds));
            for (var i = 0; i < MistLayers.Length; i++)
            {
                var (idx, zone, x0, y, w, h, speedMul, alpha) = MistLayers[i];
                if (zone != z) continue;
                var img = r.Fogs[idx];
                var drift = (float)Math.Sin(time * 0.14 * (config.MistBaseSpeed / 3.0) * speedMul + i * 1.7) * 64f;
                var x = x0 + drift;
                var pulse = 0.68f + 0.32f * (float)Math.Sin(time * 0.22 + i * 2.1);
                var a = (byte)Math.Clamp(alpha * config.MistOpacityScale * pulse * 255f, 0f, 255f);
                if (a < 3) continue;

                r.Paint.Color = new SKColor(255, 255, 255, a);
                canvas.DrawImage(img, new SKRect(x, y, x + w, y + h), _linearSampling, r.Paint);
            }
            r.Paint.Color = SKColors.White;
            canvas.DrawImage(mask.Image, mask.Bounds, _linearSampling, r.MaskPaint);
            canvas.Restore();
        }
    }

    private void DrawWaterfalls(SKCanvas canvas, MainMenuSceneResources r, double time, MainMenuAnimationConfig config)
    {
        var effect = r.WaterfallEffect;
        if (effect is null || r.WaterfallChildren is null) return;

        for (var i = 0; i < r.Waterfalls.Length; i++)
        {
            var wf = r.Waterfalls[i];
            var children = r.WaterfallChildren[i];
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
                ["uSpeed"] = wf.Speed * (float)config.WaterfallSpeedScale,
                ["uOpacity"] = (float)Math.Clamp(config.WaterfallOpacity, 0.0, 1.0),
            };

            using var shader = effect.ToShader(uniforms, children);
            if (shader is null) continue;

            r.Paint.Shader = shader;
            r.Paint.Color = SKColors.White;
            canvas.DrawRect(wf.Mask.Bounds, r.Paint);
            r.Paint.Shader = null;
        }
    }

    private void DrawLake(SKCanvas canvas, MainMenuSceneResources r, double time, MainMenuAnimationConfig config)
    {
        if (r.LakeEffect is null || r.LakeChildren is null || r.LakeMask.Bounds.IsEmpty) return;

        _uMaskOrigin[0] = r.LakeMask.Bounds.Left; _uMaskOrigin[1] = r.LakeMask.Bounds.Top;
        _uMaskSize[0] = r.LakeMask.Bounds.Width; _uMaskSize[1] = r.LakeMask.Bounds.Height;
        using var uniforms = new SKRuntimeEffectUniforms(r.LakeEffect)
        {
            ["uMaskOrigin"] = _uMaskOrigin,
            ["uMaskSize"] = _uMaskSize,
            ["uTime"] = (float)time,
            ["uDistortion"] = (float)config.LakeDistortionPx,
        };
        using var shader = r.LakeEffect.ToShader(uniforms, r.LakeChildren);
        if (shader is null) return;

        r.Paint.Shader = shader;
        r.Paint.Color = SKColors.White;
        canvas.DrawRect(r.LakeMask.Bounds, r.Paint);
        r.Paint.Shader = null;
    }

    private void DrawLantern(SKCanvas canvas, MainMenuSceneResources r, double time, MainMenuAnimationConfig config)
    {
        // Двусторонняя непериодическая модуляция пламени (-1..+1):
        // тёплое приглушение при delta < 0 и тёплое усиление при delta > 0.
        var delta = 0.50 * Math.Sin(time * 1.13)
            + 0.31 * Math.Sin(time * 2.47 + 0.9)
            + 0.19 * Math.Sin(time * 4.31 + 2.1);

        if (delta < 0.0)
        {
            var strength = -delta;
            var dimGlow = (byte)Math.Clamp(strength * config.LanternDimAmplitude * 255.0, 0.0, 255.0);
            var dimArch = (byte)Math.Clamp(strength * config.LanternArchDimAmplitude * 255.0, 0.0, 255.0);
            if (dimGlow > 1 && !r.LanternGlowMask.Bounds.IsEmpty)
            {
                r.Paint.Color = new SKColor(42, 20, 6, dimGlow);
                canvas.DrawImage(r.LanternGlowMask.Image, r.LanternGlowMask.Bounds, _linearSampling, r.Paint);
            }
            if (dimArch > 1 && !r.LanternArchMask.Bounds.IsEmpty)
            {
                r.Paint.Color = new SKColor(38, 18, 8, dimArch);
                canvas.DrawImage(r.LanternArchMask.Image, r.LanternArchMask.Bounds, _linearSampling, r.Paint);
            }
            r.Paint.Color = SKColors.White;
        }
        else if (delta > 0.0)
        {
            var glowAlpha = (byte)Math.Clamp(delta * config.LanternGlowAmplitude * 255.0, 0.0, 255.0);
            var archAlpha = (byte)Math.Clamp(delta * config.LanternArchAmplitude * 255.0, 0.0, 255.0);
            if (glowAlpha > 1 && !r.LanternGlowMask.Bounds.IsEmpty)
            {
                r.AdditivePaint.Color = new SKColor(255, 212, 110, glowAlpha);
                canvas.DrawImage(r.LanternGlowMask.Image, r.LanternGlowMask.Bounds, _linearSampling, r.AdditivePaint);
            }
            if (archAlpha > 1 && !r.LanternArchMask.Bounds.IsEmpty)
            {
                r.AdditivePaint.Color = new SKColor(255, 185, 86, archAlpha);
                canvas.DrawImage(r.LanternArchMask.Image, r.LanternArchMask.Bounds, _linearSampling, r.AdditivePaint);
            }
        }
    }

    private void DrawSakuraBranches(SKCanvas canvas, MainMenuSceneResources r, double time, MainMenuAnimationConfig config)
    {
        var bm = r.BranchMeta;
        if (!config.EnableSakuraBranches || r.BranchEffect is null || r.BranchChildren is null)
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
            ["uAmplitude"] = (float)config.BranchSwayAmplitudePx,
        };
        using var shader = r.BranchEffect.ToShader(uniforms, r.BranchChildren);
        if (shader is null)
        {
            canvas.DrawImage(r.BranchesForeground, bm.OffsetX, bm.OffsetY);
            return;
        }

        r.Paint.Shader = shader;
        r.Paint.Color = SKColors.White;
        canvas.DrawRect(new SKRect(bm.OffsetX - 8, bm.OffsetY - 8, bm.OffsetX + bm.Width + 8, bm.OffsetY + bm.Height + 8), r.Paint);
        r.Paint.Shader = null;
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
        r.Paint.Shader = composed;
        r.Paint.Color = SKColors.White;
        canvas.DrawRect(new SKRect(0f, 0f, fadeEndX, MainMenuSceneResources.CanvasHeight), r.Paint);
        r.Paint.Shader = null;
    }

    private void DrawPetals(SKCanvas canvas, MainMenuSceneResources r, ReadOnlySpan<SakuraPetalSystem.Petal> petals, bool farPlane)
    {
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
            r.Paint.Color = new SKColor(255, 255, 255, (byte)Math.Clamp(alpha * 255f, 0f, 255f));
            // Мипмап-интерполяция исключает пикселизацию и мерцание мелких лепестков при движении.
            canvas.DrawImage(img, new SKRect(-w * pivot.X, -h * pivot.Y, w * (1f - pivot.X), h * (1f - pivot.Y)), _mipmapSampling, r.Paint);
            canvas.Restore();
        }
        r.Paint.Color = SKColors.White;
    }

    public void DisposeResources()
    {
        VerifyAccess();
        _disposed = true;
        DetachScene();
        FrameRendered = null;
        AnimationTicked = null;
    }

    private void ReleaseSceneResources()
    {
        lock (_renderLock)
        {
            _resources?.Dispose();
            _resources = null;
        }
    }

    private sealed class SceneDrawOperation(MainMenuSceneControl owner, Rect bounds,
        MainMenuSceneResources resources, MainMenuFrame frame) : ICustomDrawOperation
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
            (string, long, long) backend;
            if (gr is not null)
            {
                gr.GetResourceCacheUsage(out _, out var used);
                backend = (gr.Backend.ToString(), used, gr.GetResourceCacheLimit());
            }
            else
            {
                backend = ("Software (Skia CPU)", 0, 0);
            }

            var placement = MainMenuLayout.Compute(bounds.Size);
            var bg = placement.LandscapeRect;
            var dstRect = new SKRect((float)bg.Left, (float)bg.Top, (float)bg.Right, (float)bg.Bottom);
            owner.RenderSkia(lease.SkCanvas, bounds, dstRect, placement.WashiExtensionStrength, resources, frame, backend);
        }
    }
}

/// <summary>Снимок для отложенной отрисовки. Массив симуляции остаётся в UI-потоке.</summary>
internal readonly struct MainMenuFrame(double time, MainMenuAnimationConfig config, SakuraPetalSystem simulation)
{
    private readonly SakuraPetalSystem.Petal[] _petals = config.EnableSakuraPetals ? simulation.Petals.ToArray() : [];
    public double Time { get; } = time;
    public MainMenuAnimationConfig Config { get; } = config;
    public ReadOnlySpan<SakuraPetalSystem.Petal> Petals => _petals;
}
