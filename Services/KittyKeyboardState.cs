using System.Text;

namespace BetterTerminal.Services;

/// <summary>
/// The Kitty keyboard protocol state of one session: which progressive-enhancement flags the
/// application has asked for, learned by reading its output.
/// Spec: https://sw.kovidgoyal.net/kitty/keyboard-protocol/
///
/// <para>Parsing and state live together because a query has to be answered with the flags as
/// they stood <i>at that point in the stream</i>: one chunk may carry a push, a query and a
/// pop, and only the first two belong in the answer.</para>
///
/// <para>Unlike the OSC parsers, this one keeps its own position between chunks rather than
/// asking the caller to buffer a tail. A replayed tail would execute a push twice.</para>
///
/// <para>Thread-safe: output is parsed on the session's ConPTY thread, while
/// <see cref="ActiveFlags"/> is read by the UI thread on a key press.</para>
/// </summary>
public sealed class KittyKeyboardState
{
    /// <summary>Flag 1, the only one that changes how <see cref="KittyKeyEncoder"/> encodes.</summary>
    public const int DisambiguateEscapeCodes = 1;

    /// <summary>
    /// The five flags the spec defines. Unimplemented ones are stored and reported anyway;
    /// bits the spec does not define are dropped.
    /// </summary>
    private const int KnownFlags = 0b11111;

    /// <summary>Bounds what an application can make this app remember.</summary>
    public const int MaxStackDepth = 16;

    /// <summary>Longer than any sequence handled here; a longer one is skipped, not stored.</summary>
    private const int MaxParameterLength = 32;

    private enum Position { Ground, Escape, Csi }

    private readonly object _gate = new();
    private readonly Func<Func<bool>?>? _captureOwner;

    // The top entry is the active one; an empty stack means flags 0.
    private readonly List<int> _mainStack      = new();
    private readonly List<int> _alternateStack = new();
    private bool _alternateScreen;

    private Position _position;
    private readonly StringBuilder _parameters = new();
    private bool _unsupported;   // intermediates or an overlong parameter list: ignore the final byte

    private Func<bool>? _ownerHasExited;

    /// <param name="captureOwner">
    /// Called when the application turns flags on. Returns a test for "that application is
    /// gone", or null when it cannot be told. Without it, a program that dies before popping
    /// its flags would leave the shell receiving escape codes it never asked for.
    /// </param>
    public KittyKeyboardState(Func<Func<bool>?>? captureOwner = null) => _captureOwner = captureOwner;

    /// <summary>The flags in force on the current screen.</summary>
    public int ActiveFlags
    {
        get
        {
            lock (_gate)
            {
                DropFlagsOfExitedOwner();
                return Top(Stack);
            }
        }
    }

    /// <summary>
    /// Consumes a chunk of application output and returns the reply to write to the
    /// application's input, or null when nothing was asked.
    /// </summary>
    public string? Process(ReadOnlySpan<char> output)
    {
        lock (_gate)
        {
            string? reply = null;

            for (int i = 0; i < output.Length; i++)
            {
                if (_position == Position.Ground)
                {
                    // Most output is plain text; jump straight to the next escape.
                    int next = output[i..].IndexOf('\x1b');
                    if (next < 0) break;
                    i += next;
                }

                if (Advance(output[i]) is { } answer)
                    reply += answer;
            }

            return reply;
        }
    }

    private string? Advance(char c)
    {
        // ESC starts over from any state. That is also why OSC and DCS payloads need no state
        // of their own: they cannot contain an ESC, so nothing in them can look like a CSI.
        if (c == '\x1b')
        {
            _position = Position.Escape;
            return null;
        }

        if (_position == Position.Escape)
        {
            _position = Position.Ground;

            if (c == '[')
            {
                _position    = Position.Csi;
                _unsupported = false;
                _parameters.Clear();
            }
            else if (c == 'c')   // RIS, hard reset
            {
                Clear();
                _alternateScreen = false;
            }

            return null;
        }

        switch (c)
        {
            case '\x18' or '\x1a':              // CAN, SUB: abort the sequence
                _position = Position.Ground;
                return null;

            case < ' ':                         // other controls act inside a sequence
                return null;

            case < '0':                         // intermediate: a different sequence altogether
                _unsupported = true;
                return null;

            case <= '?':
                if (_parameters.Length < MaxParameterLength) _parameters.Append(c);
                else _unsupported = true;
                return null;

            default:
                _position = Position.Ground;
                return _unsupported ? null : Execute(c, _parameters.ToString());
        }
    }

    private string? Execute(char final, string parameters)
    {
        if (parameters.Length == 0) return null;   // plain CSI u is "restore cursor"

        char prefix    = parameters[0];
        var  arguments = parameters[1..].Split(';');

        switch (final, prefix)
        {
            case ('h' or 'l', '?'):
                if (arguments.Any(a => a is "47" or "1047" or "1049"))
                    _alternateScreen = final == 'h';
                return null;

            case ('u', '?'):
                if (parameters.Length > 1) return null;   // that is a reply, not a query
                DropFlagsOfExitedOwner();
                return $"\x1b[?{Top(Stack)}u";

            case ('u', '>'):
                DropFlagsOfExitedOwner();
                if (Stack.Count == MaxStackDepth) Stack.RemoveAt(0);
                Stack.Add(Argument(arguments, 0, 0) & KnownFlags);
                CaptureOwner();
                return null;

            case ('u', '<'):
                int count = Math.Min(Argument(arguments, 0, 1), Stack.Count);
                Stack.RemoveRange(Stack.Count - count, count);
                return null;

            case ('u', '='):
                DropFlagsOfExitedOwner();
                Set(Argument(arguments, 0, 0) & KnownFlags, Argument(arguments, 1, 1));
                CaptureOwner();
                return null;

            default:
                return null;
        }
    }

    private void Set(int flags, int mode)
    {
        int current = Top(Stack);
        int updated = mode switch
        {
            1 => flags,
            2 => current | flags,
            3 => current & ~flags,
            _ => current,
        };

        if (Stack.Count == 0) Stack.Add(updated);
        else Stack[^1] = updated;
    }

    private List<int> Stack => _alternateScreen ? _alternateStack : _mainStack;

    private static int Top(List<int> stack) => stack.Count == 0 ? 0 : stack[^1];

    /// <summary>The argument at <paramref name="index"/>, or the default when it was omitted.</summary>
    private static int Argument(string[] arguments, int index, int fallback)
    {
        if (index >= arguments.Length || arguments[index].Length == 0) return fallback;

        // Too large for an int only happens for a nonsense pop count, where "all" is right.
        return int.TryParse(arguments[index], out int value) ? value : int.MaxValue;
    }

    private void CaptureOwner()
    {
        if (Top(Stack) != 0) _ownerHasExited = _captureOwner?.Invoke();
    }

    private void DropFlagsOfExitedOwner()
    {
        if (_ownerHasExited?.Invoke() == true) Clear();
    }

    private void Clear()
    {
        _mainStack.Clear();
        _alternateStack.Clear();
        _ownerHasExited = null;
    }
}
