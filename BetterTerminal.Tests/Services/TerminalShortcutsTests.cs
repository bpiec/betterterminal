using BetterTerminal.Services;
using Xunit;

namespace BetterTerminal.Tests.Services;

/// <summary>
/// The modifier arithmetic behind Ctrl+C, Ctrl+V, Tab forwarding and Ctrl+Tab.
///
/// Mostly a guard against one bug: Windows reports AltGr as left Ctrl plus right Alt, so on
/// every layout that has an AltGr key -- Polish, German, French, almost everything outside
/// the US -- a plain "is Ctrl down" test mistakes typing a character for pressing a shortcut.
/// Nothing in the test suite could have caught that before, because the key state only
/// reaches the app through an HwndSource hook.
///
/// Tab is now forwarded unconditionally rather than only while a terminal held focus, and
/// Ctrl+Tab took over the session switching that WPF's focus traversal used to provide. That
/// makes the AltGr cases sharper, not weaker: AltGr+Tab must stay a plain Tab, because
/// reading its Ctrl bit at face value would switch sessions while somebody types.
/// </summary>
public class TerminalShortcutsTests
{
    // Named arguments throughout: the signature is five flags and a positional call would be
    // unreadable in exactly the place where a swapped pair is the bug being tested for.
    private static TerminalShortcut Resolve(
        int  key,
        bool ctrl              = false,
        bool shift             = false,
        bool rightAlt          = false,
        bool textInputHasFocus = false)
        => TerminalShortcuts.Resolve(key, ctrl, shift, rightAlt, textInputHasFocus);

    // -- Ctrl shortcuts --------------------------------------------------

    [Fact]
    public void CtrlC_CopiesOrInterrupts()
        => Assert.Equal(TerminalShortcut.CopyOrInterrupt, Resolve(TerminalShortcuts.VkC, ctrl: true));

    [Fact]
    public void CtrlShiftC_CopiesOnly()
        => Assert.Equal(TerminalShortcut.CopyOnly, Resolve(TerminalShortcuts.VkC, ctrl: true, shift: true));

    [Fact]
    public void CtrlV_Pastes()
        => Assert.Equal(TerminalShortcut.Paste, Resolve(TerminalShortcuts.VkV, ctrl: true));

    [Fact]
    public void CtrlShiftV_StillPastes()
        => Assert.Equal(TerminalShortcut.Paste, Resolve(TerminalShortcuts.VkV, ctrl: true, shift: true));

    [Fact]
    public void PlainC_IsNotAShortcut()
        => Assert.Equal(TerminalShortcut.None, Resolve(TerminalShortcuts.VkC));

    [Fact]
    public void CtrlWithAnUnrelatedKey_IsNotAShortcut()
        => Assert.Equal(TerminalShortcut.None, Resolve(0x41 /* A */, ctrl: true));

    // -- AltGr ------------------------------------------------------------

    [Fact]
    public void AltGrC_IsACharacter_NotCtrlC()
    {
        // The bug: AltGr is left Ctrl + right Alt, so ctrl arrives true. On a Polish layout
        // this key press is "c" with an acute accent; treating it as Ctrl+C sent an interrupt
        // to the shell, or copied the selection and overwrote the clipboard.
        Assert.Equal(TerminalShortcut.None, Resolve(TerminalShortcuts.VkC, ctrl: true, rightAlt: true));
    }

    [Fact]
    public void AltGrV_IsACharacter_NotCtrlV()
        => Assert.Equal(TerminalShortcut.None, Resolve(TerminalShortcuts.VkV, ctrl: true, rightAlt: true));

    [Fact]
    public void AltGrShiftC_IsACharacter_NotCtrlShiftC()
        => Assert.Equal(TerminalShortcut.None,
                        Resolve(TerminalShortcuts.VkC, ctrl: true, shift: true, rightAlt: true));

    [Fact]
    public void RightAltAlone_IsNotAShortcutEither()
    {
        // A layout without AltGr: right Alt is a plain Alt, and Alt+C is nobody's shortcut.
        Assert.Equal(TerminalShortcut.None, Resolve(TerminalShortcuts.VkC, rightAlt: true));
    }

    [Fact]
    public void LeftAltIsNotConsidered_SoCtrlCKeepsWorkingWhileAltIsHeld()
    {
        // Only the *right* Alt is excluded. Nothing reports left Alt here, and excluding both
        // would break Ctrl+C for anyone resting a thumb on the left Alt.
        Assert.Equal(TerminalShortcut.CopyOrInterrupt, Resolve(TerminalShortcuts.VkC, ctrl: true));
    }

    // -- Tab --------------------------------------------------------------

    [Fact]
    public void Tab_IsForwardedToTheShell()
        => Assert.Equal(TerminalShortcut.ForwardTab, Resolve(TerminalShortcuts.VkTab));

    [Fact]
    public void ShiftTab_IsStillForwarded()
        => Assert.Equal(TerminalShortcut.ForwardTab, Resolve(TerminalShortcuts.VkTab, shift: true));

    [Fact]
    public void CtrlTab_SelectsTheNextSession()
        => Assert.Equal(TerminalShortcut.NextSession,
                        Resolve(TerminalShortcuts.VkTab, ctrl: true));

    [Fact]
    public void CtrlShiftTab_SelectsThePreviousSession()
        => Assert.Equal(TerminalShortcut.PreviousSession,
                        Resolve(TerminalShortcuts.VkTab, ctrl: true, shift: true));

    [Fact]
    public void AltGrTab_IsAPlainTab()
    {
        // The Ctrl bit here belongs to the layout, not to a key the user pressed -- so this
        // must not switch sessions.
        Assert.Equal(TerminalShortcut.ForwardTab,
                     Resolve(TerminalShortcuts.VkTab, ctrl: true, rightAlt: true));
    }

    [Fact]
    public void AltGrShiftTab_IsAPlainTab()
        => Assert.Equal(TerminalShortcut.ForwardTab,
                        Resolve(TerminalShortcuts.VkTab, ctrl: true, shift: true, rightAlt: true));

    // -- Dialog focus -----------------------------------------------------

    [Fact]
    public void CtrlC_IsLeftToATextBox()
    {
        // The rename dialog needs its own copy and paste.
        Assert.Equal(TerminalShortcut.None,
                     Resolve(TerminalShortcuts.VkC, ctrl: true, textInputHasFocus: true));
    }

    [Fact]
    public void CtrlV_IsLeftToATextBox()
        => Assert.Equal(TerminalShortcut.None,
                        Resolve(TerminalShortcuts.VkV, ctrl: true, textInputHasFocus: true));

    [Fact]
    public void Tab_IsLeftToATextBox()
    {
        // This guard used to be redundant, because Tab was gated on terminal focus as well.
        // It is now the only thing keeping Tab out of the rename dialog's text box.
        Assert.Equal(TerminalShortcut.None,
                     Resolve(TerminalShortcuts.VkTab, textInputHasFocus: true));
    }

    [Fact]
    public void CtrlTab_IsLeftToATextBox()
        => Assert.Equal(TerminalShortcut.None,
                        Resolve(TerminalShortcuts.VkTab, ctrl: true, textInputHasFocus: true));

    // -- Virtual-key codes ------------------------------------------------

    [Fact]
    public void VirtualKeyCodesMatchWin32()
    {
        // Wrong constants would fail silently: the shortcut would simply never fire.
        Assert.Equal(0x09, TerminalShortcuts.VkTab);
        Assert.Equal(0x10, TerminalShortcuts.VkShift);
        Assert.Equal(0x11, TerminalShortcuts.VkControl);
        Assert.Equal(0x43, TerminalShortcuts.VkC);
        Assert.Equal(0x56, TerminalShortcuts.VkV);
        Assert.Equal(0xA5, TerminalShortcuts.VkRightAlt);
    }
}
