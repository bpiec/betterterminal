using System.Diagnostics;
using BetterTerminal.Services;
using Xunit;

namespace BetterTerminal.Tests.Services;

/// <summary>Runs a real shell with a real child, since the answer comes from Windows.</summary>
public class ShellChildProcessesTests
{
    private static Process StartShell(string arguments) => Process.Start(new ProcessStartInfo("cmd.exe", arguments)
    {
        UseShellExecute        = false,
        CreateNoWindow         = true,
        RedirectStandardInput  = true,
        RedirectStandardOutput = true,
    })!;

    [Fact]
    public void ReportsTheExitOfTheChild_WhileTheShellLivesOn()
    {
        // The inner cmd waits for a line; the outer one, kept by /K, outlives it.
        using var shell = StartShell("/Q /K cmd /Q /C \"echo ready& set /p x=\"");
        try
        {
            while (shell.StandardOutput.ReadLine() is { } line && !line.Contains("ready")) { }

            var exited = ShellChildProcesses.CaptureExit(shell.Id);
            Assert.NotNull(exited);
            Assert.False(exited());

            shell.StandardInput.WriteLine("done");
            Assert.True(SpinWait.SpinUntil(exited, TimeSpan.FromSeconds(10)));
            Assert.False(shell.HasExited);
        }
        finally
        {
            shell.Kill(entireProcessTree: true);
        }
    }

    [Fact]
    public void WithNoChildren_OnlyTheShellItselfCounts()
    {
        using var shell = StartShell("/Q /D /C \"echo ready& set /p x=\"");
        try
        {
            shell.StandardOutput.ReadLine();

            // CreateNoWindow gives the shell a conhost, which must not pass for a program.
            var exited = ShellChildProcesses.CaptureExit(shell.Id);
            Assert.NotNull(exited);
            Assert.False(exited());

            shell.StandardInput.WriteLine("done");
            Assert.True(SpinWait.SpinUntil(exited, TimeSpan.FromSeconds(10)));
        }
        finally
        {
            if (!shell.HasExited) shell.Kill(entireProcessTree: true);
        }
    }

    [Fact]
    public void AMissingProcess_CannotBeWatched()
        => Assert.Null(ShellChildProcesses.CaptureExit(int.MaxValue));
}
