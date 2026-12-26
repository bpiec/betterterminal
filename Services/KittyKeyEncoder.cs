namespace BetterTerminal.Services;

/// <summary>
/// Encodes a key press the way the Kitty keyboard protocol asks for under flag 1
/// ("disambiguate escape codes"): <c>CSI codepoint ; modifiers u</c>.
///
/// <para>Returns null for every key whose encoding flag 1 does not change: plain text, AltGr
/// characters, unmodified Enter / Tab / Backspace, arrows, F-keys. Those keep going to the
/// terminal control, which owns dead keys, IME and the legacy tables. With flag 1 off
/// everything is null, so an application that never enables the protocol sees no difference.</para>
///
/// <para>Pure for the same reason as <see cref="TerminalShortcuts"/>: key state reaches the app
/// through a message hook that no test can drive.</para>
/// </summary>
public static class KittyKeyEncoder
{
    private const int VkBack     = 0x08;
    private const int VkReturn   = 0x0D;
    private const int VkEscape   = 0x1B;
    private const int VkSpace    = 0x20;
    private const int VkNumpad0  = 0x60;
    private const int VkMultiply = 0x6A;
    private const int VkDivide   = 0x6F;

    /// <param name="flags">The active flags, from <see cref="KittyKeyboardState.ActiveFlags"/>.</param>
    /// <param name="virtualKey">The virtual-key code of the message.</param>
    /// <param name="unshifted">
    /// The character the key gives with no modifiers in the current layout, or '\0' when it
    /// gives none (function keys, modifiers, dead keys).
    /// </param>
    /// <param name="extended">
    /// The message's extended-key bit, which is all that separates keypad Enter from Enter and
    /// the arrow keys from the keypad's.
    /// </param>
    /// <param name="ctrlDown">Either Ctrl key is down, <b>including</b> the one AltGr fakes.</param>
    /// <param name="ctrlAltTypesText">
    /// With Ctrl and Alt down, the layout gives a character for this key. Windows treats left
    /// Ctrl+Alt as AltGr, so on a Polish layout Ctrl+Alt+A is "ą" and must stay text.
    /// </param>
    public static string? Encode(
        int  flags,
        int  virtualKey,
        char unshifted,
        bool extended,
        bool ctrlDown,
        bool shiftDown,
        bool leftAltDown,
        bool rightAltDown,
        bool ctrlAltTypesText)
    {
        if ((flags & KittyKeyboardState.DisambiguateEscapeCodes) == 0) return null;

        // Ctrl plus right Alt is how Windows reports AltGr (see TerminalShortcuts), and AltGr
        // types characters.
        if (ctrlDown && rightAltDown) return null;

        bool alt = leftAltDown || rightAltDown;
        if (ctrlDown && alt && ctrlAltTypesText) return null;

        int modifiers = 1 + (shiftDown ? 1 : 0) + (alt ? 2 : 0) + (ctrlDown ? 4 : 0);

        switch (virtualKey)
        {
            case VkEscape:
                return Csi(27, modifiers);

            case VkReturn when extended:
                return Csi(57414, modifiers);

            // Bare Enter, Tab and Backspace stay legacy so that a shell remains usable after
            // an application dies without popping its flags.
            case VkReturn:
                return modifiers == 1 ? null : Csi(13, modifiers);

            case VkBack:
                return modifiers == 1 ? null : Csi(127, modifiers);

            case TerminalShortcuts.VkTab:
                return modifiers switch
                {
                    1 => null,
                    2 => "\x1b[Z",
                    _ => Csi(9, modifiers),
                };

            // Alt+Space opens the window menu, and like Alt+F4 it belongs to Windows.
            case VkSpace when alt && !ctrlDown:
                return null;
        }

        bool producesText = !alt && !ctrlDown;

        if (KeypadCode(virtualKey, extended) is var (code, isText))
        {
            // Alt plus keypad digits is how Windows enters a character by its code.
            if (alt && !ctrlDown) return null;

            return isText && producesText ? null : Csi(code, modifiers);
        }

        if (producesText || unshifted <= ' ' && virtualKey != VkSpace || unshifted == '\x7f')
            return null;

        return Csi(char.ToLowerInvariant(unshifted), modifiers);
    }

    private static string Csi(int code, int modifiers)
        => modifiers == 1 ? $"\x1b[{code}u" : $"\x1b[{code};{modifiers}u";

    /// <summary>
    /// The protocol's own code for a keypad key, and whether the key types a character. With
    /// Num Lock off the keypad sends the navigation keys' virtual codes without the extended bit.
    /// </summary>
    private static (int Code, bool IsText)? KeypadCode(int virtualKey, bool extended)
    {
        if (virtualKey is >= VkNumpad0 and < VkMultiply)
            return (57399 + virtualKey - VkNumpad0, true);

        if (virtualKey is >= VkMultiply and <= VkDivide)
            return (virtualKey switch
            {
                0x6A => 57411,   // *
                0x6B => 57413,   // +
                0x6C => 57416,   // separator
                0x6D => 57412,   // -
                0x6E => 57409,   // decimal
                _    => 57410,   // /
            }, true);

        if (extended) return null;

        return virtualKey switch
        {
            0x25 => (57417, false),   // Left
            0x27 => (57418, false),   // Right
            0x26 => (57419, false),   // Up
            0x28 => (57420, false),   // Down
            0x21 => (57421, false),   // Page Up
            0x22 => (57422, false),   // Page Down
            0x24 => (57423, false),   // Home
            0x23 => (57424, false),   // End
            0x2D => (57425, false),   // Insert
            0x2E => (57426, false),   // Delete
            _    => null,
        };
    }
}
