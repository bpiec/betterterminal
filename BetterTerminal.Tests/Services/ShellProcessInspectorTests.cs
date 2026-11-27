using System.Diagnostics;
using System.IO;
using BetterTerminal.Services;
using Xunit;

namespace BetterTerminal.Tests.Services;

public class ShellProcessInspectorTests
{
    // ── The canary ──────────────────────────────────────────────────────

    /// <summary>
    /// Reading a working directory relies on undocumented PEB layout, so this test exists to
    /// fail loudly the day Windows, the runtime or process hardening breaks it. If it goes
    /// red, sessions silently stop reopening where they were — the feature does not crash,
    /// it just quietly does nothing, which is exactly why it needs a canary.
    /// </summary>
    [Fact]
    public void ReadsTheCurrentProcessWorkingDirectory()
    {
        var actual = ShellProcessInspector.GetWorkingDirectory(Environment.ProcessId);

        Assert.NotNull(actual);
        Assert.Equal(
            Environment.CurrentDirectory.TrimEnd('\\'),
            actual!.TrimEnd('\\'),
            ignoreCase: true);
    }

    [Fact]
    public void FollowsTheCurrentProcessWhenItChangesDirectory()
    {
        var original = Environment.CurrentDirectory;
        var target   = Path.GetTempPath().TrimEnd('\\');
        try
        {
            Environment.CurrentDirectory = target;

            var actual = ShellProcessInspector.GetWorkingDirectory(Environment.ProcessId);

            Assert.Equal(target, actual, ignoreCase: true);
        }
        finally
        {
            Environment.CurrentDirectory = original;
        }
    }

    // ── Another process ─────────────────────────────────────────────────

    [Fact]
    public void ReadsAnotherProcessWorkingDirectory()
    {
        var target = Path.GetTempPath().TrimEnd('\\');

        using var child = StartWaitingShell(target);
        try
        {
            var actual = ShellProcessInspector.GetWorkingDirectory(child.Id);

            Assert.Equal(target, actual, ignoreCase: true);
        }
        finally
        {
            Kill(child);
        }
    }

    [Fact]
    public void KeepsTheTrailingSeparatorOfADriveRoot()
    {
        // "C:" would mean "the current directory on drive C", not the root.
        var root = Path.GetPathRoot(Path.GetTempPath())!;   // e.g. C:\

        using var child = StartWaitingShell(root);
        try
        {
            var actual = ShellProcessInspector.GetWorkingDirectory(child.Id);

            Assert.Equal(root, actual, ignoreCase: true);
            Assert.EndsWith("\\", actual);
        }
        finally
        {
            Kill(child);
        }
    }

    // ── The limitation, pinned down ─────────────────────────────────────

    /// <summary>
    /// Characterises what this can and cannot see, because the difference decides whether the
    /// feature is useful at all.
    ///
    /// PowerShell's Set-Location changes its provider location ($PWD) and deliberately leaves
    /// the process's Win32 current directory alone, so the PEB keeps reporting the directory
    /// the shell <i>started</i> in. cmd.exe's cd does change it. With pwsh as the default
    /// shell, restoring a session therefore reopens it where it was started, not where the
    /// user navigated to.
    ///
    /// If this test ever fails, PowerShell changed its behaviour and the feature just got
    /// better — fix the test and the docs.
    /// </summary>
    [Fact]
    public void PowerShellNavigationIsInvisible_ItOnlyReportsTheStartupDirectory()
    {
        var startIn   = Path.GetTempPath().TrimEnd('\\');
        var navigateTo = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        Assert.False(string.Equals(startIn, navigateTo, StringComparison.OrdinalIgnoreCase),
            "the two directories must differ for this test to mean anything");

        using var child = Process.Start(new ProcessStartInfo("pwsh.exe",
            $"-NoProfile -NoLogo -Command \"Set-Location -LiteralPath '{navigateTo}'; Start-Sleep 10\"")
        {
            WorkingDirectory = startIn,
            UseShellExecute  = false,
            CreateNoWindow   = true,
        })!;

        try
        {
            string? reported = null;
            for (int i = 0; i < 40 && reported is null && !child.HasExited; i++)
            {
                reported = ShellProcessInspector.GetWorkingDirectory(child.Id);
                if (reported is null) Thread.Sleep(50);
            }

            Assert.Equal(startIn, reported, ignoreCase: true);   // where it started
            Assert.False(string.Equals(navigateTo, reported, StringComparison.OrdinalIgnoreCase),
                "PowerShell navigation became visible to the process — the feature improved, update the docs");
        }
        finally
        {
            Kill(child);
        }
    }

    /// <summary>The counterpart: cmd.exe's cd does move the process, so there it works fully.</summary>
    [Fact]
    public void CmdNavigationIsVisible()
    {
        var startIn    = Path.GetTempPath().TrimEnd('\\');
        var navigateTo = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

        using var child = Process.Start(new ProcessStartInfo("cmd.exe")
        {
            WorkingDirectory      = startIn,
            UseShellExecute       = false,
            CreateNoWindow        = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
        })!;

        try
        {
            child.StandardInput.WriteLine($"cd /d \"{navigateTo}\"");
            child.StandardInput.Flush();

            string? reported = null;
            for (int i = 0; i < 40 && !child.HasExited; i++)
            {
                reported = ShellProcessInspector.GetWorkingDirectory(child.Id);
                if (string.Equals(reported, navigateTo, StringComparison.OrdinalIgnoreCase)) break;
                Thread.Sleep(50);
            }

            Assert.Equal(navigateTo, reported, ignoreCase: true);
        }
        finally
        {
            Kill(child);
        }
    }

    [Fact]
    public void UnknownProcessId_ReturnsNull()
    {
        // Process ids are multiples of 4; this one is deliberately invalid.
        Assert.Null(ShellProcessInspector.GetWorkingDirectory(-1));
    }

    [Fact]
    public void ExitedProcess_ReturnsNullRatherThanThrowing()
    {
        var child = StartWaitingShell(Path.GetTempPath().TrimEnd('\\'));
        int pid = child.Id;
        Kill(child);
        child.Dispose();

        var exception = Record.Exception(() => ShellProcessInspector.GetWorkingDirectory(pid));

        Assert.Null(exception);
    }

    // ── Pid extraction ──────────────────────────────────────────────────

    private sealed class ProcessWithIntPid  { public int  Pid => 4321; }
    private sealed class ProcessWithUIntPid { public uint Pid => 8765; }
    private sealed class ProcessWithoutPid  { public int  Other => 1; }

    [Fact]
    public void GetPid_ReadsTheProperty()
    {
        Assert.Equal(4321, ShellProcessInspector.GetPid(new ProcessWithIntPid()));
    }

    [Fact]
    public void GetPid_AcceptsUnsigned()
    {
        Assert.Equal(8765, ShellProcessInspector.GetPid(new ProcessWithUIntPid()));
    }

    [Fact]
    public void GetPid_WithoutSuchProperty_ReturnsNull()
    {
        // What a future library version that renames Pid would look like.
        Assert.Null(ShellProcessInspector.GetPid(new ProcessWithoutPid()));
    }

    [Fact]
    public void GetPid_Null_ReturnsNull()
    {
        Assert.Null(ShellProcessInspector.GetPid(null));
    }

    [Fact]
    public void GetPid_FindsItOnTheRealLibraryType()
    {
        // Guards the actual contract this depends on: the terminal library's process object
        // still exposes a public Pid getter, even though its type is internal.
        var type = typeof(EasyWindowsTerminalControl.EasyTerminalControl).Assembly
            .GetTypes()
            .FirstOrDefault(t => t.Name == "WrappedProcess");

        Assert.NotNull(type);
        var property = type!.GetProperty("Pid");
        Assert.NotNull(property);
        Assert.True(property!.GetMethod!.IsPublic);
        Assert.Equal(typeof(int), property.PropertyType);
    }

    // ── Helpers ─────────────────────────────────────────────────────────

    /// <summary>Starts a shell that sits waiting on stdin, so it stays alive to be inspected.</summary>
    private static Process StartWaitingShell(string workingDirectory)
    {
        var process = Process.Start(new ProcessStartInfo("cmd.exe")
        {
            WorkingDirectory       = workingDirectory,
            UseShellExecute        = false,
            CreateNoWindow         = true,
            RedirectStandardInput  = true,
            RedirectStandardOutput = true,
        })!;

        // The PEB is populated at creation, but give the process a moment to exist.
        for (int i = 0; i < 20 && !process.HasExited; i++)
        {
            if (ShellProcessInspector.GetWorkingDirectory(process.Id) is not null) break;
            Thread.Sleep(50);
        }

        return process;
    }

    private static void Kill(Process process)
    {
        try
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
            // Already gone.
        }
    }
}
