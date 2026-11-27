using System.IO;
using BetterTerminal.Services;
using Xunit;

namespace BetterTerminal.Tests.Services;

public class ShellLocatorTests
{
    // ── ResolveOrFallback: a restored shell path may be stale ───────────

    [Fact]
    public void ResolveOrFallback_KeepsAnExistingPath()
    {
        var existing = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.System), "cmd.exe");
        Assert.True(File.Exists(existing));

        Assert.Equal(existing, ShellLocator.ResolveOrFallback(existing));
    }

    [Fact]
    public void ResolveOrFallback_ReplacesAMissingPath()
    {
        // e.g. the workspace file arrived from another machine through roaming AppData.
        var gone = @"C:\no-such-directory-" + Guid.NewGuid() + @"\pwsh.exe";

        var resolved = ShellLocator.ResolveOrFallback(gone);

        Assert.NotEqual(gone, resolved);
        Assert.Equal(ShellLocator.Resolve(), resolved);
    }

    [Fact]
    public void ResolveOrFallback_LeavesABareNameAlone()
    {
        // The OS resolves it through PATH; replacing it would turn a cmd session into pwsh.
        Assert.Equal("cmd.exe", ShellLocator.ResolveOrFallback("cmd.exe"));
    }

    [Fact]
    public void ResolveOrFallback_EmptyFallsBackToResolve()
    {
        Assert.Equal(ShellLocator.Resolve(), ShellLocator.ResolveOrFallback(null));
        Assert.Equal(ShellLocator.Resolve(), ShellLocator.ResolveOrFallback("   "));
    }

    private static readonly string[] KnownShells =
        ["pwsh.exe", "powershell.exe", "cmd.exe"];

    [Fact]
    public void Resolve_ReturnsNonEmptyString()
    {
        string shell = ShellLocator.Resolve();
        Assert.False(string.IsNullOrWhiteSpace(shell));
    }

    [Fact]
    public void Resolve_ReturnsOneOfTheKnownShells()
    {
        string shell = ShellLocator.Resolve();
        string name  = Path.GetFileName(shell).ToLowerInvariant();
        Assert.Contains(name, KnownShells);
    }

    [Fact]
    public void Resolve_ReturnedPath_ExistsOnDisk_OrIsCmdExe()
    {
        // cmd.exe is resolved without a full path ("cmd.exe") — that's fine.
        // Everything else should be a resolvable full path.
        string shell = ShellLocator.Resolve();
        bool isCmdShorthand = shell.Equals("cmd.exe", StringComparison.OrdinalIgnoreCase);
        Assert.True(isCmdShorthand || File.Exists(shell),
            $"Shell path does not exist on disk: {shell}");
    }

    [Fact]
    public void Resolve_CalledTwice_ReturnsSameResult()
    {
        // Deterministic — no randomness or side effects.
        Assert.Equal(ShellLocator.Resolve(), ShellLocator.Resolve());
    }
}
