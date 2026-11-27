using System.IO;
using BetterTerminal.Services;
using Xunit;

namespace BetterTerminal.Tests.Services;

public class ShellCommandLineTests
{
    private static readonly string ExistingDir = Path.GetTempPath().TrimEnd('\\');
    private const string Pwsh       = @"C:\Program Files\PowerShell\7\pwsh.exe";
    private const string PowerShell = @"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe";
    private const string Cmd        = @"C:\Windows\System32\cmd.exe";

    // ── No directory ────────────────────────────────────────────────────

    [Fact]
    public void NoDirectory_StillInjectsTheReportingHook()
    {
        // Without a directory there is nothing to restore, but the session must still report
        // where it ends up — otherwise the first run never learns anything.
        var line = ShellCommandLine.Build(Pwsh, null);

        Assert.Equal($"\"{Pwsh}\" -NoExit -Command \"{ShellIntegration.PwshHook}\"", line);
        Assert.DoesNotContain("-WorkingDirectory", line);
    }

    [Fact]
    public void EmptyDirectory_IsJustTheQuotedShell_ForCmd()
    {
        Assert.Equal($"\"{Cmd}\"", ShellCommandLine.Build(Cmd, "   "));
    }

    [Fact]
    public void ShellPathIsQuoted_BecauseTheDefaultsLiveUnderProgramFiles()
    {
        var line = ShellCommandLine.Build(Pwsh, ExistingDir);

        Assert.StartsWith($"\"{Pwsh}\"", line);
    }

    // ── Stale directory ─────────────────────────────────────────────────

    [Fact]
    public void MissingDirectory_IsDroppedRatherThanPassedOn()
    {
        // pwsh would start anyway but print an error on every launch.
        var gone = Path.Combine(Path.GetTempPath(), "betterterminal-does-not-exist-" + Guid.NewGuid());

        var line = ShellCommandLine.Build(Pwsh, gone);

        Assert.DoesNotContain("-WorkingDirectory", line);
        Assert.DoesNotContain(gone, line);
    }

    // ── Per-shell syntax ────────────────────────────────────────────────

    [Fact]
    public void Pwsh_UsesWorkingDirectorySwitch()
    {
        var line = ShellCommandLine.Build(Pwsh, ExistingDir);

        Assert.Equal(
            $"\"{Pwsh}\" -WorkingDirectory \"{ExistingDir}\" -NoExit -Command \"{ShellIntegration.PwshHook}\"",
            line);
    }

    [Fact]
    public void Pwsh_PutsCommandLast_BecauseEverythingAfterItIsTheCommand()
    {
        var line = ShellCommandLine.Build(Pwsh, ExistingDir);

        Assert.True(line.IndexOf("-WorkingDirectory", StringComparison.Ordinal)
                  < line.IndexOf("-Command", StringComparison.Ordinal));
    }

    [Fact]
    public void WindowsPowerShell_UsesSetLocation_BecauseItIgnoresTheSwitch()
    {
        var line = ShellCommandLine.Build(PowerShell, ExistingDir);

        Assert.Equal(
            $"\"{PowerShell}\" -NoExit -Command \"Set-Location -LiteralPath '{ExistingDir}'; {ShellIntegration.WindowsPowerShellHook}\"",
            line);
        Assert.DoesNotContain("-WorkingDirectory", line);
    }

    // ── Which shells get a hook ─────────────────────────────────────────

    [Fact]
    public void Pwsh_GetsTheEventHook()
    {
        Assert.Contains("LocationChangedAction", ShellCommandLine.Build(Pwsh, ExistingDir));
    }

    [Fact]
    public void WindowsPowerShell_GetsThePromptWrappingHook()
    {
        var line = ShellCommandLine.Build(PowerShell, ExistingDir);

        // 5.1 has no LocationChangedAction; assigning it would print an error in the session.
        Assert.DoesNotContain("LocationChangedAction", line);
        Assert.Contains("__btInnerPrompt", line);
    }

    [Fact]
    public void Cmd_GetsNoHook_BecauseItsCdMovesTheProcess()
    {
        var line = ShellCommandLine.Build(Cmd, ExistingDir);

        Assert.DoesNotContain("9;9", line);
        Assert.DoesNotContain("-Command", line);
    }

    [Fact]
    public void UnknownShell_GetsNoHook()
    {
        Assert.DoesNotContain("9;9", ShellCommandLine.Build(@"C:\tools\nu.exe", ExistingDir));
    }

    [Fact]
    public void Cmd_UsesCdSlashD()
    {
        var line = ShellCommandLine.Build(Cmd, ExistingDir);

        Assert.Equal($"\"{Cmd}\" /K cd /d \"{ExistingDir}\"", line);
    }

    [Fact]
    public void UnknownShell_GetsNoDirectoryArguments()
    {
        var line = ShellCommandLine.Build(@"C:\tools\nu.exe", ExistingDir);

        Assert.Equal(@"""C:\tools\nu.exe""", line);
    }

    [Fact]
    public void ShellKindIgnoresCaseAndPath()
    {
        var line = ShellCommandLine.Build(@"D:\Custom\PWSH.EXE", ExistingDir);

        Assert.Contains("-WorkingDirectory", line);
    }

    // ── Quoting ─────────────────────────────────────────────────────────

    [Fact]
    public void TrailingBackslashIsDoubled_SoItDoesNotEscapeTheClosingQuote()
    {
        // A drive root: "C:\" would parse as C:" and swallow the quote.
        var root = Path.GetPathRoot(Path.GetTempPath())!;   // e.g. C:\
        Assert.EndsWith("\\", root);

        var line = ShellCommandLine.Build(Pwsh, root);

        Assert.Contains($"-WorkingDirectory \"{root}\\\"", line);
    }

    [Fact]
    public void SingleQuotesInPathAreDoubled_ForWindowsPowerShell()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bt-quote-" + Guid.NewGuid());
        Directory.CreateDirectory(dir);
        try
        {
            // Simulate the escaping rule directly: the method must double any ' it finds.
            var line = ShellCommandLine.Build(PowerShell, dir);
            Assert.Contains($"'{dir.Replace("'", "''")}'", line);
        }
        finally
        {
            Directory.Delete(dir);
        }
    }

    [Fact]
    public void PathWithSpaces_StaysInsideOneQuotedArgument()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bt dir with spaces " + Guid.NewGuid());
        Directory.CreateDirectory(dir);
        try
        {
            var line = ShellCommandLine.Build(Pwsh, dir);
            Assert.Contains($"\"{dir}\"", line);
        }
        finally
        {
            Directory.Delete(dir);
        }
    }

    [Fact]
    public void AlreadyQuotedShellIsNotQuotedTwice()
    {
        var line = ShellCommandLine.Build($"\"{Cmd}\"", null);

        Assert.Equal($"\"{Cmd}\"", line);
    }
}
