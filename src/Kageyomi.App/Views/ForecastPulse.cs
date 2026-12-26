using System;
using System.Diagnostics;
using Avalonia.Threading;

namespace Kageyomi.App.Views;

/// <summary>
/// Единый синхронный такт мягкого чередования фактических и прогнозируемых значений HUD.
/// Работает только на уровне представления и автоматически останавливается без подписчиков.
/// </summary>
internal static class ForecastPulse
{
    private const double CycleSeconds = 2.6;
    private static readonly DispatcherTimer Timer = new(DispatcherPriority.Render)
    {
        Interval = TimeSpan.FromMilliseconds(33) // ~30 fps — плавно и легковесно
    };
    private static long _startTimestamp;
    private static double _phase;

    /// <summary>Текущая фаза анимации: 0 = факт, 1 = прогноз (плавный переход).</summary>
    internal static double Phase => _phase;

    /// <summary>True, когда отображаемая фаза ближе к прогнозу (для нецветового признака).</summary>
    internal static bool IsShowingForecast => _phase >= 0.5;

    internal static event Action<double>? PhaseChanged;

    /// <summary>Детерминированная фиксация фазы для диагностических снимков/GIF.</summary>
    internal static double? FrozenPhaseOverride { get; set; }

    static ForecastPulse()
    {
        Timer.Tick += (_, _) => Tick();
    }

    internal static void Subscribe(Action<double> handler)
    {
        bool wasEmpty = PhaseChanged is null;
        PhaseChanged -= handler;
        PhaseChanged += handler;
        if (wasEmpty)
        {
            _startTimestamp = Stopwatch.GetTimestamp();
            _phase = FrozenPhaseOverride ?? 0.0;
            if (!FrozenPhaseOverride.HasValue)
                Timer.Start();
        }
    }

    internal static void Unsubscribe(Action<double> handler)
    {
        PhaseChanged -= handler;
        if (PhaseChanged is null)
        {
            Timer.Stop();
            _phase = 0.0;
        }
    }

    internal static void ForcePhaseForDiagnostics(double? phase)
    {
        FrozenPhaseOverride = phase;
        if (phase is double p)
        {
            Timer.Stop();
            _phase = Math.Clamp(p, 0.0, 1.0);
            PhaseChanged?.Invoke(_phase);
        }
        else if (PhaseChanged is not null)
        {
            _startTimestamp = Stopwatch.GetTimestamp();
            Timer.Start();
        }
    }

    private static void Tick()
    {
        if (FrozenPhaseOverride is double frozen)
        {
            if (Math.Abs(_phase - frozen) > 0.0001)
            {
                _phase = frozen;
                PhaseChanged?.Invoke(_phase);
            }
            return;
        }

        double elapsed = Stopwatch.GetElapsedTime(_startTimestamp).TotalSeconds;
        double u = (elapsed % CycleSeconds) / CycleSeconds;
        double next = ComputeSmoothPhase(u);
        if (Math.Abs(next - _phase) > 0.002)
        {
            _phase = next;
            PhaseChanged?.Invoke(_phase);
        }
    }

    /// <summary>
    /// Спокойный цикл: пауза на факте (0.0–0.38) → плавно к прогнозу (0.38–0.52)
    /// → пауза на прогнозе (0.52–0.86) → плавно обратно к факту (0.86–1.00).
    /// </summary>
    internal static double ComputeSmoothPhase(double u)
    {
        u = Math.Clamp(u, 0.0, 1.0);
        if (u < 0.38) return 0.0;
        if (u < 0.52) return SmoothStep((u - 0.38) / 0.14);
        if (u < 0.86) return 1.0;
        return 1.0 - SmoothStep((u - 0.86) / 0.14);
    }

    private static double SmoothStep(double t)
    {
        t = Math.Clamp(t, 0.0, 1.0);
        return t * t * (3.0 - 2.0 * t);
    }
}
