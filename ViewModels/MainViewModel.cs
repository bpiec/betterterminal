using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using BetterTerminal.Models;
using BetterTerminal.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BetterTerminal.ViewModels;

/// <summary>
/// Root view-model: owns the flat session list, the group list, and the flattened
/// sidebar row list derived from both.
///
/// <para><b>Sessions stays flat and complete.</b> It is the single collection the view
/// watches to create and destroy ConPTY terminals, so grouping must never add or remove
/// anything from it — moving a session between groups is only a
/// <see cref="SessionViewModel.GroupId"/> change, which keeps the shell alive.</para>
///
/// <para><b>Selection can be a session or a group.</b> <see cref="SelectedRow"/> is the
/// authority; <see cref="ActiveSession"/> is it narrowed to a session, and is null while a
/// group header is selected — which is what makes the terminal area go empty.</para>
/// </summary>
public partial class MainViewModel : ObservableObject
{
    /// <summary>
    /// The session whose terminal is shown, or null when a group header is selected
    /// (or nothing is). Derived from <see cref="SelectedRow"/>.
    /// </summary>
    [ObservableProperty]
    private SessionViewModel? _activeSession;

    /// <summary>
    /// The selected sidebar row — a <see cref="SessionViewModel"/> or a
    /// <see cref="SessionGroupViewModel"/>. Bound to <c>ListBox.SelectedItem</c>.
    /// </summary>
    [ObservableProperty]
    private object? _selectedRow;

    /// <summary>Every live session, in sidebar order within its group. Drives terminal lifecycle.</summary>
    public ObservableCollection<SessionViewModel> Sessions { get; } = new();

    /// <summary>Groups in sidebar order. Order here is the only source of group ordering.</summary>
    public ObservableCollection<SessionGroupViewModel> Groups { get; } = new();

    /// <summary>What the sidebar renders: headers and sessions flattened by <see cref="SidebarLayout"/>.</summary>
    public ObservableCollection<object> SidebarRows { get; } = new();

    /// <summary>
    /// Headline for the terminal area while <see cref="ActiveSession"/> is null. Selecting a
    /// group header is a normal state now, not an error, so the message says which group and
    /// what is still running inside it.
    /// </summary>
    [ObservableProperty]
    private string _emptyStateHeading = "";

    /// <summary>Second line of the same message.</summary>
    [ObservableProperty]
    private string _emptyStateDetail = "";

    /// <summary>The view shows its rename dialog and writes the new title back.</summary>
    public event Action<SessionViewModel>? RenameRequested;

    /// <summary>The view shows its rename dialog for a group header.</summary>
    public event Action<SessionGroupViewModel>? GroupRenameRequested;

    /// <summary>
    /// Closing a non-empty group destroys shells, so the view must confirm first and then
    /// call <see cref="CloseGroupConfirmed"/>. Empty groups close without asking.
    /// </summary>
    public event Action<SessionGroupViewModel>? GroupCloseRequested;

    public MainViewModel()
    {
        Sessions.CollectionChanged += OnSessionsCollectionChanged;
        Groups.CollectionChanged   += OnGroupsCollectionChanged;
        AddSession();
    }

    // ── Session commands ────────────────────────────────────────────────

    [RelayCommand]
    private void AddSession()
    {
        var group = TargetGroupForNewSession();

        // A collapsed target would swallow the new row, leaving "+" with no visible
        // result, so open the group first.
        if (group is not null)
            group.IsExpanded = true;

        var vm = new SessionViewModel(new Session
        {
            Title   = $"Terminal {Sessions.Count + 1}",
            Shell   = ShellLocator.Resolve(),
            GroupId = group?.Id,
        });
        Sessions.Add(vm);
        SelectedRow = vm;
    }

    /// <summary>
    /// Where "+" puts a new session: the group whose header is selected, or the group of
    /// the selected session. A loose session, no selection, or a session with a stale
    /// group id all mean ungrouped.
    /// </summary>
    private SessionGroupViewModel? TargetGroupForNewSession() => SelectedRow switch
    {
        SessionGroupViewModel group when Groups.Contains(group) => group,
        SessionViewModel session                               => GroupOf(session),
        _                                                      => null,
    };

    /// <summary>
    /// Closes <paramref name="session"/> and, if it was the one on screen, shows the row that
    /// takes its place in the sidebar — the next one down, or the last session when it was
    /// the bottom row.
    ///
    /// <para>"Which row takes its place" is asked of
    /// <see cref="SidebarLayout.SessionOrder"/>, not of <see cref="Sessions"/>: the two
    /// disagree as soon as anything is grouped, so closing the shown session used to jump the
    /// selection to a session somewhere else entirely — the same surprise
    /// <see cref="CycleSession"/> had. A collapsed group is opened when the replacement lives
    /// inside one, so closing a session always leaves a terminal on screen rather than a
    /// group header and an empty area.</para>
    /// </summary>
    [RelayCommand]
    private void CloseSession(SessionViewModel? session)
    {
        if (session is null || !Sessions.Contains(session)) return;

        // Where the closed session sat on screen. Taken before the removal, because
        // afterwards there is nothing left to locate.
        int row = SidebarLayout.SessionOrder(Sessions, Groups).IndexOf(session);

        // Only take over the selection if this session was the one on screen. Closing a
        // background session from the context menu must not move the selection — in
        // particular not when a group header is selected and ActiveSession is already null.
        bool wasShown = ReferenceEquals(ActiveSession, session);

        Sessions.Remove(session);   // rebuilds rows; selection falls back if it pointed here

        if (!wasShown) return;

        if (Sessions.Count == 0)
        {
            SelectedRow = null;
            return;
        }

        var order  = SidebarLayout.SessionOrder(Sessions, Groups);
        var target = order[Math.Clamp(row, 0, order.Count - 1)];

        if (GroupOf(target) is { IsExpanded: false } group)
            group.IsExpanded = true;

        SelectSession(target);
    }

    [RelayCommand]
    private void RequestRename(SessionViewModel? session)
    {
        if (session is not null)
            RenameRequested?.Invoke(session);
    }

    /// <summary>
    /// Moves to the next session down the sidebar, or the previous one when
    /// <paramref name="delta"/> is negative, wrapping at both ends. This is what Ctrl+Tab
    /// does, and it is the only way to change sessions from the keyboard now that Tab is
    /// forwarded to the shell.
    ///
    /// Three cases decide the shape of this method:
    ///
    /// It steps through <see cref="SidebarLayout.SessionOrder"/>, not <see cref="Sessions"/>.
    /// Those two agree only while nothing is grouped: <see cref="Sessions"/> is creation
    /// order, so a session added to a group sits at the end of it while its row is drawn in
    /// the middle of the sidebar. Cycling that collection therefore moved the selection in an
    /// order that looked like "newest first" rather than top-to-bottom.
    ///
    /// It still covers sessions inside collapsed groups, so a session can never be
    /// unreachable from the keyboard just because somebody collapsed its group. That means it
    /// may land on a session with no row of its own, and <see cref="SelectSession"/> would
    /// then fall back to selecting the group header — which shows no terminal at all. So a
    /// collapsed group is opened first, exactly as "+" does.
    ///
    /// A null <see cref="ActiveSession"/> (a group header is selected, or nothing is) has no
    /// position to step from, so the walk starts at whichever end the direction implies
    /// instead of skipping the first session.
    /// </summary>
    public void CycleSession(int delta)
    {
        if (Sessions.Count == 0 || delta == 0) return;

        var order = SidebarLayout.SessionOrder(Sessions, Groups);

        int current = ActiveSession is { } active ? order.IndexOf(active) : -1;

        int next = current < 0
            ? (delta > 0 ? 0 : order.Count - 1)
            : (((current + delta) % order.Count) + order.Count) % order.Count;

        var target = order[next];

        if (GroupOf(target) is { IsExpanded: false } group)
            group.IsExpanded = true;

        SelectSession(target);
    }

    // ── Group commands ──────────────────────────────────────────────────

    /// <summary>Creates an empty group at the end of the list (sidebar button).</summary>
    [RelayCommand]
    private void CreateGroup() => AddGroup();

    /// <summary>Creates a group containing just <paramref name="session"/> (context menu).</summary>
    [RelayCommand]
    private void CreateGroupFromSession(SessionViewModel? session)
    {
        if (session is null || !Sessions.Contains(session)) return;

        var group = AddGroup();
        session.GroupId = group.Id;
    }

    [RelayCommand]
    private void ToggleGroup(SessionGroupViewModel? group)
    {
        if (group is not null)
            group.IsExpanded = !group.IsExpanded;
    }

    [RelayCommand]
    private void RequestGroupRename(SessionGroupViewModel? group)
    {
        if (group is not null)
            GroupRenameRequested?.Invoke(group);
    }

    /// <summary>
    /// Asks the view to confirm, because closing a group kills every shell inside it.
    /// An empty group has nothing to lose, so it closes straight away.
    /// </summary>
    [RelayCommand]
    private void RequestCloseGroup(SessionGroupViewModel? group)
    {
        if (group is null || !Groups.Contains(group)) return;

        if (SessionsIn(group).Count == 0)
            CloseGroupConfirmed(group);
        else
            GroupCloseRequested?.Invoke(group);
    }

    /// <summary>Closes every session in the group, then the group itself. Called after the view confirms.</summary>
    public void CloseGroupConfirmed(SessionGroupViewModel? group)
    {
        if (group is null || !Groups.Contains(group)) return;

        foreach (var session in SessionsIn(group))
            CloseSession(session);

        Groups.Remove(group);
    }

    /// <summary>
    /// Moves a session into <paramref name="group"/>, or out of any group when it is null.
    /// Deliberately not a command: drag-and-drop and the context menu both need two
    /// arguments, and nothing is removed from <see cref="Sessions"/>, so the terminal survives.
    /// </summary>
    public void MoveSessionToGroup(SessionViewModel? session, SessionGroupViewModel? group)
    {
        if (session is null || !Sessions.Contains(session)) return;
        if (group is not null && !Groups.Contains(group)) return;

        session.GroupId = group?.Id;
    }

    /// <summary>Takes a session out of its group, leaving it loose in the sidebar.</summary>
    public void UngroupSession(SessionViewModel? session) => MoveSessionToGroup(session, null);

    /// <summary>Command form of <see cref="UngroupSession"/>, for the session context menu.</summary>
    [RelayCommand]
    private void Ungroup(SessionViewModel? session) => UngroupSession(session);

    /// <summary>
    /// Applies a drag-and-drop: puts <paramref name="session"/> in the target group and
    /// reorders <see cref="Sessions"/> so the sidebar shows it at the dropped position.
    /// Nothing is removed from <see cref="Sessions"/>, so the shell keeps running.
    /// </summary>
    public void ApplyDrop(SessionViewModel? session, SidebarDrop.Target target)
    {
        if (session is null || !Sessions.Contains(session)) return;

        var group = target.GroupId is { } id ? Groups.FirstOrDefault(g => g.Id == id) : null;
        if (target.GroupId is not null && group is null) return;   // group vanished mid-drag

        // Dropping into a collapsed group would make the session disappear, so open it —
        // same rule as "+" adding into a collapsed group.
        if (group is not null)
            group.IsExpanded = true;

        session.GroupId = group?.Id;

        int from = Sessions.IndexOf(session);
        int to   = Math.Clamp(target.SessionIndex, 0, Sessions.Count - 1);
        if (from != to)
            Sessions.Move(from, to);
    }

    /// <summary>Sessions belonging to <paramref name="group"/>, in sidebar order.</summary>
    public List<SessionViewModel> SessionsIn(SessionGroupViewModel group)
        => Sessions.Where(s => s.GroupId == group.Id).ToList();

    private SessionGroupViewModel AddGroup()
    {
        var group = new SessionGroupViewModel(new SessionGroup
        {
            Title = $"Group {Groups.Count + 1}",
        });
        Groups.Add(group);
        return group;
    }

    // ── Row projection ──────────────────────────────────────────────────

    private void RebuildRows()
    {
        var previous = SelectedRow;

        SidebarRows.Clear();
        foreach (var row in SidebarLayout.BuildRows(Sessions, Groups))
            SidebarRows.Add(row);

        RestoreSelection(previous);
        RefreshEmptyState();
    }

    /// <summary>
    /// Keeps the selection on a row that still exists. The interesting case is a selected
    /// session whose group was just collapsed: selection moves to that group's header, so
    /// the sidebar keeps a sensible highlight while the terminal area empties out.
    /// </summary>
    private void RestoreSelection(object? previous)
    {
        if (previous is not null && SidebarRows.Contains(previous))
        {
            SelectedRow = previous;
            return;
        }

        if (previous is SessionViewModel session &&
            Sessions.Contains(session) &&
            GroupOf(session) is { } group)
        {
            SelectedRow = group;
            return;
        }

        SelectedRow = null;
    }

    /// <summary>
    /// Recomputes everything derived from membership: each group's badge counts and
    /// activity, and each session's indent flag.
    /// </summary>
    private void RefreshDerivedState()
    {
        foreach (var session in Sessions)
            session.IsGrouped = SidebarLayout.IsGrouped(session, Groups);

        foreach (var group in Groups)
        {
            int  count  = 0;
            bool busy   = false;
            bool unseen = false;

            foreach (var session in Sessions)
            {
                if (session.GroupId != group.Id) continue;
                count++;
                busy   |= session.Status == SessionStatus.Busy;
                unseen |= session.Status == SessionStatus.Unseen;
            }

            group.SessionCount = count;

            // The same precedence a single session uses, for the same reason: while anything
            // in here is still working, that outranks "something in here finished unseen".
            group.Status = busy   ? SessionStatus.Busy
                         : unseen ? SessionStatus.Unseen
                                  : SessionStatus.Seen;
        }

        RefreshEmptyState();   // the message quotes those counts
    }

    /// <summary>
    /// Rebuilds the message shown while no terminal is on screen. Three distinct states:
    /// a selected group (whose sessions are alive but not displayed), nothing left at all,
    /// and sessions existing but none picked.
    /// </summary>
    private void RefreshEmptyState()
    {
        if (SelectedRow is SessionGroupViewModel group)
        {
            int count = group.SessionCount;

            EmptyStateHeading = group.Title;
            EmptyStateDetail  = count == 0
                ? "Empty group — New Session starts one in here."
                : group.IsExpanded
                    ? $"{count} session{Plural(count)} in this group — pick one in the sidebar."
                    : $"{count} session{Plural(count)} still running, collapsed out of sight.";
            return;
        }

        if (Sessions.Count == 0)
        {
            EmptyStateHeading = "No sessions";
            EmptyStateDetail  = "Press New Session to start one.";
            return;
        }

        EmptyStateHeading = "No session selected";
        EmptyStateDetail  = "Pick a terminal in the sidebar.";
    }

    private static string Plural(int count) => count == 1 ? "" : "s";

    private SessionGroupViewModel? GroupOf(SessionViewModel session)
        => session.GroupId is { } id ? Groups.FirstOrDefault(g => g.Id == id) : null;

    // ── Change tracking ─────────────────────────────────────────────────

    private void OnSessionsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems is not null)
            foreach (SessionViewModel session in e.OldItems)
                session.PropertyChanged -= OnSessionPropertyChanged;

        if (e.NewItems is not null)
            foreach (SessionViewModel session in e.NewItems)
                session.PropertyChanged += OnSessionPropertyChanged;

        RebuildRows();
        RefreshDerivedState();
    }

    private void OnGroupsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems is not null)
            foreach (SessionGroupViewModel group in e.OldItems)
                group.PropertyChanged -= OnGroupPropertyChanged;

        if (e.NewItems is not null)
            foreach (SessionGroupViewModel group in e.NewItems)
                group.PropertyChanged += OnGroupPropertyChanged;

        RebuildRows();
        RefreshDerivedState();
    }

    private void OnSessionPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(SessionViewModel.GroupId):
                RebuildRows();
                RefreshDerivedState();
                break;

            // One case covers both flags: Status is notified for either, and the group
            // headers only ever care about the combined value.
            case nameof(SessionViewModel.Status):
                RefreshDerivedState();
                break;
        }
    }

    private void OnGroupPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SessionGroupViewModel.IsExpanded))
            RebuildRows();

        // A rename or a collapse of the *selected* group changes what the empty state says.
        if (ReferenceEquals(sender, SelectedRow))
            RefreshEmptyState();
    }

    // ── Selection plumbing ──────────────────────────────────────────────

    partial void OnSelectedRowChanged(object? value)
    {
        ActiveSession = value as SessionViewModel;
        RefreshEmptyState();
    }

    partial void OnActiveSessionChanged(SessionViewModel? value)
    {
        // Null means "no terminal showing", which is also the state while a group header
        // is selected — so don't clear the selection here, or picking a group would
        // immediately deselect it.
        if (value is null || ReferenceEquals(SelectedRow, value)) return;

        SelectSession(value);
    }

    /// <summary>
    /// Selects the row that represents <paramref name="session"/>: the session itself when
    /// it is drawn, otherwise its group header — a session inside a collapsed group has no
    /// row of its own, so selecting it directly would leave the ListBox with a selection
    /// it cannot show.
    /// </summary>
    private void SelectSession(SessionViewModel session)
    {
        if (SidebarRows.Contains(session))
        {
            SelectedRow = session;
            return;
        }

        if (GroupOf(session) is { } group)
        {
            // Assigning the header normally clears ActiveSession through
            // OnSelectedRowChanged, but that assignment is a no-op when the header is
            // already selected — so clear it explicitly, or the hidden session's terminal
            // would stay on screen while the sidebar highlights the group.
            SelectedRow   = group;
            ActiveSession = null;
            return;
        }

        SelectedRow = session;
    }
}
