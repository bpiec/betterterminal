using BetterTerminal.Services;
using Xunit;

namespace BetterTerminal.Tests.Services;

public class OscBufferingTests
{
    [Fact]
    public void NothingPending_IsMinusOne()
    {
        Assert.Equal(-1, OscBuffering.EarliestPartial(-1, -1));
    }

    [Fact]
    public void OnlyTheFirstParserHasATail()
    {
        Assert.Equal(7, OscBuffering.EarliestPartial(7, -1));
    }

    [Fact]
    public void OnlyTheSecondParserHasATail()
    {
        Assert.Equal(3, OscBuffering.EarliestPartial(-1, 3));
    }

    [Fact]
    public void BothPending_TakesTheEarlier()
    {
        Assert.Equal(4, OscBuffering.EarliestPartial(4, 9));
        Assert.Equal(4, OscBuffering.EarliestPartial(9, 4));
    }

    [Fact]
    public void BothAtTheSameIndex()
    {
        Assert.Equal(5, OscBuffering.EarliestPartial(5, 5));
    }

    [Fact]
    public void ZeroIsAValidIndex_NotAbsence()
    {
        // A chunk can begin mid-sequence, so index 0 must survive the "-1 means none" check.
        Assert.Equal(0, OscBuffering.EarliestPartial(0, -1));
        Assert.Equal(0, OscBuffering.EarliestPartial(-1, 0));
        Assert.Equal(0, OscBuffering.EarliestPartial(0, 12));
    }

    [Fact]
    public void BufferingFromTheEarlierTail_KeepsBothSequencesWhole()
    {
        // The reason this exists: one buffer, two parsers. Cutting at the later index would
        // lose the start of the earlier sequence.
        const string chunk = "text\u001b]0;title-without-end";   // title tail at 4
        int titlePartial = 4;
        int cwdPartial   = 11;

        int start = OscBuffering.EarliestPartial(titlePartial, cwdPartial);

        Assert.Equal(4, start);
        Assert.StartsWith("\u001b]0;", chunk[start..]);
    }
}
