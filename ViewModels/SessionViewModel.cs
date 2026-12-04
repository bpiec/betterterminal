using System.Globalization;
using BetterTerminal.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterTerminal.ViewModels;

/// <summary>
/// UI state for one session entry in the sidebar.
/// Title is observable so renaming updates the list in real-time.
/// </summary>
public partial class SessionViewModel : ObservableObject
{
    [ObservableProperty]
    private string _title;

    /// <summary>
    /// True while the session is producing output (cleared by the idle timer ~500 ms
    /// after output stops). This is <b>activity</b>, not selection — the selected row
    /// is <c>MainViewModel.SelectedRow</c>.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Status))]
    private bool _isBusy;

    /// <summary>
    /// True when output has arrived that the user has not looked at. Set by the output
    /// callback unless the user is watching this very session, and cleared by
    /// <c>MainWindow</c> when they are — which means the session is on screen <i>and</i> the
    /// window is in the foreground, since output that arrives while the app is behind a
    /// browser has not been seen either.
    ///
    /// <para>Not persisted: after a restart every shell is a new process, so nothing has been
    /// missed yet. Restored sessions do come up red as their shells print banners into
    /// terminals nobody is looking at, which is the flag being right rather than wrong.</para>
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Status))]
    private bool _hasUnseenOutput;

    /// <summary>
    /// Group membership, or null when the session sits loose in the sidebar.
    /// Changing this is the <i>only</i> step needed to move a session between groups:
    /// <c>MainViewModel.Sessions</c> stays untouched, so the ConPTY terminal is never
    /// detached and the shell keeps running.
    /// </summary>
    [ObservableProperty]
    private Guid? _groupId;

    /// <summary>
    /// True when this session is drawn inside a group, so the sidebar indents its row.
    /// Maintained by <c>MainViewModel</c> rather than derived from <see cref="GroupId"/>,
    /// because a stale id means "ungrouped" and only the owner knows which groups exist.
    /// </summary>
    [ObservableProperty]
    private bool _isGrouped;

    /// <summary>
    /// The single value the sidebar binds its colours to, and the precedence rule between the
    /// two flags above: working outranks unread. A hidden session that is still producing
    /// output reads as <see cref="SessionStatus.Busy"/>, and turns
    /// <see cref="SessionStatus.Unseen"/> the moment it falls quiet — so the colour change
    /// itself is the "it finished" signal.
    ///
    /// Derived rather than stored, so the two flags cannot drift out of step with it;
    /// <c>NotifyPropertyChangedFor</c> on both is what makes the bindings follow.
    /// </summary>
    public SessionStatus Status =>
        IsBusy          ? SessionStatus.Busy   :
        HasUnseenOutput ? SessionStatus.Unseen :
                          SessionStatus.Seen;

    public Guid   Id    { get; }
    public string Shell { get; }

    /// <summary>
    /// Last known directory, used to reopen the session there — from the shell's own OSC 9;9
    /// report, or from the process for shells that get no hook. Written from the UI thread by
    /// the output callback; nothing binds to it, so it is a plain property rather than an
    /// observable one.
    /// </summary>
    public string? WorkingDirectory { get; set; }

    /// <summary>
    /// True once the shell has reported its directory itself (OSC 9;9). Not persisted — it
    /// describes this run only. While true, the process-level fallback must leave
    /// <see cref="WorkingDirectory"/> alone: for PowerShell the reported value is where the
    /// user actually is, while the process still points at the startup directory.
    /// </summary>
    public bool ReportsWorkingDirectory { get; set; }

    /// <summary>
    /// Set when the user renames the session, and persisted. While true the OSC title stream
    /// is ignored for this session — otherwise the shell would overwrite the chosen name
    /// moments after a restore.
    /// </summary>
    public bool HasCustomTitle { get; set; }

    public SessionViewModel(Session model)
    {
        Id               = model.Id;
        Shell            = model.Shell;
        WorkingDirectory = model.WorkingDirectory;
        HasCustomTitle   = model.HasCustomTitle;
        _title           = model.Title;
        _groupId         = model.GroupId;
    }

    /// <summary>
    /// Leading emoji / Nerd-Font glyph extracted from <see cref="Title"/>, or null.
    /// OSC-emitted titles like "🐍 python" or " src" are split here.
    /// </summary>
    public string? Icon         => ExtractIcon(Title);

    /// <summary>Title with any leading icon (and its trailing space) stripped.</summary>
    public string  DisplayTitle => StripIcon(Title);

    partial void OnTitleChanged(string value)
    {
        OnPropertyChanged(nameof(Icon));
        OnPropertyChanged(nameof(DisplayTitle));
    }

    // ── Icon parsing helpers ─────────────────────────────────────────────

    private static string? ExtractIcon(string title)
    {
        if (string.IsNullOrEmpty(title)) return null;
        var grapheme = StringInfo.GetNextTextElement(title);
        return IsIconGrapheme(grapheme) ? grapheme : null;
    }

    private static string StripIcon(string title)
    {
        var icon = ExtractIcon(title);
        return icon is null ? title : title[icon.Length..].TrimStart();
    }

    /// <summary>
    /// Returns true for grapheme clusters that are visual icons rather than text:
    ///   • Multi-code-unit clusters  — surrogate pairs (emoji above U+FFFF), ZWJ sequences
    ///   • U+2600–U+FFFF             — Misc symbols, dingbats, emoji blocks
    ///   • U+E000–U+F8FF             — Nerd Fonts private-use area
    /// </summary>
    private static bool IsIconGrapheme(string grapheme)
    {
        if (string.IsNullOrEmpty(grapheme)) return false;
        if (grapheme.Length > 1) return true;          // surrogate pair or ZWJ sequence
        var cp = grapheme[0];
        return cp >= '\u2600'                           // symbols / emoji / dingbats
            || (cp >= '\uE000' && cp <= '\uF8FF');      // Nerd Fonts PUA
    }

    /// <summary>Snapshot back to a persisted model.</summary>
    public Session ToModel() => new()
    {
        Id               = Id,
        Shell            = Shell,
        Title            = Title,
        WorkingDirectory = WorkingDirectory,
        HasCustomTitle   = HasCustomTitle,
        GroupId          = GroupId,
    };
}
