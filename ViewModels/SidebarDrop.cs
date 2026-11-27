namespace BetterTerminal.ViewModels;

/// <summary>
/// Turns a drop position in the flattened sidebar into "which group, and where in
/// <c>Sessions</c>".
///
/// This exists because the sidebar renders rows (headers + sessions) while ordering lives
/// in the flat <c>Sessions</c> collection: a row index is <b>not</b> a session index once
/// groups are present. Keeping the translation here, as a pure function over the row list,
/// makes it unit-testable without a ListBox.
/// </summary>
public static class SidebarDrop
{
    /// <summary>
    /// Where a dragged session should end up. <see cref="SessionIndex"/> is the index to
    /// pass to <c>ObservableCollection.Move</c> — i.e. the item's position in the list
    /// after it has been removed from its old slot.
    /// </summary>
    public readonly record struct Target(Guid? GroupId, int SessionIndex);

    /// <summary>
    /// Resolves a drop.
    /// <paramref name="insertAt"/> is the row index the drop line sits in front of
    /// (0 = above everything, <c>rows.Count</c> = below everything).
    ///
    /// The group is taken from the row above the line: a header means "first in that
    /// group", a session means "next to that session, in its group". Above everything, or
    /// after an ungrouped session, means ungrouped — so dragging a session out of a group
    /// is just dropping it below the groups.
    /// </summary>
    public static Target Resolve(
        IReadOnlyList<object>           rows,
        int                             insertAt,
        SessionViewModel                dragged,
        IReadOnlyList<SessionViewModel> sessions)
    {
        insertAt = Math.Clamp(insertAt, 0, rows.Count);

        Guid?                  context    = null;   // group the line falls into
        SessionViewModel?      anchor     = null;   // nearest session above, inside that group
        SessionGroupViewModel? lastHeader = null;

        for (int i = 0; i < insertAt; i++)
        {
            switch (rows[i])
            {
                case SessionGroupViewModel header:
                    lastHeader = header;
                    context    = header.Id;
                    anchor     = null;              // the line now sits right under the header
                    break;

                // The dragged row is leaving its slot, so it must not act as an anchor.
                case SessionViewModel session when !ReferenceEquals(session, dragged):
                    bool insideLastHeader = lastHeader is not null && session.GroupId == lastHeader.Id;
                    context = insideLastHeader ? lastHeader!.Id : null;
                    anchor  = session;
                    break;
            }
        }

        // Work against the list without the dragged session: an insertion index into that
        // list is exactly the index ObservableCollection.Move expects.
        var others = new List<SessionViewModel>(sessions.Count);
        foreach (var session in sessions)
            if (!ReferenceEquals(session, dragged))
                others.Add(session);

        if (anchor is not null)
            return new Target(context, others.IndexOf(anchor) + 1);

        // No anchor: the line is directly under a header (or above everything), so the
        // session becomes the first member of the target group.
        int firstOfContext = others.FindIndex(s => s.GroupId == context);
        return new Target(context, firstOfContext >= 0 ? firstOfContext : others.Count);
    }
}
