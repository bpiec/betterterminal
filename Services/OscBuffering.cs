namespace BetterTerminal.Services;

/// <summary>
/// Helps a caller that runs several OSC parsers over the same output chunk.
///
/// ConPTY splits output at arbitrary points, so each parser reports where an unterminated
/// sequence of its own starts (-1 when there is none) and expects the caller to buffer that
/// tail and prepend it to the next chunk. With more than one parser there is only one buffer,
/// so the tail has to start early enough to keep every parser's unfinished sequence intact.
/// </summary>
public static class OscBuffering
{
    /// <summary>
    /// The index to buffer from, given two parsers' trailing-partial indices, or -1 when
    /// neither has anything pending. Note 0 is a valid index — the chunk can begin mid-sequence
    /// — so it must not be confused with "nothing pending".
    /// </summary>
    public static int EarliestPartial(int first, int second)
    {
        if (first  < 0) return second;
        if (second < 0) return first;

        return Math.Min(first, second);
    }
}
