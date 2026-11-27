using System.IO;

namespace BetterTerminal.Services;

/// <summary>
/// Builds the command line handed to <c>EasyTerminalControl.StartupCommandLine</c>.
///
/// It does two things, both of which have to be shell-specific: it restores the session's
/// directory, and it injects the directory-reporting hook from <see cref="ShellIntegration"/>
/// so the session can be saved where it ends up.
///
/// The control exposes no working-directory property — only a single command-line string —
/// so a restored session's directory has to be expressed as shell arguments, and every shell
/// spells that differently:
///
/// <list type="bullet">
///   <item><c>pwsh</c> (7+) understands <c>-WorkingDirectory</c>.</item>
///   <item><c>powershell.exe</c> (5.1) does <b>not</b>: it accepts the switch and silently
///         ignores it, starting in the parent's directory, so it needs
///         <c>-NoExit -Command "Set-Location ..."</c> instead.</item>
///   <item><c>cmd.exe</c> needs <c>/K cd /d</c>.</item>
/// </list>
/// </summary>
public static class ShellCommandLine
{
    /// <summary>
    /// Returns the command line that starts <paramref name="shell"/>, in
    /// <paramref name="workingDirectory"/> when one is given and still exists.
    ///
    /// A directory that has since been deleted is ignored rather than passed through: the
    /// shell would start anyway, but greet the user with an error on every launch.
    /// An unrecognised shell gets no directory arguments, because guessing its syntax
    /// would more likely produce a broken command line than a working one.
    /// </summary>
    public static string Build(string shell, string? workingDirectory)
    {
        string quotedShell = Quote(shell);
        string? directory  = UsableDirectory(workingDirectory);

        // Inside double quotes, a trailing backslash would escape the closing quote
        // ("C:\" parses as C:"), so a run of them at the end is doubled.
        string? quotable = directory is null ? null : EscapeTrailingBackslashes(directory);

        return ShellKind(shell) switch
        {
            // -Command must come last: pwsh treats everything after it as the command.
            Kind.Pwsh => directory is null
                ? $"{quotedShell} -NoExit -Command \"{ShellIntegration.PwshHook}\""
                : $"{quotedShell} -WorkingDirectory \"{quotable}\" -NoExit -Command \"{ShellIntegration.PwshHook}\"",

            // 5.1 ignores -WorkingDirectory, so the directory change joins the same -Command.
            Kind.PowerShell => directory is null
                ? $"{quotedShell} -NoExit -Command \"{ShellIntegration.WindowsPowerShellHook}\""
                : $"{quotedShell} -NoExit -Command \"Set-Location -LiteralPath '{EscapeSingleQuotes(directory)}'; {ShellIntegration.WindowsPowerShellHook}\"",

            // cmd needs no hook: its cd moves the process, so ShellProcessInspector sees it.
            Kind.Cmd => directory is null
                ? quotedShell
                : $"{quotedShell} /K cd /d \"{quotable}\"",

            _ => quotedShell,
        };
    }

    /// <summary>
    /// The directory to start in, or null when there is none to use. A directory that has
    /// since been deleted is ignored rather than passed through: the shell would start anyway,
    /// but greet the user with an error on every launch.
    /// </summary>
    private static string? UsableDirectory(string? workingDirectory)
    {
        if (string.IsNullOrWhiteSpace(workingDirectory)) return null;
        if (!Directory.Exists(workingDirectory))         return null;

        return workingDirectory;
    }

    private enum Kind { Unknown, Pwsh, PowerShell, Cmd }

    private static Kind ShellKind(string shell) =>
        Path.GetFileNameWithoutExtension(shell).ToLowerInvariant() switch
        {
            "pwsh"       => Kind.Pwsh,
            "powershell" => Kind.PowerShell,
            "cmd"        => Kind.Cmd,
            _            => Kind.Unknown,
        };

    /// <summary>Quotes the executable path — the default shells live under "Program Files".</summary>
    private static string Quote(string path)
        => path.StartsWith('"') ? path : $"\"{EscapeTrailingBackslashes(path)}\"";

    private static string EscapeTrailingBackslashes(string value)
    {
        int trailing = 0;
        for (int i = value.Length - 1; i >= 0 && value[i] == '\\'; i--) trailing++;

        return trailing == 0 ? value : value + new string('\\', trailing);
    }

    /// <summary>PowerShell single-quoted strings escape a quote by doubling it.</summary>
    private static string EscapeSingleQuotes(string value) => value.Replace("'", "''");
}
