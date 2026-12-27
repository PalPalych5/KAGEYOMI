using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace Kageyomi.App.Tests;

/// <summary>
/// Разметка обновлённых LAN-экранов: Полноэкранный светлый пейзаж без карточки,
/// утверждённые кистевые поля и кнопки, состояния без Fluent-хрома, отсутствие
/// технических заглушек и автофокуса на полях.
/// </summary>
public sealed class LanSetupPresentationTests
{
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static readonly string Root = FindRepoRoot();
    private static readonly string ViewPath = Path.Combine(Root, "src", "Kageyomi.App", "Views", "Screens", "LanSetupView.axaml");
    private static readonly string CodePath = ViewPath + ".cs";

    private static string XamlText => File.ReadAllText(ViewPath);

    private static string Compact(string text) => Regex.Replace(text, @"\s+", " ");

    private static XElement Named(XDocument document, string name) =>
        document.Descendants().Single(element => element.Attribute(Xaml + "Name")?.Value == name);

    private static string Attr(XElement element, string name) =>
        element.Attribute(name)?.Value ?? throw new InvalidOperationException($"Нет атрибута {name} у {element.Name}.");

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "KAGEYOMI.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("Repository root not found.");
    }

    [Fact]
    public void Markup_UsesFullBleedLightLandscapeWithNoCardOrDecorativeChrome()
    {
        var doc = XDocument.Parse(XamlText);
        var background = Named(doc, "BackgroundImage");
        var source = Attr(background, "Source");

        Assert.Equal("{x:Static screens:ResultsAssets.Background}", source);
        Assert.Equal("UniformToFill", Attr(background, "Stretch"));
        Assert.DoesNotContain("washi_sheet_confirm", XamlText, StringComparison.Ordinal);
        Assert.DoesNotContain("sumie_dark_backdrop", XamlText, StringComparison.Ordinal);
        Assert.DoesNotContain("washi-divider", XamlText, StringComparison.Ordinal);
        Assert.DoesNotContain("washi-underline\"", XamlText, StringComparison.Ordinal);
        Assert.DoesNotContain("Border.brush", XamlText, StringComparison.Ordinal);
        Assert.DoesNotContain("Grid.RowDefinitions=\"Auto,*,Auto\"", XamlText, StringComparison.Ordinal);
    }

    [Fact]
    public void Markup_DefinesBothScreensAllFieldsAndBothCornerActions()
    {
        var doc = XDocument.Parse(XamlText);

        foreach (var name in new[]
                 {
                     "HostContent", "JoinContent", "HostNameBox", "HostPortBox",
                     "JoinNameBox", "JoinAddressBox", "JoinPortBox", "AddressList",
                     "HostWaitingPanel", "JoinConnectingPanel", "HostErrorBlock", "JoinErrorBlock",
                     "BackButton", "PrimaryButton"
                 })
        {
            Assert.NotNull(Named(doc, name));
        }

        var texts = doc.Descendants()
            .Where(element => element.Name.LocalName == "TextBlock")
            .Select(element => element.Attribute("Text")?.Value)
            .Where(text => !string.IsNullOrWhiteSpace(text))
            .ToArray();
        Assert.Contains("Имя бойца", texts);
        Assert.Contains("Порт", texts);
        Assert.Contains("IP-адрес соперника", texts);
        Assert.Contains("{Binding AddressSectionTitle}", texts);
        Assert.Contains("Назад", texts);
        Assert.Contains("{Binding Subtitle}", texts);
        Assert.Contains("{Binding Title}", texts);
        Assert.Contains("{Binding PrimaryActionLabel}", texts);
        Assert.Contains("{Binding StatusTitle}", texts);
        Assert.Contains("{Binding StatusDetail}", texts);
        Assert.Contains("{Binding ErrorTitle}", texts);
        Assert.Contains("{Binding ErrorDetail}", texts);
    }

    [Fact]
    public void ActionsSitInBottomCorners_WithBackLeftPrimaryRightAndNoOldButton()
    {
        var doc = XDocument.Parse(XamlText);
        var actionRow = Named(doc, "ActionRow");
        var back = Named(doc, "BackButton");
        var primary = Named(doc, "PrimaryButton");

        Assert.Equal("2", Attr(actionRow, "Grid.Row"));
        Assert.Equal("0", Attr(back, "Grid.Column"));
        Assert.Equal("2", Attr(primary, "Grid.Column"));
        Assert.Equal("Left", Attr(back, "HorizontalAlignment"));
        Assert.Equal("Right", Attr(primary, "HorizontalAlignment"));
        Assert.Equal("Назад", Attr(back, "AutomationProperties.Name"));
        Assert.Equal("{Binding CanGoBack}", Attr(back, "IsEnabled"));
        Assert.Equal("{Binding CanUsePrimaryAction}", Attr(primary, "IsEnabled"));
        Assert.Equal("{Binding PrimaryActionLabel}", Attr(primary, "AutomationProperties.Name"));
        Assert.Equal("{Binding PrimaryActionLabel}", Attr(Named(doc, "PrimaryLabel"), "Text"));
        Assert.Equal("OnBackClick", Attr(back, "Click"));
        Assert.Equal("OnPrimaryClick", Attr(primary, "Click"));
        Assert.DoesNotContain("StartLanButton", XamlText, StringComparison.Ordinal);
        Assert.DoesNotContain("x:Name=\"BackFromLan\"", XamlText, StringComparison.Ordinal);
    }

    [Fact]
    public void Host_UsesBluePlayerBrushFieldsAndListsEveryAddressWithIndividualCopy()
    {
        var doc = XDocument.Parse(XamlText);
        var host = Named(doc, "HostContent");
        var hostImages = host.Descendants()
            .Where(element => element.Name.LocalName == "Image")
            .Select(element => Attr(element, "Source"))
            .ToList();

        Assert.Equal(2, hostImages.Count(source => source.Contains("MatchSetupAssets.InputPlayerOne")));
        Assert.Contains("{x:Static screens:MatchSetupAssets.InputPlayerOne}", hostImages);

        var list = Named(doc, "AddressList");
        Assert.Equal("{Binding AddressOptions}", Attr(list, "ItemsSource"));
        Assert.NotNull(Named(doc, "NoInterfaceNotice"));
        Assert.NotNull(Named(doc, "RefreshAddressesButton"));
        Assert.DoesNotContain("HostPortSummary", XamlText, StringComparison.Ordinal);
        Assert.Contains("Text=\"{Binding Address}\"", host.ToString(SaveOptions.DisableFormatting));
        Assert.Contains("Text=\"{Binding Descriptor}\"", host.ToString(SaveOptions.DisableFormatting));
        Assert.Contains("Click=\"OnCopyAddressClick\"", host.ToString(SaveOptions.DisableFormatting));
        Assert.Contains("{Binding IsCopied}", Compact(XamlText));
        Assert.Contains("x:DataType=\"vm:LanAddressOption\"", XamlText, StringComparison.Ordinal);
        Assert.Contains("AutomationProperties.Name=\"{Binding CopyAutomationName}\"", XamlText);
        Assert.Contains("AutomationProperties.HelpText=\"Копировать адрес\"", XamlText);
        Assert.Contains("ToolTip.Tip=\"Копировать адрес\"", XamlText);
        Assert.DoesNotContain("Text=\"{Binding CopyLabel}\"", XamlText, StringComparison.Ordinal);
    }

    [Fact]
    public void Join_HasThreeRedBrushFieldsInOrder_WithoutStepsColumnOrPersistentLoopbackHint()
    {
        var doc = XDocument.Parse(XamlText);
        var join = Named(doc, "JoinContent");
        var images = join.Descendants()
            .Where(element => element.Name.LocalName == "Image")
            .Select(element => Attr(element, "Source"))
            .ToList();
        Assert.Equal(3, images.Count(source => source.Contains("MatchSetupAssets.InputPlayerTwo")));

        var boxes = join.Descendants()
            .Where(element => element.Name.LocalName == "TextBox")
            .Select(element => element.Attribute(Xaml + "Name")?.Value ?? string.Empty)
            .ToArray();
        Assert.Equal(["JoinNameBox", "JoinAddressBox", "JoinPortBox"], boxes);
        Assert.DoesNotContain("#5918110D", XamlText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Property=\"SelectionBrush\"", XamlText, StringComparison.Ordinal);

        foreach (var boxName in new[] { "HostNameBox", "HostPortBox" })
            Assert.Contains("player-one", Attr(Named(doc, boxName), "Classes").Split(' ', StringSplitOptions.RemoveEmptyEntries));
        foreach (var boxName in new[] { "JoinNameBox", "JoinAddressBox", "JoinPortBox" })
            Assert.Contains("player-two", Attr(Named(doc, boxName), "Classes").Split(' ', StringSplitOptions.RemoveEmptyEntries));

        Assert.DoesNotContain("JoinStepsPanel", XamlText, StringComparison.Ordinal);
        Assert.DoesNotContain("Порядок действий", XamlText, StringComparison.Ordinal);
        Assert.DoesNotContain("127.0.0.1", XamlText, StringComparison.Ordinal);
        Assert.DoesNotContain("IPv4-адрес компьютера-хоста", XamlText, StringComparison.Ordinal);
        Assert.Equal("ShowAddressError", Attr(Named(doc, "JoinAddressError"), "IsVisible").Trim('{', '}').Replace("Binding ", string.Empty));
    }

    [Fact]
    public void Buttons_ReuseApprovedBrushStatesWithoutFluentRectangles()
    {
        var compact = Compact(XamlText);

        Assert.Contains("Source=\"{x:Static screens:MatchSetupAssets.ButtonBack}\"", XamlText);
        Assert.Contains("Source=\"{x:Static screens:MatchSetupAssets.ButtonStart}\"", XamlText);
        Assert.Contains("Classes=\"typo-display brush-button-label\"", XamlText);
        Assert.Contains("Classes=\"button-paper-wash\"", XamlText);
        Assert.DoesNotContain("washi-btn", XamlText, StringComparison.Ordinal);
        Assert.DoesNotContain("washi-underline-btn", XamlText, StringComparison.Ordinal);

        foreach (var state in new[] { "pointerover", "pressed", "focus-visible", "disabled" })
        {
            Assert.Contains($"Button.brush-button:{state}", compact);
        }

        Assert.Contains("Button.brush-button /template/ ContentPresenter#PART_ContentPresenter, Button.brush-button:pointerover /template/ ContentPresenter#PART_ContentPresenter, Button.brush-button:pressed /template/ ContentPresenter#PART_ContentPresenter, Button.brush-button:focus /template/ ContentPresenter#PART_ContentPresenter, Button.brush-button:focus-visible /template/ ContentPresenter#PART_ContentPresenter, Button.brush-button:disabled /template/ ContentPresenter#PART_ContentPresenter", compact);
        Assert.Contains("<Setter Property=\"Background\" Value=\"Transparent\" />", compact);
        Assert.Contains("<Setter Property=\"BorderBrush\" Value=\"Transparent\" />", compact);

        Assert.Contains("Button.brush-button:pointerover:not(:disabled) Image.brush-surface", compact);
        Assert.Contains("Button.brush-button:focus-visible:not(:disabled) Image.brush-surface", compact);
        Assert.Contains("Button.brush-button:pressed:not(:disabled) Image.brush-surface", compact);
        Assert.Contains("Button.brush-button:disabled Image.brush-surface", compact);
        Assert.Contains("Button.brush-button:pointerover:not(:disabled) TextBlock.brush-button-label", compact);
        Assert.Contains("Button.brush-button:focus-visible:not(:disabled) TextBlock.brush-button-label", compact);
        Assert.Contains("Button.brush-button:pressed:not(:disabled) TextBlock.brush-button-label", compact);
        Assert.Contains("Button.brush-button:disabled TextBlock.brush-button-label", compact);
        Assert.Contains("Value=\"0.90\"", compact);
        Assert.Contains("Value=\"#F3E2C2\"", compact);
        Assert.Contains("Value=\"#DCC39A\"", compact);
        Assert.Contains("Value=\"#655A4F\"", compact);
        Assert.Contains("ClipToBounds=\"False\"", XamlText);
    }

    [Fact]
    public void BrushFields_RepeatApprovedInputChromeAndAllowLongNamesToScrollWhenFocused()
    {
        var compact = Compact(XamlText);
        var doc = XDocument.Parse(XamlText);

        Assert.Contains("Grid.brush-field Image.brush-surface", compact);
        Assert.Contains("Opacity\" Value=\"1\"", compact);
        Assert.DoesNotContain("Grid.brush-field-viewport", compact);
        Assert.Contains("Grid.brush-field\"> <Setter Property=\"ClipToBounds\" Value=\"False\" />", compact);
        Assert.Contains("TextBox.brush-field-input", compact);
        Assert.Contains("FontFamily\" Value=\"{DynamicResource DisplayFont}\"", compact);
        Assert.Contains("Value=\"#FFFFFF\"", compact);
        Assert.Contains("Property=\"CaretBrush\" Value=\"#FFFFFF\"", compact);
        Assert.DoesNotContain("LanFieldLineHeight", compact);
        Assert.DoesNotContain("Property=\"LineHeight\"", compact.Substring(compact.IndexOf("TextBox.brush-field-input", StringComparison.Ordinal)));
        Assert.Contains("Property=\"Margin\" Value=\"{DynamicResource LanFieldPresenterMargin}\"", compact);
        Assert.Contains("TextBlock.brush-field-display", compact);
        Assert.Contains("TextTrimming\" Value=\"CharacterEllipsis\"", compact);
        Assert.Contains("Grid.brush-field:focus-within TextBlock.brush-field-display", compact);
        Assert.Contains("TextBox.brush-field-input /template/ TextBlock#PART_Placeholder", compact);
        Assert.Contains("Property=\"ClipToBounds\" Value=\"False\" /> <Setter Property=\"Padding\" Value=\"{DynamicResource LanFieldPresenterMargin}\"", compact);
        Assert.Contains("TextBlock.lan-title", compact);
        Assert.Contains("Property=\"Padding\" Value=\"8,0,16,8\"", compact);
        Assert.Contains("TextBox.brush-field-input:focus /template/ TextBlock#PART_Placeholder", compact);
        Assert.Contains("<Setter Property=\"Opacity\" Value=\"0\" />", compact);
        Assert.Contains("<Setter Property=\"IsVisible\" Value=\"False\" />", compact);
        foreach (var name in new[] { "HostNameField", "HostPortField", "JoinNameField", "JoinAddressField", "JoinPortField" })
        {
            var field = Named(doc, name);
            var image = field.Elements().Single(child => child.Name.LocalName == "Image");
            Assert.NotNull(field.Elements().SingleOrDefault(child => child.Name.LocalName == "TextBox"));
            Assert.NotNull(field.Elements().SingleOrDefault(child => child.Name.LocalName == "TextBlock"));
            Assert.NotNull(image);
        }

        // Пояснение перенесено к списку адресов компьютера сразу под строкой заголовка.
        var addressPanel = Named(doc, "HostAddressesPanel");
        var addressChildren = addressPanel.Elements().Single().Elements().ToArray();
        Assert.Equal("AddressHeadingRow", addressChildren[0].Attribute(Xaml + "Name")?.Value);
        Assert.Equal("PageSubtitle", addressChildren[1].Attribute(Xaml + "Name")?.Value);

        // Поле порта на экране подключения компактное и центрировано относительно колонки.
        var joinPortField = Named(doc, "JoinPortField");
        Assert.Equal("Center", Attr(joinPortField, "HorizontalAlignment"));
        Assert.Equal("232", Attr(joinPortField, "Width"));
        Assert.Equal("Center", Attr(Named(doc, "JoinPortError"), "HorizontalAlignment"));
        Assert.Equal("Center", Attr(Named(doc, "JoinPortError"), "TextAlignment"));

        // Блоки имён резервируют тот же вертикальный зазор, что и поля с ошибками.
        Assert.Equal("{DynamicResource LanErrorReserve}",
            Named(doc, "HostNameField").Parent!.Elements().Last().Attribute("MinHeight")?.Value);
        Assert.Equal("{DynamicResource LanErrorReserve}",
            Named(doc, "JoinNameField").Parent!.Elements().Last().Attribute("MinHeight")?.Value);

        foreach (var nameBox in new[] { Named(doc, "HostNameBox"), Named(doc, "JoinNameBox") })
        {
            Assert.Null(nameBox.Attribute("MaxLength"));
            Assert.DoesNotContain("NameError", nameBox.Attribute("Text")?.Value ?? string.Empty);
        }
        Assert.DoesNotContain("NameError", XamlText, StringComparison.Ordinal);
        Assert.DoesNotContain("ShowNameError", XamlText, StringComparison.Ordinal);
        Assert.DoesNotContain("HostNameError", XamlText, StringComparison.Ordinal);
        Assert.DoesNotContain("JoinNameError", XamlText, StringComparison.Ordinal);
        Assert.DoesNotContain("washi-input", XamlText, StringComparison.Ordinal);
        Assert.Contains("TextBox.brush-field-input:pointerover /template/ Border#PART_BorderElement", compact);
        Assert.Contains("TextBox.brush-field-input:focus /template/ Border#PART_BorderElement", compact);
        Assert.Contains("TextBox.brush-field-input /template/ TextPresenter#PART_TextPresenter", compact);
        Assert.Contains("TextBox.brush-field-input:focus /template/ TextPresenter#PART_TextPresenter", compact);
    }

    [Fact]
    public void CopyCommand_IsMonochromeOverlappingRectanglesWithCheckmarkAndNoText()
    {
        var compact = Compact(XamlText);

        Assert.Contains("Button.copy-address", compact);
        Assert.Contains("Button.copy-address /template/ ContentPresenter#PART_ContentPresenter, Button.copy-address:pointerover /template/ ContentPresenter#PART_ContentPresenter, Button.copy-address:pressed /template/ ContentPresenter#PART_ContentPresenter, Button.copy-address:focus /template/ ContentPresenter#PART_ContentPresenter, Button.copy-address:focus-visible /template/ ContentPresenter#PART_ContentPresenter, Button.copy-address:disabled /template/ ContentPresenter#PART_ContentPresenter", compact);
        Assert.Contains("Name=\"CopyGlyph\"", compact);
        Assert.Contains("Name=\"CheckGlyph\"", compact);
        Assert.Contains("Fill=\"{TemplateBinding Foreground}\"", compact);
        Assert.Contains("Data=\"M16 1H4C2.9 1 2 1.9 2 3V17H4V3H16V1ZM19 5H8C6.9 5 6 5.9 6 7V21C6 22.1 6.9 23 8 23H19C20.1 23 21 22.1 21 21V7C21 5.9 20.1 5 19 5ZM19 21H8V7H19V21Z\"", compact);
        Assert.Contains("Button.copy-address.copied /template/ Path#CopyGlyph", compact);
        Assert.Contains("Button.copy-address.copied /template/ Path#CheckGlyph", compact);
        Assert.Contains("<Setter Property=\"Opacity\" Value=\"0\" />", compact);
        Assert.Contains("<Setter Property=\"Opacity\" Value=\"1\" />", compact);
        Assert.Contains("Button.copy-address:pointerover:not(:disabled) /template/ Border#PART_Underline", compact);
        Assert.Contains("Button.copy-address:focus-visible:not(:disabled) /template/ Border#PART_Underline", compact);
        Assert.Contains("Button.copy-address:pressed:not(:disabled) /template/ Border#PART_Underline", compact);
        Assert.DoesNotContain("Button.copy-address TextBlock", compact);
        Assert.DoesNotContain("Text=\"{Binding CopyLabel}\"", compact);
        Assert.Contains("Source=\"/Assets/Deck/horizontal.png\"", compact);

        var button = Named(XDocument.Parse(XamlText), "AddressList")
            .Descendants().Single(element => element.Name.LocalName == "Button");
        Assert.Null(button.Attribute("Content"));
        Assert.Equal("Копировать адрес", button.Attribute("ToolTip.Tip")?.Value);
        Assert.Equal("Копировать адрес", button.Attribute("AutomationProperties.HelpText")?.Value);
    }

    [Fact]
    public void OpenCode_FocusesScreenNotFieldAndWiresClipboardCancelAndErrors()
    {
        var xaml = XamlText;
        var code = File.ReadAllText(CodePath);

        Assert.DoesNotContain("FocusInitial", xaml, StringComparison.Ordinal);
        Assert.Contains("Focus(NavigationMethod.Unspecified)", code);
        Assert.DoesNotContain("PlayerNameBox.Focus", code, StringComparison.Ordinal);
        Assert.DoesNotContain("SelectAll()", code, StringComparison.Ordinal);
        Assert.Contains("LostFocus=\"OnFieldLostFocus\"", xaml);
        Assert.DoesNotContain("ShowNameError", xaml, StringComparison.Ordinal);
        Assert.Contains("ShowPortError", xaml);
        Assert.Contains("ShowAddressError", xaml);
        Assert.Contains("OnFieldLostFocus", code);
        Assert.Contains("CopyAddressAsync", code);
        Assert.Contains("clipboard.SetTextAsync", code);
        Assert.Contains("OnCopyAddressClick", code);
        Assert.Contains("BeginCopyFeedback", code);
        Assert.Contains("ClearCopyConfirmation", code);
        Assert.Contains("DispatcherTimer", code);
        Assert.Contains("CopyFeedbackLifetime", code);
        Assert.Contains("WireLongTextEditing", code);
        Assert.Contains("UpdateFieldLayout", code);
        Assert.Contains("HorizontalContentAlignment", code);
        Assert.Contains("TextAlignment.Left", code);
        Assert.Contains("PART_TextPresenter", code);
        Assert.Contains("PART_ScrollViewer", code);
        Assert.Contains("CancelConnection()", code);
        Assert.Contains("OnDetachedFromVisualTree", code);
        Assert.Contains("IsBusy", code);
        Assert.Contains("OnPrimaryClick", code);
        Assert.Contains("SubmitPrimaryAsync", code);
    }

    [Fact]
    public void UserFacingFiles_DoNotContainRemovedTechnicalOrRedundantCopy()
    {
        var userFacingFiles = new[]
        {
            ViewPath, CodePath,
            Path.Combine(Root, "src", "Kageyomi.App", "ViewModels", "LanSetupViewModel.cs"),
            Path.Combine(Root, "src", "Kageyomi.App", "ViewModels", "LanAddressOption.cs"),
            Path.Combine(Root, "src", "Kageyomi.App", "Models", "LanSetupModels.cs")
        };
        var removed = new[]
        {
            "СЕТЕВОЙ МАТЧ", "Сетевой модуль ещё не подключён", "сетевая подсистема",
            "Порядок действий", "127.0.0.1 —", "IPv4-адрес компьютера-хоста",
            "Пустое имя станет", "Проверьте поля формы",
            "Запуск пока недоступен", "после подключения сетевой подсистемы",
            "Issue #35", "Issue #44"
        };

        foreach (var file in userFacingFiles)
        {
            var text = File.ReadAllText(file);
            foreach (var phrase in removed)
            {
                // В комментариях к контракту допустимо упоминание Issue #35; проверяем
                // только пользовательские строки, поэтому для кода отбрасываем /// и //.
                var visible = file.EndsWith(".cs", StringComparison.Ordinal)
                    ? string.Join('\n', text.Split('\n').Where(line =>
                    {
                        var trimmed = line.TrimStart();
                        return !trimmed.StartsWith("//", StringComparison.Ordinal);
                    }))
                    : text;
                Assert.DoesNotContain(phrase, visible, StringComparison.OrdinalIgnoreCase);
            }
        }

        // Постоянная подсказка диапазона удалена из разметки; диапазон остаётся
        // только в тексте ошибки валидации, когда ввод действительно некорректен.
        Assert.DoesNotContain("от 1 до 65535", XamlText, StringComparison.Ordinal);
    }
}
