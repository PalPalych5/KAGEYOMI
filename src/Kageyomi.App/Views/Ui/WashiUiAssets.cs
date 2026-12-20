using System;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Kageyomi.App.Views.Ui;

/// <summary>
/// Однократно загружаемые графические поверхности общих экранов настроек, паузы
/// и подтверждения навигации.
/// </summary>
public static class WashiUiAssets
{
    private const string UiRoot = "avares://KAGEYOMI/Assets/Ui/";
    private const string HoverStrokeUri = "avares://KAGEYOMI/Assets/MainMenu/Interface/Brushes/hover_stroke.png";

    private static readonly Lazy<Bitmap> SumieBackdropValue = Load(UiRoot + "Background/sumie_dark_backdrop.png");
    private static readonly Lazy<Bitmap> PauseSheetValue = Load(UiRoot + "Paper/washi_sheet_pause.png");
    private static readonly Lazy<Bitmap> SettingsSheetValue = Load(UiRoot + "Paper/washi_sheet_settings.png");
    private static readonly Lazy<Bitmap> ConfirmSheetValue = Load(UiRoot + "Paper/washi_sheet_confirm.png");
    private static readonly Lazy<Bitmap> HoverStrokeValue = Load(HoverStrokeUri);

    public static Bitmap SumieBackdrop => SumieBackdropValue.Value;
    public static Bitmap PauseSheet => PauseSheetValue.Value;
    public static Bitmap SettingsSheet => SettingsSheetValue.Value;
    public static Bitmap ConfirmSheet => ConfirmSheetValue.Value;
    public static Bitmap HoverStroke => HoverStrokeValue.Value;

    /// <summary>Фоновая предзагрузка поверхностей настроек, паузы и диалогов подтверждения.</summary>
    internal static void Preload(System.Threading.CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        _ = SumieBackdrop;
        token.ThrowIfCancellationRequested();
        _ = SettingsSheet;
        token.ThrowIfCancellationRequested();
        _ = ConfirmSheet;
        token.ThrowIfCancellationRequested();
        _ = PauseSheet;
    }

    private static Lazy<Bitmap> Load(string uri) =>
        new(() =>
        {
            using var stream = AssetLoader.Open(new Uri(uri));
            return new Bitmap(stream);
        });
}
