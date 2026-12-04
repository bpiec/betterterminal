using BetterTerminal.ViewModels;
using Xunit;

namespace BetterTerminal.Tests.ViewModels;

/// <summary>
/// Grouping behaviour of <see cref="MainViewModel"/>. The invariant under test throughout:
/// grouping never adds to or removes from <c>Sessions</c>, because that collection is what
/// creates and destroys ConPTY terminals.
/// </summary>
public class MainViewModelGroupTests
{
    // ── Creating groups ─────────────────────────────────────────────────

    [Fact]
    public void CreateGroup_AddsAnEmptyExpandedGroup()
    {
        var vm = new MainViewModel();

        vm.CreateGroupCommand.Execute(null);

        var group = Assert.Single(vm.Groups);
        Assert.True(group.IsExpanded);
        Assert.Equal(0, group.SessionCount);
    }

    [Fact]
    public void CreateGroup_TitlesAreSequential()
    {
        var vm = new MainViewModel();

        vm.CreateGroupCommand.Execute(null);
        vm.CreateGroupCommand.Execute(null);

        Assert.Equal("Group 1", vm.Groups[0].Title);
        Assert.Equal("Group 2", vm.Groups[1].Title);
    }

    [Fact]
    public void CreateGroup_DoesNotTouchSessions()
    {
        var vm = new MainViewModel();
        var before = vm.Sessions.ToList();

        vm.CreateGroupCommand.Execute(null);

        Assert.Equal(before, vm.Sessions);
    }

    [Fact]
    public void CreateGroupFromSession_PutsThatSessionInTheNewGroup()
    {
        var vm = new MainViewModel();
        var session = vm.Sessions[0];

        vm.CreateGroupFromSessionCommand.Execute(session);

        var group = Assert.Single(vm.Groups);
        Assert.Equal(group.Id, session.GroupId);
        Assert.Equal(1, group.SessionCount);
    }

    [Fact]
    public void CreateGroupFromSession_KeepsTheSessionInSessions()
    {
        var vm = new MainViewModel();
        var session = vm.Sessions[0];

        vm.CreateGroupFromSessionCommand.Execute(session);

        Assert.Single(vm.Sessions);
        Assert.Contains(session, vm.Sessions);
    }

    [Fact]
    public void CreateGroupFromSession_UnknownSession_DoesNothing()
    {
        var vm = new MainViewModel();
        var foreign = new MainViewModel().Sessions[0];

        vm.CreateGroupFromSessionCommand.Execute(foreign);

        Assert.Empty(vm.Groups);
    }

    // ── Where "+" puts a new session ────────────────────────────────────

    [Fact]
    public void AddSession_WithGroupSelected_PutsNewSessionInThatGroup()
    {
        var vm = new MainViewModel();
        vm.CreateGroupCommand.Execute(null);
        var group = vm.Groups[0];
        vm.SelectedRow = group;

        vm.AddSessionCommand.Execute(null);

        var added = vm.Sessions[^1];
        Assert.Equal(group.Id, added.GroupId);
        Assert.Equal(1, group.SessionCount);
        Assert.Same(added, vm.ActiveSession);
    }

    [Fact]
    public void AddSession_WithGroupedSessionSelected_JoinsTheSameGroup()
    {
        var vm = new MainViewModel();
        vm.CreateGroupFromSessionCommand.Execute(vm.Sessions[0]);
        var group = vm.Groups[0];
        vm.SelectedRow = vm.Sessions[0];

        vm.AddSessionCommand.Execute(null);

        Assert.Equal(group.Id, vm.Sessions[^1].GroupId);
        Assert.Equal(2, group.SessionCount);
    }

    [Fact]
    public void AddSession_WithLooseSessionSelected_StaysUngrouped()
    {
        var vm = new MainViewModel();
        vm.CreateGroupCommand.Execute(null);   // a group exists but nothing selects it
        vm.SelectedRow = vm.Sessions[0];

        vm.AddSessionCommand.Execute(null);

        Assert.Null(vm.Sessions[^1].GroupId);
        Assert.Equal(0, vm.Groups[0].SessionCount);
    }

    [Fact]
    public void AddSession_WithNothingSelected_StaysUngrouped()
    {
        var vm = new MainViewModel();
        vm.CreateGroupCommand.Execute(null);
        vm.SelectedRow = null;

        vm.AddSessionCommand.Execute(null);

        Assert.Null(vm.Sessions[^1].GroupId);
    }

    [Fact]
    public void AddSession_IntoCollapsedGroup_ExpandsItSoTheNewRowIsVisible()
    {
        var vm = new MainViewModel();
        vm.CreateGroupFromSessionCommand.Execute(vm.Sessions[0]);
        var group = vm.Groups[0];
        vm.ToggleGroupCommand.Execute(group);   // collapse; selection lands on the header

        vm.AddSessionCommand.Execute(null);

        var added = vm.Sessions[^1];
        Assert.True(group.IsExpanded);
        Assert.Contains(added, vm.SidebarRows);
        Assert.Same(added, vm.SelectedRow);
        Assert.Same(added, vm.ActiveSession);   // "+" always yields a visible terminal
    }

    [Fact]
    public void AddSession_AppendsAtTheEndOfItsGroup()
    {
        var vm = new MainViewModel();
        vm.CreateGroupFromSessionCommand.Execute(vm.Sessions[0]);
        var group = vm.Groups[0];
        var first = vm.Sessions[0];
        vm.SelectedRow = group;

        vm.AddSessionCommand.Execute(null);
        var second = vm.Sessions[^1];

        Assert.Equal(new object[] { group, first, second }, vm.SidebarRows);
    }

    [Fact]
    public void AddSession_WithStaleGroupIdSelected_StaysUngrouped()
    {
        var vm = new MainViewModel();
        vm.Sessions[0].GroupId = Guid.NewGuid();   // group never existed
        vm.SelectedRow = vm.Sessions[0];

        vm.AddSessionCommand.Execute(null);

        Assert.Null(vm.Sessions[^1].GroupId);
    }

    // ── Moving between groups ───────────────────────────────────────────

    [Fact]
    public void MoveSessionToGroup_OnlyChangesGroupId()
    {
        var vm = new MainViewModel();
        vm.CreateGroupCommand.Execute(null);
        var session = vm.Sessions[0];
        var group   = vm.Groups[0];

        vm.MoveSessionToGroup(session, group);

        Assert.Equal(group.Id, session.GroupId);
        Assert.Single(vm.Sessions);              // nothing removed → terminal survives
        Assert.Contains(session, vm.Sessions);
    }

    [Fact]
    public void MoveSessionToGroup_BetweenTwoGroups_KeepsSessionAlive()
    {
        var vm = new MainViewModel();
        vm.CreateGroupCommand.Execute(null);
        vm.CreateGroupCommand.Execute(null);
        var session = vm.Sessions[0];

        vm.MoveSessionToGroup(session, vm.Groups[0]);
        vm.MoveSessionToGroup(session, vm.Groups[1]);

        Assert.Equal(vm.Groups[1].Id, session.GroupId);
        Assert.Single(vm.Sessions);
        Assert.Equal(0, vm.Groups[0].SessionCount);
        Assert.Equal(1, vm.Groups[1].SessionCount);
    }

    [Fact]
    public void UngroupSession_ClearsGroupId()
    {
        var vm = new MainViewModel();
        vm.CreateGroupFromSessionCommand.Execute(vm.Sessions[0]);
        var session = vm.Sessions[0];

        vm.UngroupSession(session);

        Assert.Null(session.GroupId);
        Assert.Equal(0, vm.Groups[0].SessionCount);
    }

    [Fact]
    public void MoveSessionToGroup_ForeignGroup_IsIgnored()
    {
        var vm = new MainViewModel();
        var session = vm.Sessions[0];
        var foreignGroup = new MainViewModel();
        foreignGroup.CreateGroupCommand.Execute(null);

        vm.MoveSessionToGroup(session, foreignGroup.Groups[0]);

        Assert.Null(session.GroupId);
    }

    // ── Rows ────────────────────────────────────────────────────────────

    [Fact]
    public void SidebarRows_StartsWithTheSingleSession()
    {
        var vm = new MainViewModel();

        Assert.Equal(new object[] { vm.Sessions[0] }, vm.SidebarRows);
    }

    [Fact]
    public void SidebarRows_ReflectGroupingImmediately()
    {
        var vm = new MainViewModel();
        var session = vm.Sessions[0];

        vm.CreateGroupFromSessionCommand.Execute(session);

        Assert.Equal(new object[] { vm.Groups[0], session }, vm.SidebarRows);
    }

    [Fact]
    public void CollapsingGroup_RemovesItsSessionRows()
    {
        var vm = new MainViewModel();
        vm.CreateGroupFromSessionCommand.Execute(vm.Sessions[0]);
        var group = vm.Groups[0];

        vm.ToggleGroupCommand.Execute(group);

        Assert.False(group.IsExpanded);
        Assert.Equal(new object[] { group }, vm.SidebarRows);
    }

    [Fact]
    public void ToggleGroup_IsReversible()
    {
        var vm = new MainViewModel();
        vm.CreateGroupFromSessionCommand.Execute(vm.Sessions[0]);
        var group = vm.Groups[0];

        vm.ToggleGroupCommand.Execute(group);
        vm.ToggleGroupCommand.Execute(group);

        Assert.True(group.IsExpanded);
        Assert.Equal(new object[] { group, vm.Sessions[0] }, vm.SidebarRows);
    }

    // ── Selection (the "collapsed group is selected" behaviour) ─────────

    [Fact]
    public void SelectingGroup_ClearsActiveSession()
    {
        var vm = new MainViewModel();
        vm.CreateGroupCommand.Execute(null);

        vm.SelectedRow = vm.Groups[0];

        Assert.Null(vm.ActiveSession);   // terminal area shows nothing
    }

    [Fact]
    public void SelectingSessionRow_SetsActiveSession()
    {
        var vm = new MainViewModel();
        var session = vm.Sessions[0];
        vm.SelectedRow = null;

        vm.SelectedRow = session;

        Assert.Same(session, vm.ActiveSession);
    }

    [Fact]
    public void CollapsingGroupOfActiveSession_SelectsTheGroupAndHidesTerminal()
    {
        var vm = new MainViewModel();
        var session = vm.Sessions[0];
        vm.CreateGroupFromSessionCommand.Execute(session);
        var group = vm.Groups[0];
        vm.SelectedRow = session;

        vm.ToggleGroupCommand.Execute(group);

        Assert.Same(group, vm.SelectedRow);
        Assert.Null(vm.ActiveSession);
    }

    [Fact]
    public void ExpandingGroupAgain_LeavesSelectionOnTheHeader()
    {
        var vm = new MainViewModel();
        var session = vm.Sessions[0];
        vm.CreateGroupFromSessionCommand.Execute(session);
        var group = vm.Groups[0];
        vm.SelectedRow = session;

        vm.ToggleGroupCommand.Execute(group);   // collapse → header selected
        vm.ToggleGroupCommand.Execute(group);   // expand again

        Assert.Same(group, vm.SelectedRow);     // header still exists, so selection stays
        Assert.Null(vm.ActiveSession);
    }

    [Fact]
    public void SettingActiveSessionInsideCollapsedGroup_SelectsHeaderInstead()
    {
        var vm = new MainViewModel();
        var session = vm.Sessions[0];
        vm.CreateGroupFromSessionCommand.Execute(session);
        var group = vm.Groups[0];
        vm.ToggleGroupCommand.Execute(group);

        vm.ActiveSession = session;             // has no row of its own

        Assert.Same(group, vm.SelectedRow);
        Assert.Null(vm.ActiveSession);
    }

    [Fact]
    public void ClosingBackgroundSession_WhileGroupSelected_KeepsGroupSelected()
    {
        var vm = new MainViewModel();
        vm.AddSessionCommand.Execute(null);
        vm.CreateGroupCommand.Execute(null);
        var group = vm.Groups[0];
        vm.SelectedRow = group;

        vm.CloseSessionCommand.Execute(vm.Sessions[0]);

        Assert.Same(group, vm.SelectedRow);
        Assert.Null(vm.ActiveSession);
    }

    // ── Empty-state message ─────────────────────────────────────────────

    [Fact]
    public void EmptyState_WithASessionShown_IsIrrelevantButStillSensible()
    {
        var vm = new MainViewModel();   // one session, selected

        Assert.NotNull(vm.ActiveSession);           // message is hidden in this state
        Assert.Equal("No session selected", vm.EmptyStateHeading);
    }

    [Fact]
    public void EmptyState_NothingSelected_AsksForAPick()
    {
        var vm = new MainViewModel();

        vm.SelectedRow = null;

        Assert.Equal("No session selected", vm.EmptyStateHeading);
        Assert.Contains("sidebar", vm.EmptyStateDetail);
    }

    [Fact]
    public void EmptyState_NoSessionsAtAll_OffersNewSession()
    {
        var vm = new MainViewModel();

        vm.CloseSessionCommand.Execute(vm.Sessions[0]);

        Assert.Empty(vm.Sessions);
        Assert.Equal("No sessions", vm.EmptyStateHeading);
        Assert.Contains("New Session", vm.EmptyStateDetail);
    }

    [Fact]
    public void EmptyState_SelectedGroup_NamesItAndCountsItsSessions()
    {
        var vm = new MainViewModel();
        vm.AddSessionCommand.Execute(null);
        vm.CreateGroupCommand.Execute(null);
        var group = vm.Groups[0];
        vm.MoveSessionToGroup(vm.Sessions[0], group);
        vm.MoveSessionToGroup(vm.Sessions[1], group);

        vm.SelectedRow = group;

        Assert.Equal(group.Title, vm.EmptyStateHeading);
        Assert.Contains("2 sessions", vm.EmptyStateDetail);
    }

    [Fact]
    public void EmptyState_SelectedGroup_UsesSingularForOneSession()
    {
        var vm = new MainViewModel();
        vm.CreateGroupFromSessionCommand.Execute(vm.Sessions[0]);

        vm.SelectedRow = vm.Groups[0];

        Assert.Contains("1 session ", vm.EmptyStateDetail);
        Assert.DoesNotContain("1 sessions", vm.EmptyStateDetail);
    }

    [Fact]
    public void EmptyState_CollapsedGroup_SaysSessionsAreStillRunning()
    {
        var vm = new MainViewModel();
        vm.CreateGroupFromSessionCommand.Execute(vm.Sessions[0]);
        var group = vm.Groups[0];
        vm.SelectedRow = vm.Sessions[0];

        vm.ToggleGroupCommand.Execute(group);   // collapse → header gets selected

        Assert.Same(group, vm.SelectedRow);
        Assert.Contains("still running", vm.EmptyStateDetail);
    }

    [Fact]
    public void EmptyState_EmptyGroup_PointsAtNewSession()
    {
        var vm = new MainViewModel();
        vm.CreateGroupCommand.Execute(null);

        vm.SelectedRow = vm.Groups[0];

        Assert.Contains("Empty group", vm.EmptyStateDetail);
    }

    [Fact]
    public void EmptyState_FollowsAGroupRename()
    {
        var vm = new MainViewModel();
        vm.CreateGroupCommand.Execute(null);
        var group = vm.Groups[0];
        vm.SelectedRow = group;

        group.Title = "Deploys";

        Assert.Equal("Deploys", vm.EmptyStateHeading);
    }

    [Fact]
    public void EmptyState_FollowsMembershipChanges()
    {
        var vm = new MainViewModel();
        vm.CreateGroupCommand.Execute(null);
        var group = vm.Groups[0];
        vm.SelectedRow = group;

        vm.MoveSessionToGroup(vm.Sessions[0], group);

        Assert.Contains("1 session ", vm.EmptyStateDetail);
    }

    // ── Group stats ─────────────────────────────────────────────────────

    [Fact]
    public void SessionCount_TracksMembership()
    {
        var vm = new MainViewModel();
        vm.AddSessionCommand.Execute(null);
        vm.CreateGroupCommand.Execute(null);
        var group = vm.Groups[0];

        vm.MoveSessionToGroup(vm.Sessions[0], group);
        Assert.Equal(1, group.SessionCount);

        vm.MoveSessionToGroup(vm.Sessions[1], group);
        Assert.Equal(2, group.SessionCount);
    }

    [Fact]
    public void SessionCount_DropsWhenMemberIsClosed()
    {
        var vm = new MainViewModel();
        vm.CreateGroupFromSessionCommand.Execute(vm.Sessions[0]);
        var group = vm.Groups[0];

        vm.CloseSessionCommand.Execute(vm.Sessions[0]);

        Assert.Equal(0, group.SessionCount);
    }

    [Fact]
    public void Status_FollowsMemberBusy()
    {
        var vm = new MainViewModel();
        vm.CreateGroupFromSessionCommand.Execute(vm.Sessions[0]);
        var group   = vm.Groups[0];
        var session = vm.Sessions[0];

        Assert.Equal(SessionStatus.Seen, group.Status);

        session.IsBusy = true;
        Assert.Equal(SessionStatus.Busy, group.Status);

        session.IsBusy = false;
        Assert.Equal(SessionStatus.Seen, group.Status);
    }

    [Fact]
    public void Status_FollowsMemberUnseenOutput()
    {
        var vm = new MainViewModel();
        vm.CreateGroupFromSessionCommand.Execute(vm.Sessions[0]);
        var group   = vm.Groups[0];
        var session = vm.Sessions[0];

        session.HasUnseenOutput = true;
        Assert.Equal(SessionStatus.Unseen, group.Status);

        session.HasUnseenOutput = false;
        Assert.Equal(SessionStatus.Seen, group.Status);
    }

    /// <summary>
    /// A group is as busy as its busiest member, not as unread as its worst one: the header
    /// has one dot, and "something in here is still working" is the fact that matters while
    /// it is true.
    /// </summary>
    [Fact]
    public void Status_BusyMemberOutranksUnseenMember()
    {
        var vm = new MainViewModel();
        vm.AddSessionCommand.Execute(null);
        vm.CreateGroupFromSessionCommand.Execute(vm.Sessions[0]);
        var group = vm.Groups[0];
        vm.Sessions[1].GroupId = group.Id;

        vm.Sessions[0].HasUnseenOutput = true;
        vm.Sessions[1].IsBusy          = true;

        Assert.Equal(SessionStatus.Busy, group.Status);
    }

    /// <summary>
    /// The unseen flag outlives the busy one: that transition is what reports "it finished
    /// while you were not looking".
    /// </summary>
    [Fact]
    public void Status_FallsBackToUnseen_WhenTheBusyMemberFallsQuiet()
    {
        var vm = new MainViewModel();
        vm.CreateGroupFromSessionCommand.Execute(vm.Sessions[0]);
        var group   = vm.Groups[0];
        var session = vm.Sessions[0];

        session.IsBusy          = true;
        session.HasUnseenOutput = true;
        Assert.Equal(SessionStatus.Busy, group.Status);

        session.IsBusy = false;
        Assert.Equal(SessionStatus.Unseen, group.Status);
    }

    [Fact]
    public void Status_IgnoresSessionsOutsideTheGroup()
    {
        var vm = new MainViewModel();
        vm.AddSessionCommand.Execute(null);
        vm.CreateGroupFromSessionCommand.Execute(vm.Sessions[0]);
        var group = vm.Groups[0];

        vm.Sessions[1].IsBusy          = true;   // loose session
        vm.Sessions[1].HasUnseenOutput = true;

        Assert.Equal(SessionStatus.Seen, group.Status);
    }

    // ── Closing groups ──────────────────────────────────────────────────

    [Fact]
    public void RequestCloseGroup_EmptyGroup_ClosesWithoutConfirmation()
    {
        var vm = new MainViewModel();
        vm.CreateGroupCommand.Execute(null);
        bool asked = false;
        vm.GroupCloseRequested += _ => asked = true;

        vm.RequestCloseGroupCommand.Execute(vm.Groups[0]);

        Assert.False(asked);
        Assert.Empty(vm.Groups);
    }

    [Fact]
    public void RequestCloseGroup_NonEmptyGroup_AsksFirstAndChangesNothing()
    {
        var vm = new MainViewModel();
        vm.CreateGroupFromSessionCommand.Execute(vm.Sessions[0]);
        SessionGroupViewModel? asked = null;
        vm.GroupCloseRequested += g => asked = g;

        vm.RequestCloseGroupCommand.Execute(vm.Groups[0]);

        Assert.Same(vm.Groups[0], asked);
        Assert.Single(vm.Groups);
        Assert.Single(vm.Sessions);     // shell untouched until confirmed
    }

    [Fact]
    public void CloseGroupConfirmed_ClosesMembersAndRemovesGroup()
    {
        var vm = new MainViewModel();
        vm.AddSessionCommand.Execute(null);   // T1, T2
        vm.CreateGroupCommand.Execute(null);
        var group = vm.Groups[0];
        var doomed = vm.Sessions[0];
        var keeper = vm.Sessions[1];
        vm.MoveSessionToGroup(doomed, group);

        vm.CloseGroupConfirmed(group);

        Assert.Empty(vm.Groups);
        Assert.Single(vm.Sessions);
        Assert.Contains(keeper, vm.Sessions);
        Assert.DoesNotContain(doomed, vm.Sessions);
    }

    [Fact]
    public void CloseGroupConfirmed_LastGroupAndLastSession_LeavesEmptyState()
    {
        var vm = new MainViewModel();
        vm.CreateGroupFromSessionCommand.Execute(vm.Sessions[0]);

        vm.CloseGroupConfirmed(vm.Groups[0]);

        Assert.Empty(vm.Sessions);
        Assert.Empty(vm.Groups);
        Assert.Empty(vm.SidebarRows);
        Assert.Null(vm.ActiveSession);
        Assert.Null(vm.SelectedRow);
    }

    [Fact]
    public void CloseGroupConfirmed_ForeignGroup_IsIgnored()
    {
        var vm = new MainViewModel();
        var other = new MainViewModel();
        other.CreateGroupCommand.Execute(null);

        vm.CloseGroupConfirmed(other.Groups[0]);

        Assert.Single(vm.Sessions);
        Assert.Single(other.Groups);
    }

    // ── Rename plumbing ─────────────────────────────────────────────────

    [Fact]
    public void RequestGroupRename_FiresEventWithTheGroup()
    {
        var vm = new MainViewModel();
        vm.CreateGroupCommand.Execute(null);
        SessionGroupViewModel? asked = null;
        vm.GroupRenameRequested += g => asked = g;

        vm.RequestGroupRenameCommand.Execute(vm.Groups[0]);

        Assert.Same(vm.Groups[0], asked);
    }

    [Fact]
    public void RequestGroupRename_Null_DoesNotFireEvent()
    {
        var vm = new MainViewModel();
        bool fired = false;
        vm.GroupRenameRequested += _ => fired = true;

        vm.RequestGroupRenameCommand.Execute(null);

        Assert.False(fired);
    }

    // ── Null safety ─────────────────────────────────────────────────────

    [Fact]
    public void GroupCommands_WithNull_DoNotThrow()
    {
        var vm = new MainViewModel();

        var ex = Record.Exception(() =>
        {
            vm.CreateGroupFromSessionCommand.Execute(null);
            vm.ToggleGroupCommand.Execute(null);
            vm.RequestCloseGroupCommand.Execute(null);
            vm.CloseGroupConfirmed(null);
            vm.MoveSessionToGroup(null, null);
            vm.UngroupSession(null);
        });

        Assert.Null(ex);
    }
}
