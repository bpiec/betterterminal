using System.IO;

namespace BetterTerminal.Services;

/// <summary>
/// Picks the best available interactive shell on this machine.
/// Priority: PowerShell 7 (pwsh) → Windows PowerShell → cmd.
/// </summary>
public static class ShellLocator
{
    /// <summary>
    /// Keeps <paramref name="preferred"/> — a shell path restored from a saved session — when
    /// it is still usable, and otherwise falls back to <see cref="Resolve"/>. A stored path can
    /// go stale: the workspace file lives in roaming AppData and may arrive on a machine where
    /// that shell is not installed, or PowerShell may simply have been removed. Without this
    /// the session comes back as a dead terminal with no process in it.
    ///
    /// A bare name such as <c>cmd.exe</c> is left alone: the OS resolves it through PATH, and
    /// replacing it would silently turn a cmd session into a PowerShell one.
    /// </summary>
    public static string ResolveOrFallback(string? preferred)
    {
        if (string.IsNullOrWhiteSpace(preferred)) return Resolve();

        bool hasDirectory = !string.IsNullOrEmpty(Path.GetDirectoryName(preferred));
        if (!hasDirectory) return preferred;

        return File.Exists(preferred) ? preferred : Resolve();
    }

    public static string Resolve()
    {
        // 1. PowerShell 7 — look on PATH
        string? pwsh = FindOnPath("pwsh.exe");
        if (pwsh is not null) return pwsh;

        // 2. Windows PowerShell — fixed location
        string ps1 = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.System),
            @"WindowsPowerShell\v1.0\powershell.exe");
        if (File.Exists(ps1)) return ps1;

        // 3. cmd.exe — always present
        return "cmd.exe";
    }

    private static string? FindOnPath(string exe)
    {
        string? pathVar = Environment.GetEnvironmentVariable("PATH");
        if (pathVar is null) return null;

        foreach (string dir in pathVar.Split(';'))
        {
            string full = Path.Combine(dir.Trim(), exe);
            if (File.Exists(full)) return full;
        }
        return null;
    }
}
