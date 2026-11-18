using Lens.Core.Input;

namespace Lens.Core.Tests.Input;

public class HotkeyGestureTests
{
    [Theory]
    [InlineData("Ctrl+Shift+F9", HotkeyModifiers.Control | HotkeyModifiers.Shift, "F9")]
    [InlineData("control + alt + T", HotkeyModifiers.Control | HotkeyModifiers.Alt, "T")]
    [InlineData("Win+Shift+S", HotkeyModifiers.Windows | HotkeyModifiers.Shift, "S")]
    public void TryParse_ValidGesture_ReturnsModifiersAndKey(string text, HotkeyModifiers modifiers, string key)
    {
        Assert.True(HotkeyGesture.TryParse(text, out var gesture));
        Assert.Equal(modifiers, gesture.Modifiers);
        Assert.Equal(key, gesture.Key);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("F9")]
    [InlineData("Ctrl+Ctrl+F9")]
    [InlineData("Hyper+F9")]
    public void TryParse_InvalidGesture_ReturnsFalse(string? text)
    {
        Assert.False(HotkeyGesture.TryParse(text, out _));
    }

    [Theory]
    [InlineData("Ctrl+Alt+T", true)]
    [InlineData("Ctrl+Shift+F10", false)]
    public void UsesAltGr_CtrlAltCombination_IsDetected(string text, bool expected)
    {
        Assert.True(HotkeyGesture.TryParse(text, out var gesture));
        Assert.Equal(expected, gesture.UsesAltGr);
    }

    [Fact]
    public void ToString_ParsedGesture_RoundTrips()
    {
        Assert.True(HotkeyGesture.TryParse("shift+ctrl+F11", out var gesture));
        Assert.Equal("Ctrl+Shift+F11", gesture.ToString());
    }
}
