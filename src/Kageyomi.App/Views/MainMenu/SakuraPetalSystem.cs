using System;

namespace Kageyomi.App.Views.MainMenu;

/// <summary>
/// Детерминированная процедурная система частиц медленно парящих лепестков сакуры.
/// Работает в координатной системе эталона (1672×941) с плавной инерцией ветра, без округления
/// координат и без выделений памяти на кадр.
/// </summary>
internal sealed class SakuraPetalSystem
{
    public const float CanvasWidth = 1672f;
    public const float CanvasHeight = 941f;
    public const int SpriteCount = 16;

    internal struct Petal
    {
        public float X;
        public float Y;
        public float Vx;
        public float Size;
        public float FallSpeed;
        public float Angle;
        public float AngularSpeed;
        public float SwayAmp;
        public float SwayFreq;
        public float Phase;
        public float WindFactor;
        public float Opacity;
        public float Depth; // 0 = дальний план, 1 = ближний план
        public int SpriteIndex;
    }

    private readonly Petal[] _petals;
    private readonly MainMenuAnimationConfig _config;
    private readonly Random _rng;

    public SakuraPetalSystem(MainMenuAnimationConfig config, int seed = 20261213)
    {
        _config = config;
        _rng = new Random(seed);
        _petals = new Petal[Math.Max(0, config.PetalCount)];
        PopulateInitial();
    }

    public ReadOnlySpan<Petal> Petals => _petals;

    public void PopulateInitial()
    {
        for (var i = 0; i < _petals.Length; i++)
            _petals[i] = CreatePetal(randomY: true);
    }

    public void Update(double dtSeconds, double totalTimeSeconds)
    {
        if (dtSeconds <= 0.0) return;

        var dt = (float)dtSeconds;
        var t = (float)totalTimeSeconds;
        var wind = (float)MainMenuAnimationClock.EvaluateWind(totalTimeSeconds, _config);
        // Плавная инерция скорости по X, исключающая резкие смены направления.
        var blend = Math.Clamp(dt * 1.4f, 0f, 1f);

        for (var i = 0; i < _petals.Length; i++)
        {
            ref var p = ref _petals[i];
            var sway = MathF.Sin(t * p.SwayFreq + p.Phase) * p.SwayAmp;
            var targetVx = wind * p.WindFactor + sway;
            p.Vx += (targetVx - p.Vx) * blend;

            p.X += p.Vx * dt;
            p.Y += p.FallSpeed * dt;
            p.Angle += (p.AngularSpeed + 0.08f * MathF.Cos(t * p.SwayFreq * 0.65f + p.Phase)) * dt;

            if (p.Y > CanvasHeight + p.Size * 2.5f || p.X > CanvasWidth + 90f || p.X < -90f)
                _petals[i] = CreatePetal(randomY: false);
        }
    }

    /// <summary>
    /// Возвращает итоговую непрозрачность с мягким fade-in/fade-out у границ холста.
    /// </summary>
    public static float ComputeEdgeOpacity(in Petal p)
    {
        const float topFade = 85f;
        const float bottomFade = 100f;
        var alpha = p.Opacity;

        if (p.Y < topFade)
            alpha *= Math.Clamp((p.Y + 35f) / (topFade + 35f), 0f, 1f);
        else if (p.Y > CanvasHeight - bottomFade)
            alpha *= Math.Clamp((CanvasHeight + 25f - p.Y) / (bottomFade + 25f), 0f, 1f);

        return alpha;
    }

    private Petal CreatePetal(bool randomY)
    {
        var depth = (float)_rng.NextDouble();
        // Смещаем распределение правее, чтобы не перегружать область навигации слева.
        var xBias = _rng.NextDouble() < 0.78
            ? 380.0 + _rng.NextDouble() * (CanvasWidth - 340.0)
            : 20.0 + _rng.NextDouble() * 400.0;
        var y = randomY
            ? -20.0 + _rng.NextDouble() * (CanvasHeight + 20.0)
            : -25.0 - _rng.NextDouble() * 140.0;

        var size = (float)(_config.PetalMinSizePx + (_config.PetalMaxSizePx - _config.PetalMinSizePx) * (0.28 + 0.72 * depth));
        var fallSpeed = (float)(_config.PetalMinFallSpeed + (_config.PetalMaxFallSpeed - _config.PetalMinFallSpeed) * (0.35 + 0.65 * depth));
        var baseOpacity = (float)(_config.PetalMaxOpacity * (0.58 + 0.42 * depth));
        var windFactor = (float)(0.45 + 0.65 * depth);

        return new Petal
        {
            X = (float)xBias,
            Y = (float)y,
            Vx = (float)_config.WindBaseSpeed * windFactor,
            Size = size,
            FallSpeed = fallSpeed,
            Angle = (float)(_rng.NextDouble() * Math.PI * 2.0),
            AngularSpeed = (float)((_rng.NextDouble() * 2.0 - 1.0) * 0.48),
            SwayAmp = (float)(5.5 + _rng.NextDouble() * 6.5),
            SwayFreq = (float)(0.35 + _rng.NextDouble() * 0.37),
            Phase = (float)(_rng.NextDouble() * Math.PI * 2.0),
            WindFactor = windFactor,
            Opacity = baseOpacity,
            Depth = depth,
            SpriteIndex = _rng.Next(SpriteCount),
        };
    }
}
