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

    /// <summary>
    /// Last known directory, used to reopen the session where it was. Comes either from the
    /// shell's own report (OSC 9;9, via the hook <c>ShellIntegration</c> injects) or, for
    /// shells that get no hook, from the process itself. Null when neither source had an
    /// answer.
    /// </summary>
    public string? WorkingDirectory { get; set;  }

    /// <summary>
    /// True once the user has renamed the session. The shell keeps emitting OSC titles, and
    /// without this flag a restored custom name would be overwritten a second after startup,
    /// making restore look broken.
    /// </summary>
    public bool    HasCustomTitle   { get; set;  }

    /// <summary>
    /// Group this session belongs to, or null when it sits loose in the sidebar.
    /// A dangling id (group no longer exists) is treated as ungrouped rather than
    /// hiding the session — see <c>SidebarLayout.BuildRows</c>.
    /// </summary>
    public Guid?   GroupId          { get; set;  }
}
