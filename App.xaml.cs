using System;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using BetterTerminal.Persistence;

namespace BetterTerminal;

public partial class App : Application
{
    /// <summary>
    /// True while a crash dialog is on screen.
    ///
    /// <c>MessageBox.Show</c> runs its own modal message loop, so messages keep being
    /// dispatched while it waits. An exception source that repeats — a timer tick, terminal
    /// output, a failing repaint — would therefore re-enter the handler and stack a second
    /// dialog on top of the first, without limit. While one is up, further failures are
    /// written to the log only.
    /// </summary>
    private bool _reportingCrash;

    /// <summary>
    /// How long a crash on another thread may wait for the UI thread to run the save. Long
    /// enough for a healthy dispatcher, short enough not to sit on a wedged one.
    /// </summary>
    private static readonly TimeSpan SaveTimeout = TimeSpan.FromSeconds(2);

    /// <summary><c>%APPDATA%\BetterTerminal\crash.log</c>, beside the workspace file.</summary>
    private static string LogPath => Path.Combine(
        Path.GetDirectoryName(WorkspaceStore.DefaultPath) ?? ".",
        "crash.log");

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Staying alive matters more than exiting cleanly. Every session is a shell in its own
        // process, and those processes live only as long as this one — so dying on an
        // unhandled exception would kill whatever is running in all of them, which is usually
        // worth far more than this window. The cost is that the UI may be left in a state
        // nobody designed; that is the deliberate trade, not an oversight.
        DispatcherUnhandledException += OnDispatcherUnhandledException;

        // Exceptions on other threads cannot be stopped: this event is a notification, and the
        // runtime terminates the process as soon as the handler returns. So it logs and saves
        // but shows nothing — a modal window raised from a dying background thread can
        // deadlock against a UI thread that may itself be in trouble.
        //
        // Nothing here can catch StackOverflowException or an AccessViolationException from
        // the native pseudoconsole. Those end the process on the spot.
        AppDomain.CurrentDomain.UnhandledException += OnAppDomainUnhandledException;

        new MainWindow().Show();
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log("UI thread", e.Exception);
        SaveWorkspaceQuietly();

        if (!_reportingCrash)
        {
            _reportingCrash = true;
            try
            {
                // Type and message only: Exception.ToString() includes the whole stack trace,
                // which turns a MessageBox into an unscrollable wall of text. The stack goes
                // to the log, and the dialog says where to find it.
                MessageBox.Show(
                    $"{e.Exception.GetType().Name}: {e.Exception.Message}\n\n" +
                    $"Full details were written to:\n{LogPath}\n\n" +
                    "Your sessions are still running and this window stays open, but its " +
                    "state is no longer guaranteed. Finish what you need and restart when " +
                    "convenient.",
                    "BetterTerminal - unexpected error",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            finally
            {
                _reportingCrash = false;
            }
        }

        // Keep going. Whatever was in flight when this threw stays unfinished.
        e.Handled = true;
    }

    private void OnAppDomainUnhandledException(object? sender, UnhandledExceptionEventArgs e)
    {
        Log("background thread (fatal)", e.ExceptionObject as Exception);
        SaveWorkspaceQuietly();
    }

    /// <summary>
    /// Persists the workspace on the way through a crash, swallowing anything it hits.
    ///
    /// This is best-effort by design: reporting a failure must not become a second failure.
    /// The save reads process memory for working directories and then writes to disk, both at
    /// the worst possible moment, so nothing from here is allowed to escape.
    ///
    /// It does, however, say so in the log. An earlier version discarded the exception
    /// silently, and the result was a test run that showed the workspace had not been saved
    /// with no indication of why — a guard that hides its own failures costs more than it
    /// saves. <see cref="Log"/> cannot throw, so logging here is safe.
    /// </summary>
    private static void SaveWorkspaceQuietly()
    {
        try
        {
            // The AppDomain handler runs on the thread that threw, and everything this needs
            // is thread-affine WPF state — including the lookup. `Application.MainWindow`'s
            // *getter* calls VerifyAccess, so merely asking for the window from a worker
            // thread throws "the calling thread cannot access this object because a different
            // thread owns it". That is why the whole body runs on the UI thread and not just
            // the save: marshalling only the save left the lookup outside, and the exception
            // moved from `SaveWorkspace` to `get_MainWindow` without the save ever happening.
            //
            // `Application.Current` and `.Dispatcher` are the two things safe to touch here:
            // neither verifies thread access.
            var dispatcher = Current?.Dispatcher;
            if (dispatcher is null)
            {
                Log("workspace save skipped",
                    new InvalidOperationException("There is no Application.Dispatcher to save on."));
                return;
            }

            if (dispatcher.CheckAccess())
                Save();
            else
                // Bounded wait: the process is already being torn down, and the UI thread may
                // itself be wedged, in which case an open-ended Invoke would hang until the
                // runtime killed us — saving nothing and delaying the log entry that explains
                // it. A timeout surfaces as a TimeoutException in the catch below.
                dispatcher.Invoke(Save, DispatcherPriority.Send, CancellationToken.None, SaveTimeout);

            static void Save()
            {
                if (Current?.MainWindow is not MainWindow main)
                {
                    Log("workspace save skipped", new InvalidOperationException(
                        $"Application.MainWindow is {Current?.MainWindow?.GetType().FullName ?? "null"}, " +
                        "so there was no window to save from."));
                    return;
                }

                if (!main.TrySaveWorkspace(out var error))
                    Log("workspace save failed", error);
            }
        }
        catch (Exception exception)
        {
            Log("workspace save failed", exception);
        }
    }

    /// <summary>
    /// Appends one entry to the crash log, and likewise cannot throw.
    ///
    /// The log is rotated at 1 MB because an exception that repeats on every chunk of terminal
    /// output can arrive many times a second, and an unbounded append would fill the disk
    /// while the app kept running — exactly the situation this handler creates.
    /// </summary>
    private static void Log(string source, Exception? exception)
    {
        try
        {
            var directory = Path.GetDirectoryName(LogPath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            if (File.Exists(LogPath) && new FileInfo(LogPath).Length > 1024 * 1024)
                File.Move(LogPath, LogPath + ".1", overwrite: true);

            File.AppendAllText(
                LogPath,
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {source}{Environment.NewLine}" +
                // ToString() carries the type, message, inner exceptions and stack trace.
                $"{exception?.ToString() ?? "a non-Exception object was thrown"}" +
                $"{Environment.NewLine}{Environment.NewLine}");
        }
        catch
        {
            // Intentionally ignored: a log that fails must not raise anything of its own.
        }
    }
}
