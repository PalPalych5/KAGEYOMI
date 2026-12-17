using System;
using Xunit;
using Kageyomi.App.Views.MainMenu;

namespace Kageyomi.App.Tests;

public sealed class MainMenuFrameTests
{
    [Fact]
    public void DeferredFrameKeepsBothPetalPlanesAfterSimulationAdvances()
    {
        var config = MainMenuAnimationConfig.Default;
        var simulation = new SakuraPetalSystem(config);
        var expected = simulation.Petals.ToArray();
        var frame = new MainMenuFrame(0, config, simulation);

        // Имитируем задержку рендера, включая замену частиц при выходе за край.
        for (var i = 1; i <= 2400; i++)
            simulation.Update(1.0 / 30, i / 30.0);
        var next = new MainMenuFrame(80, config, simulation);

        Assert.Equal(expected, frame.Petals.ToArray());
        Assert.NotEqual(frame.Petals[0].Y, next.Petals[0].Y);
        Assert.Equal(simulation.Petals.ToArray(), next.Petals.ToArray());
        Assert.Equal(0.0, frame.Time);
        Assert.Equal(80.0, next.Time);
    }

    [Fact]
    public void DisabledPetalsDoNotRequireAParticleCopy()
    {
        var simulation = new SakuraPetalSystem(MainMenuAnimationConfig.Default);
        var frame = new MainMenuFrame(1, MainMenuAnimationConfig.StaticOnly, simulation);

        Assert.True(frame.Petals.IsEmpty);
        Assert.Same(MainMenuAnimationConfig.StaticOnly, frame.Config);
    }
}
