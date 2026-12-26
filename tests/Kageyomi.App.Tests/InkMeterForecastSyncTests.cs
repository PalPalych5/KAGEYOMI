using Kageyomi.App.Views;
using Xunit;

namespace Kageyomi.App.Tests;

public sealed class InkMeterForecastSyncTests
{
    [Theory]
    [InlineData(100, 0)]    // Burst 100% -> 0%
    [InlineData(0, 100)]    // Super 0% -> 100%
    [InlineData(0, 15)]     // Partial increase
    [InlineData(100, 94)]   // Partial decrease (HP)
    public void ContinuousGauges_SyncStrictlyWithPulsePhase(double actual, double forecast)
    {
        for (int i = 0; i <= 40; i++)
        {
            double phase = ForecastPulse.ComputeSmoothPhase(i / 40.0);
            double shown = InkMeter.ResolveDisplayedValue(actual, forecast, phase, hasDelta: true);
            if (phase < 0.5)
                Assert.Equal(actual, shown);
            else
                Assert.Equal(forecast, shown);
        }
    }

    [Theory]
    [InlineData(2, 1, 2)]   // Cancel spend 2 -> 1
    [InlineData(1, 0, 2)]   // Cancel spend 1 -> 0
    [InlineData(1, 2, 2)]   // Cancel restore 1 -> 2
    [InlineData(1, 0, 1)]   // Air spend 1 -> 0
    [InlineData(0, 1, 1)]   // Air restore 0 -> 1
    public void DiscreteGauges_AlwaysRenderWholeIcons(double actual, double forecast, int maxCount)
    {
        for (int i = 0; i <= 40; i++)
        {
            double phase = ForecastPulse.ComputeSmoothPhase(i / 40.0);
            int shown = InkMeter.ResolveDisplayedDiscreteCount(actual, forecast, phase, hasDelta: true, maxCount);
            Assert.InRange(shown, 0, maxCount);
            Assert.Equal(phase < 0.5 ? (int)actual : (int)forecast, shown);
        }
    }

    [Fact]
    public void NoDelta_NeverAlternatesOrChangesValue()
    {
        for (int i = 0; i <= 20; i++)
        {
            double phase = ForecastPulse.ComputeSmoothPhase(i / 20.0);
            Assert.Equal(75.0, InkMeter.ResolveDisplayedValue(75.0, 75.0, phase, hasDelta: false));
            Assert.Equal(2, InkMeter.ResolveDisplayedDiscreteCount(2, 2, phase, hasDelta: false, 2));
        }

        // Дробная разница ниже порога отображения не должна просачиваться при hasDelta: false.
        Assert.Equal(75.0, InkMeter.ResolveDisplayedValue(75.0, 75.25, 0.75, hasDelta: false));
        Assert.Equal(75.25, InkMeter.ResolveDisplayedValue(75.0, 75.25, 0.75, hasDelta: true));
        Assert.Equal(75.0, InkMeter.ResolveDisplayedValue(75.0, null, 0.75, hasDelta: true));
        Assert.Equal(75.25, InkMeter.ResolveDisplayedValue(75.0, 75.25, 0.5, hasDelta: true));
    }
}
