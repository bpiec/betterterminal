using BetterTerminal.Services;
using Xunit;

namespace BetterTerminal.Tests.Services;

public class OscCwdParserTests
{
    private const char Esc = '\x1b';
    private const char Bel = '\x07';

    private static string Osc7(string uri)   => $"{Esc}]7;{uri}{Bel}";
    private static string Osc99(string path) => $"{Esc}]9;9;{path}{Esc}\\";

    // ── Happy paths ─────────────────────────────────────────────────────

    [Fact]
    public void ParsesBelTerminatedFileUri()
    {
        var path = OscCwdParser.ParseOscCwd(Osc7("file:///C:/Users/bt"), out _);

        Assert.Equal(@"C:\Users\bt", path);
    }

    [Fact]
    public void ParsesStTerminatedFileUri()
    {
        var input = $"{Esc}]7;file:///C:/Temp{Esc}\\";

        var path = OscCwdParser.ParseOscCwd(input, out _);

        Assert.Equal(@"C:\Temp", path);
    }

    [Fact]
    public void ParsesUriWithHostname()
    {
        // Shells commonly include the host: file://MACHINE/C:/path
        var path = OscCwdParser.ParseOscCwd(Osc7("file://desktop/C:/Work"), out _);

        Assert.NotNull(path);
        Assert.Contains("Work", path);
    }

    [Fact]
    public void DecodesPercentEscapes()
    {
        var path = OscCwdParser.ParseOscCwd(Osc7("file:///C:/My%20Projects/app"), out _);

        Assert.Equal(@"C:\My Projects\app", path);
    }

    [Fact]
    public void ReturnsLastReportWhenSeveralArrive()
    {
        var input = Osc7("file:///C:/first") + "output" + Osc7("file:///C:/second");

        var path = OscCwdParser.ParseOscCwd(input, out _);

        Assert.Equal(@"C:\second", path);
    }

    [Fact]
    public void FindsSequenceSurroundedByOrdinaryOutput()
    {
        var input = "PS C:\\> " + Osc7("file:///D:/repo") + "\r\n";

        Assert.Equal(@"D:\repo", OscCwdParser.ParseOscCwd(input, out _));
    }

    // ── OSC 9;9 — the ConEmu / Windows Terminal convention ──────────────

    [Fact]
    public void ParsesOsc99PlainPath()
    {
        // What the Microsoft shell-integration snippet emits on Windows.
        var path = OscCwdParser.ParseOscCwd(Osc99(@"C:\Users\bt\repo"), out _);

        Assert.Equal(@"C:\Users\bt\repo", path);
    }

    [Fact]
    public void ParsesOsc99QuotedPath()
    {
        var path = OscCwdParser.ParseOscCwd(Osc99("\"C:\\Program Files\\app\""), out _);

        Assert.Equal(@"C:\Program Files\app", path);
    }

    [Fact]
    public void ParsesOsc99TerminatedByBel()
    {
        var path = OscCwdParser.ParseOscCwd($"{Esc}]9;9;D:\\work{Bel}", out _);

        Assert.Equal(@"D:\work", path);
    }

    [Fact]
    public void ParsesOsc99CarryingAFileUriAnyway()
    {
        var path = OscCwdParser.ParseOscCwd(Osc99("file:///C:/mixed"), out _);

        Assert.Equal(@"C:\mixed", path);
    }

    [Fact]
    public void IgnoresOtherOsc9Subcommands()
    {
        // OSC 9;4 is a progress report, not a directory.
        Assert.Null(OscCwdParser.ParseOscCwd($"{Esc}]9;4;1;50{Bel}", out _));
    }

    [Fact]
    public void BothConventionsInOneChunk_LastOneWins()
    {
        var input = Osc7("file:///C:/from-osc7") + Osc99(@"C:\from-osc99");

        Assert.Equal(@"C:\from-osc99", OscCwdParser.ParseOscCwd(input, out _));
    }

    [Fact]
    public void ReportsTrailingPartialOsc99Header()
    {
        OscCwdParser.ParseOscCwd($"text{Esc}]9;9", out var partial);

        Assert.Equal(4, partial);
    }

    [Fact]
    public void BufferedOsc99TailReassembles()
    {
        var first = "x" + $"{Esc}]9;9;C:\\Pro";
        OscCwdParser.ParseOscCwd(first, out var partial);
        Assert.True(partial >= 0);

        var combined = first[partial..] + $"jects{Bel}";

        Assert.Equal(@"C:\Projects", OscCwdParser.ParseOscCwd(combined, out _));
    }

    // ── Things that are not a cwd report ────────────────────────────────

    [Fact]
    public void IgnoresTitleSequences()
    {
        var input = $"{Esc}]0;some title{Bel}";

        Assert.Null(OscCwdParser.ParseOscCwd(input, out _));
    }

    [Fact]
    public void IgnoresNonFileScheme()
    {
        Assert.Null(OscCwdParser.ParseOscCwd(Osc7("http://example.com/x"), out _));
    }

    [Fact]
    public void IgnoresGarbagePayload()
    {
        Assert.Null(OscCwdParser.ParseOscCwd(Osc7("not a uri at all"), out _));
    }

    [Fact]
    public void EmptyInputReturnsNull()
    {
        Assert.Null(OscCwdParser.ParseOscCwd("", out var partial));
        Assert.Equal(-1, partial);
    }

    [Fact]
    public void PlainOutputReturnsNull()
    {
        Assert.Null(OscCwdParser.ParseOscCwd("just some text\r\n", out var partial));
        Assert.Equal(-1, partial);
    }

    [Fact]
    public void KeepsEarlierValueWhenALaterReportIsUnusable()
    {
        var input = Osc7("file:///C:/good") + Osc7("nonsense");

        Assert.Equal(@"C:\good", OscCwdParser.ParseOscCwd(input, out _));
    }

    // ── Fragmentation ───────────────────────────────────────────────────

    [Fact]
    public void ReportsTrailingPartialHeader()
    {
        var input = "output" + $"{Esc}]7;file:///C:/Tem";

        OscCwdParser.ParseOscCwd(input, out var partial);

        Assert.Equal(6, partial);
    }

    [Fact]
    public void ReportsLoneEscAtEnd()
    {
        OscCwdParser.ParseOscCwd($"abc{Esc}", out var partial);

        Assert.Equal(3, partial);
    }

    [Fact]
    public void BufferedTailReassemblesAcrossChunks()
    {
        var first  = "work" + $"{Esc}]7;file:///C:/Pro";
        OscCwdParser.ParseOscCwd(first, out var partial);
        Assert.True(partial >= 0);

        var combined = first[partial..] + $"jects{Bel}";

        Assert.Equal(@"C:\Projects", OscCwdParser.ParseOscCwd(combined, out var done));
        Assert.Equal(-1, done);
    }

    [Fact]
    public void CompleteSequenceClearsThePartialMarker()
    {
        OscCwdParser.ParseOscCwd(Osc7("file:///C:/x"), out var partial);

        Assert.Equal(-1, partial);
    }

    [Fact]
    public void TitleSequenceIsNotMistakenForAPartialCwd()
    {
        // A complete title sequence owns no cwd and leaves nothing pending.
        OscCwdParser.ParseOscCwd($"{Esc}]0;title{Bel}", out var partial);

        Assert.Equal(-1, partial);
    }
}
