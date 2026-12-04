using BetterTerminal.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterTerminal.ViewModels;

/// <summary>
/// UI state for one group header in the sidebar. Holds no sessions: membership is
/// read from <see cref="SessionViewModel.GroupId"/> and <see cref="SessionCount"/> /
/// <see cref="Status"/> are recomputed by <c>MainViewModel</c>. Keeping a single
/// source of membership is what lets a session change groups without its terminal
/// being torn down.
/// </summary>
public partial class SessionGroupViewModel : ObservableObject
{
    [ObservableProperty]
    private string _title;

    /// <summary>Collapsed groups keep their sessions running — only the rows are hidden.</summary>
    [ObservableProperty]
    private bool _isExpanded;

    /// <summary>Number of sessions in this group, for the header badge.</summary>
    [ObservableProperty]
    private int _sessionCount;

    /// <summary>
    /// The strongest state among this group's sessions, by the same precedence the sessions
    /// use: busy, then unseen, then seen. It is what a <i>collapsed</i> header reports, since
    /// that is when the member rows are not there to speak for themselves; an expanded header
    /// shows its session count instead and lets the rows carry the colour.
    /// </summary>
    [ObservableProperty]
    private SessionStatus _status;

    public Guid Id { get; }

    public SessionGroupViewModel(SessionGroup model)
    {
        Id          = model.Id;
        _title      = model.Title;
        _isExpanded = model.IsExpanded;
    }

    /// <summary>
    /// Snapshot back to a persisted model. <paramref name="order"/> comes from the
    /// position in <c>MainViewModel.Groups</c>, which is the only source of ordering.
    /// </summary>
    public SessionGroup ToModel(int order) => new()
    {
        Id         = Id,
        Title      = Title,
        IsExpanded = IsExpanded,
        Order      = order,
    };
}
