using System;
using System.Collections.Generic;
using System.Linq;

namespace Kageyomi.App.Audio;

internal sealed record AudioLoopSpec(string RelativePath, float Gain);

/// <summary>
/// Централизованный каталог аудиоресурсов KAGEYOMI: пути в Avalonia-ресурсах,
/// шины громкости, базовые усиления и ограничения полифонии/частоты запуска.
/// </summary>
internal static class AudioCatalog
{
    public const string AssetRoot = "avares://KAGEYOMI/Assets/Audio/";

    public const int LoopCrossfadeMs = 750;
    public const int PauseCombatFadeMs = 80;
    public const int ContextRetireFadeMs = 60;

    private static readonly IReadOnlyDictionary<AudioUiCue, AudioCueSpec> UiCues =
        new Dictionary<AudioUiCue, AudioCueSpec>
        {
            [AudioUiCue.Click] = new("Ui/ui_click.wav", AudioBus.UiSfx, 0.56f, MaxVoices: 1, MinIntervalMs: 40),
            [AudioUiCue.Confirm] = new("Ui/ui_confirm.wav", AudioBus.UiSfx, 0.59f, MaxVoices: 1, MinIntervalMs: 60),
            [AudioUiCue.Back] = new("Ui/ui_back.wav", AudioBus.UiSfx, 0.50f, MaxVoices: 1, MinIntervalMs: 50),
            [AudioUiCue.Denied] = new("Ui/ui_denied.wav", AudioBus.UiSfx, 0.53f, MaxVoices: 1, MinIntervalMs: 90)
            // AudioUiCue.Adjust намеренно не имеет ресурса: пошаговая настройка и
            // служебная навигация не озвучиваются (см. UiAudio).
        };

    private static readonly IReadOnlyDictionary<AudioCombatCue, AudioCueSpec> CombatCues =
        new Dictionary<AudioCombatCue, AudioCueSpec>
        {
            [AudioCombatCue.AttackLight] = new("Combat/attack_light.wav", AudioBus.CombatSfx, 0.40f, MaxVoices: 2, MinIntervalMs: 25),
            [AudioCombatCue.AttackHeavy] = new("Combat/attack_heavy.wav", AudioBus.CombatSfx, 0.42f, MaxVoices: 2, MinIntervalMs: 25),
            [AudioCombatCue.AttackSuper] = new("Combat/attack_super.wav", AudioBus.CombatSfx, 0.45f, MaxVoices: 1, MinIntervalMs: 40),
            [AudioCombatCue.HitLight] = new("Combat/hit_light.wav", AudioBus.CombatSfx, 0.42f, MaxVoices: 2, MinIntervalMs: 25),
            [AudioCombatCue.HitHeavy] = new("Combat/hit_heavy.wav", AudioBus.CombatSfx, 0.45f, MaxVoices: 2, MinIntervalMs: 25),
            [AudioCombatCue.Block] = new("Combat/block.wav", AudioBus.CombatSfx, 0.62f, MaxVoices: 2, MinIntervalMs: 25),
            [AudioCombatCue.Parry] = new("Combat/parry.wav", AudioBus.CombatSfx, 0.56f, MaxVoices: 1, MinIntervalMs: 40),
            [AudioCombatCue.Clash] = new("Combat/clash.wav", AudioBus.CombatSfx, 0.56f, MaxVoices: 1, MinIntervalMs: 40),
            [AudioCombatCue.Burst] = new("Combat/burst.wav", AudioBus.CombatSfx, 0.72f, MaxVoices: 1, MinIntervalMs: 80),
            [AudioCombatCue.Knockdown] = new("Combat/knockdown.wav", AudioBus.CombatSfx, 0.47f, MaxVoices: 1, MinIntervalMs: 50),
            [AudioCombatCue.Cancel] = new("Combat/cancel.wav", AudioBus.CombatSfx, 0.32f, MaxVoices: 1, MinIntervalMs: 50),
            [AudioCombatCue.MatchStart] = new("Stingers/match_start.wav", AudioBus.CombatSfx, 0.52f, MaxVoices: 1, MinIntervalMs: 250),
            [AudioCombatCue.MatchVictory] = new("Stingers/match_victory.wav", AudioBus.CombatSfx, 0.42f, MaxVoices: 1, MinIntervalMs: 250),
            [AudioCombatCue.MatchDefeat] = new("Stingers/match_defeat.wav", AudioBus.CombatSfx, 0.52f, MaxVoices: 1, MinIntervalMs: 250),
            [AudioCombatCue.MatchDraw] = new("Stingers/match_draw.wav", AudioBus.CombatSfx, 0.32f, MaxVoices: 1, MinIntervalMs: 250)
        };

    private static readonly IReadOnlyDictionary<AudioMusicTrack, AudioLoopSpec> MusicTracks =
        new Dictionary<AudioMusicTrack, AudioLoopSpec>
        {
            [AudioMusicTrack.Menu] = new("Music/menu_theme.wav", 0.6725f),
            [AudioMusicTrack.Battle] = new("Music/battle_theme.wav", 0.4611f)
        };

    private static readonly IReadOnlyDictionary<AudioAmbienceTrack, AudioLoopSpec> AmbienceTracks =
        new Dictionary<AudioAmbienceTrack, AudioLoopSpec>
        {
            [AudioAmbienceTrack.Menu] = new("Ambience/menu_garden.wav", 0.3185f),
            [AudioAmbienceTrack.Battle] = new("Ambience/battle_waterfall.wav", 0.2010f)
        };

    public static AudioCueSpec GetUi(AudioUiCue cue) =>
        UiCues.TryGetValue(cue, out var spec)
            ? spec
            : throw new ArgumentOutOfRangeException(nameof(cue), cue, null);

    public static AudioCueSpec GetCombat(AudioCombatCue cue) =>
        CombatCues.TryGetValue(cue, out var spec)
            ? spec
            : throw new ArgumentOutOfRangeException(nameof(cue), cue, null);

    public static AudioLoopSpec? GetMusic(AudioMusicTrack track) =>
        MusicTracks.TryGetValue(track, out var spec) ? spec : null;

    public static AudioLoopSpec? GetAmbience(AudioAmbienceTrack track) =>
        AmbienceTracks.TryGetValue(track, out var spec) ? spec : null;

    public static IEnumerable<string> AllRelativePaths =>
        MusicTracks.Values.Select(spec => spec.RelativePath)
            .Concat(AmbienceTracks.Values.Select(spec => spec.RelativePath))
            .Concat(UiCues.Values.Select(spec => spec.RelativePath))
            .Concat(CombatCues.Values.Select(spec => spec.RelativePath))
            .Distinct(StringComparer.Ordinal);

    /// <summary>Короткие эффекты и стингеры, которые разумно предзагрузить в фоне.</summary>
    public static IEnumerable<string> PreloadPaths =>
        UiCues.Values.Select(spec => spec.RelativePath)
            .Concat(CombatCues.Values.Select(spec => spec.RelativePath))
            .Distinct(StringComparer.Ordinal);
}
