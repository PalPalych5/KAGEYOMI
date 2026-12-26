using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Kageyomi.App.ViewModels;

namespace Kageyomi.App.Models;

/// <summary>
/// Каналы громкости игры. Общая громкость (<see cref="Master"/>) применяется как
/// множитель к остальным каналам, не изменяя их индивидуальных значений.
/// </summary>
public enum AudioChannel
{
    Master,
    Music,
    Ambience,
    CombatSfx,
    UiSfx
}

/// <summary>
/// Модель пользовательских настроек звука (0–100% на канал).
/// Значения хранятся независимо от звуковой подсистемы.
/// </summary>
public sealed record AudioSettings(
    int MasterVolume,
    int MusicVolume,
    int AmbienceVolume,
    int CombatSfxVolume,
    int UiSfxVolume)
{
    public const int MinVolume = 0;
    public const int MaxVolume = 100;

    public const int DefaultMasterVolume = 100;
    public const int DefaultMusicVolume = 70;
    public const int DefaultAmbienceVolume = 80;
    public const int DefaultCombatSfxVolume = 100;
    public const int DefaultUiSfxVolume = 80;

    public static AudioSettings Default { get; } = new(
        DefaultMasterVolume,
        DefaultMusicVolume,
        DefaultAmbienceVolume,
        DefaultCombatSfxVolume,
        DefaultUiSfxVolume);

    public static int ClampVolume(int value) => Math.Clamp(value, MinVolume, MaxVolume);

    public AudioSettings Normalized() => new(
        ClampVolume(MasterVolume),
        ClampVolume(MusicVolume),
        ClampVolume(AmbienceVolume),
        ClampVolume(CombatSfxVolume),
        ClampVolume(UiSfxVolume));

    public int GetChannelVolume(AudioChannel channel) => channel switch
    {
        AudioChannel.Master => ClampVolume(MasterVolume),
        AudioChannel.Music => ClampVolume(MusicVolume),
        AudioChannel.Ambience => ClampVolume(AmbienceVolume),
        AudioChannel.CombatSfx => ClampVolume(CombatSfxVolume),
        AudioChannel.UiSfx => ClampVolume(UiSfxVolume),
        _ => throw new ArgumentOutOfRangeException(nameof(channel), channel, null)
    };

    /// <summary>
    /// Эффективный коэффициент усиления [0.0..1.0]. Для не-Master каналов
    /// общая громкость выступает множителем; 0% полностью отключает канал.
    /// </summary>
    public double GetEffectiveGain(AudioChannel channel)
    {
        var master = ClampVolume(MasterVolume) / 100.0;
        if (channel == AudioChannel.Master)
            return master;

        return master * (GetChannelVolume(channel) / 100.0);
    }

    public double EffectiveMusicGain => GetEffectiveGain(AudioChannel.Music);
    public double EffectiveAmbienceGain => GetEffectiveGain(AudioChannel.Ambience);
    public double EffectiveCombatSfxGain => GetEffectiveGain(AudioChannel.CombatSfx);
    public double EffectiveUiSfxGain => GetEffectiveGain(AudioChannel.UiSfx);
}

/// <summary>
/// Наблюдатель изменений настроек громкости.
/// Наблюдатель получает актуальные значения каналов при подключении и изменениях.
/// </summary>
public interface IAudioSettingsObserver
{
    void Apply(AudioSettings settings);
}

/// <summary>
/// Полный снимок пользовательских настроек приложения.
/// </summary>
public sealed record UserSettings(
    bool ShowActionNames,
    DisplayMode Mode,
    bool ShowArenaGrid,
    AudioSettings Audio)
{
    public static UserSettings Default { get; } = new(
        ShowActionNames: true,
        Mode: DisplayMode.Maximized,
        ShowArenaGrid: false,
        Audio: AudioSettings.Default);

    public UserSettings Normalized() => new(
        ShowActionNames,
        Enum.IsDefined(Mode) ? Mode : DisplayMode.Maximized,
        ShowArenaGrid,
        (Audio ?? AudioSettings.Default).Normalized());
}

/// <summary>
/// Чтение и атомарная запись пользовательских настроек в settings.json
/// с обратной совместимостью со старыми форматами файлов.
/// </summary>
internal static class UserSettingsStore
{
    private sealed record PersistedSettings(
        bool ShowActionNames,
        DisplayMode Mode,
        bool? ShowArenaGrid,
        AudioSettings Audio);

    public static UserSettings Load(string path)
    {
        try
        {
            if (!File.Exists(path))
                return UserSettings.Default;

            using var json = JsonDocument.Parse(File.ReadAllText(path));
            var root = json.RootElement;

            // Самый старый формат: корневой JSON boolean (только ShowActionNames).
            if (root.ValueKind is JsonValueKind.True or JsonValueKind.False)
                return UserSettings.Default with { ShowActionNames = root.GetBoolean() };

            if (root.ValueKind != JsonValueKind.Object)
                return UserSettings.Default;

            // Поле Mode: если отсутствует или некорректно (неизвестный enum / неверный тип),
            // возвращаем полный набор значений по умолчанию (совместимость с DisplaySettingsTests).
            if (!root.TryGetProperty("Mode", out var modeElement) ||
                !TryReadDisplayMode(modeElement, out var mode))
            {
                return UserSettings.Default;
            }

            var showActionNames = true;
            if (root.TryGetProperty("ShowActionNames", out var actionNamesElement))
            {
                if (actionNamesElement.ValueKind is JsonValueKind.True or JsonValueKind.False)
                    showActionNames = actionNamesElement.GetBoolean();
                else if (actionNamesElement.ValueKind != JsonValueKind.Null)
                    return UserSettings.Default;
            }

            var showArenaGrid = false;
            if (root.TryGetProperty("ShowArenaGrid", out var arenaGridElement) &&
                arenaGridElement.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                showArenaGrid = arenaGridElement.GetBoolean();
            }

            // Поле Theme намеренно игнорируется при чтении и отбрасывается при следующем сохранении.
            var audio = root.TryGetProperty("Audio", out var audioElement)
                ? ReadAudio(audioElement)
                : AudioSettings.Default;

            return new UserSettings(showActionNames, mode, showArenaGrid, audio);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            Trace.TraceWarning($"Failed to load settings from '{path}': {error.Message}");
            return UserSettings.Default;
        }
    }

    public static void Save(string path, UserSettings settings)
    {
        var tmpPath = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            var normalized = settings.Normalized();
            var persisted = new PersistedSettings(
                normalized.ShowActionNames,
                normalized.Mode,
                normalized.ShowArenaGrid,
                normalized.Audio);

            File.WriteAllText(tmpPath, JsonSerializer.Serialize(persisted));
            File.Move(tmpPath, path, overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Настройки в памяти остаются доступными до конца текущего запуска.
            Trace.TraceWarning($"Failed to save settings to '{path}': {error.Message}");
        }
        finally
        {
            try
            {
                if (File.Exists(tmpPath))
                    File.Delete(tmpPath);
            }
            catch (Exception cleanupError) when (cleanupError is IOException or UnauthorizedAccessException)
            {
                Trace.TraceWarning($"Failed to clean up temp settings file '{tmpPath}': {cleanupError.Message}");
            }
        }
    }

    private static bool TryReadDisplayMode(JsonElement element, out DisplayMode mode)
    {
        mode = DisplayMode.Maximized;
        if (element.ValueKind != JsonValueKind.Number || !element.TryGetInt32(out var raw))
            return false;

        var candidate = (DisplayMode)raw;
        if (!Enum.IsDefined(candidate))
            return false;

        mode = candidate;
        return true;
    }

    private static AudioSettings ReadAudio(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
            return AudioSettings.Default;

        return new AudioSettings(
            ReadVolume(element, nameof(AudioSettings.MasterVolume), AudioSettings.DefaultMasterVolume),
            ReadVolume(element, nameof(AudioSettings.MusicVolume), AudioSettings.DefaultMusicVolume),
            ReadVolume(element, nameof(AudioSettings.AmbienceVolume), AudioSettings.DefaultAmbienceVolume),
            ReadVolume(element, nameof(AudioSettings.CombatSfxVolume), AudioSettings.DefaultCombatSfxVolume),
            ReadVolume(element, nameof(AudioSettings.UiSfxVolume), AudioSettings.DefaultUiSfxVolume));
    }

    private static int ReadVolume(JsonElement parent, string propertyName, int fallback)
    {
        if (!parent.TryGetProperty(propertyName, out var element))
            return fallback;

        if (element.ValueKind != JsonValueKind.Number || !element.TryGetDouble(out var number) || !double.IsFinite(number))
            return fallback;

        var rounded = Math.Round(number, MidpointRounding.AwayFromZero);
        if (rounded <= AudioSettings.MinVolume)
            return AudioSettings.MinVolume;
        if (rounded >= AudioSettings.MaxVolume)
            return AudioSettings.MaxVolume;

        return (int)rounded;
    }
}
