using Xunit;
using Kageyomi.App.Views.Ui;

namespace Kageyomi.App.Tests;

public sealed class WashiUiInteractionTests
{
    [Fact]
    public void InitialSilentOpenShowsNoHighlightButKeepsInternalFocus()
    {
        var state = new ExclusiveHighlightState<string>();
        state.Reset("continue", showFocusVisual: false);

        Assert.Null(state.Active);
        Assert.Equal("continue", state.Focused);
        Assert.Null(state.Hovered);
        Assert.False(state.IsKeyboardVisualActive);
    }

    [Fact]
    public void HoverHighlightsOnlyItemUnderCursor()
    {
        var state = new ExclusiveHighlightState<string>();
        state.Reset("continue", showFocusVisual: false);

        state.SetHover("restart");

        Assert.Equal("restart", state.Active);
        Assert.False(state.IsKeyboardVisualActive);
    }

    [Fact]
    public void LeavingItemIntoGapClearsHighlightWithoutSnappingBackToFirstItem()
    {
        var state = new ExclusiveHighlightState<string>();
        state.Reset("continue", showFocusVisual: false);
        state.SetHover("exit");
        Assert.Equal("exit", state.Active);

        state.ClearHover("exit");

        Assert.Null(state.Active);
    }

    [Fact]
    public void KeyboardNavigationShowsFocusedItemAndClearsHover()
    {
        var state = new ExclusiveHighlightState<string>();
        state.SetHover("settings");

        state.SetKeyboardFocus("restart");

        Assert.Equal("restart", state.Active);
        Assert.True(state.IsKeyboardVisualActive);
        Assert.Null(state.Hovered);
    }

    [Fact]
    public void MouseAfterKeyboardSwitchesBackToPointerOnlyMode()
    {
        var state = new ExclusiveHighlightState<string>();
        state.SetKeyboardFocus("continue");
        Assert.Equal("continue", state.Active);

        state.SetHover("menu");
        Assert.Equal("menu", state.Active);
        Assert.False(state.IsKeyboardVisualActive);

        // При уходе курсора с «Главное меню» выделение исчезает и НЕ возвращается на «Продолжить»
        state.ClearHover("menu");
        Assert.Null(state.Active);
    }

    [Fact]
    public void LeavingContainerClearsHover()
    {
        var state = new ExclusiveHighlightState<string>();
        state.Reset("cancel", showFocusVisual: false);
        state.SetHover("accept");
        Assert.Equal("accept", state.Active);

        state.ClearAllHover();

        Assert.Null(state.Active);
    }
}
