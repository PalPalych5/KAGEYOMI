using System.Text.Json;
using Xunit;
using Kageyomi.App.ViewModels;

namespace Kageyomi.App.Tests;

public sealed class DisplaySettingsTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"kageyomi-display-{Guid.NewGuid():N}.json");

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

    [Fact]
    public void MigratesLegacySettingsToKageyomiDirectoryWithoutDeletingSource()
    {
        var root = Path.Combine(Path.GetTempPath(), "Kageyomi.SettingsTests", Guid.NewGuid().ToString("N"));
        try
        {
            var legacyDirectory = Path.Combine(root, "YomiLite");
            Directory.CreateDirectory(legacyDirectory);
            var legacyPath = Path.Combine(legacyDirectory, "settings.json");
            const string content = """{"Mode":2,"ShowActionNames":false}""";
            File.WriteAllText(legacyPath, content);

            var currentPath = MainViewModel.PrepareSettingsPath(root);

            Assert.Equal(Path.Combine(root, "Kageyomi", "settings.json"), currentPath);
            Assert.Equal(content, File.ReadAllText(currentPath));
            Assert.Equal(content, File.ReadAllText(legacyPath));
            var model = new MainViewModel(currentPath);
            Assert.Equal(DisplayMode.Windowed, model.DisplayMode);
            Assert.False(model.ShowActionNames);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void KeepsExistingKageyomiSettingsInsteadOfLegacyCopy()
    {
        var root = Path.Combine(Path.GetTempPath(), "Kageyomi.SettingsTests", Guid.NewGuid().ToString("N"));
        try
        {
            var currentDirectory = Path.Combine(root, "Kageyomi");
            var legacyDirectory = Path.Combine(root, "YomiLite");
            Directory.CreateDirectory(currentDirectory);
            Directory.CreateDirectory(legacyDirectory);
            var currentPath = Path.Combine(currentDirectory, "settings.json");
            var legacyPath = Path.Combine(legacyDirectory, "settings.json");
            File.WriteAllText(currentPath, """{"Mode":1,"ShowActionNames":true}""");
            File.WriteAllText(legacyPath, """{"Mode":2,"ShowActionNames":false}""");

            Assert.Equal(currentPath, MainViewModel.PrepareSettingsPath(root));
            Assert.Contains("\"Mode\":1", File.ReadAllText(currentPath));
            Assert.Contains("\"Mode\":2", File.ReadAllText(legacyPath));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    public void Dispose()
    {
        File.Delete(_path);
        File.Delete(_path + ".tmp");
    }
}
