namespace BetterTerminal.Services;

/// <summary>
/// Turns on directory reporting for the sessions this app starts.
///
/// A terminal cannot ask a shell where it is — the pipe only carries characters — so the
/// shell has to announce it, and no shell does by default. The usual answer is to tell users
/// to edit their PowerShell profile. This app does not: it injects the reporting hook through
/// the command line it already controls, so sessions report their directory out of the box
/// and nothing outside the app is modified.
///
/// Both hooks emit <b>OSC 9;9</b> (<c>ESC ] 9 ; 9 ; path ST</c>), the ConEmu/Windows Terminal
/// convention, which <see cref="OscCwdParser"/> reads back.
///
/// <para>Why two hooks: <c>pwsh</c> has
/// <c>SessionState.InvokeCommand.LocationChangedAction</c>, an event that fires on every
/// location change and leaves the user's prompt completely untouched. Windows PowerShell 5.1
/// does not have that property at all — assigning it prints an error into the session — so
/// there the existing <c>prompt</c> function is wrapped instead, calling the original first so
/// a customised prompt (oh-my-posh, Starship) keeps working.</para>
///
/// <para>Both filter on the <c>FileSystem</c> provider: <c>cd HKLM:\Software</c> is a valid
/// PowerShell location but not a directory any shell could be restored into.</para>
/// </summary>
public static class ShellIntegration
{
    /// <summary>Emits the current location if it is a real directory. Shared by both hooks.</summary>
    private const string EmitCurrentLocation =
        "$l = $ExecutionContext.SessionState.Path.CurrentLocation; " +
        "if ($l.Provider.Name -eq 'FileSystem') { " +
        "[Console]::Write(([char]27) + ']9;9;' + $l.ProviderPath + ([char]27) + '\\') }";

    /// <summary>
    /// PowerShell 6+: subscribe to location changes, then report once for the starting
    /// directory — the event only fires on a change, so without this a session that is never
    /// navigated would report nothing.
    /// </summary>
    public const string PwshHook =
        "$ExecutionContext.SessionState.InvokeCommand.LocationChangedAction = { param($s,$e) " +
        "$l = $e.SessionState.Path.CurrentLocation; " +
        "if ($l.Provider.Name -eq 'FileSystem') { " +
        "[Console]::Write(([char]27) + ']9;9;' + $l.ProviderPath + ([char]27) + '\\') } }; " +
        EmitCurrentLocation;

    /// <summary>
    /// Windows PowerShell 5.1: wrap <c>prompt</c>, keeping whatever the user's profile set up.
    /// Reporting on every prompt also covers the starting directory.
    /// </summary>
    public const string WindowsPowerShellHook =
        "$global:__btInnerPrompt = $function:prompt; " +
        "function global:prompt { $t = & $global:__btInnerPrompt; " +
        EmitCurrentLocation + "; $t }";
}
