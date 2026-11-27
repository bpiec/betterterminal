namespace BetterTerminal.Services;

/// <summary>
/// Extracts "current working directory" reports from raw terminal output.
///
/// The directory belongs to the child process, so the only way this app can learn it is if
/// the shell announces it. Two conventions are accepted:
///
/// <list type="bullet">
///   <item><b>OSC 9;9</b> — <c>ESC ] 9 ; 9 ; C:\path ST</c>, the ConEmu sequence that Windows
///         Terminal documents. The payload is a plain Windows path, often double-quoted.
///         This is what <see cref="ShellIntegration"/> makes the sessions this app starts
///         emit, so it is the one normally seen here.</item>
///   <item><b>OSC 7</b> — <c>ESC ] 7 ; file://HOST/PATH ST</c>, the xterm/VTE convention,
///         typical of bash and WSL. Nothing this app injects emits it; it is accepted so a
///         shell the user configured themselves is understood too.</item>
/// </list>
///
/// Mirrors <see cref="OscTitleParser"/>: same chunk-fragmentation contract, so the caller can
/// run both over one chunk and buffer whichever tail is still incomplete.
/// </summary>
public static class OscCwdParser
{
    /// <summary>
    /// Scans <paramref name="output"/> for cwd reports and returns the <b>last</b> usable one
    /// as a local path, or null if there is none. <paramref name="trailingPartialStart"/> is
    /// the index of an unterminated trailing sequence (-1 if none), so the caller can buffer
    /// the remainder and prepend it to the next chunk.
    /// </summary>
    public static string? ParseOscCwd(ReadOnlySpan<char> output, out int trailingPartialStart)
    {
        trailingPartialStart = -1;
        if (output.Length == 0) return null;

        string? lastPath = null;
        int pos = 0;

        while (pos < output.Length)
        {
            int esc = output[pos..].IndexOf('\x1b');
            if (esc < 0) break;
            esc += pos;

            var header = ReadHeader(output[esc..], out int payloadOffset);

            if (header == Header.Partial)
            {
                trailingPartialStart = esc;
                break;
            }

            if (header == Header.None)
            {
                pos = esc + 1;
                continue;
            }

            int payloadStart = esc + payloadOffset;
            int bel          = output[payloadStart..].IndexOf('\x07');
            int stEsc        = output[payloadStart..].IndexOf('\x1b');

            int stEnd = -1;
            if (stEsc >= 0 && payloadStart + stEsc + 1 < output.Length &&
                output[payloadStart + stEsc + 1] == '\\')
            {
                stEnd = stEsc;
            }

            if (bel >= 0 && (stEnd < 0 || bel <= stEnd))
            {
                lastPath = ToLocalPath(output.Slice(payloadStart, bel), header) ?? lastPath;
                trailingPartialStart = -1;
                pos = payloadStart + bel + 1;
            }
            else if (stEnd >= 0)
            {
                lastPath = ToLocalPath(output.Slice(payloadStart, stEnd), header) ?? lastPath;
                trailingPartialStart = -1;
                pos = payloadStart + stEnd + 2;   // skip ESC and backslash
            }
            else
            {
                trailingPartialStart = esc;
                break;
            }
        }

        return lastPath;
    }

    private enum Header { None, Partial, Osc7, Osc99 }

    /// <summary>
    /// Classifies the sequence starting at <paramref name="span"/>[0] (an ESC) and reports how
    /// many characters precede its payload. <see cref="Header.Partial"/> means the chunk ended
    /// mid-header and the caller should buffer from here.
    /// </summary>
    private static Header ReadHeader(ReadOnlySpan<char> span, out int payloadOffset)
    {
        payloadOffset = 0;

        if (span.Length == 1) return Header.Partial;          // lone ESC
        if (span[1] != ']')   return Header.None;
        if (span.Length == 2) return Header.Partial;          // ESC ]

        switch (span[2])
        {
            case '7':
                if (span.Length == 3) return Header.Partial;  // ESC ] 7
                if (span[3] != ';')   return Header.None;
                payloadOffset = 4;
                return Header.Osc7;

            case '9':
                // Only 9;9 is a cwd report — OSC 9 also carries progress (9;4) and others.
                if (span.Length == 3) return Header.Partial;  // ESC ] 9
                if (span[3] != ';')   return Header.None;
                if (span.Length == 4) return Header.Partial;  // ESC ] 9 ;
                if (span[4] != '9')   return Header.None;
                if (span.Length == 5) return Header.Partial;  // ESC ] 9 ; 9
                if (span[5] != ';')   return Header.None;
                payloadOffset = 6;
                return Header.Osc99;

            default:
                return Header.None;
        }
    }

    private static string? ToLocalPath(ReadOnlySpan<char> payload, Header header)
    {
        var text = payload.ToString().Trim();
        if (text.Length == 0) return null;

        // The Windows Terminal snippets wrap the path in double quotes.
        if (text.Length >= 2 && text[0] == '"' && text[^1] == '"')
            text = text[1..^1];

        if (text.Length == 0) return null;

        // OSC 9;9 carries a plain path, but some emitters send a file URI anyway.
        bool looksLikeUri = header == Header.Osc7 ||
                            text.StartsWith("file:", StringComparison.OrdinalIgnoreCase);

        if (!looksLikeUri)
            return text;

        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || !uri.IsFile) return null;

        try
        {
            var path = uri.LocalPath;
            return string.IsNullOrWhiteSpace(path) ? null : path;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }
}
