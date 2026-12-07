namespace BetterTerminal.ViewModels;

/// <summary>
/// Flattens groups and sessions into the single row list the sidebar ListBox renders.
///
/// Rows are the existing view-model instances — a <see cref="SessionGroupViewModel"/>
/// for a header, a <see cref="SessionViewModel"/> for a session — never wrappers.
/// That is deliberate: it keeps <c>ListBox.SelectedItem</c> usable (so a group header
/// is selectable like any other row), keeps item identity stable across rebuilds, and
/// keeps the existing index-based drag-and-drop arithmetic applicable.
///
/// Layout rules:
/// <list type="number">
///   <item>Groups first, in <c>Groups</c> order, each followed by its sessions in <c>Sessions</c> order.</item>
///   <item>A collapsed group contributes its header only — the sessions keep running, they are just not drawn.</item>
///   <item>Ungrouped sessions come last, in <c>Sessions</c> order.</item>
///   <item>A session whose GroupId names a group that no longer exists is drawn as ungrouped,
///         so a stale id can never make a running session invisible.</item>
/// </list>
/// </summary>
public static class SidebarLayout
{
    public static IReadOnlyList<object> BuildRows(
        IEnumerable<SessionViewModel>      sessions,
        IEnumerable<SessionGroupViewModel> groups)
    {
        var sessionList = sessions as IReadOnlyList<SessionViewModel>      ?? sessions.ToList();
        var groupList   = groups   as IReadOnlyList<SessionGroupViewModel> ?? groups.ToList();

        var rows     = new List<object>(sessionList.Count + groupList.Count);
        var knownIds = new HashSet<Guid>(groupList.Count);
        foreach (var group in groupList) knownIds.Add(group.Id);

        foreach (var group in groupList)
        {
            rows.Add(group);
            if (!group.IsExpanded) continue;

            foreach (var session in sessionList)
                if (session.GroupId == group.Id)
                    rows.Add(session);
        }

        foreach (var session in sessionList)
            if (session.GroupId is null || !knownIds.Contains(session.GroupId.Value))
                rows.Add(session);

        return rows;
    }

    /// <summary>
    /// The sessions in sidebar order: <see cref="BuildRows"/> without the headers and
    /// without the collapse rule — every session appears exactly once, grouped ones first
    /// in <c>Groups</c> order, then the ungrouped ones.
    ///
    /// <para>This is the order Ctrl+Tab walks. <c>Sessions</c> order cannot be used for
    /// that: it is creation order within a group, so a session added to a group is appended
    /// to the end of <c>Sessions</c> while its row appears in the middle of the sidebar, and
    /// cycling then jumps around the list seemingly by age. Collapsed groups are included
    /// precisely because a session must never become unreachable from the keyboard.</para>
    /// </summary>
    public static List<SessionViewModel> SessionOrder(
        IEnumerable<SessionViewModel>      sessions,
        IEnumerable<SessionGroupViewModel> groups)
    {
        var sessionList = sessions as IReadOnlyList<SessionViewModel>      ?? sessions.ToList();
        var groupList   = groups   as IReadOnlyList<SessionGroupViewModel> ?? groups.ToList();

        var ordered  = new List<SessionViewModel>(sessionList.Count);
        var knownIds = new HashSet<Guid>(groupList.Count);
        foreach (var group in groupList) knownIds.Add(group.Id);

        foreach (var group in groupList)
            foreach (var session in sessionList)
                if (session.GroupId == group.Id)
                    ordered.Add(session);

        foreach (var session in sessionList)
            if (session.GroupId is null || !knownIds.Contains(session.GroupId.Value))
                ordered.Add(session);

        return ordered;
    }

    /// <summary>
    /// True when <paramref name="session"/> is drawn inside a group (and so indented),
    /// given the groups that currently exist. A dangling GroupId counts as ungrouped,
    /// matching <see cref="BuildRows"/>.
    /// </summary>
    public static bool IsGrouped(SessionViewModel session, IEnumerable<SessionGroupViewModel> groups)
        => session.GroupId is { } id && groups.Any(g => g.Id == id);
}
