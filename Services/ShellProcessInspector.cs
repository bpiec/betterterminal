using System.Reflection;
using System.Runtime.InteropServices;

namespace BetterTerminal.Services;

/// <summary>
/// Asks Windows for a shell process's Win32 current directory.
///
/// <para><b>Know what this does not see.</b> It reports the directory the process is attached
/// to, which is not the same thing as where the user has navigated:</para>
///
/// <list type="bullet">
///   <item><c>cmd.exe</c> — <c>cd</c> moves the process, so this is fully correct.</item>
///   <item><c>pwsh</c> / <c>powershell.exe</c> — <c>Set-Location</c> changes PowerShell's own
///         provider location (<c>$PWD</c>) and deliberately leaves the process directory
///         alone, so this only ever reports where the session <b>started</b>. With pwsh as the
///         default shell, a restored session reopens at its startup directory, not where the
///         user went. <c>ShellProcessInspectorTests</c> pins that behaviour down.</item>
/// </list>
///
/// <para>Seeing a PowerShell session's real location needs the shell to report it, which is
/// what <see cref="ShellIntegration"/> arranges for the sessions this app starts. This class is
/// the fallback for the rest: <c>cmd.exe</c> and unknown shells, which get no hook because
/// their <c>cd</c> moves the process anyway or because guessing their syntax would break the
/// command line. <c>MainWindow</c> skips any session that did report, so the two never fight
/// over the same value.</para>
///
/// <para>It is also built on structures Windows does not document, so <b>every failure returns
/// null</b> and the caller simply persists a session without a directory. Known limits beyond
/// the above: a shell running elevated (OpenProcess is refused), a 32-bit shell under this
/// 64-bit app (different PEB layout), and a future layout change.</para>
/// </summary>
public static class ShellProcessInspector
{
    /// <summary>
    /// Pulls the process id out of the terminal's process object.
    ///
    /// The library's public <c>IProcess</c> exposes only WaitForExit / Kill / HasExited; the
    /// concrete type behind it is internal but carries a public <c>Pid</c> getter, so one
    /// reflection lookup is the cheapest route. Returns null if a future version renames or
    /// drops it, which only costs the working directory.
    /// </summary>
    public static int? GetPid(object? process)
    {
        var property = process?.GetType().GetProperty("Pid", BindingFlags.Public | BindingFlags.Instance);
        if (property is null) return null;

        return property.GetValue(process) switch
        {
            int value         => value,
            uint value        => (int)value,
            _                 => null,
        };
    }

    /// <summary>
    /// Returns the current directory of <paramref name="processId"/>, or null when it cannot
    /// be read. The value comes from the process's PEB, so it is a live snapshot: reading it
    /// once, while saving, is enough — there is nothing to poll.
    /// </summary>
    public static string? GetWorkingDirectory(int processId)
    {
        // The PEB offsets below are the 64-bit layout; a 32-bit host would need the other one.
        if (IntPtr.Size != 8) return null;

        IntPtr handle = OpenProcess(PROCESS_QUERY_INFORMATION | PROCESS_VM_READ, false, processId);
        if (handle == IntPtr.Zero) return null;   // most often: the shell is elevated

        try
        {
            // A WOW64 process keeps a 32-bit PEB; reading it with these offsets yields garbage.
            if (!IsWow64Process(handle, out bool isWow64) || isWow64) return null;

            if (NtQueryInformationProcess(handle, ProcessBasicInformation,
                    out PROCESS_BASIC_INFORMATION info,
                    Marshal.SizeOf<PROCESS_BASIC_INFORMATION>(), out _) != 0)
                return null;

            if (info.PebBaseAddress == IntPtr.Zero) return null;

            // PEB -> ProcessParameters
            if (!TryReadPointer(handle, info.PebBaseAddress + ProcessParametersOffset, out var parameters) ||
                parameters == IntPtr.Zero)
                return null;

            // RTL_USER_PROCESS_PARAMETERS -> CurrentDirectory.DosPath (a UNICODE_STRING)
            var unicodeString = new byte[UnicodeStringSize];
            if (!TryReadBytes(handle, parameters + CurrentDirectoryOffset, unicodeString))
                return null;

            int length = BitConverter.ToUInt16(unicodeString, 0);
            var buffer = (IntPtr)BitConverter.ToInt64(unicodeString, 8);

            if (length <= 0 || length > MaxPathBytes || buffer == IntPtr.Zero) return null;

            var pathBytes = new byte[length];
            if (!TryReadBytes(handle, buffer, pathBytes)) return null;

            return Normalize(System.Text.Encoding.Unicode.GetString(pathBytes));
        }
        catch (Exception e) when (e is EntryPointNotFoundException or DllNotFoundException)
        {
            return null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    /// <summary>
    /// The PEB stores the directory with a trailing separator. It is dropped for ordinary
    /// paths, but kept for a drive root, where "C:" would mean "the current directory on C:"
    /// rather than the root itself.
    /// </summary>
    private static string? Normalize(string path)
    {
        var trimmed = path.Trim('\0').Trim();
        if (trimmed.Length == 0) return null;

        if (trimmed.Length > 3 && trimmed.EndsWith('\\'))
            trimmed = trimmed.TrimEnd('\\');

        return trimmed.Length == 0 ? null : trimmed;
    }

    // ── Win32 ───────────────────────────────────────────────────────────

    private const int ProcessBasicInformation = 0;
    private const int PROCESS_QUERY_INFORMATION = 0x0400;
    private const int PROCESS_VM_READ           = 0x0010;

    /// <summary>Offset of ProcessParameters inside the 64-bit PEB.</summary>
    private const int ProcessParametersOffset = 0x20;

    /// <summary>Offset of CurrentDirectory inside the 64-bit RTL_USER_PROCESS_PARAMETERS.</summary>
    private const int CurrentDirectoryOffset = 0x38;

    private const int UnicodeStringSize = 16;   // USHORT + USHORT + padding + PWSTR
    private const int MaxPathBytes      = 2 * 32767;

    private static bool TryReadPointer(IntPtr process, IntPtr address, out IntPtr value)
    {
        var buffer = new byte[8];
        value = IntPtr.Zero;
        if (!TryReadBytes(process, address, buffer)) return false;

        value = (IntPtr)BitConverter.ToInt64(buffer, 0);
        return true;
    }

    private static bool TryReadBytes(IntPtr process, IntPtr address, byte[] buffer)
        => ReadProcessMemory(process, address, buffer, buffer.Length, out var read)
           && read == (IntPtr)buffer.Length;

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_BASIC_INFORMATION
    {
        public IntPtr Reserved1;
        public IntPtr PebBaseAddress;
        public IntPtr Reserved2_0;
        public IntPtr Reserved2_1;
        public IntPtr UniqueProcessId;
        public IntPtr Reserved3;
    }

    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(
        IntPtr processHandle, int informationClass,
        out PROCESS_BASIC_INFORMATION information, int informationLength, out int returnLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(int access, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, int processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReadProcessMemory(
        IntPtr process, IntPtr address, byte[] buffer, int size, out IntPtr bytesRead);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWow64Process(IntPtr process, [MarshalAs(UnmanagedType.Bool)] out bool isWow64);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);
}
