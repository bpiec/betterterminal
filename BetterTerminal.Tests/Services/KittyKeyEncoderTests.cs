using BetterTerminal.Services;
using Xunit;

namespace BetterTerminal.Tests.Services;

/// <summary>
/// The Kitty protocol's key table under flag 1. Null means "not ours": the key takes the same
/// path it took before the protocol existed, which is what keeps legacy mode untouched.
/// </summary>
public class KittyKeyEncoderTests
{
    private const int Back = 0x08, Tab = 0x09, Enter = 0x0D, Esc = 0x1B, Space = 0x20, C = 0x43;

    [Flags]
    public enum Mods { None = 0, Shift = 1, Alt = 2, Ctrl = 4, RightAlt = 8 }

    private static string? Encode(int key, char unshifted, Mods mods, int flags = 1, bool extended = false, bool typesText = false)
        => KittyKeyEncoder.Encode(
            flags, key, unshifted, extended,
            ctrlDown:     mods.HasFlag(Mods.Ctrl),
            shiftDown:    mods.HasFlag(Mods.Shift),
            leftAltDown:  mods.HasFlag(Mods.Alt),
            rightAltDown: mods.HasFlag(Mods.RightAlt),
            ctrlAltTypesText: typesText);

    public static TheoryData<int, char, Mods, string?> Table => new()
    {
        { Enter, '\r', Mods.None,                 null },
        { Enter, '\r', Mods.Shift,                "\x1b[13;2u" },
        { Enter, '\r', Mods.Ctrl,                 "\x1b[13;5u" },
        { Enter, '\r', Mods.Alt,                  "\x1b[13;3u" },
        { Enter, '\r', Mods.Ctrl | Mods.Shift,    "\x1b[13;6u" },
        { Tab,   '\t', Mods.None,                 null },
        { Tab,   '\t', Mods.Shift,                "\x1b[Z" },
        { Tab,   '\t', Mods.Ctrl,                 "\x1b[9;5u" },
        { Back,  '\b', Mods.None,                 null },
        { Back,  '\b', Mods.Ctrl,                 "\x1b[127;5u" },
        { Esc,   '\x1b', Mods.None,               "\x1b[27u" },
        { Esc,   '\x1b', Mods.Shift,              "\x1b[27;2u" },
        { C,     'C',  Mods.Ctrl,                 "\x1b[99;5u" },
        { C,     'C',  Mods.Ctrl | Mods.Shift,    "\x1b[99;6u" },
        { C,     'C',  Mods.Alt,                  "\x1b[99;3u" },
        { C,     'C',  Mods.Alt | Mods.Shift,     "\x1b[99;4u" },
        { C,     'C',  Mods.RightAlt,             "\x1b[99;3u" },
        { Space, ' ',  Mods.Ctrl,                 "\x1b[32;5u" },
        { 0xDB,  '[',  Mods.Alt,                  "\x1b[91;3u" },
    };

    [Theory]
    [MemberData(nameof(Table))]
    public void Flag1_EncodesTheTable(int key, char unshifted, Mods mods, string? expected)
        => Assert.Equal(expected, Encode(key, unshifted, mods));

    [Theory]
    [MemberData(nameof(Table))]
    public void WithoutFlag1_NothingIsEncoded(int key, char unshifted, Mods mods, string? encodedUnderFlag1)
    {
        _ = encodedUnderFlag1;
        Assert.Null(Encode(key, unshifted, mods, flags: 0));
        Assert.Null(Encode(key, unshifted, mods, flags: 0b11110));
    }

    [Theory]
    [MemberData(nameof(Table))]
    public void UnimplementedFlags_DoNotChangeTheEncoding(int key, char unshifted, Mods mods, string? expected)
        => Assert.Equal(expected, Encode(key, unshifted, mods, flags: 0b11111));

    [Theory]
    [InlineData(C, 'C', Mods.None)]
    [InlineData(C, 'C', Mods.Shift)]
    [InlineData(C, 'C', Mods.Ctrl | Mods.RightAlt)]                // AltGr+C types "ć"
    [InlineData(C, 'C', Mods.Ctrl | Mods.RightAlt | Mods.Shift)]
    [InlineData(Space, ' ', Mods.None)]
    [InlineData(Space, ' ', Mods.Shift)]
    public void Text_IsLeftAlone(int key, char unshifted, Mods mods)
        => Assert.Null(Encode(key, unshifted, mods));

    [Fact]
    public void LeftCtrlAlt_IsTextOnlyWhereTheLayoutSaysSo()
    {
        Assert.Null(Encode(0x41, 'A', Mods.Ctrl | Mods.Alt, typesText: true));   // Polish "ą"
        Assert.Equal("\x1b[97;7u", Encode(0x41, 'A', Mods.Ctrl | Mods.Alt));
    }

    [Theory]
    [InlineData(0x26, Mods.None)]     // Up
    [InlineData(0x26, Mods.Ctrl)]
    [InlineData(0x24, Mods.Shift)]    // Home
    [InlineData(0x2E, Mods.Ctrl)]     // Delete
    public void NavigationKeys_KeepTheirLegacyForms(int key, Mods mods)
        => Assert.Null(Encode(key, '\0', mods, extended: true));

    [Theory]
    [InlineData(0x72, Mods.None)]     // F3
    [InlineData(0x72, Mods.Ctrl)]
    [InlineData(0x73, Mods.Alt)]      // Alt+F4 closes the window
    [InlineData(0x11, Mods.Ctrl)]     // Ctrl on its own
    [InlineData(0x12, Mods.Alt)]      // Alt on its own
    [InlineData(0xE5, Mods.None)]     // a key the IME is composing with
    public void KeysWithoutACharacter_AreLeftAlone(int key, Mods mods)
        => Assert.Null(Encode(key, '\0', mods));

    [Fact]
    public void AltSpace_StaysWithWindows()
        => Assert.Null(Encode(Space, ' ', Mods.Alt));

    // -- Keypad ----------------------------------------------------------

    [Theory]
    [InlineData(Enter, true,  Mods.None, "\x1b[57414u")]
    [InlineData(0x26,  false, Mods.None, "\x1b[57419u")]        // keypad 8, Num Lock off
    [InlineData(0x26,  false, Mods.Ctrl, "\x1b[57419;5u")]
    [InlineData(0x61,  false, Mods.None, null)]                 // keypad 1, Num Lock on: text
    [InlineData(0x61,  false, Mods.Ctrl, "\x1b[57400;5u")]
    [InlineData(0x6F,  true,  Mods.Ctrl, "\x1b[57410;5u")]      // keypad /
    [InlineData(0x61,  false, Mods.Alt,  null)]                 // Alt+0243 types a character
    [InlineData(0x26,  false, Mods.Alt,  null)]
    public void KeypadKeys(int key, bool extended, Mods mods, string? expected)
        => Assert.Equal(expected, Encode(key, '\0', mods, extended: extended));
}
