using BetterTerminal.ViewModels;
using Xunit;

namespace BetterTerminal.Tests.ViewModels;

/// <summary>
/// Tests for MainViewModel session management logic.
/// No WPF UI involved — pure ViewModel/model layer.
/// </summary>
public class MainViewModelTests
{
    // ── Construction ────────────────────────────────────────────────────

    [Fact]
    public void Constructor_CreatesExactlyOneSession()
    {
        var vm = new MainViewModel();
        Assert.Single(vm.Sessions);
    }

    [Fact]
    public void Constructor_SetsActiveSessionToFirstSession()
    {
        var vm = new MainViewModel();
        Assert.NotNull(vm.ActiveSession);
        Assert.Same(vm.Sessions[0], vm.ActiveSession);
    }

    [Fact]
    public void Constructor_FirstSessionTitled_Terminal1()
    {
        var vm = new MainViewModel();
        Assert.Equal("Terminal 1", vm.Sessions[0].Title);
    }

    // ── CycleSession (Ctrl+Tab) ─────────────────────────────────────────

    private static MainViewModel WithSessions(int count)
    {
        var vm = new MainViewModel();           // starts with one
        for (int i = 1; i < count; i++)
            vm.AddSessionCommand.Execute(null);
        return vm;
    }

    [Fact]
    public void CycleSession_Forward_MovesToTheNextSession()
    {
        var vm = WithSessions(3);
        vm.SelectedRow = vm.Sessions[0];

        vm.CycleSession(1);

        Assert.Same(vm.Sessions[1], vm.ActiveSession);
    }

    [Fact]
    public void CycleSession_Backward_MovesToThePreviousSession()
    {
        var vm = WithSessions(3);
        vm.SelectedRow = vm.Sessions[2];

        vm.CycleSession(-1);

        Assert.Same(vm.Sessions[1], vm.ActiveSession);
    }

    [Fact]
    public void CycleSession_Forward_WrapsPastTheLastSession()
    {
        var vm = WithSessions(3);
        vm.SelectedRow = vm.Sessions[2];

        vm.CycleSession(1);

        Assert.Same(vm.Sessions[0], vm.ActiveSession);
    }

    [Fact]
    public void CycleSession_Backward_WrapsPastTheFirstSession()
    {
        var vm = WithSessions(3);
        vm.SelectedRow = vm.Sessions[0];

        vm.CycleSession(-1);

        Assert.Same(vm.Sessions[2], vm.ActiveSession);
    }

    [Fact]
    public void CycleSession_WithASingleSession_StaysOnIt()
    {
        var vm = WithSessions(1);

        vm.CycleSession(1);

        Assert.Same(vm.Sessions[0], vm.ActiveSession);
    }

    [Fact]
    public void CycleSession_WithNoSessionsAtAll_DoesNothing()
    {
        var vm = WithSessions(1);
        vm.CloseSessionCommand.Execute(vm.Sessions[0]);
        Assert.Empty(vm.Sessions);

        vm.CycleSession(1);

        Assert.Null(vm.ActiveSession);
    }

    [Fact]
    public void CycleSession_WithZeroDelta_DoesNothing()
    {
        var vm = WithSessions(3);
        vm.SelectedRow = vm.Sessions[1];

        vm.CycleSession(0);

        Assert.Same(vm.Sessions[1], vm.ActiveSession);
    }

    [Fact]
    public void CycleSession_FromAGroupHeader_Forward_StartsAtTheFirstSession()
    {
        // A selected header means ActiveSession is null -- there is no position to step from,
        // so the walk starts at the end the direction implies rather than skipping a session.
        var vm = WithSessions(3);
        vm.CreateGroupCommand.Execute(null);
        vm.SelectedRow = vm.Groups[0];
        Assert.Null(vm.ActiveSession);

        vm.CycleSession(1);

        Assert.Same(vm.Sessions[0], vm.ActiveSession);
    }

    [Fact]
    public void CycleSession_FromAGroupHeader_Backward_StartsAtTheLastSession()
    {
        var vm = WithSessions(3);
        vm.CreateGroupCommand.Execute(null);
        vm.SelectedRow = vm.Groups[0];

        vm.CycleSession(-1);

        Assert.Same(vm.Sessions[2], vm.ActiveSession);
    }

    [Fact]
    public void CycleSession_OpensACollapsedGroupRatherThanLandingOnItsHeader()
    {
        // Cycling walks Sessions, not the visible rows, so no session is unreachable from the
        // keyboard. A session inside a collapsed group has no row of its own, and selecting it
        // would otherwise fall back to the header -- which shows no terminal at all.
        var vm = WithSessions(2);
        vm.CreateGroupCommand.Execute(null);
        var group = vm.Groups[0];
        vm.MoveSessionToGroup(vm.Sessions[1], group);
        group.IsExpanded = false;

        vm.SelectedRow = vm.Sessions[0];
        vm.CycleSession(1);

        Assert.True(group.IsExpanded);
        Assert.Same(vm.Sessions[1], vm.ActiveSession);
        Assert.Same(vm.Sessions[1], vm.SelectedRow);
    }

    [Fact]
    public void CycleSession_WalksTheSidebarTopDown_NotTheCreationOrder()
    {
        // The reported symptom: Sessions is creation order, so a session put into a group
        // stays at the end of it while its row moves up under the group header. Cycling
        // Sessions therefore jumped around the sidebar, roughly newest-first.
        var vm = WithSessions(3);
        var (first, second, third) = (vm.Sessions[0], vm.Sessions[1], vm.Sessions[2]);

        vm.CreateGroupCommand.Execute(null);
        vm.MoveSessionToGroup(third, vm.Groups[0]);   // drawn first, still last in Sessions

        // Sidebar now reads: [Group] third, first, second.
        vm.SelectedRow = third;

        vm.CycleSession(1);
        Assert.Same(first, vm.ActiveSession);

        vm.CycleSession(1);
        Assert.Same(second, vm.ActiveSession);

        vm.CycleSession(1);
        Assert.Same(third, vm.ActiveSession);        // wraps to the top row
    }

    [Fact]
    public void CycleSession_Backward_WalksTheSidebarBottomUp()
    {
        var vm = WithSessions(3);
        var (first, second, third) = (vm.Sessions[0], vm.Sessions[1], vm.Sessions[2]);

        vm.CreateGroupCommand.Execute(null);
        vm.MoveSessionToGroup(third, vm.Groups[0]);

        // Sidebar reads: [Group] third, first, second.
        vm.SelectedRow = first;

        vm.CycleSession(-1);
        Assert.Same(third, vm.ActiveSession);

        vm.CycleSession(-1);
        Assert.Same(second, vm.ActiveSession);        // wraps to the bottom row
    }

    [Fact]
    public void CycleSession_VisitsEverySessionOncePerLap()
    {
        // Two groups and a loose session: the order must be a permutation of Sessions, so
        // nothing is skipped and nothing is visited twice before the lap closes.
        var vm = WithSessions(4);
        vm.CreateGroupCommand.Execute(null);
        vm.CreateGroupCommand.Execute(null);
        vm.MoveSessionToGroup(vm.Sessions[3], vm.Groups[0]);
        vm.MoveSessionToGroup(vm.Sessions[0], vm.Groups[1]);

        vm.SelectedRow = vm.Sessions[0];
        var visited = new List<SessionViewModel> { vm.ActiveSession! };

        for (int i = 0; i < vm.Sessions.Count - 1; i++)
        {
            vm.CycleSession(1);
            visited.Add(vm.ActiveSession!);
        }

        Assert.Equal(vm.Sessions.OrderBy(s => s.Id).ToList(), visited.OrderBy(s => s.Id).ToList());

        vm.CycleSession(1);
        Assert.Same(visited[0], vm.ActiveSession);
    }

    [Fact]
    public void CycleSession_NeverAddsOrRemovesSessions()
    {
        // The invariant the whole sidebar design rests on: Sessions drives ConPTY terminal
        // lifetime, so anything that merely changes what is shown must not touch it.
        var vm = WithSessions(3);
        var before = vm.Sessions.ToList();

        for (int i = 0; i < 5; i++) vm.CycleSession(1);
        for (int i = 0; i < 5; i++) vm.CycleSession(-1);

        Assert.Equal(before, vm.Sessions);
    }

    // ── AddSession ──────────────────────────────────────────────────────

    [Fact]
    public void AddSession_IncreasesCountByOne()
    {
        var vm = new MainViewModel();
        vm.AddSessionCommand.Execute(null);
        Assert.Equal(2, vm.Sessions.Count);
    }

    [Fact]
    public void AddSession_MakesNewSessionActive()
    {
        var vm = new MainViewModel();
        vm.AddSessionCommand.Execute(null);
        Assert.Same(vm.Sessions[1], vm.ActiveSession);
    }

    [Fact]
    public void AddSession_TitlesAreSequential()
    {
        var vm = new MainViewModel();
        vm.AddSessionCommand.Execute(null);
        vm.AddSessionCommand.Execute(null);
        Assert.Equal("Terminal 1", vm.Sessions[0].Title);
        Assert.Equal("Terminal 2", vm.Sessions[1].Title);
        Assert.Equal("Terminal 3", vm.Sessions[2].Title);
    }

    [Fact]
    public void AddSession_ShellIsNotEmpty()
    {
        var vm = new MainViewModel();
        Assert.False(string.IsNullOrWhiteSpace(vm.Sessions[0].Shell));
    }

    // ── CloseSession ────────────────────────────────────────────────────

    [Fact]
    public void CloseSession_RemovesSessionFromCollection()
    {
        var vm = new MainViewModel();
        var s = vm.Sessions[0];
        vm.CloseSessionCommand.Execute(s);
        Assert.DoesNotContain(s, vm.Sessions);
    }

    [Fact]
    public void CloseSession_LastSession_ActiveBecomesNull()
    {
        var vm = new MainViewModel();
        vm.CloseSessionCommand.Execute(vm.Sessions[0]);
        Assert.Null(vm.ActiveSession);
    }

    [Fact]
    public void CloseSession_ActiveSession_SelectsNeighbor()
    {
        var vm = new MainViewModel();
        vm.AddSessionCommand.Execute(null);   // T1, T2
        var t1 = vm.Sessions[0];

        vm.ActiveSession = t1;
        vm.CloseSessionCommand.Execute(t1);   // close T1, T2 remains

        Assert.Single(vm.Sessions);
        Assert.NotNull(vm.ActiveSession);
        Assert.Same(vm.Sessions[0], vm.ActiveSession);
    }

    [Fact]
    public void CloseSession_NonActiveSession_ActiveUnchanged()
    {
        var vm = new MainViewModel();
        vm.AddSessionCommand.Execute(null);   // T1, T2
        var t1 = vm.Sessions[0];
        var t2 = vm.Sessions[1];

        vm.ActiveSession = t2;
        vm.CloseSessionCommand.Execute(t1);   // close T1 while T2 is active

        Assert.Same(t2, vm.ActiveSession);
    }

    [Fact]
    public void CloseSession_PicksTheNeighbourBelowItOnScreen_NotInSessionsOrder()
    {
        // Same root cause as the Ctrl+Tab bug: the grouped session is last in Sessions but
        // first on screen, so the replacement for the closed row has to come from sidebar
        // order. Sidebar reads: [Group] third, first, second.
        var vm = WithSessions(3);
        var (first, second, third) = (vm.Sessions[0], vm.Sessions[1], vm.Sessions[2]);

        vm.CreateGroupCommand.Execute(null);
        vm.MoveSessionToGroup(third, vm.Groups[0]);

        vm.SelectedRow = third;
        vm.CloseSessionCommand.Execute(third);      // top row closed

        Assert.Same(first, vm.ActiveSession);       // the row that moved up into its place
    }

    [Fact]
    public void CloseSession_TheBottomRow_FallsBackToTheNewBottomRow()
    {
        var vm = WithSessions(3);
        var (first, second, third) = (vm.Sessions[0], vm.Sessions[1], vm.Sessions[2]);

        vm.CreateGroupCommand.Execute(null);
        vm.MoveSessionToGroup(third, vm.Groups[0]);

        // Sidebar reads: [Group] third, first, second — so "second" is the bottom row.
        vm.SelectedRow = second;
        vm.CloseSessionCommand.Execute(second);

        Assert.Same(first, vm.ActiveSession);
    }

    [Fact]
    public void CloseSession_OpensACollapsedGroupRatherThanShowingNoTerminal()
    {
        // The replacement row lives in a collapsed group, which has no row for it --
        // SelectSession would fall back to the header and blank the terminal area. Closing a
        // session must still leave something on screen, exactly as "+" and Ctrl+Tab do.
        var vm = WithSessions(2);
        var (shown, hidden) = (vm.Sessions[0], vm.Sessions[1]);

        vm.CreateGroupCommand.Execute(null);
        vm.MoveSessionToGroup(hidden, vm.Groups[0]);
        vm.Groups[0].IsExpanded = false;

        vm.SelectedRow = shown;
        vm.CloseSessionCommand.Execute(shown);

        Assert.True(vm.Groups[0].IsExpanded);
        Assert.Same(hidden, vm.ActiveSession);
        Assert.Same(hidden, vm.SelectedRow);
    }

    [Fact]
    public void CloseSession_ABackgroundSession_LeavesCollapsedGroupsAlone()
    {
        // Nothing on screen changed, so nothing should open: the group is only expanded as a
        // consequence of having to show a replacement.
        var vm = WithSessions(3);
        var shown = vm.Sessions[0];

        vm.CreateGroupCommand.Execute(null);
        vm.MoveSessionToGroup(vm.Sessions[1], vm.Groups[0]);
        vm.Groups[0].IsExpanded = false;

        vm.SelectedRow = shown;
        vm.CloseSessionCommand.Execute(vm.Sessions[2]);   // a background session

        Assert.False(vm.Groups[0].IsExpanded);
        Assert.Same(shown, vm.ActiveSession);
    }

    [Fact]
    public void CloseSession_Null_DoesNotThrow()
    {
        var vm = new MainViewModel();
        var ex = Record.Exception(() => vm.CloseSessionCommand.Execute(null));
        Assert.Null(ex);
    }

    [Fact]
    public void CloseSession_LastActiveSession_OtherSessionAtEndSelected()
    {
        var vm = new MainViewModel();
        vm.AddSessionCommand.Execute(null);
        vm.AddSessionCommand.Execute(null);   // T1, T2, T3
        var t3 = vm.Sessions[2];

        vm.ActiveSession = t3;
        vm.CloseSessionCommand.Execute(t3);   // close last; should pick T2

        Assert.Equal(2, vm.Sessions.Count);
        Assert.Same(vm.Sessions[1], vm.ActiveSession); // T2, now at index 1
    }

    // ── RequestRename ───────────────────────────────────────────────────

    [Fact]
    public void RequestRename_FiresRenameRequestedEvent()
    {
        var vm = new MainViewModel();
        SessionViewModel? received = null;
        vm.RenameRequested += s => received = s;

        vm.RequestRenameCommand.Execute(vm.Sessions[0]);

        Assert.Same(vm.Sessions[0], received);
    }

    [Fact]
    public void RequestRename_Null_DoesNotFireEvent()
    {
        var vm = new MainViewModel();
        bool fired = false;
        vm.RenameRequested += _ => fired = true;

        vm.RequestRenameCommand.Execute(null);

        Assert.False(fired);
    }
}
