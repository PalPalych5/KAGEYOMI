using System;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace YomiLite.App.Views.Ui;

/// <summary>
/// Однократно загружаемые графические ресурсы для общих поверхностей и каллиграфии
/// экранов настроек, паузы, подтверждения навигации и завершения окна решений.
/// </summary>
public static class WashiUiAssets
{
    private const string UiRoot = "avares://YomiLite.App/Assets/Ui/";
    private const string HoverStrokeUri = "avares://YomiLite.App/Assets/MainMenu/Interface/Brushes/hover_stroke.png";

    private static readonly Lazy<Bitmap> SumieBackdropValue = Load(UiRoot + "Background/sumie_dark_backdrop.png");
    private static readonly Lazy<Bitmap> PauseSheetValue = Load(UiRoot + "Paper/washi_sheet_pause.png");
    private static readonly Lazy<Bitmap> SettingsSheetValue = Load(UiRoot + "Paper/washi_sheet_settings.png");
    private static readonly Lazy<Bitmap> ConfirmSheetValue = Load(UiRoot + "Paper/washi_sheet_confirm.png");
    private static readonly Lazy<Bitmap> HoverStrokeValue = Load(HoverStrokeUri);

    private static readonly Lazy<Bitmap> TitleSettingsValue = Load(UiRoot + "Calligraphy/title_settings.png");
    private static readonly Lazy<Bitmap> TitlePauseValue = Load(UiRoot + "Calligraphy/title_pause.png");
    private static readonly Lazy<Bitmap> TitleConfirmRestartValue = Load(UiRoot + "Calligraphy/title_confirm_restart.png");
    private static readonly Lazy<Bitmap> TitleConfirmMainMenuValue = Load(UiRoot + "Calligraphy/title_confirm_main_menu.png");
    private static readonly Lazy<Bitmap> TitleConfirmExitValue = Load(UiRoot + "Calligraphy/title_confirm_exit.png");

    private static readonly Lazy<Bitmap> ActionContinueValue = Load(UiRoot + "Calligraphy/action_continue.png");
    private static readonly Lazy<Bitmap> ActionRestartValue = Load(UiRoot + "Calligraphy/action_restart.png");
    private static readonly Lazy<Bitmap> ActionMainMenuValue = Load(UiRoot + "Calligraphy/action_main_menu.png");
    private static readonly Lazy<Bitmap> ActionExitValue = Load(UiRoot + "Calligraphy/action_exit.png");
    private static readonly Lazy<Bitmap> ActionBackValue = Load(UiRoot + "Calligraphy/action_back.png");
    private static readonly Lazy<Bitmap> ActionCancelValue = Load(UiRoot + "Calligraphy/action_cancel.png");
    private static readonly Lazy<Bitmap> StatusChoicesCollectedValue = Load(UiRoot + "Calligraphy/status_choices_collected.png");

    public static Bitmap SumieBackdrop => SumieBackdropValue.Value;
    public static Bitmap PauseSheet => PauseSheetValue.Value;
    public static Bitmap SettingsSheet => SettingsSheetValue.Value;
    public static Bitmap ConfirmSheet => ConfirmSheetValue.Value;
    public static Bitmap HoverStroke => HoverStrokeValue.Value;

    public static Bitmap TitleSettings => TitleSettingsValue.Value;
    public static Bitmap TitlePause => TitlePauseValue.Value;
    public static Bitmap TitleConfirmRestart => TitleConfirmRestartValue.Value;
    public static Bitmap TitleConfirmMainMenu => TitleConfirmMainMenuValue.Value;
    public static Bitmap TitleConfirmExit => TitleConfirmExitValue.Value;

    public static Bitmap ActionContinue => ActionContinueValue.Value;
    public static Bitmap ActionRestart => ActionRestartValue.Value;
    public static Bitmap ActionMainMenu => ActionMainMenuValue.Value;
    public static Bitmap ActionExit => ActionExitValue.Value;
    public static Bitmap ActionBack => ActionBackValue.Value;
    public static Bitmap ActionCancel => ActionCancelValue.Value;
    public static Bitmap StatusChoicesCollected => StatusChoicesCollectedValue.Value;

    private static Lazy<Bitmap> Load(string uri) =>
        new(() =>
        {
            using var stream = AssetLoader.Open(new Uri(uri));
            return new Bitmap(stream);
        });
}
