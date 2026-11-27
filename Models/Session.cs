namespace BetterTerminal.Models;

/// <summary>
/// Persisted data for a single terminal session.
/// Serialised to JSON by SessionStore.
/// </summary>
public class Session
{
    public Guid    Id               { get; init; } = Guid.NewGuid();
    public string  Title            { get; set;  } = "Terminal";
    public string  Shell            { get; set;  } = string.Empty;
    public string? WorkingDirectory { get; set;  }

    /// <summary>
    /// Group this session belongs to, or null when it sits loose in the sidebar.
    /// A dangling id (group no longer exists) is treated as ungrouped rather than
    /// hiding the session — see <c>SidebarLayout.BuildRows</c>.
    /// </summary>
    public Guid?   GroupId          { get; set;  }
}
