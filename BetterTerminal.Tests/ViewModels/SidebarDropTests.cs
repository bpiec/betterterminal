using BetterTerminal.Models;
using BetterTerminal.ViewModels;
using Xunit;

namespace BetterTerminal.Tests.ViewModels;

public class SidebarDropTests
{
    private static SessionViewModel Session(string title, Guid? groupId = null)
        => new(new Session { Title = title, GroupId = groupId });

    private static SessionGroupViewModel Group(string title, bool expanded = true)
        => new(new SessionGroup { Title = title, IsExpanded = expanded });

    private static IReadOnlyList<object> Rows(
        IReadOnlyList<SessionViewModel> sessions, params SessionGroupViewModel[] groups)
        => SidebarLayout.BuildRows(sessions, groups);

    // ── Flat list (no groups): behaves like a plain reorder ─────────────

    [Fact]
    public void NoGroups_DropAtTop_MovesToIndexZero()
    {
        var a = Session("a");
        var b = Session("b");
        var sessions = new[] { a, b };

        var target = SidebarDrop.Resolve(Rows(sessions), insertAt: 0, dragged: b, sessions);

        Assert.Null(target.GroupId);
        Assert.Equal(0, target.SessionIndex);
    }

    [Fact]
    public void NoGroups_DropAtBottom_MovesToLastIndex()
    {
        var a = Session("a");
        var b = Session("b");
        var sessions = new[] { a, b };

        var target = SidebarDrop.Resolve(Rows(sessions), insertAt: 2, dragged: a, sessions);

        Assert.Null(target.GroupId);
        Assert.Equal(1, target.SessionIndex);
    }

    [Fact]
    public void NoGroups_DraggedItselfIsNotAnAnchor()
    {
        var a = Session("a");
        var b = Session("b");
        var c = Session("c");
        var sessions = new[] { a, b, c };

        // Line sits just below a (index 1); dragging a itself must anchor on nothing above.
        var target = SidebarDrop.Resolve(Rows(sessions), insertAt: 1, dragged: a, sessions);

        Assert.Equal(0, target.SessionIndex);
    }

    // ── Dropping into a group ───────────────────────────────────────────

    [Fact]
    public void UnderGroupHeader_JoinsGroupAsFirstMember()
    {
        var g      = Group("Work");
        var member = Session("member", g.Id);
        var loose  = Session("loose");
        var sessions = new[] { member, loose };
        var rows = Rows(sessions, g);           // [g, member, loose]

        // Line directly under the header.
        var target = SidebarDrop.Resolve(rows, insertAt: 1, dragged: loose, sessions);

        Assert.Equal(g.Id, target.GroupId);
        Assert.Equal(0, target.SessionIndex);   // before member, which sits at 0 without loose
    }

    [Fact]
    public void AfterGroupMember_JoinsSameGroupBehindIt()
    {
        var g      = Group("Work");
        var first  = Session("first", g.Id);
        var second = Session("second", g.Id);
        var loose  = Session("loose");
        var sessions = new[] { first, second, loose };
        var rows = Rows(sessions, g);           // [g, first, second, loose]

        // Line between first and second.
        var target = SidebarDrop.Resolve(rows, insertAt: 2, dragged: loose, sessions);

        Assert.Equal(g.Id, target.GroupId);
        Assert.Equal(1, target.SessionIndex);   // right after first
    }

    [Fact]
    public void IntoEmptyGroup_SetsGroupAndParksIndex()
    {
        var empty = Group("Empty");
        var loose = Session("loose");
        var sessions = new[] { loose };
        var rows = Rows(sessions, empty);       // [empty, loose]

        var target = SidebarDrop.Resolve(rows, insertAt: 1, dragged: loose, sessions);

        Assert.Equal(empty.Id, target.GroupId);
        Assert.Equal(0, target.SessionIndex);   // no other sessions to order against
    }

    [Fact]
    public void CollapsedGroupHeaderAboveLine_StillTargetsThatGroup()
    {
        var collapsed = Group("Collapsed", expanded: false);
        var hidden    = Session("hidden", collapsed.Id);
        var loose     = Session("loose");
        var sessions  = new[] { hidden, loose };
        var rows = Rows(sessions, collapsed);   // [collapsed, loose] — hidden has no row

        var target = SidebarDrop.Resolve(rows, insertAt: 1, dragged: loose, sessions);

        Assert.Equal(collapsed.Id, target.GroupId);
    }

    [Fact]
    public void SecondGroupHeader_TargetsTheSecondGroup()
    {
        var first  = Group("first");
        var second = Group("second");
        var inFirst = Session("in-first", first.Id);
        var loose   = Session("loose");
        var sessions = new[] { inFirst, loose };
        var rows = Rows(sessions, first, second);   // [first, inFirst, second, loose]

        var target = SidebarDrop.Resolve(rows, insertAt: 3, dragged: loose, sessions);

        Assert.Equal(second.Id, target.GroupId);
    }

    // ── Dropping out of a group ─────────────────────────────────────────

    [Fact]
    public void BelowUngroupedSession_LeavesTheGroup()
    {
        var g      = Group("Work");
        var member = Session("member", g.Id);
        var loose  = Session("loose");
        var sessions = new[] { member, loose };
        var rows = Rows(sessions, g);           // [g, member, loose]

        // Line below the loose session, i.e. outside every group.
        var target = SidebarDrop.Resolve(rows, insertAt: 3, dragged: member, sessions);

        Assert.Null(target.GroupId);
    }

    [Fact]
    public void AboveEverything_IsUngrouped()
    {
        var g      = Group("Work");
        var member = Session("member", g.Id);
        var sessions = new[] { member };
        var rows = Rows(sessions, g);

        var target = SidebarDrop.Resolve(rows, insertAt: 0, dragged: member, sessions);

        Assert.Null(target.GroupId);
    }

    [Fact]
    public void LastMemberOfGroupAboveLine_KeepsTargetingThatGroup()
    {
        var g = Group("Work");
        var only = Session("only", g.Id);
        var loose = Session("loose");
        var sessions = new[] { only, loose };
        var rows = Rows(sessions, g);           // [g, only, loose]

        // Line between the group's last member and the loose block.
        var target = SidebarDrop.Resolve(rows, insertAt: 2, dragged: loose, sessions);

        Assert.Equal(g.Id, target.GroupId);
    }

    // ── Robustness ──────────────────────────────────────────────────────

    [Fact]
    public void InsertIndexIsClamped()
    {
        var a = Session("a");
        var b = Session("b");
        var sessions = new[] { a, b };
        var rows = Rows(sessions);

        var below = SidebarDrop.Resolve(rows, insertAt: 99, dragged: a, sessions);
        var above = SidebarDrop.Resolve(rows, insertAt: -5, dragged: a, sessions);

        Assert.Equal(1, below.SessionIndex);
        Assert.Equal(0, above.SessionIndex);
    }

    [Fact]
    public void SessionWithStaleGroupIdAboveLine_CountsAsUngrouped()
    {
        var g      = Group("Work");
        var orphan = Session("orphan", Guid.NewGuid());
        var loose  = Session("loose");
        var sessions = new[] { orphan, loose };
        var rows = Rows(sessions, g);           // [g, orphan, loose] — orphan renders loose

        var target = SidebarDrop.Resolve(rows, insertAt: 2, dragged: loose, sessions);

        Assert.Null(target.GroupId);
    }

    [Fact]
    public void EmptySidebar_ResolvesToUngroupedZero()
    {
        var only = Session("only");
        var sessions = new[] { only };

        var target = SidebarDrop.Resolve(Array.Empty<object>(), insertAt: 0, dragged: only, sessions);

        Assert.Null(target.GroupId);
        Assert.Equal(0, target.SessionIndex);
    }
}
