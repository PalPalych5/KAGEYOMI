
namespace Kageyomi.Rendering.Animation;

/// <summary>
/// Ключевая угловая поза.
/// Time — нормализованное время от 0 до 1.
/// </summary>
internal readonly record struct PoseKeyframe(
    double Time,
    JointAngles Angles
);

/// <summary>
/// Последовательность ключевых угловых поз.
/// Не зависит от частоты отрисовки.
/// </summary>
internal sealed class PoseClip
{
    private readonly PoseKeyframe[] _keyframes;

    public PoseClip(params PoseKeyframe[] keyframes)
    {
        ArgumentNullException.ThrowIfNull(keyframes);

        if (keyframes.Length < 2)
        {
            throw new ArgumentException(
                "At least two keyframes are required.",
                nameof(keyframes));
        }

        if (keyframes[0].Time != 0.0 ||
            keyframes[^1].Time != 1.0)
        {
            throw new ArgumentException(
                "Clip must start at 0 and end at 1.",
                nameof(keyframes));
        }

        for (int i = 1; i < keyframes.Length; i++)
        {
            if (!double.IsFinite(keyframes[i].Time) ||
                keyframes[i].Time <= keyframes[i - 1].Time)
            {
                throw new ArgumentException(
                    "Keyframe times must be increasing.",
                    nameof(keyframes));
            }
        }

        // Защитное копирование при создании клипа.
        _keyframes = (PoseKeyframe[])keyframes.Clone();
    }

    public JointAngles Sample(double time)
    {
        if (!double.IsFinite(time) || time <= 0.0)
            return _keyframes[0].Angles;

        if (time >= 1.0)
            return _keyframes[^1].Angles;

        for (int i = 1; i < _keyframes.Length; i++)
        {
            if (time > _keyframes[i].Time)
                continue;

            PoseKeyframe from = _keyframes[i - 1];
            PoseKeyframe to = _keyframes[i];

            double progress =
                (time - from.Time) /
                (to.Time - from.Time);

            JointAngles fromAngles = from.Angles;
            JointAngles toAngles = to.Angles;

            return JointAngles.Interpolate(
                in fromAngles,
                in toAngles,
                progress);
        }

        return _keyframes[^1].Angles;
    }
}
