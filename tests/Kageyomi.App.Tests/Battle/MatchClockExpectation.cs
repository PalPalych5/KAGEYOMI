using System;
using System.Globalization;
using Kageyomi.Core;

namespace Kageyomi.App.Tests.Battle;

internal static class MatchClockExpectation
{
    internal static string AtElapsedFrame(int elapsedFrames = 0)
    {
        double seconds = Math.Ceiling(Math.Max(0,
            SimulationConstants.DefaultMatchTimeLimitFrames - elapsedFrames) /
            (double)SimulationConstants.FramesPerSecond);
        return TimeSpan.FromSeconds(seconds).ToString(@"mm\:ss", CultureInfo.InvariantCulture);
    }
}
