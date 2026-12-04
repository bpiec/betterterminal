namespace BetterTerminal.ViewModels;

/// <summary>
/// What a sidebar row's status colour is reporting. One value, not two flags, because the
/// interesting part is the <i>precedence</i> between them, and that rule belongs somewhere a
/// test can reach: see <see cref="SessionViewModel.Status"/>.
///
/// <para>Note what the colours no longer mean. Until this existed, green meant "output arrived
/// in the last 500 ms" and red was simply the absence of that, so a session sitting idle at a
/// prompt was red and the pair reported liveness. Red now reports something the user cares
/// about rather than something the process is doing: output they have not looked at.</para>
/// </summary>
public enum SessionStatus
{
    /// <summary>
    /// Nothing to report — everything the session has printed has been on screen in front of
    /// the user. Green, and the state a quiet session settles into.
    /// </summary>
    Seen,

    /// <summary>
    /// Output arrived while the user was not looking at this session: another session was on
    /// screen, or this window was in the background or minimized. Red, until they look.
    /// </summary>
    Unseen,

    /// <summary>
    /// Output is arriving right now (within the idle window). Yellow, and it outranks
    /// <see cref="Unseen"/>: while a hidden session is still working, "it is working" is the
    /// more useful of the two facts, and "you have not seen the result" is still true the
    /// moment it stops.
    /// </summary>
    Busy,
}
