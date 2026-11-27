namespace BetterTerminal.Models;

/// <summary>
/// Persisted data for one sidebar group. Membership is *not* stored here —
/// it lives on <see cref="Session.GroupId"/>, so a session can only ever belong
/// to one group and moving it between groups is a single field change.
/// </summary>
public class SessionGroup
{
    public Guid   Id         { get; init; } = Guid.NewGuid();
    public string Title      { get; set;  } = "Group";
    public bool   IsExpanded { get; set;  } = true;

    /// <summary>
    /// Position in the sidebar. The running app keeps order implicitly in
    /// <c>MainViewModel.Groups</c>; this field exists so that order survives a
    /// round-trip through storage (M3) and is written from the collection index.
    /// </summary>
    public int    Order      { get; set;  }
}
