namespace BetterTerminal.Services;

/// <summary>What a key press means to the terminal, once the modifiers are understood.</summary>
public enum TerminalShortcut
{
    /// <summary>Let WPF and the terminal control have the key.</summary>
    None,

    /// <summary>Write a tab into the shell instead of moving WPF focus.</summary>
    ForwardTab,

    /// <summary>Show the next session. Tab's navigation role, moved onto Ctrl+Tab.</summary>
    NextSession,

    /// <summary>Show the previous session.</summary>
    PreviousSession,

    /// <summary>Copy the selection, or send an interrupt when there is none.</summary>
    CopyOrInterrupt,

    /// <summary>Copy the selection, and do nothing when there is none.</summary>
    CopyOnly,

    /// <summary>Write the clipboard's text into the shell.</summary>
    Paste,
}

/// <summary>
/// Turns a key press plus the state of the modifier keys into the shortcut it means.
///
/// Pure on purpose: the interesting part is the modifier arithmetic, which is wrong in ways
/// that only show up on some keyboard layouts, and which cannot be exercised through an
/// <c>HwndSource</c> hook. The view reads the key state and performs the result; everything
/// that decides *which* shortcut it is lives here.
/// </summary>
public static class TerminalShortcuts
{
    public const int VkTab      = 0x09;
    public const int VkShift    = 0x10;
    public const int VkControl  = 0x11;
    public const int VkC        = 0x43;
    public const int VkV        = 0x56;
    public const int VkAlt      = 0x12;   // VK_MENU, either Alt
    public const int VkLeftAlt  = 0xA4;   // VK_LMENU
    public const int VkRightAlt = 0xA5;   // VK_RMENU

    /// <param name="virtualKey">The <c>WM_KEYDOWN</c> virtual-key code.</param>
    /// <param name="ctrlDown">Either Ctrl key is down — <b>including</b> the one AltGr fakes.</param>
    /// <param name="shiftDown">Either Shift key is down.</param>
    /// <param name="rightAltDown">The right Alt key is down, which on many layouts means AltGr.</param>
    /// <param name="textInputHasFocus">A WPF text box has focus — a dialog is taking input.</param>
    public static TerminalShortcut Resolve(
        int  virtualKey,
        bool ctrlDown,
        bool shiftDown,
        bool rightAltDown,
        bool textInputHasFocus)
    {
        // Windows has no AltGr key. On layouts that use one — Polish, German, French and most
        // others outside the US — the keyboard reports AltGr as *left Ctrl plus right Alt*, so
        // asking only "is Ctrl down" cannot tell AltGr+C from Ctrl+C. Taking the Ctrl bit at
        // face value turns every AltGr character into a shortcut: on a Polish layout AltGr+C
        // is "ć", and it would send an interrupt, or silently overwrite the clipboard when
        // text happens to be selected.
        //
        // The cost is that a deliberate Ctrl+RightAlt+C stops counting as Ctrl+C. Nothing can
        // be done about that — it is the same key state AltGr produces, and Windows itself
        // cannot distinguish them either.
        bool ctrl = ctrlDown && !rightAltDown;

        // Tab belongs to the shell, unconditionally. It used to be claimed only while a
        // terminal held focus, but focus inside an HwndHost cannot be tracked reliably -- the
        // same reason paste never trusted it -- so every path that left focus on the sidebar
        // or a button turned Tab back into WPF focus traversal. The terminal is the only
        // thing in this window that wants a Tab, so there is nothing to arbitrate.
        //
        // Ctrl+Tab is the replacement for the traversal that is being taken away: it cycles
        // sessions. AltGr+Tab stays a plain Tab, because the Ctrl bit there belongs to the
        // layout rather than to a key the user pressed.
        if (virtualKey == VkTab)
        {
            if (textInputHasFocus) return TerminalShortcut.None;

            if (ctrl)
                return shiftDown ? TerminalShortcut.PreviousSession : TerminalShortcut.NextSession;

            return TerminalShortcut.ForwardTab;
        }

        if (!ctrl || textInputHasFocus) return TerminalShortcut.None;

        return virtualKey switch
        {
            VkC => shiftDown ? TerminalShortcut.CopyOnly : TerminalShortcut.CopyOrInterrupt,
            VkV => TerminalShortcut.Paste,
            _   => TerminalShortcut.None,
        };
    }
}
