using System;
using System.Collections.Generic;
using Kageyomi.Core;

namespace Kageyomi.App.Models.Replay;

/// <summary>
/// Управляет временем покадрового повтора. Не рассчитывает бой и не управляет
/// рендером, таймером или интерфейсом. Вызывается из одного потока.
/// </summary>
public sealed class ReplayController
{
    private decimal _frameCredit;
    private decimal _speed = 1m;

    public ReplayController(MatchRecord record, int framesPerSecond)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(framesPerSecond);

        Frames = record.FrameSnapshots;
        FramesPerSecond = framesPerSecond;

        if (Frames.Count == 0)
            throw new ArgumentException("Повтор должен содержать начальный кадр.", nameof(record));

        if (Frames[0].FrameIndex != record.InitialState.FrameIndex)
            throw new ArgumentException("В повторе отсутствует начальный кадр матча.", nameof(record));

        for (int i = 1; i < Frames.Count; i++)
        {
            if ((long)Frames[i].FrameIndex != (long)Frames[i - 1].FrameIndex + 1)
                throw new ArgumentException("Кадры повтора должны идти непрерывно и без дубликатов.", nameof(record));
        }
    }

    /// <summary>Неизменяемые снимки из MatchRecord, включая начальный кадр.</summary>
    public IReadOnlyList<FrameSnapshot> Frames { get; }
    public int FramesPerSecond { get; }
    public int Position { get; private set; }
    public int FrameCount => Frames.Count;
    public FrameSnapshot CurrentFrame => Frames[Position];
    public bool IsPlaying { get; private set; }
    public bool IsAtEnd => Position == FrameCount - 1;
    public double Speed => (double)_speed;

    public void Play()
    {
        if (!IsAtEnd)
            IsPlaying = true;
    }

    public void Pause() => IsPlaying = false;

    /// <summary>Перематывает по индексу списка, а не по FrameSnapshot.FrameIndex, и ставит на паузу.</summary>
    public void Seek(int position)
    {
        if (position < 0 || position >= FrameCount)
            throw new ArgumentOutOfRangeException(nameof(position));

        Pause();
        Position = position;
        _frameCredit = 0;
    }

    /// <summary>Возвращает к первому кадру и оставляет повтор на паузе.</summary>
    public void Restart() => Seek(0);

    public void SetSpeed(double speed)
    {
        if (speed != 0.5 && speed != 1.0 && speed != 2.0)
            throw new ArgumentOutOfRangeException(nameof(speed));

        _speed = (decimal)speed;
    }

    /// <summary>
    /// Продвигает повтор на основании времени, прошедшего с предыдущего вызова.
    /// Возвращает ВСЕ новые кадры по порядку, включая промежуточные кадры при 2x.
    /// Вызывающая сторона должна обработать их последовательно для анимаций и событий.
    /// </summary>
    public IReadOnlyList<FrameSnapshot> Advance(TimeSpan elapsed)
    {
        if (elapsed < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(elapsed));

        if (!IsPlaying || elapsed == TimeSpan.Zero)
            return Array.Empty<FrameSnapshot>();

        _frameCredit += (decimal)elapsed.Ticks * FramesPerSecond * _speed
            / TimeSpan.TicksPerSecond;

        int steps = (int)Math.Min(decimal.Floor(_frameCredit), FrameCount - 1 - Position);

        if (steps == 0)
            return Array.Empty<FrameSnapshot>();

        var advanced = new FrameSnapshot[steps];
        for (int i = 0; i < steps; i++)
            advanced[i] = Frames[Position + i + 1];

        Position += steps;
        _frameCredit -= steps;

        if (IsAtEnd)
        {
            Pause();
            _frameCredit = 0;
        }

        return advanced;
    }
}
