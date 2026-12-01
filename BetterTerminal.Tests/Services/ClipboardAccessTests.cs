using System.Runtime.InteropServices;
using BetterTerminal.Services;
using Xunit;

namespace BetterTerminal.Tests.Services;

/// <summary>
/// The point of <see cref="ClipboardAccess"/> is that a refused clipboard never reaches the
/// message pump as an exception, so most of these tests are about what does *not* escape.
///
/// The real <c>Clipboard</c> is never touched: it needs an STA thread (xunit runs MTA) and
/// using it would overwrite the clipboard of whoever is running the suite. The delegate
/// overloads exist for exactly that reason.
/// </summary>
public class ClipboardAccessTests
{
    /// <summary>The HRESULT behind "OpenClipboard failed" — the one that crashed the app.</summary>
    private const int ClipbrdECantOpen = unchecked((int)0x800401D0);

    private static Exception CantOpen() => new COMException("OpenClipboard failed.", ClipbrdECantOpen);

    // ── TrySetText ───────────────────────────────────────────────────────

    [Fact]
    public void TrySetText_PassesTheTextThrough()
    {
        string? captured = null;

        var ok = ClipboardAccess.TrySetText("hello", t => captured = t);

        Assert.True(ok);
        Assert.Equal("hello", captured);
    }

    [Fact]
    public void TrySetText_ReturnsFalseWhenTheClipboardIsHeldOpen()
    {
        var ok = ClipboardAccess.TrySetText("hello", _ => throw CantOpen());

        Assert.False(ok);
    }

    [Fact]
    public void TrySetText_SwallowsAnyExternalException()
    {
        // WPF throws the base type for some clipboard failures, not only COMException.
        var ok = ClipboardAccess.TrySetText("hello", _ => throw new ExternalException("nope"));

        Assert.False(ok);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void TrySetText_RefusesEmptyInputWithoutTouchingTheClipboard(string? text)
    {
        var called = false;

        var ok = ClipboardAccess.TrySetText(text, _ => called = true);

        Assert.False(ok);
        Assert.False(called);
    }

    [Fact]
    public void TrySetText_LetsUnrelatedExceptionsPropagate()
    {
        // A bug in this app must stay visible; only clipboard contention is swallowed.
        Assert.Throws<InvalidOperationException>(
            () => ClipboardAccess.TrySetText("hello", _ => throw new InvalidOperationException()));
    }

    // ── TryGetText ───────────────────────────────────────────────────────

    [Fact]
    public void TryGetText_ReturnsWhatTheClipboardHolds()
    {
        Assert.Equal("pasted", ClipboardAccess.TryGetText(() => "pasted"));
    }

    [Fact]
    public void TryGetText_ReturnsNullWhenTheClipboardIsHeldOpen()
    {
        Assert.Null(ClipboardAccess.TryGetText(() => throw CantOpen()));
    }

    [Fact]
    public void TryGetText_SwallowsAnyExternalException()
    {
        Assert.Null(ClipboardAccess.TryGetText(() => throw new ExternalException("nope")));
    }

    [Fact]
    public void TryGetText_TreatsAnEmptyClipboardAsNothingToPaste()
    {
        // Same answer as a failure on purpose: the caller writes the result into a shell.
        Assert.Null(ClipboardAccess.TryGetText(() => ""));
    }

    [Fact]
    public void TryGetText_KeepsWhitespaceThatTheUserActuallyCopied()
    {
        // A newline alone is a legitimate paste — it submits the command line.
        Assert.Equal("\r\n", ClipboardAccess.TryGetText(() => "\r\n"));
    }

    [Fact]
    public void TryGetText_LetsUnrelatedExceptionsPropagate()
    {
        Assert.Throws<InvalidOperationException>(
            () => ClipboardAccess.TryGetText(() => throw new InvalidOperationException()));
    }
}
