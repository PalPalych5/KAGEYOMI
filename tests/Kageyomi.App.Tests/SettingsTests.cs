using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using Kageyomi.App.Models;
using Kageyomi.App.ViewModels;
using Kageyomi.App.Views.Screens;
using Xunit;

namespace Kageyomi.App.Tests;

public sealed class SettingsTests : IDisposable
{
    private readonly string _path = Path.Combine(
        Path.GetTempPath(),
        $"kageyomi-settings-test-{Guid.NewGuid():N}.json");

    private sealed class RecordingAudioObserver : IAudioSettingsObserver
    {
        public AudioSettings? LastApplied { get; private set; }
        public int CallCount { get; private set; }

        public void Apply(AudioSettings settings)
        {
            LastApplied = settings;
            CallCount++;
        }
    }

    [Fact]
    public void AudioDefaultsAndEffectiveGainFollowMasterMultiplier()
    {
        var defaults = AudioSettings.Default;
        Assert.Equal(100, defaults.MasterVolume);
        Assert.Equal(70, defaults.MusicVolume);
        Assert.Equal(80, defaults.AmbienceVolume);
        Assert.Equal(100, defaults.CombatSfxVolume);
        Assert.Equal(80, defaults.UiSfxVolume);

        Assert.Equal(1.0, defaults.GetEffectiveGain(AudioChannel.Master), precision: 6);
        Assert.Equal(0.7, defaults.EffectiveMusicGain, precision: 6);
        Assert.Equal(0.8, defaults.EffectiveAmbienceGain, precision: 6);
        Assert.Equal(1.0, defaults.EffectiveCombatSfxGain, precision: 6);
        Assert.Equal(0.8, defaults.EffectiveUiSfxGain, precision: 6);

        var halved = defaults with { MasterVolume = 50 };
        Assert.Equal(70, halved.MusicVolume);
        Assert.Equal(80, halved.AmbienceVolume);
        Assert.Equal(100, halved.CombatSfxVolume);
        Assert.Equal(80, halved.UiSfxVolume);
        Assert.Equal(0.35, halved.EffectiveMusicGain, precision: 6);
        Assert.Equal(0.40, halved.EffectiveAmbienceGain, precision: 6);
        Assert.Equal(0.50, halved.EffectiveCombatSfxGain, precision: 6);
        Assert.Equal(0.40, halved.EffectiveUiSfxGain, precision: 6);

        var mutedMaster = defaults with { MasterVolume = 0 };
        Assert.Equal(0.0, mutedMaster.EffectiveMusicGain, precision: 6);
        Assert.Equal(0.0, mutedMaster.EffectiveAmbienceGain, precision: 6);
        Assert.Equal(0.0, mutedMaster.EffectiveCombatSfxGain, precision: 6);
        Assert.Equal(0.0, mutedMaster.EffectiveUiSfxGain, precision: 6);
        Assert.Equal(70, mutedMaster.MusicVolume);
    }

    [Fact]
    public void AudioSectionIsVisibleByDefaultAndObserverReceivesUpdates()
    {
        var model = new MainViewModel(_path);
        Assert.True(model.Settings.IsAudioSectionVisible);

        model.SetAudioSettingsPreview(false);
        Assert.False(model.Settings.IsAudioSectionVisible);

        model.SetAudioSettingsPreview(true);
        Assert.True(model.Settings.IsAudioSectionVisible);

        var observer = new RecordingAudioObserver();
        model.AttachAudioSettingsObserver(observer);
        Assert.True(model.Settings.IsAudioSectionVisible);
        Assert.Equal(1, observer.CallCount);
        Assert.Equal(AudioSettings.Default, observer.LastApplied);

        model.Settings.MusicVolume = 42;
        Assert.Equal(2, observer.CallCount);
        Assert.Equal(42, observer.LastApplied!.MusicVolume);
        model.FlushPendingSettingsSave();
    }

    [Fact]
    public void LoadsLegacyFileWithoutAudioSectionUsingAudioDefaults()
    {
        File.WriteAllText(_path, """{"ShowActionNames":false,"Mode":2,"ShowArenaGrid":true,"Theme":"Light"}""");

        var settings = UserSettingsStore.Load(_path);
        Assert.False(settings.ShowActionNames);
        Assert.Equal(DisplayMode.Windowed, settings.Mode);
        Assert.True(settings.ShowArenaGrid);
        Assert.Equal(AudioSettings.Default, settings.Audio);
    }

    [Fact]
    public void ClampsAndValidatesCorruptedAudioFieldsWithoutDroppingValidOnes()
    {
        File.WriteAllText(_path, """
            {
              "ShowActionNames": true,
              "Mode": 0,
              "ShowArenaGrid": false,
              "Audio": {
                "MasterVolume": 150,
                "MusicVolume": -12,
                "AmbienceVolume": "invalid",
                "CombatSfxVolume": 64.6,
                "UiSfxVolume": null
              }
            }
            """);

        var settings = UserSettingsStore.Load(_path);
        Assert.Equal(100, settings.Audio.MasterVolume);
        Assert.Equal(0, settings.Audio.MusicVolume);
        Assert.Equal(AudioSettings.DefaultAmbienceVolume, settings.Audio.AmbienceVolume);
        Assert.Equal(65, settings.Audio.CombatSfxVolume);
        Assert.Equal(AudioSettings.DefaultUiSfxVolume, settings.Audio.UiSfxVolume);
    }

    [Fact]
    public void DebouncesVolumeWritesAndFlushPersistsLatestValues()
    {
        using var vm = new SettingsViewModel(_path, saveDebounceMs: 250);
        for (var v = 90; v >= 30; v -= 5)
            vm.MusicVolume = v;

        Assert.True(vm.HasPendingSave);
        Assert.Equal(0, vm.SaveCount);

        vm.FlushPendingSave();
        Assert.False(vm.HasPendingSave);
        Assert.Equal(1, vm.SaveCount);

        var reloaded = UserSettingsStore.Load(_path);
        Assert.Equal(30, reloaded.Audio.MusicVolume);
    }

    [Fact]
    public void DebounceTimerAutomaticallySavesAfterInterval()
    {
        using var vm = new SettingsViewModel(_path, saveDebounceMs: 60);
        vm.AmbienceVolume = 35;
        Assert.True(vm.HasPendingSave);

        Assert.True(SpinWait.SpinUntil(() => !vm.HasPendingSave && vm.SaveCount >= 1, TimeSpan.FromSeconds(2)));
        Assert.Equal(35, UserSettingsStore.Load(_path).Audio.AmbienceVolume);
    }

    [Fact]
    public void ResetToDefaultsRestoresAllGroupsSavesImmediatelyAndNotifiesObserver()
    {
        var observer = new RecordingAudioObserver();
        using var vm = new SettingsViewModel(_path, saveDebounceMs: 250);
        vm.AttachAudioObserver(observer);

        vm.DisplayMode = DisplayMode.Windowed;
        vm.ShowArenaGrid = true;
        vm.ShowActionNames = false;
        vm.MasterVolume = 40;
        vm.MusicVolume = 15;
        vm.AmbienceVolume = 20;
        vm.CombatSfxVolume = 10;
        vm.UiSfxVolume = 0;

        vm.ResetToDefaults();

        Assert.False(vm.HasPendingSave);
        Assert.Equal(DisplayMode.Maximized, vm.DisplayMode);
        Assert.False(vm.ShowArenaGrid);
        Assert.True(vm.ShowActionNames);
        Assert.Equal(AudioSettings.Default, vm.AudioSettings);
        Assert.Equal(AudioSettings.Default, observer.LastApplied);

        var reloaded = UserSettingsStore.Load(_path);
        Assert.Equal(UserSettings.Default, reloaded);
    }

    [Theory]
    [InlineData(1920, 1080, true, true, false)]
    [InlineData(1280, 720, true, true, false)]
    [InlineData(1024, 768, true, true, false)]
    [InlineData(800, 600, true, false, true)]
    [InlineData(1920, 1080, false, false, false)]
    [InlineData(1280, 720, false, false, false)]
    [InlineData(1024, 768, false, false, false)]
    [InlineData(800, 600, false, false, false)]
    public void SettingsLayoutAdaptsCleanlyAcrossSupportedResolutions(
        double width, double height, bool showAudio, bool expectTwoColumn, bool expectScroll)
    {
        var metrics = SettingsLayout.Calculate(width, height, showAudio);
        Assert.Equal(expectTwoColumn, metrics.IsTwoColumn);
        Assert.Equal(expectScroll, metrics.UseScrollableBody);
        Assert.True(metrics.SheetWidth <= width);
        Assert.True(metrics.SheetHeight <= height);
        Assert.True(metrics.TitleFontSize >= 40);
    }

    [Fact]
    public void SettingsAndVolumeSliderKeepCaveatOverhangProtectionAndNoFluentChrome()
    {
        var root = FindRepoRoot();
        var viewXaml = File.ReadAllText(Path.Combine(root, "src", "Kageyomi.App", "Views", "Screens", "SettingsView.axaml"));
        var sliderXaml = File.ReadAllText(Path.Combine(root, "src", "Kageyomi.App", "Views", "VolumeSlider.axaml"));
        var selectorXaml = File.ReadAllText(Path.Combine(root, "src", "Kageyomi.App", "Views", "SettingSelector.axaml"));

        Assert.Contains("ClipToBounds=\"False\"", viewXaml);
        Assert.Contains("ClipToBounds=\"False\"", sliderXaml);
        Assert.Contains("ClipToBounds=\"False\"", selectorXaml);
        Assert.Contains("DisplayFont", sliderXaml);
        Assert.Contains("Assets/Deck/horizontal.png", sliderXaml);
        Assert.DoesNotContain("<Slider", sliderXaml, StringComparison.Ordinal);
        Assert.DoesNotContain("<ToggleSwitch", viewXaml, StringComparison.Ordinal);
        Assert.DoesNotContain("<CheckBox", viewXaml, StringComparison.Ordinal);
        Assert.Contains("ResetSettingsButton", viewXaml);
        Assert.Contains("BackFromSettings", viewXaml);
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "KAGEYOMI.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("Repository root not found.");
    }

    public void Dispose()
    {
        TryDelete(_path);
        TryDelete(_path + ".tmp");
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (IOException)
        {
        }
    }
}
