using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using BetterTerminal.Services;
using Xunit;

namespace BetterTerminal.Tests.Services;

/// <summary>
/// The hooks are strings executed by a real shell, so a typo in them cannot be caught by the
/// compiler and would only show up as "directories stopped being restored". These tests run
/// the hooks for real and read the escape sequences back out.
/// </summary>
public class ShellIntegrationTests
{
    private const char Esc = '\x1b';

    // ── The hooks actually run ──────────────────────────────────────────

    [Fact]
    public void PwshHook_ReportsTheStartingDirectoryAndEveryChange()
    {
        var start = Path.GetTempPath().TrimEnd('\\');
        var moveTo = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

        var reported = RunHook("pwsh.exe", ShellIntegration.PwshHook, start, $"Set-Location -LiteralPath '{moveTo}'");

        Assert.Contains(start,  reported, StringComparer.OrdinalIgnoreCase);
        Assert.Contains(moveTo, reported, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void WindowsPowerShellHook_ReportsTheStartingDirectoryAndEveryChange()
    {
        // 5.1 has no LocationChangedAction, hence the separate prompt-wrapping hook.
        var shell  = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.System),
            @"WindowsPowerShell\v1.0\powershell.exe");
        Assert.True(File.Exists(shell), "Windows PowerShell is expected on every Windows install");

        var start  = Path.GetTempPath().TrimEnd('\\');
        var moveTo = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

        var reported = RunHook(shell, ShellIntegration.WindowsPowerShellHook, start, $"Set-Location -LiteralPath '{moveTo}'");

        Assert.Contains(start,  reported, StringComparer.OrdinalIgnoreCase);
        Assert.Contains(moveTo, reported, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void Hooks_StayQuietOnNonFileSystemLocations()
    {
        // "cd HKLM:\Software" is a valid PowerShell location but not a directory a shell can
        // be restored into, so it must not be reported.
        var start = Path.GetTempPath().TrimEnd('\\');

        var reported = RunHook("pwsh.exe", ShellIntegration.PwshHook, start, "Set-Location HKLM:\\SOFTWARE");

        Assert.DoesNotContain(reported, path => path.Contains("HKLM", StringComparison.OrdinalIgnoreCase));
        Assert.All(reported, path => Assert.True(path.Length > 1 && path[1] == ':', $"not a drive path: {path}"));
    }

    [Fact]
    public void PwshHook_LeavesTheUsersPromptAlone()
    {
        // Variant A hooks an event rather than replacing prompt, so a custom prompt survives.
        var start  = Path.GetTempPath().TrimEnd('\\');
        var output = RunHookRaw("pwsh.exe", ShellIntegration.PwshHook, start,
            "function prompt { 'MY-OWN-PROMPT> ' }", "Set-Location -LiteralPath 'C:\\Windows'");

        Assert.Contains("MY-OWN-PROMPT", output);
        Assert.Contains($"{Esc}]9;9;", output);
    }

    [Fact]
    public void WindowsPowerShellHook_KeepsTheUsersPromptOutput()
    {
        var shell = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.System),
            @"WindowsPowerShell\v1.0\powershell.exe");
        var start = Path.GetTempPath().TrimEnd('\\');

        // The wrapper must call the original prompt, not replace it.
        var output = RunHookRaw(shell, ShellIntegration.WindowsPowerShellHook, start,
            "function prompt { 'WRAPPED-PROMPT> ' }", "Set-Location -LiteralPath 'C:\\Windows'");

        Assert.Contains("WRAPPED-PROMPT", output);
    }

    [Fact]
    public void Hooks_WriteNothingToStandardError()
    {
        // An unsupported property or a syntax error would surface as red text in the session.
        Assert.Empty(RunHookStdErr("pwsh.exe", ShellIntegration.PwshHook).Trim());
    }

    [Fact]
    public void WindowsPowerShellHook_WritesNothingToStandardError()
    {
        var shell = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.System),
            @"WindowsPowerShell\v1.0\powershell.exe");

        Assert.Empty(RunHookStdErr(shell, ShellIntegration.WindowsPowerShellHook).Trim());
    }

    // ── Helpers ─────────────────────────────────────────────────────────

    private static List<string> RunHook(string shell, string hook, string startIn, params string[] commands)
    {
        var output = RunHookRaw(shell, hook, startIn, commands);

        var matches = Regex.Matches(output, $"{Regex.Escape($"{Esc}]9;9;")}([^{Esc}\x07]*)");
        return matches.Select(m => m.Groups[1].Value).ToList();
    }

    private static string RunHookRaw(string shell, string hook, string startIn, params string[] commands)
    {
        using var process = StartShell(shell, hook, startIn, redirectError: false);

        foreach (var command in commands)
        {
            process.StandardInput.WriteLine(command);
            process.StandardInput.Flush();
            Thread.Sleep(400);
        }

        process.StandardInput.Close();
        string output = process.StandardOutput.ReadToEnd();
        Finish(process);
        return output;
    }

    private static string RunHookStdErr(string shell, string hook)
    {
        using var process = StartShell(shell, hook, Path.GetTempPath().TrimEnd('\\'), redirectError: true);

        process.StandardInput.WriteLine("Set-Location -LiteralPath 'C:\\Windows'");
        process.StandardInput.Flush();
        Thread.Sleep(600);
        process.StandardInput.Close();

        _ = process.StandardOutput.ReadToEnd();
        string error = process.StandardError.ReadToEnd();
        Finish(process);
        return error;
    }

    private static Process StartShell(string shell, string hook, string startIn, bool redirectError)
        => Process.Start(new ProcessStartInfo(shell, $"-NoLogo -NoExit -Command \"{hook}\"")
        {
            WorkingDirectory       = startIn,
            UseShellExecute        = false,
            CreateNoWindow         = true,
            RedirectStandardInput  = true,
            RedirectStandardOutput = true,
            RedirectStandardError  = redirectError,
        })!;

    private static void Finish(Process process)
    {
        try
        {
            if (!process.WaitForExit(2000) && !process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
            // Already gone.
        }
    }
}
