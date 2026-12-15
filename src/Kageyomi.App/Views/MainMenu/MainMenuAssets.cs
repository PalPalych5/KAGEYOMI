using System;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Kageyomi.App.Views.Ui;

namespace Kageyomi.App.Views.MainMenu;

/// <summary>
/// Однократно загружаемые изображения главного меню. Ресурсы живут весь сеанс:
/// меню возвращается после каждого матча, повторная загрузка не нужна.
/// </summary>
internal static class MainMenuAssets
{
    private const string Root = "avares://KAGEYOMI/Assets/MainMenu/";

    private static readonly Lazy<Bitmap> LogoValue = Load("Interface/Logo/kageyomi_logo.png");

    public static Bitmap Logo => LogoValue.Value;
    public static Bitmap HoverStroke => WashiUiAssets.HoverStroke;

    private static Lazy<Bitmap> Load(string path) =>
        new(() =>
        {
            using var stream = AssetLoader.Open(new Uri(Root + path));
            return new Bitmap(stream);
        });
}
