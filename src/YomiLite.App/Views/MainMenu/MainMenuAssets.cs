using System;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace YomiLite.App.Views.MainMenu;

/// <summary>
/// Однократно загружаемые изображения главного меню. Ресурсы живут весь сеанс:
/// меню возвращается после каждого матча, повторная загрузка не нужна.
/// </summary>
internal static class MainMenuAssets
{
    private const string Root = "avares://YomiLite.App/Assets/MainMenu/";

    private static readonly Lazy<Bitmap> LogoValue = Load("Interface/Logo/yomi_lite_logo.png");
    private static readonly Lazy<Bitmap> HoverStrokeValue = Load("Interface/Brushes/hover_stroke.png");

    private static readonly Lazy<Bitmap>[] LabelValues =
    [
        Load("Interface/Labels/label_1_local_match.png"),
        Load("Interface/Labels/label_2_host_match.png"),
        Load("Interface/Labels/label_3_join_match.png"),
        Load("Interface/Labels/label_4_training.png"),
        Load("Interface/Labels/label_5_how_to_play.png"),
        Load("Interface/Labels/label_6_settings.png"),
        Load("Interface/Labels/label_7_exit.png"),
    ];

    public static Bitmap Logo => LogoValue.Value;
    public static Bitmap HoverStroke => HoverStrokeValue.Value;
    public static Bitmap Label(int index) => LabelValues[index].Value;

    private static Lazy<Bitmap> Load(string path) =>
        new(() =>
        {
            using var stream = AssetLoader.Open(new Uri(Root + path));
            return new Bitmap(stream);
        });
}
