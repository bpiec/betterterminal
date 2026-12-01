using System.Runtime.InteropServices;
using System.Windows;

namespace BetterTerminal.Services;

/// <summary>
/// Copy and paste that cannot take the app down with them.
///
/// <para>The Windows clipboard is a single system-wide resource opened exclusively: a process
/// calls <c>OpenClipboard</c>, does its work and closes it again. While somebody else holds it
/// open — a clipboard manager, Teams, an RDP session, occasionally Explorer itself — every
/// other caller is refused with <c>CLIPBRD_E_CANT_OPEN</c> (0x800401D0). There is no way to ask
/// first and no lock to wait on; the call simply fails.</para>
///
/// <para><b>Why this class exists at all.</b> Copy and paste are reached from
/// <c>MainWindow.OnThreadPreprocessMessage</c>, a <c>ComponentDispatcher</c> hook that runs
/// inside the Win32 message pump. An exception thrown there is not caught by anything: it
/// unwinds through the dispatcher and terminates the process. So a clipboard held open for a
/// moment by another app turned Ctrl+C into a crash that also lost the workspace, because the
/// kill skips <c>Closing</c> and nothing gets saved.</para>
///
/// <para><b>Why there is no retry loop here.</b> WPF already has one. <c>Clipboard.SetText</c>
/// (via <c>Flush</c>) and <c>Clipboard.GetText</c> each retry the OLE call ten times at 100 ms
/// intervals before throwing, so by the time an exception arrives the clipboard has been
/// unavailable for a full second. A second loop on top would add nothing but another second of
/// a frozen window — WPF's loop does not pump messages while it sleeps, so the app is already
/// unresponsive for the duration. Giving up is the honest answer.</para>
///
/// <para><b>Failure is silent, deliberately.</b> There is no status bar to report into, and a
/// dialog in front of a terminal over a lost copy would be worse than the lost copy. The
/// caller sees <c>false</c> / <c>null</c> and does nothing; the user presses Ctrl+C again.</para>
///
/// <para>Only <see cref="ExternalException"/> is swallowed — the base of
/// <see cref="COMException"/>, which is what a failed clipboard HRESULT becomes. Anything else
/// propagates, because a bug in this app should still be visible.</para>
/// </summary>
public static class ClipboardAccess
{
    /// <summary>
    /// Puts <paramref name="text"/> on the clipboard, returning whether it got there.
    ///
    /// Empty input is refused without touching the clipboard, so a "copy" with nothing
    /// selected cannot wipe what is already on it.
    /// </summary>
    public static bool TrySetText(string? text) => TrySetText(text, Clipboard.SetText);

    /// <summary>
    /// Testable core of <see cref="TrySetText(string?)"/>: the real
    /// <c>Clipboard.SetText</c> needs an STA thread and would clobber the clipboard of
    /// whoever is running the tests, so the setter is a parameter.
    /// </summary>
    public static bool TrySetText(string? text, Action<string> setText)
    {
        if (string.IsNullOrEmpty(text)) return false;

        try
        {
            setText(text);
            return true;
        }
        catch (ExternalException)
        {
            // Held by another process. Nothing to do and nothing worth saying.
            return false;
        }
    }

    /// <summary>
    /// Reads text off the clipboard, or null if there is none or it could not be read.
    ///
    /// An empty clipboard and an unreadable one are deliberately the same answer: the caller
    /// writes the result into a shell, and both cases mean "write nothing".
    /// </summary>
    public static string? TryGetText() => TryGetText(Clipboard.GetText);

    /// <summary>Testable core of <see cref="TryGetText()"/>; see <see cref="TrySetText(string?, Action{string})"/>.</summary>
    public static string? TryGetText(Func<string> getText)
    {
        try
        {
            var text = getText();
            return string.IsNullOrEmpty(text) ? null : text;
        }
        catch (ExternalException)
        {
            return null;
        }
    }
}
