using System.Collections.Concurrent;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using BetterTerminal.Persistence;
using BetterTerminal.Services;
using BetterTerminal.ViewModels;
using BetterTerminal.Views;
using EasyWindowsTerminalControl;

namespace BetterTerminal;

public partial class MainWindow : Window
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [DllImport("user32.dll")]
    private static extern short GetKeyState(int nVirtKey);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint MapVirtualKey(uint uCode, uint uMapType);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetKeyboardState(byte[] lpKeyState);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int ToUnicode(
        uint wVirtKey, uint wScanCode, byte[] lpKeyState, [Out] char[] pwszBuff, int cchBuff, uint wFlags);

    [DllImport("user32.dll")]
    private static extern IntPtr SetFocus(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hWnd, out NativeRect lpRect);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int        cbSize;
        public NativeRect rcMonitor;   // full monitor, including the taskbar
        public NativeRect rcWork;      // monitor minus taskbar / appbars
        public uint       dwFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MINMAXINFO
    {
        public NativePoint ptReserved;
        public NativePoint ptMaxSize;
        public NativePoint ptMaxPosition;
        public NativePoint ptMinTrackSize;
        public NativePoint ptMaxTrackSize;
    }

    private readonly MainViewModel _vm;

    // Transient bottom-right notice. One instance, created on first use and reused: see
    // ToastWindow for why it is a separate window and not an overlay.
    private ToastWindow? _toast;

    // One terminal control per session, keyed by session Id.
    private readonly Dictionary<Guid, EasyTerminalControl> _terminals = new();

    // Idle debounce timers — fire 500 ms after last output to mark session idle.
    private readonly Dictionary<Guid, DispatcherTimer> _idleTimers = new();

    // Per-session buffer for partial OSC title sequences split across ConPTY chunks.
    // ConcurrentDictionary because ConPTY callbacks run on per-session background threads.
    private readonly ConcurrentDictionary<Guid, string> _oscBuffers = new();

    // Kitty keyboard protocol flags per session: written by the session's ConPTY thread, read
    // here on key presses. Touched as a dictionary by the UI thread only.
    private readonly Dictionary<Guid, KittyKeyboardState> _kittyStates = new();

    // An Alt combination was written to the shell, so Windows must not see the Alt release.
    private bool _swallowAltRelease;

    private SessionViewModel? _draggedSession;
    private Point             _dragStartPoint;
    private FrameworkElement? _dragSourceContainer;

    public MainWindow()
    {
        InitializeComponent();

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;

            // Apply Windows 11 rounded corners via DWM.
            int preference = 2; // DWMWCP_ROUND
            DwmSetWindowAttribute(hwnd, 33, ref preference, sizeof(int));

            // Keep maximize inside the monitor's work area (see OnWindowMessage).
            var source = HwndSource.FromHwnd(hwnd);
            source?.AddHook(OnWindowMessage);
            Closed += (_, _) => source?.RemoveHook(OnWindowMessage);
        };

        _vm = new MainViewModel();

        // Restore before anything subscribes or attaches a terminal: LoadFrom replaces the
        // view-model's default session, and doing it here means no handler sees that churn
        // and no shell is started for a session that is about to be discarded.
        _vm.LoadFrom(WorkspaceStore.Load());

        Closing += (_, _) => SaveWorkspace();

        // Logging off or shutting down does not reliably reach Closing, and SessionEnding is
        // the documented hook for it. Saving twice is harmless: the write is small and atomic.
        if (Application.Current is { } application)
            application.SessionEnding += (_, _) => SaveWorkspace();

        _vm.RenameRequested      += OnRenameRequested;
        _vm.GroupRenameRequested += OnGroupRenameRequested;
        _vm.GroupCloseRequested  += OnGroupCloseRequested;
        _vm.PropertyChanged += OnViewModelPropertyChanged;
        _vm.Sessions.CollectionChanged += OnSessionsChanged;

        // Create terminals for sessions that already exist (from the VM constructor).
        // We do this before setting DataContext so every terminal is ready before
        // any binding fires and tries to show one.
        foreach (var session in _vm.Sessions)
            AttachTerminal(session);

        UpdateVisibility();

        // Intercept Tab at the Win32 message level before WPF's HwndHost tab-traversal runs.
        ComponentDispatcher.ThreadPreprocessMessage += OnThreadPreprocessMessage;
        Closed += (_, _) => ComponentDispatcher.ThreadPreprocessMessage -= OnThreadPreprocessMessage;

        // Covers both "focus the terminal at startup" and "focus the terminal when the window
        // is returned to with Alt+Tab": the first activation arrives when the window is shown,
        // which is after this constructor, so focusing here would be too early to stick.
        // Coming back to the window is looking at whatever is on screen, so the notice that
        // something happened while away is cleared here. MarkShownSessionSeen reads
        // Window.IsActive, which is already true by the time Activated is raised.
        Activated += (_, _) =>
        {
            MarkShownSessionSeen();
            FocusActiveTerminal();
        };

        DataContext = _vm;
    }

    // ── Terminal lifecycle ───────────────────────────────────────────────

    private void AttachTerminal(SessionViewModel session)
    {
        var theme = TerminalThemeFactory.CreateDark();

        var term = new EasyTerminalControl
        {
            // Carries the restored working directory as shell arguments: the control has no
            // property for it.
            StartupCommandLine         = ShellCommandLine.Build(session.Shell, session.WorkingDirectory),
            // Font must be set before Theme so it's picked up by SetTheme internally.
            FontFamilyWhenSettingTheme = new FontFamily("Cascadia Mono"),
            FontSizeWhenSettingTheme   = 12,
            Theme                      = theme,
            HorizontalAlignment        = HorizontalAlignment.Stretch,
            VerticalAlignment          = VerticalAlignment.Stretch,
            // Start hidden; UpdateVisibility will show the right one.
            Visibility                 = Visibility.Hidden,
        };

        _terminals[session.Id] = term;
        TerminalHost.Children.Add(term);

        term.Loaded += (_, _) =>
        {
            // UpdateVisibility already tried to focus this terminal if it is the active one,
            // but a freshly attached control has no hosted HWND yet, so Win32 focus had
            // nowhere to go. By Loaded it does. This is what puts the cursor in a session
            // created with "+", and in the session restored at startup.
            if (ReferenceEquals(_vm.ActiveSession, session))
                FocusActiveTerminal();

            if (term.ConPTYTerm is not { } pty) return;

            // Loaded can fire again for the same control; the flags belong to the session.
            if (!_kittyStates.TryGetValue(session.Id, out var kitty))
                _kittyStates[session.Id] = kitty = new KittyKeyboardState(
                    () => ShellProcessInspector.GetPid(pty.Process) is { } pid
                        ? ShellChildProcesses.CaptureExit(pid)
                        : null);

            pty.InterceptOutputToUITerminal = (ref Span<char> output) =>
            {
                if (output.Length == 0) return;

                // Answered here rather than through the dispatcher, because order matters: an
                // application detects the protocol by sending this query followed by a device
                // attributes request, and reads "attributes came first" as "not supported".
                // The terminal answers the latter as soon as this callback returns.
                if (kitty.Process(output) is { } reply)
                {
                    try { pty.WriteToTerm(reply); }
                    catch (Exception e) when (e is IOException or ObjectDisposedException)
                    {
                        // The shell exited after asking. Nobody is left to answer.
                    }
                }

                // Resolve the OSC title and the OSC 9;9 directory report, handling sequences
                // split across chunks. Both parsers scan the same text and each ignores what
                // it does not own, so the tail is buffered from whichever reports the earlier
                // incomplete sequence.
                string? oscTitle;
                string? oscCwd;
                int titlePartial;
                int cwdPartial;

                if (_oscBuffers.TryRemove(session.Id, out var buffered))
                {
                    // Combine buffered partial with current chunk (requires allocation).
                    var combined = string.Concat(buffered, output.ToString());
                    oscTitle = OscTitleParser.ParseOscTitle(combined.AsSpan(), out titlePartial);
                    oscCwd   = OscCwdParser.ParseOscCwd(combined.AsSpan(), out cwdPartial);

                    int partialStart = OscBuffering.EarliestPartial(titlePartial, cwdPartial);
                    if (partialStart >= 0)
                    {
                        var partial = combined[partialStart..];
                        if (partial.Length <= 512)
                            _oscBuffers[session.Id] = partial;
                    }
                }
                else
                {
                    // Fast path — parse Span directly, no allocation unless partial found.
                    oscTitle = OscTitleParser.ParseOscTitle(output, out titlePartial);
                    oscCwd   = OscCwdParser.ParseOscCwd(output, out cwdPartial);

                    int partialStart = OscBuffering.EarliestPartial(titlePartial, cwdPartial);
                    if (partialStart >= 0)
                    {
                        var partial = output[partialStart..].ToString();
                        if (partial.Length <= 512)
                            _oscBuffers[session.Id] = partial;
                    }
                }

                Dispatcher.BeginInvoke(() =>
                {
                    session.IsBusy = true;

                    // Output the user is not looking at is output they have not seen. Checked
                    // here, at the moment it arrives, because that is the only point where
                    // "was anyone watching?" can still be answered — a flag set now survives
                    // until they look, whereas the arrival itself is gone immediately.
                    if (!IsWatching(session))
                        session.HasUnseenOutput = true;

                    // Restart the idle timer: 500 ms after output stops the row drops out of
                    // the busy colour, and lands on unseen or seen depending on the flag
                    // above. That transition is what reports "the job finished".
                    if (!_idleTimers.TryGetValue(session.Id, out var timer))
                    {
                        timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
                        timer.Tick += (_, _) => { timer.Stop(); session.IsBusy = false; };
                        _idleTimers[session.Id] = timer;
                    }
                    timer.Stop();
                    timer.Start();

                    // A name the user chose wins over whatever the shell keeps announcing.
                    if (oscTitle is not null && !session.HasCustomTitle)
                        session.Title = oscTitle;

                    if (oscCwd is not null)
                    {
                        session.WorkingDirectory        = oscCwd;
                        session.ReportsWorkingDirectory = true;
                    }
                });
            };
        };
    }

    /// <summary>
    /// Captures each session's directory, then writes the workspace file, discarding any
    /// failure. This is what the <c>Closing</c> and <c>SessionEnding</c> paths use.
    /// </summary>
    internal void SaveWorkspace() => TrySaveWorkspace(out _);

    /// <summary>
    /// The same save, reporting why it failed. <c>App</c> uses this while handling a crash:
    /// saving is the one thing worth doing there, so a save that quietly does nothing has to
    /// be able to say so in the crash log.
    ///
    /// Both are internal rather than private for that caller. Everything touched here —
    /// the view-model, the terminals, the sessions — is thread-affine WPF state, so this must
    /// run on the UI thread; <c>App</c> marshals onto it when the crash arrived elsewhere.
    /// </summary>
    internal bool TrySaveWorkspace(out Exception? error)
    {
        CaptureWorkingDirectories();
        return WorkspaceStore.TrySave(_vm.ToState(), out error);
    }

    /// <summary>
    /// Fallback for sessions whose shell never reported a directory itself: ask the OS for the
    /// process's working directory. Run once while closing.
    ///
    /// Sessions that did report (<see cref="SessionViewModel.ReportsWorkingDirectory"/>) are
    /// skipped deliberately. For PowerShell the two sources disagree — the report says where
    /// the user is, the process still says where the session started — so overwriting here
    /// would throw away the right answer. This path is what makes <c>cmd.exe</c>, where <c>cd</c>
    /// does move the process, and unknown shells work without any hook.
    /// </summary>
    private void CaptureWorkingDirectories()
    {
        foreach (var session in _vm.Sessions)
        {
            if (session.ReportsWorkingDirectory) continue;
            if (!_terminals.TryGetValue(session.Id, out var term)) continue;
            if (ShellProcessInspector.GetPid(term.ConPTYTerm?.Process) is not { } pid) continue;

            if (ShellProcessInspector.GetWorkingDirectory(pid) is { } directory)
                session.WorkingDirectory = directory;
        }
    }

    private void DetachTerminal(SessionViewModel session)
    {
        if (!_terminals.TryGetValue(session.Id, out var term)) return;
        TerminalHost.Children.Remove(term);
        _terminals.Remove(session.Id);
        // EasyTerminalControl doesn't implement IDisposable publicly,
        // but try anyway in case a future version does.
        (term as IDisposable)?.Dispose();

        if (_idleTimers.TryGetValue(session.Id, out var timer))
        {
            timer.Stop();
            _idleTimers.Remove(session.Id);
        }

        _oscBuffers.TryRemove(session.Id, out _);
        _kittyStates.Remove(session.Id);
    }

    /// <summary>
    /// Shows the terminal for the active session; hides all others.
    /// Uses Hidden (not Collapsed) so each HwndHost keeps its HWND alive
    /// and the shell process keeps running in the background.
    /// </summary>
    private void UpdateVisibility()
    {
        var activeId = _vm.ActiveSession?.Id;
        foreach (var (id, term) in _terminals)
            term.Visibility = id == activeId ? Visibility.Visible : Visibility.Hidden;

        // Switching to a session is looking at it.
        MarkShownSessionSeen();

        FocusActiveTerminal();
    }

    /// <summary>
    /// True when the user can actually see <paramref name="session"/>: it is the one on
    /// screen, this window is in the foreground, and the window is not minimized.
    ///
    /// <para>All three conditions matter. Output arriving in a hidden session has not been
    /// seen, and neither has output that arrives in the visible one while the app sits behind
    /// a browser — which is the common case for a long build. <c>Window.IsActive</c> covers
    /// the foreground test; the explicit <c>WindowState</c> test covers minimized, which is
    /// also inactive in practice but is the state the whole feature exists for, so it is
    /// asserted rather than assumed.</para>
    /// </summary>
    private bool IsWatching(SessionViewModel session)
        => ReferenceEquals(_vm.ActiveSession, session)
           && IsActive
           && WindowState != WindowState.Minimized;

    /// <summary>
    /// Clears the unseen flag on the session on screen, if the user is in fact looking at it.
    /// Called from the two paths that can make a session watched without any output arriving:
    /// a selection change (through <see cref="UpdateVisibility"/>) and the window coming to
    /// the foreground. Everything else goes through <see cref="IsWatching"/> at arrival time.
    /// </summary>
    private void MarkShownSessionSeen()
    {
        if (_vm.ActiveSession is { } session && IsWatching(session))
            session.HasUnseenOutput = false;
    }

    /// <summary>
    /// Puts keyboard focus on the shown terminal, which is where every key is meant to go.
    ///
    /// This is the mechanism behind "every keystroke reaches the shell", and it is deliberately
    /// not done by forwarding keys: once the hosted console window holds Win32 focus, Windows
    /// delivers each message to it directly, so dead keys, IME composition, AltGr characters,
    /// key repeat and the VT encoding of arrows and function keys all keep working. Forwarding
    /// them by hand would mean reimplementing that translation, and the first casualties would
    /// be the AltGr characters on every layout outside the US.
    ///
    /// Both calls are deliberate. <c>Focus()</c> moves WPF's keyboard focus to the host
    /// element, and <c>SetFocus</c> pushes Win32 focus into the hosted HWND, because an
    /// <see cref="System.Windows.Interop.HwndHost"/> does not reliably propagate the first on
    /// its own - the same unreliability that made the old <c>_anyTerminalHasFocus</c> flag
    /// unusable as a guard for Tab.
    ///
    /// Does nothing when no session is shown. That is a reachable state, not a guard against
    /// the impossible: a selected group header leaves <c>ActiveSession</c> null with every
    /// shell still running, and closing the last session empties the collection.
    /// </summary>
    private void FocusActiveTerminal()
    {
        if (_vm.ActiveSession is not { } session) return;
        if (!_terminals.TryGetValue(session.Id, out var term)) return;
        if (term.Visibility != Visibility.Visible) return;

        term.Focus();

        if (HostedWindow(term) is { Handle: var hwnd } && hwnd != IntPtr.Zero)
            SetFocus(hwnd);
    }

    /// <summary>
    /// Finds the hosted Win32 window inside a terminal control by walking the visual tree.
    ///
    /// <see cref="EasyTerminalControl"/> composes an
    /// <see cref="System.Windows.Interop.HwndHost"/> rather than deriving from one, so it
    /// exposes no <c>Handle</c> of its own - and that handle is exactly what Win32 focus has
    /// to land on, since WPF focus stops at the host element.
    /// </summary>
    private static HwndHost? HostedWindow(DependencyObject root)
    {
        if (root is HwndHost host) return host;

        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
            if (HostedWindow(VisualTreeHelper.GetChild(root, i)) is { } found)
                return found;

        return null;
    }

    // ── Collection / property change handlers ───────────────────────────

    private void OnSessionsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        // Move just reorders the collection — terminals stay as they are.
        if (e.Action == NotifyCollectionChangedAction.Move) return;

        if (e.NewItems is not null)
            foreach (SessionViewModel s in e.NewItems)
                AttachTerminal(s);

        if (e.OldItems is not null)
            foreach (SessionViewModel s in e.OldItems)
                DetachTerminal(s);
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.ActiveSession))
            UpdateVisibility();
    }

    // ── Keyboard forwarding ──────────────────────────────────────────────

    /// <summary>
    /// Intercepts Win32 messages before WPF processes them.
    /// WPF's HwndHost tab-traversal runs at the Win32 level and never reaches
    /// OnPreviewKeyDown, so this is the only reliable interception point.
    /// </summary>
    private void OnThreadPreprocessMessage(ref MSG msg, ref bool handled)
    {
        if (handled || !IsActive) return;

        const int WM_KEYDOWN    = 0x0100;
        const int WM_KEYUP      = 0x0101;
        const int WM_SYSKEYDOWN = 0x0104;
        const int WM_SYSKEYUP   = 0x0105;

        if (_swallowAltRelease && (int)msg.wParam == TerminalShortcuts.VkAlt)
        {
            // Windows opens the window menu when Alt is released with no key pressed in
            // between, and it never saw the key that was written to the shell below.
            handled            = msg.message is WM_KEYUP or WM_SYSKEYUP;
            _swallowAltRelease = !handled && msg.message == WM_SYSKEYDOWN && WasAlreadyDown(msg);
            if (handled) return;
        }

        // Every Alt combination arrives as WM_SYSKEYDOWN, and that separation is load-bearing:
        // Alt+F4 and Alt+Space belong to Windows. The only thing that may claim one is the
        // Kitty encoder, which declines both and does nothing until an application opts in.
        if (msg.message == WM_SYSKEYDOWN)
        {
            if (_vm.ActiveSession is { } shown
                && _terminals.TryGetValue(shown.Id, out var target)
                && TryWriteKittyKey(shown, target, msg))
            {
                handled            = true;
                _swallowAltRelease = true;
            }
            return;
        }

        if (msg.message != WM_KEYDOWN) return;

        var shortcut = TerminalShortcuts.Resolve(
            virtualKey:        (int)msg.wParam,
            ctrlDown:          IsDown(TerminalShortcuts.VkControl),
            shiftDown:         IsDown(TerminalShortcuts.VkShift),
            rightAltDown:      IsDown(TerminalShortcuts.VkRightAlt),
            // The guard is that no WPF text input (rename dialog, etc.) has focus. Terminal
            // focus is deliberately not consulted: WPF's GotKeyboardFocus on an HwndHost child
            // is unreliable, and these keys belong to the shell regardless of what WPF thinks.
            textInputHasFocus: Keyboard.FocusedElement is TextBox);

        // Cycling sessions is resolved before the active terminal is looked up, because it is
        // the one shortcut that must work when no terminal is on screen: with a group header
        // selected there is no active session, and Ctrl+Tab is the way out of that state from
        // the keyboard.
        switch (shortcut)
        {
            case TerminalShortcut.NextSession:
                _vm.CycleSession(1);
                handled = true;
                return;

            case TerminalShortcut.PreviousSession:
                _vm.CycleSession(-1);
                handled = true;
                return;
        }

        if (_vm.ActiveSession is not { } session) return;
        if (!_terminals.TryGetValue(session.Id, out var term)) return;

        // Copying a selection and pasting text are this app's own shortcuts and win over the
        // protocol, as they do in other terminals.
        switch (shortcut)
        {
            case TerminalShortcut.CopyOrInterrupt:
            case TerminalShortcut.CopyOnly:
                var selected = term.Terminal?.GetSelectedText();
                if (!string.IsNullOrEmpty(selected))
                {
                    // A failed copy is swallowed rather than thrown: this runs inside the
                    // message pump, where an exception kills the process (see
                    // ClipboardAccess). The key stays handled either way — there was a
                    // selection, so the press meant "copy", and falling through to the
                    // interrupt below would send ETX to the shell instead.
                    //
                    // The notice appears only after WPF's own retry loop has given up, which
                    // takes about a second and does not pump messages, so it reads as "the
                    // window froze, then told me why".
                    if (!ClipboardAccess.TrySetText(selected))
                        ShowNotice("Clipboard is busy – nothing was copied.");

                    handled = true;
                    return;
                }
                break;

            case TerminalShortcut.Paste:
                var text = ClipboardAccess.TryGetText();
                if (!string.IsNullOrEmpty(text))
                {
                    term.ConPTYTerm?.WriteToTerm(text);
                    handled = true;
                    return;
                }
                break;
        }

        // Otherwise the key is the application's, in the encoding it asked for.
        if (TryWriteKittyKey(session, term, msg))
        {
            handled = true;
            return;
        }

        switch (shortcut)
        {
            case TerminalShortcut.ForwardTab:
                term.ConPTYTerm?.WriteToTerm("\t");
                handled = true;
                break;

            case TerminalShortcut.CopyOrInterrupt:
                // No selection -> send interrupt (ETX).
                term.ConPTYTerm?.WriteToTerm("\x03");
                handled = true;
                break;
        }
    }

    private static bool IsDown(int vk) => (GetKeyState(vk) & 0x8000) != 0;

    /// <summary>Bit 30 of a key message: set when the message is an auto-repeat.</summary>
    private static bool WasAlreadyDown(in MSG msg) => ((long)msg.lParam & (1L << 30)) != 0;

    /// <summary>
    /// Whether the layout turns this key, with the modifiers held now, into a printable
    /// character or a dead key.
    /// </summary>
    private static bool TypesText(in MSG msg)
    {
        // Without this flag the call would consume a pending dead key.
        const uint LeaveKeyboardStateAlone = 0x4;

        var state     = new byte[256];
        var character = new char[8];
        if (!GetKeyboardState(state)) return false;

        int count = ToUnicode((uint)msg.wParam, (uint)((long)msg.lParam >> 16) & 0xFF,
            state, character, character.Length, LeaveKeyboardStateAlone);

        return count < 0 || (count > 0 && !char.IsControl(character[0]));
    }

    /// <summary>
    /// Writes the key to the shell in the Kitty protocol's encoding, if the application in the
    /// session enabled it and it changes this key. False leaves the key to the usual path.
    /// </summary>
    private bool TryWriteKittyKey(SessionViewModel session, EasyTerminalControl term, in MSG msg)
    {
        const uint MAPVK_VK_TO_CHAR = 2;
        const uint DeadKey          = 0x80000000;

        if (Keyboard.FocusedElement is TextBox) return false;
        if (term.ConPTYTerm is not { } pty) return false;
        if (!_kittyStates.TryGetValue(session.Id, out var kitty)) return false;

        int  key       = (int)msg.wParam;
        uint character = MapVirtualKey((uint)key, MAPVK_VK_TO_CHAR);

        var sequence = KittyKeyEncoder.Encode(
            flags:        kitty.ActiveFlags,
            virtualKey:   key,
            unshifted:    (character & DeadKey) != 0 ? '\0' : (char)character,
            extended:     ((long)msg.lParam & (1L << 24)) != 0,
            ctrlDown:     IsDown(TerminalShortcuts.VkControl),
            shiftDown:    IsDown(TerminalShortcuts.VkShift),
            leftAltDown:  IsDown(TerminalShortcuts.VkLeftAlt),
            rightAltDown: IsDown(TerminalShortcuts.VkRightAlt),
            ctrlAltTypesText: IsDown(TerminalShortcuts.VkControl)
                              && IsDown(TerminalShortcuts.VkAlt)
                              && TypesText(msg));

        if (sequence is null) return false;

        pty.WriteToTerm(sequence);
        return true;
    }

    // ── Maximize bounds ──────────────────────────────────────────────────

    /// <summary>
    /// A borderless window (<c>WindowStyle="None"</c>) has no OS frame for Windows to
    /// subtract, so the default maximized size is the monitor's whole pixel rectangle —
    /// which covers the taskbar. Answering WM_GETMINMAXINFO with the monitor's work area
    /// fixes that, per-monitor, for every maximize path (button, double-click, Win+Up,
    /// drag-to-top, Aero Snap).
    ///
    /// <paramref name="handled"/> is deliberately left alone: WPF's own WM_GETMINMAXINFO
    /// handler is what enforces this window's MinWidth / MinHeight via ptMinTrackSize, and
    /// claiming the message would skip it. We only overwrite the two fields WPF never sets.
    /// </summary>
    private IntPtr OnWindowMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WM_GETMINMAXINFO = 0x0024;

        if (msg == WM_GETMINMAXINFO)
            ClampMaximizedBounds(hwnd, lParam);

        return IntPtr.Zero;
    }

    private static void ClampMaximizedBounds(IntPtr hwnd, IntPtr lParam)
    {
        const uint MONITOR_DEFAULTTONEAREST = 0x00000002;

        if (lParam == IntPtr.Zero) return;

        var monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
        if (monitor == IntPtr.Zero) return;

        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monitor, ref info)) return;

        var placement = WindowPlacementService.MaximizedPlacement(
            new WindowPlacementService.Bounds(
                info.rcMonitor.Left, info.rcMonitor.Top, info.rcMonitor.Right, info.rcMonitor.Bottom),
            new WindowPlacementService.Bounds(
                info.rcWork.Left, info.rcWork.Top, info.rcWork.Right, info.rcWork.Bottom));

        // The OS pre-fills MINMAXINFO with defaults before the message is dispatched,
        // so read it back and override only the maximized rectangle.
        var mmi = Marshal.PtrToStructure<MINMAXINFO>(lParam);
        mmi.ptMaxPosition = new NativePoint { X = placement.X,     Y = placement.Y      };
        mmi.ptMaxSize     = new NativePoint { X = placement.Width, Y = placement.Height };
        Marshal.StructureToPtr(mmi, lParam, false);
    }

    // ── Transient notices ───────────────────────────────────────────────

    /// <summary>
    /// Slides a short notice into the bottom-right corner of the work area — above the clock
    /// for the usual bottom taskbar — and lets it fade out on its own.
    ///
    /// This exists because the obvious alternatives do not work here. An overlay inside
    /// <c>TerminalHost</c> would be invisible: the terminal is an <c>HwndHost</c>, and a
    /// native child window paints over WPF content whatever <c>Panel.ZIndex</c> says. A
    /// <c>MessageBox</c> would be worse than the problem it reports — it is modal, so the
    /// keystroke that dismisses it is a keystroke taken away from the shell, and the next
    /// characters of a half-typed command land on its OK button.
    ///
    /// Every failure path returns without a notice rather than throwing: this is reached from
    /// the message-pump hook, where an exception would terminate the process.
    /// </summary>
    private void ShowNotice(string message, NoticeKind kind = NoticeKind.Warning)
    {
        const uint MONITOR_DEFAULTTONEAREST = 0x00000002;

        var hwnd = new WindowInteropHelper(this).Handle;

        var monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
        if (monitor == IntPtr.Zero) return;

        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monitor, ref info)) return;

        var work = new WindowPlacementService.Bounds(
            info.rcWork.Left, info.rcWork.Top, info.rcWork.Right, info.rcWork.Bottom);

        // Anchor on this window, so the notice sits in the app's own corner and travels with
        // it. GetWindowRect rather than Left/Top: for a maximized window WPF reports the
        // position it will return to when restored, which would put the notice in the wrong
        // corner in the most common window state of all.
        //
        // A minimized window is reported far off-screen, so it anchors on the work area
        // instead. Reaching this at all would take a key press in a window that is not on
        // screen, but the fallback costs one line.
        var anchor = work;
        if (WindowState != WindowState.Minimized && GetWindowRect(hwnd, out var rect))
            anchor = new WindowPlacementService.Bounds(rect.Left, rect.Top, rect.Right, rect.Bottom);

        var spot = WindowPlacementService.ToastPlacement(
            anchor,
            work,
            ToastWindow.ToastWidth,
            ToastWindow.ToastHeight,
            ToastWindow.ToastMargin,
            // GetWindowRect and GetMonitorInfo speak physical pixels, Window.Left/Top speak
            // DIPs. With no app manifest this app is system-DPI-aware, so the main window's
            // scale is the only scale there is.
            VisualTreeHelper.GetDpi(this).DpiScaleX);

        // Owner, so the notice closes with the main window: WPF's default ShutdownMode is
        // OnLastWindowClose, and a visible notice would otherwise keep the process alive.
        _toast ??= new ToastWindow { Owner = this };
        _toast.Show(message, spot.X, spot.Y, kind);
    }

    // ── Window controls ──────────────────────────────────────────────────

    private void MinimizeButton_Click(object sender, RoutedEventArgs e)
        => WindowState = WindowState.Minimized;

    private void MaximizeButton_Click(object sender, RoutedEventArgs e)
        => WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;

    private void CloseButton_Click(object sender, RoutedEventArgs e)
        => Close();

    // ── Clear history ───────────────────────────────────────────────────

    /// <summary>
    /// The session row a context-menu item was opened on.
    ///
    /// The menu is declared inside a <c>DataTemplate</c>, so it is not in the visual tree;
    /// its target is read through <c>PlacementTarget</c>, which is how the command bindings
    /// in <c>MainWindow.xaml</c> reach the same row.
    /// </summary>
    private static SessionViewModel? ContextMenuSession(object sender)
        => (sender as MenuItem)?.Parent is ContextMenu menu && menu.PlacementTarget is FrameworkElement target
            ? target.DataContext as SessionViewModel
            : null;

    /// <summary>
    /// Purges one session's scrollback — and says so, because the sequence it sends erases
    /// only the lines <i>above</i> the viewport. The visible screen, the prompt and the cursor
    /// are all left exactly as they were, so a successful clear looks identical to a click
    /// that did nothing at all: the one observable difference is that scrolling up no longer
    /// reaches the old output. The notice is what tells the two apart.
    ///
    /// The target is the row the menu was opened on, <b>not</b> <c>ActiveSession</c>: a
    /// right-click names its own session, and that session may be a hidden one. Clearing it
    /// works anyway — inactive terminals are <c>Hidden</c>, not <c>Collapsed</c>, so the
    /// control and its buffer are alive — and <c>WriteToUITerminal</c> does not pass through
    /// <c>InterceptOutputToUITerminal</c>, so the row does not flash as if the shell had
    /// produced output.
    /// </summary>
    private void ClearHistory_Click(object sender, RoutedEventArgs e)
    {
        if (ContextMenuSession(sender) is not { } session
            || !_terminals.TryGetValue(session.Id, out var term)
            || term.ConPTYTerm is null)
        {
            // Reachable before the control is loaded: a session has no ConPTYTerm until then.
            ShowNotice("This session is not ready yet.");
            return;
        }

        // Send the CSI 3 J escape sequence directly to the terminal renderer
        // via WriteToUITerminal.  This bypasses the shell entirely — nothing
        // is typed into the prompt — and tells the renderer to purge its
        // scrollback buffer while leaving visible content untouched.
        var seq = TerminalHistoryService.BuildClearSequence();
        term.ConPTYTerm.WriteToUITerminal(seq.AsSpan());

        ShowNotice("Scrollback cleared.", NoticeKind.Success);

        // The menu held the keyboard while it was open and restores focus as it closes —
        // which happens after this handler returns, so a direct call here would be undone by
        // it. Nothing else refocuses on this path: clearing a scrollback changes nothing in
        // the view-model, so UpdateVisibility never runs, and a right-click does not reach
        // the sidebar's mouse-up handler either.
        Dispatcher.BeginInvoke(FocusActiveTerminal);
    }

    // ── Drag-and-drop reordering ─────────────────────────────────────────

    private void SessionList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _dragStartPoint = e.GetPosition(null);
        _draggedSession = (e.OriginalSource as FrameworkElement)?.DataContext as SessionViewModel;
    }

    /// <summary>
    /// Returns focus to the terminal after a click in the sidebar. Selecting a *different*
    /// session already refocuses through <see cref="UpdateVisibility"/>, but clicking the row
    /// that is already shown changes nothing in the view-model, so without this the sidebar
    /// would quietly keep focus and the next keystroke would go to the ListBox.
    /// </summary>
    private void SessionList_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        => FocusActiveTerminal();

    private void SessionList_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _draggedSession is null) return;

        var pos = e.GetPosition(null);
        if (Math.Abs(pos.X - _dragStartPoint.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(pos.Y - _dragStartPoint.Y) < SystemParameters.MinimumVerticalDragDistance)
            return;

        _dragSourceContainer = SessionList.ItemContainerGenerator
                                   .ContainerFromItem(_draggedSession) as FrameworkElement;
        if (_dragSourceContainer is not null)
            _dragSourceContainer.Opacity = 0.4;

        DragDrop.DoDragDrop((DependencyObject)sender, _draggedSession, DragDropEffects.Move);

        // DoDragDrop blocks until drag ends — restore unconditionally here.
        if (_dragSourceContainer is not null)
        {
            _dragSourceContainer.Opacity = 1.0;
            _dragSourceContainer = null;
        }
        _draggedSession = null;
    }

    private void SessionList_DragOver(object sender, DragEventArgs e)
    {
        UpdateDropLine(e.GetPosition(SessionList));
        e.Effects = DragDropEffects.Move;
        e.Handled = true;
    }

    private void SessionList_Drop(object sender, DragEventArgs e)
    {
        HideDropLine();
        if (_draggedSession is null) return;

        var listBox = (ListBox)sender;

        // The list holds rows (group headers + sessions), so a row index is not a session
        // index. SidebarDrop translates the drop position into "which group, and where in
        // Sessions"; ApplyDrop then only reorders and re-tags — never removes — so the
        // dragged session's shell survives being moved into or out of a group.
        int insertAt = GetInsertIndex(listBox, e.GetPosition(listBox));

        var target = SidebarDrop.Resolve(
            _vm.SidebarRows.ToList(), insertAt, _draggedSession, _vm.Sessions.ToList());

        _vm.ApplyDrop(_draggedSession, target);

        _draggedSession = null;

        // DoDragDrop swallows the mouse-up, so SessionList_PreviewMouseLeftButtonUp never
        // runs for a drag and the sidebar would keep focus after a reorder.
        FocusActiveTerminal();
    }

    private void SessionList_DragLeave(object sender, DragEventArgs e)
        => HideDropLine();

    private void UpdateDropLine(Point dropPos)
    {
        double lineY = SessionList.ActualHeight - 2; // default: after last item

        for (int i = 0; i < SessionList.Items.Count; i++)
        {
            if (SessionList.ItemContainerGenerator.ContainerFromIndex(i) is not FrameworkElement item)
                continue;
            var topY = item.TranslatePoint(new Point(0, 0), SessionList).Y;
            var midY = topY + item.ActualHeight / 2;
            if (dropPos.Y < midY) { lineY = topY; break; }
            if (i == SessionList.Items.Count - 1)
                lineY = topY + item.ActualHeight;
        }

        Canvas.SetTop(DropLine, lineY - 1);
        Canvas.SetLeft(DropLine, 8);
        DropLine.Width      = DropCanvas.ActualWidth - 16;
        DropLine.Visibility = Visibility.Visible;
    }

    private void HideDropLine()
        => DropLine.Visibility = Visibility.Collapsed;

    /// <summary>
    /// The row index the drop line sits in front of: 0 above everything,
    /// <c>Items.Count</c> below everything. Note this is an insert-before index, unlike a
    /// Move() target — <see cref="SidebarDrop"/> converts it.
    /// </summary>
    private static int GetInsertIndex(ListBox listBox, Point dropPos)
    {
        for (int i = 0; i < listBox.Items.Count; i++)
        {
            if (listBox.ItemContainerGenerator.ContainerFromIndex(i) is not FrameworkElement item)
                continue;
            var midY = item.TranslatePoint(new Point(0, item.ActualHeight / 2), listBox).Y;
            if (dropPos.Y < midY) return i;
        }
        return listBox.Items.Count;
    }

    // ── Rename handler ───────────────────────────────────────────────────

    private void OnRenameRequested(SessionViewModel session)
    {
        var dialog = new RenameDialog(session.Title) { Owner = this };
        if (dialog.ShowDialog() == true && dialog.NewName is not null)
        {
            session.Title = dialog.NewName;
            // From now on the shell's OSC titles are ignored for this session, and that
            // choice is persisted — otherwise a restored name is lost on the next startup.
            session.HasCustomTitle = true;
        }

        // The dialog took focus away from the terminal; without this, closing it leaves focus
        // on whatever WPF element opened it.
        FocusActiveTerminal();
    }

    private void OnGroupRenameRequested(SessionGroupViewModel group)
    {
        var dialog = new RenameDialog(group.Title) { Owner = this, Title = "Rename Group" };
        if (dialog.ShowDialog() == true && dialog.NewName is not null)
            group.Title = dialog.NewName;

        FocusActiveTerminal();
    }

    /// <summary>
    /// Closing a group kills every shell inside it, so confirm before letting the
    /// view-model go ahead. The view-model only asks for non-empty groups.
    /// </summary>
    private void OnGroupCloseRequested(SessionGroupViewModel group)
    {
        int count = _vm.SessionsIn(group).Count;
        string message =
            $"Close \"{group.Title}\" and its {count} session{(count == 1 ? "" : "s")}? " +
            "The shells running inside will be terminated.";

        if (ConfirmDialog.Ask(this, "Close Group", message, "Close Group"))
            _vm.CloseGroupConfirmed(group);
    }
}
