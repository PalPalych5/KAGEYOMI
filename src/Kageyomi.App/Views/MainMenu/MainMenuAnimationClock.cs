using System;

namespace Kageyomi.App.Views.MainMenu;

/// <summary>
/// Единая система времени анимации главного меню с защитой от больших скачков кадра,
/// паузой/возобновлением и согласованной моделью мягкого ветра.
/// </summary>
public sealed class MainMenuAnimationClock
{
    public const double MaxDeltaSeconds = 0.05;

    public double TotalSeconds { get; private set; }
    public bool IsPaused { get; private set; }

    public void Pause() => IsPaused = true;

    public void Resume() => IsPaused = false;

    public void Reset() => TotalSeconds = 0.0;

    /// <summary>
    /// Продвигает часы на <paramref name="deltaSeconds"/> (ограничивая скачок сверху).
    /// Возвращает фактически применённое приращение времени.
    /// </summary>
    public double Advance(double deltaSeconds)
    {
        if (IsPaused || double.IsNaN(deltaSeconds) || deltaSeconds <= 0.0)
            return 0.0;

        var clamped = Math.Min(deltaSeconds, MaxDeltaSeconds);
        TotalSeconds += clamped;
        return clamped;
    }

    /// <summary>
    /// Мягкая непериодическая функция ветра для падающих лепестков сакуры.
    /// </summary>
    public static double EvaluateWind(double timeSeconds, MainMenuAnimationConfig config)
    {
        var gust = 0.62 * Math.Sin(timeSeconds * 0.27)
            + 0.26 * Math.Sin(timeSeconds * 0.53 + 1.1)
            + 0.12 * Math.Sin(timeSeconds * 0.13 + 2.4);
        return config.WindBaseSpeed + config.WindGustAmplitude * gust;
    }
}
