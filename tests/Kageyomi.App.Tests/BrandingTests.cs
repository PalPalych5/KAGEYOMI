using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using SkiaSharp;
using Xunit;
using Kageyomi.App.Views.MainMenu;

namespace Kageyomi.App.Tests;

public sealed class BrandingTests
{
    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "KAGEYOMI.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("Repository root not found.");
    }

    [Fact]
    public void AppIconContainsAllRequiredKageyomiSizes()
    {
        var path = Path.Combine(FindRepoRoot(), "src", "Kageyomi.App", "Assets", "AppIcon.ico");
        var bytes = File.ReadAllBytes(path);

        Assert.True(bytes.Length >= 6);
        Assert.Equal(0, BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(0, 2)));
        Assert.Equal(1, BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(2, 2)));
        var count = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(4, 2));
        var sizes = new HashSet<int>();
        for (var i = 0; i < count; i++)
        {
            var entry = bytes.AsSpan(6 + i * 16, 16);
            var width = entry[0] == 0 ? 256 : entry[0];
            var height = entry[1] == 0 ? 256 : entry[1];
            Assert.Equal(width, height);
            sizes.Add(width);
        }

        foreach (var required in new[] { 16, 24, 32, 48, 64, 128, 256 })
            Assert.Contains(required, sizes);
    }

    [Fact]
    public void WindowAndExecutableUseKageyomiTitleAndIcon()
    {
        var root = FindRepoRoot();
        var project = File.ReadAllText(Path.Combine(root, "src", "Kageyomi.App", "Kageyomi.App.csproj"));
        Assert.Contains("<ApplicationIcon>Assets\\AppIcon.ico</ApplicationIcon>", project);
        Assert.Contains("<AssemblyName>KAGEYOMI</AssemblyName>", project);
        Assert.Contains("<AssemblyTitle>KAGEYOMI</AssemblyTitle>", project);
        Assert.Contains("<Company>KAGEYOMI</Company>", project);
        Assert.Contains("<Product>KAGEYOMI</Product>", project);

        var window = File.ReadAllText(Path.Combine(root, "src", "Kageyomi.App", "Views", "MainWindow.axaml"));
        Assert.Contains("Title=\"KAGEYOMI\"", window);
        Assert.Contains("Icon=\"/Assets/AppIcon.ico\"", window);
        Assert.DoesNotContain("Title=\"YOMI-Lite\"", window);
    }

    [Fact]
    public void MainMenuUsesApprovedKageyomiLogoWithoutLegacyAsset()
    {
        var root = FindRepoRoot();
        var assets = Path.Combine(root, "src", "Kageyomi.App", "Assets", "MainMenu", "Interface", "Logo");
        var logoPath = Path.Combine(assets, "kageyomi_logo.png");
        Assert.True(File.Exists(logoPath));
        Assert.False(File.Exists(Path.Combine(assets, "yomi_lite_logo.png")));

        using var logo = SKBitmap.Decode(logoPath);
        Assert.NotNull(logo);
        Assert.Equal(660, logo!.Width);
        Assert.Equal(195, logo.Height);
        Assert.Equal(MainMenuLayout.LogoWidth / MainMenuLayout.LogoHeight,
            logo.Width / (double)logo.Height, 4);

        var menuAssets = File.ReadAllText(Path.Combine(
            root, "src", "Kageyomi.App", "Views", "MainMenu", "MainMenuAssets.cs"));
        Assert.Contains("Interface/Logo/kageyomi_logo.png", menuAssets);
        Assert.DoesNotContain("yomi_lite_logo", menuAssets);
    }
}
