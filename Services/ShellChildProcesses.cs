using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace BetterTerminal.Services;

/// <summary>
/// Tells when the program running in a shell has gone away.
///
/// A pseudoconsole reports nothing about the processes inside it, so this looks at the shell's
/// direct children instead. Direct ones only: helpers a program started can outlive it, and
/// waiting for those would miss the exit this exists to notice.
/// </summary>
public static class ShellChildProcesses
{
    /// <summary>
    /// Returns a test that turns true once every child the shell has <b>now</b> has exited, or
    /// the shell itself has. With no children the shell is what is talking to the terminal, so
    /// only its own exit counts. Null when the processes cannot be watched, which the caller
    /// must read as "never".
    /// </summary>
    public static Func<bool>? CaptureExit(int shellPid)
    {
        try
        {
            // HasExited opens a handle and keeps it, so a recycled process id cannot confuse
            // later checks.
            var shell = Process.GetProcessById(shellPid);
            if (shell.HasExited) return () => true;

            var children = new List<Process>();
            foreach (int pid in ChildrenOf(shellPid))
            {
                try
                {
                    var child = Process.GetProcessById(pid);
                    if (!child.HasExited) children.Add(child);
                }
                catch (ArgumentException)
                {
                    // Exited between the snapshot and here.
                }
            }

            return () => shell.HasExited || (children.Count > 0 && children.All(c => c.HasExited));
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception)
        {
            return null;   // most often: a process running elevated
        }
    }

    private static List<int> ChildrenOf(int parentPid)
    {
        const uint TH32CS_SNAPPROCESS = 0x00000002;

        var children = new List<int>();

        IntPtr snapshot = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
        if (snapshot == new IntPtr(-1)) return children;

        try
        {
            var entry = new PROCESSENTRY32 { dwSize = (uint)Marshal.SizeOf<PROCESSENTRY32>() };
            for (bool more = Process32First(snapshot, ref entry); more; more = Process32Next(snapshot, ref entry))
                // A console host is the shell's own plumbing and lives exactly as long as it does.
                if (entry.th32ParentProcessID == (uint)parentPid
                    && !entry.szExeFile.Equals("conhost.exe", StringComparison.OrdinalIgnoreCase))
                    children.Add((int)entry.th32ProcessID);
        }
        finally
        {
            CloseHandle(snapshot);
        }

        return children;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PROCESSENTRY32
    {
        public uint   dwSize;
        public uint   cntUsage;
        public uint   th32ProcessID;
        public IntPtr th32DefaultHeapID;
        public uint   th32ModuleID;
        public uint   cntThreads;
        public uint   th32ParentProcessID;
        public int    pcPriClassBase;
        public uint   dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szExeFile;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint processId);

    [DllImport("kernel32.dll", EntryPoint = "Process32FirstW", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32First(IntPtr snapshot, ref PROCESSENTRY32 entry);

    [DllImport("kernel32.dll", EntryPoint = "Process32NextW", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32Next(IntPtr snapshot, ref PROCESSENTRY32 entry);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);
}
