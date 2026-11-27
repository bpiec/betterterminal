using System.Text.Json.Serialization;
using BetterTerminal.Models;

namespace BetterTerminal.Persistence;

/// <summary>
/// Everything written to disk between launches — the root of <c>workspace.json</c>.
///
/// Kept deliberately additive: <see cref="Version"/> exists from the first release even
/// though nothing branches on it yet, and <c>System.Text.Json</c> ignores members it does not
/// know. A build that later adds a field can therefore still read today's files, and today's
/// build still reads that build's files, without a migration step.
/// </summary>
public class WorkspaceState
{
    /// <summary>Schema version of this file. Bump only for a change older builds cannot absorb.</summary>
    public int Version { get; set; } = CurrentVersion;

    public const int CurrentVersion = 1;

    public List<Session> Sessions { get; set; } = new();

    /// <summary>
    /// Sidebar groups. Membership is not stored here — it is <see cref="Session.GroupId"/> —
    /// so this list only carries each group's own state: title, collapsed or not, and order.
    /// </summary>
    public List<SessionGroup> Groups { get; set; } = new();

    /// <summary>Which session was on screen, so the right one is selected after restore.</summary>
    public Guid? ActiveSessionId { get; set; }

    /// <summary>
    /// True when there is nothing worth restoring, so the app starts as it always did.
    /// Groups alone do not count: without sessions there is nothing to put in them, and
    /// restoring empty groups over a fresh session would be more surprising than useful.
    /// Computed, never stored — without JsonIgnore it would be written into the file as a
    /// field that means nothing on the way back in.
    /// </summary>
    [JsonIgnore]
    public bool IsEmpty => Sessions.Count == 0;
}
