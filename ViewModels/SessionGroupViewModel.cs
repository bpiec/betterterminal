using BetterTerminal.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterTerminal.ViewModels;

/// <summary>
/// UI state for one group header in the sidebar. Holds no sessions: membership is
/// read from <see cref="SessionViewModel.GroupId"/> and <see cref="SessionCount"/> /
/// <see cref="HasActivity"/> are recomputed by <c>MainViewModel</c>. Keeping a single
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

    /// <summary>True when any session inside is producing output — lets a collapsed header show activity.</summary>
    [ObservableProperty]
    private bool _hasActivity;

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
