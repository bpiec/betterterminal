using BetterTerminal.Services;
using Xunit;

namespace BetterTerminal.Tests.Services;

/// <summary>
/// The Kitty keyboard protocol's stack, driven the way an application drives it: through
/// escape sequences in its output, which ConPTY may split anywhere.
/// </summary>
public class KittyKeyboardStateTests
{
    private static KittyKeyboardState After(string output)
    {
        var state = new KittyKeyboardState();
        state.Process(output);
        return state;
    }

    // -- Query -----------------------------------------------------------

    [Fact]
    public void Query_WithNothingPushed_ReportsZero()
        => Assert.Equal("\x1b[?0u", new KittyKeyboardState().Process("\x1b[?u"));

    [Fact]
    public void Query_ReportsTheFlagsAtItsOwnPlaceInTheStream()
        => Assert.Equal("\x1b[?1u\x1b[?0u",
            new KittyKeyboardState().Process("\x1b[>1u\x1b[?u\x1b[<u\x1b[?u"));

    [Theory]
    [InlineData("plain text")]
    [InlineData("\x1b[31mred\x1b[0m")]
    [InlineData("\x1b[>1u")]
    [InlineData("\x1b[?1u")]       // a reply, not a query
    [InlineData("")]
    public void AnythingButAQuery_IsNotAnswered(string output)
        => Assert.Null(new KittyKeyboardState().Process(output));

    // -- Push and pop ----------------------------------------------------

    [Theory]
    [InlineData("\x1b[>1u", 1)]
    [InlineData("\x1b[>u", 0)]
    [InlineData("\x1b[>5u", 5)]                       // what Claude Code asks for
    [InlineData("\x1b[>31u", 31)]                     // unimplemented flags are still stored
    [InlineData("\x1b[>33u", 1)]                      // bit 32 is not a flag
    [InlineData("\x1b[>1u\x1b[>3u", 3)]
    [InlineData("\x1b[>1u\x1b[>3u\x1b[<u", 1)]
    [InlineData("\x1b[>1u\x1b[>3u\x1b[>7u\x1b[<2u", 1)]
    [InlineData("\x1b[>1u\x1b[<u", 0)]
    [InlineData("\x1b[>1u\x1b[<9u", 0)]
    [InlineData("\x1b[>1u\x1b[<99999999999u", 0)]
    [InlineData("\x1b[>1u\x1b[<0u", 1)]
    [InlineData("\x1b[<u", 0)]
    public void PushAndPop(string output, int expected)
        => Assert.Equal(expected, After(output).ActiveFlags);

    [Fact]
    public void AFullStack_DropsItsOldestEntry()
    {
        // The first push is the one that must be gone: popping everything pushed after it
        // would otherwise bring its flags back.
        var state = After("\x1b[>31u" + string.Concat(Enumerable.Repeat("\x1b[>1u", KittyKeyboardState.MaxStackDepth)));

        state.Process($"\x1b[<{KittyKeyboardState.MaxStackDepth - 1}u");
        Assert.Equal(1, state.ActiveFlags);

        state.Process("\x1b[<u");
        Assert.Equal(0, state.ActiveFlags);
    }

    // -- Set -------------------------------------------------------------

    [Theory]
    [InlineData("\x1b[=1u", 1)]
    [InlineData("\x1b[>3u\x1b[=4u", 4)]
    [InlineData("\x1b[>3u\x1b[=4;1u", 4)]
    [InlineData("\x1b[>3u\x1b[=4;2u", 7)]
    [InlineData("\x1b[>3u\x1b[=2;3u", 1)]
    [InlineData("\x1b[>3u\x1b[=u", 0)]
    [InlineData("\x1b[>3u\x1b[=4;9u", 3)]             // unknown mode changes nothing
    [InlineData("\x1b[>1u\x1b[>3u\x1b[=4u\x1b[<u", 1)] // only the top entry is modified
    [InlineData("\x1b[=1u\x1b[<u", 0)]
    public void Set(string output, int expected)
        => Assert.Equal(expected, After(output).ActiveFlags);

    // -- Screens ---------------------------------------------------------

    [Theory]
    [InlineData("1049")]
    [InlineData("1047")]
    [InlineData("47")]
    [InlineData("25;1049")]
    public void EachScreenHasItsOwnStack(string mode)
    {
        var state = After($"\x1b[>1u\x1b[?{mode}h");
        Assert.Equal(0, state.ActiveFlags);

        state.Process("\x1b[>5u");
        Assert.Equal(5, state.ActiveFlags);

        state.Process($"\x1b[?{mode}l");
        Assert.Equal(1, state.ActiveFlags);

        state.Process($"\x1b[?{mode}h");
        Assert.Equal(5, state.ActiveFlags);
    }

    [Fact]
    public void OtherPrivateModes_DoNotSwitchTheStack()
        => Assert.Equal(1, After("\x1b[>1u\x1b[?25h\x1b[?2004h\x1b[?9001h").ActiveFlags);

    // -- Reset -----------------------------------------------------------

    [Fact]
    public void HardReset_ClearsBothStacksAndReturnsToTheMainScreen()
    {
        var state = After("\x1b[>1u\x1b[?1049h\x1b[>5u\u001bc");
        Assert.Equal(0, state.ActiveFlags);

        state.Process("\x1b[>3u\x1b[?1049h");
        Assert.Equal(0, state.ActiveFlags);

        state.Process("\x1b[?1049l");
        Assert.Equal(3, state.ActiveFlags);
    }

    [Fact]
    public void ExitOfTheApplication_ClearsBothStacks()
    {
        bool exited = false;
        var state = new KittyKeyboardState(() => () => exited);

        state.Process("\x1b[>1u\x1b[?1049h\x1b[>5u");
        Assert.Equal(5, state.ActiveFlags);

        exited = true;
        Assert.Equal(0, state.ActiveFlags);

        state.Process("\x1b[?1049l");
        Assert.Equal(0, state.ActiveFlags);
    }

    [Fact]
    public void ANewApplication_DoesNotInheritFlagsFromADeadOne()
    {
        bool exited = false;
        var state = new KittyKeyboardState(() => { exited = false; return () => exited; });

        state.Process("\x1b[>1u");
        exited = true;

        Assert.Equal("\x1b[?0u", state.Process("\x1b[?u"));

        state.Process("\x1b[>5u\x1b[<u");
        Assert.Equal(0, state.ActiveFlags);
    }

    [Fact]
    public void AnUnknownOwner_NeverClears()
    {
        var state = new KittyKeyboardState(() => null);
        state.Process("\x1b[>1u");
        Assert.Equal(1, state.ActiveFlags);
    }

    // -- Stream handling -------------------------------------------------

    [Fact]
    public void SequencesSplitAnywhere_AreExecutedExactlyOnce()
    {
        const string stream = "a\x1b[>1ub\x1b[>5u\x1b[?uc\x1b[<u";

        for (int cut = 0; cut <= stream.Length; cut++)
        {
            var state = new KittyKeyboardState();
            var reply = state.Process(stream.AsSpan(0, cut)) + state.Process(stream.AsSpan(cut));

            Assert.Equal("\x1b[?5u", reply);
            Assert.Equal(1, state.ActiveFlags);
        }
    }

    [Theory]
    [InlineData("\x1b[u")]                     // restore cursor
    [InlineData("\x1b[1u")]
    [InlineData("\x1b[>1 u")]                  // an intermediate makes it another sequence
    [InlineData("\x1b[>1m")]
    [InlineData("\x1b[>4;2m")]                 // xterm modifyOtherKeys
    [InlineData("\x1b[>1\x18u")]               // cancelled
    [InlineData("\x1b[>\x1b[1u")]              // restarted
    [InlineData("\x1b]0;[>1u\x07")]            // inside a title
    public void LookAlikes_AreIgnored(string output)
        => Assert.Equal(0, After(output).ActiveFlags);

    [Fact]
    public void AnOverlongSequence_IsSkippedAndTheNextOneStillWorks()
        => Assert.Equal(5, After("\x1b[>5u\x1b[>" + new string('1', 10_000) + "u").ActiveFlags);
}
