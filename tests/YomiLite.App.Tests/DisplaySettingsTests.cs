using System.Text.Json;
using Xunit;
using YomiLite.App.ViewModels;

namespace YomiLite.App.Tests;

public sealed class DisplaySettingsTests : IDisposable
{
    private readonly string _path = Path.GetTempFileName();

    [Theory]
    [InlineData(0, DisplayMode.Maximized)]
    [InlineData(1, DisplayMode.Fullscreen)]
    [InlineData(2, DisplayMode.Windowed)]
    [InlineData(3, DisplayMode.Windowed)]
    [InlineData(99, DisplayMode.Fullscreen)]
    [InlineData("Light", DisplayMode.Maximized)]
    public void IgnoresLegacyThemeAndDropsItOnlyWhenSaving(object theme, DisplayMode mode)
    {
        var original = JsonSerializer.Serialize(new
        {
            Mode = mode, Theme = theme, ShowActionNames = false, ShowArenaGrid = false
        });
        File.WriteAllText(_path, original);

        var model = new MainViewModel(_path);
        Assert.Equal(mode, model.DisplayMode);
        Assert.False(model.ShowActionNames);
        Assert.False(model.ShowArenaGrid);
        Assert.Equal(original, File.ReadAllText(_path));

        model.ShowActionNames = true;
        using var saved = JsonDocument.Parse(File.ReadAllText(_path));
        Assert.False(saved.RootElement.TryGetProperty("Theme", out _));
        var restored = new MainViewModel(_path);
        Assert.True(restored.ShowActionNames);
        Assert.False(restored.ShowArenaGrid);
        Assert.Equal(mode, restored.DisplayMode);
    }

    [Theory]
    [InlineData("false", false, DisplayMode.Maximized)]
    [InlineData("true", true, DisplayMode.Maximized)]
    [InlineData("""{"Mode":2,"ShowActionNames":false}""", false, DisplayMode.Windowed)]
    [InlineData("""{"Mode":99,"ShowActionNames":false}""", true, DisplayMode.Maximized)]
    [InlineData("{", true, DisplayMode.Maximized)]
    public void LoadsSettingsWithoutThemeOrUsesDefaultsForInvalidProfiles(
        string json, bool showActionNames, DisplayMode mode)
    {
        File.WriteAllText(_path, json);
        var model = new MainViewModel(_path);
        Assert.Equal(showActionNames, model.ShowActionNames);
        Assert.Equal(mode, model.DisplayMode);
        Assert.False(model.ShowArenaGrid);
    }

    [Fact]
    public void FreshProfileStartsWithoutGridAndRetainsExplicitChoice()
    {
        File.Delete(_path);
        var model = new MainViewModel(_path);
        Assert.False(model.ShowArenaGrid);
        model.ShowArenaGrid = true;
        Assert.True(new MainViewModel(_path).ShowArenaGrid);
    }

    public void Dispose()
    {
        File.Delete(_path);
        File.Delete(_path + ".tmp");
    }
}
