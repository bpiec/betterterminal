using BetterTerminal.Persistence;
using BetterTerminal.Services;

namespace BetterTerminal.ViewModels;

/// <summary>
/// The mapping between the live view-model and the persisted <see cref="WorkspaceState"/>.
///
/// Deliberately a separate partial file: it keeps persistence out of <c>MainViewModel.cs</c>
/// entirely, so the two evolve without touching each other. Anything added to the sidebar
/// later (groups, for instance) extends the mapping here rather than reworking the
/// view-model.
/// </summary>
public partial class MainViewModel
{
    /// <summary>
    /// Snapshot of everything worth keeping across launches. Group order comes from the
    /// position in <see cref="Groups"/>, which is the only source of ordering while running;
    /// <c>SessionGroup.Order</c> exists so it survives the round trip.
    /// </summary>
    public WorkspaceState ToState() => new()
    {
        Version         = WorkspaceState.CurrentVersion,
        Sessions        = Sessions.Select(s => s.ToModel()).ToList(),
        Groups          = Groups.Select((g, index) => g.ToModel(index)).ToList(),
        ActiveSessionId = ActiveSession?.Id,
    };

    /// <summary>
    /// Replaces the current sessions with the saved ones.
    ///
    /// Must run before the view creates terminals, which is why it is a separate call rather
    /// than part of the constructor: the view-model always starts with one session, and this
    /// discards it only when there is actually something to restore. An empty or unreadable
    /// state therefore leaves the normal first-run behaviour untouched.
    /// </summary>
    public void LoadFrom(WorkspaceState? state)
    {
        if (state is null || state.IsEmpty) return;

        Sessions.Clear();
        Groups.Clear();

        // Groups go in first: a session's GroupId only resolves against groups that already
        // exist, and a dangling id would render the session as ungrouped.
        foreach (var group in state.Groups.OrderBy(g => g.Order))
            Groups.Add(new SessionGroupViewModel(group));

        foreach (var session in state.Sessions)
        {
            // A stored shell path can be stale — another machine via roaming AppData, or an
            // uninstalled PowerShell. Correcting it here means the session comes back alive
            // and the corrected path is what gets saved next time.
            session.Shell = ShellLocator.ResolveOrFallback(session.Shell);
            Sessions.Add(new SessionViewModel(session));
        }

        ActiveSession = Sessions.FirstOrDefault(s => s.Id == state.ActiveSessionId)
                        ?? Sessions.FirstOrDefault();
    }
}
