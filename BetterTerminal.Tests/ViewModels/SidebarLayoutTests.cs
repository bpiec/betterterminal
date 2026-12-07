using BetterTerminal.Models;
using BetterTerminal.ViewModels;
using Xunit;

namespace BetterTerminal.Tests.ViewModels;

public class SidebarLayoutTests
{
    private static SessionViewModel Session(string title, Guid? groupId = null)
        => new(new Session { Title = title, GroupId = groupId });

    private static SessionGroupViewModel Group(string title, bool expanded = true)
        => new(new SessionGroup { Title = title, IsExpanded = expanded });

    [Fact]
    public void NoGroups_RowsAreJustTheSessions()
    {
        var a = Session("a");
        var b = Session("b");

        var rows = SidebarLayout.BuildRows(new[] { a, b }, Array.Empty<SessionGroupViewModel>());

        Assert.Equal(new object[] { a, b }, rows);
    }

    [Fact]
    public void ExpandedGroup_HeaderIsFollowedByItsSessions()
    {
        var g = Group("Work");
        var inside  = Session("inside", g.Id);
        var outside = Session("outside");

        var rows = SidebarLayout.BuildRows(new[] { inside, outside }, new[] { g });

        Assert.Equal(new object[] { g, inside, outside }, rows);
    }

    [Fact]
    public void CollapsedGroup_ContributesHeaderOnly()
    {
        var g = Group("Work", expanded: false);
        var inside = Session("inside", g.Id);

        var rows = SidebarLayout.BuildRows(new[] { inside }, new[] { g });

        Assert.Equal(new object[] { g }, rows);
        Assert.DoesNotContain(inside, rows);
    }

    [Fact]
    public void GroupsComeBeforeUngroupedSessions()
    {
        var g = Group("Work");
        var loose  = Session("loose");
        var inside = Session("inside", g.Id);

        // Sessions deliberately listed loose-first to prove group order wins.
        var rows = SidebarLayout.BuildRows(new[] { loose, inside }, new[] { g });

        Assert.Equal(new object[] { g, inside, loose }, rows);
    }

    [Fact]
    public void EmptyGroup_StillRendersItsHeader()
    {
        var g = Group("Empty");

        var rows = SidebarLayout.BuildRows(Array.Empty<SessionViewModel>(), new[] { g });

        Assert.Equal(new object[] { g }, rows);
    }

    [Fact]
    public void MultipleGroups_KeepGroupCollectionOrder()
    {
        var first  = Group("first");
        var second = Group("second");
        var inFirst  = Session("in-first", first.Id);
        var inSecond = Session("in-second", second.Id);

        var rows = SidebarLayout.BuildRows(new[] { inSecond, inFirst }, new[] { first, second });

        Assert.Equal(new object[] { first, inFirst, second, inSecond }, rows);
    }

    [Fact]
    public void SessionsWithinGroup_KeepSessionCollectionOrder()
    {
        var g = Group("Work");
        var one   = Session("one", g.Id);
        var two   = Session("two", g.Id);
        var three = Session("three", g.Id);

        var rows = SidebarLayout.BuildRows(new[] { three, one, two }, new[] { g });

        Assert.Equal(new object[] { g, three, one, two }, rows);
    }

    [Fact]
    public void DanglingGroupId_SessionIsDrawnAsUngrouped()
    {
        // A stale id must never make a running session disappear from the sidebar.
        var orphan = Session("orphan", Guid.NewGuid());
        var g      = Group("Work");

        var rows = SidebarLayout.BuildRows(new[] { orphan }, new[] { g });

        Assert.Equal(new object[] { g, orphan }, rows);
    }

    [Fact]
    public void DanglingGroupId_IsNotReportedAsGrouped()
    {
        var orphan = Session("orphan", Guid.NewGuid());

        Assert.False(SidebarLayout.IsGrouped(orphan, new[] { Group("Work") }));
    }

    [Fact]
    public void IsGrouped_TrueOnlyForExistingGroup()
    {
        var g      = Group("Work");
        var inside = Session("inside", g.Id);
        var loose  = Session("loose");

        Assert.True(SidebarLayout.IsGrouped(inside, new[] { g }));
        Assert.False(SidebarLayout.IsGrouped(loose, new[] { g }));
    }

    [Fact]
    public void CollapsedGroupSession_IsStillConsideredGrouped()
    {
        // Collapsing hides rows; it does not change membership.
        var g = Group("Work", expanded: false);
        var inside = Session("inside", g.Id);

        Assert.True(SidebarLayout.IsGrouped(inside, new[] { g }));
    }

    // -- SessionOrder (what Ctrl+Tab walks) ------------------------------

    [Fact]
    public void SessionOrder_NoGroups_IsTheSessionsOrder()
    {
        var a = Session("a");
        var b = Session("b");

        var order = SidebarLayout.SessionOrder(new[] { a, b }, Array.Empty<SessionGroupViewModel>());

        Assert.Equal(new[] { a, b }, order);
    }

    [Fact]
    public void SessionOrder_FollowsTheSidebar_NotTheSessionsList()
    {
        // The bug this exists for: "inside" was created last, so it sits last in Sessions,
        // but its row is drawn under the group header -- above the loose session.
        var g      = Group("Work");
        var loose  = Session("loose");
        var inside = Session("inside", g.Id);

        var order = SidebarLayout.SessionOrder(new[] { loose, inside }, new[] { g });

        Assert.Equal(new[] { inside, loose }, order);
    }

    [Fact]
    public void SessionOrder_CollapsedGroup_StillContributesItsSessions()
    {
        // Unlike BuildRows: a collapsed group draws no session rows, but Ctrl+Tab must still
        // reach the sessions inside it.
        var g      = Group("Work", expanded: false);
        var inside = Session("inside", g.Id);
        var loose  = Session("loose");

        var order = SidebarLayout.SessionOrder(new[] { inside, loose }, new[] { g });

        Assert.Equal(new[] { inside, loose }, order);
    }

    [Fact]
    public void SessionOrder_GroupsFollowTheGroupsOrder()
    {
        var first  = Group("first");
        var second = Group("second");
        var inFirst  = Session("in-first",  first.Id);
        var inSecond = Session("in-second", second.Id);

        // Sessions listed second-group-first to prove Groups order wins.
        var order = SidebarLayout.SessionOrder(new[] { inSecond, inFirst }, new[] { first, second });

        Assert.Equal(new[] { inFirst, inSecond }, order);
    }

    [Fact]
    public void SessionOrder_StaleGroupId_SortsWithTheUngrouped()
    {
        var g     = Group("Work");
        var stale = Session("stale", Guid.NewGuid());
        var inside = Session("inside", g.Id);

        var order = SidebarLayout.SessionOrder(new[] { stale, inside }, new[] { g });

        Assert.Equal(new[] { inside, stale }, order);
    }

    [Fact]
    public void SessionOrder_ContainsEverySessionExactlyOnce()
    {
        var g      = Group("Work");
        var inside = Session("inside", g.Id);
        var loose  = Session("loose");
        var stale  = Session("stale", Guid.NewGuid());

        var order = SidebarLayout.SessionOrder(new[] { inside, loose, stale }, new[] { g });

        Assert.Equal(3, order.Count);
        Assert.Equal(3, order.Distinct().Count());
    }

    [Fact]
    public void NoSessionsAndNoGroups_ProducesNoRows()
    {
        var rows = SidebarLayout.BuildRows(
            Array.Empty<SessionViewModel>(), Array.Empty<SessionGroupViewModel>());

        Assert.Empty(rows);
    }
}
