using BetterTerminal.Models;
using BetterTerminal.Persistence;
using BetterTerminal.ViewModels;
using Xunit;

namespace BetterTerminal.Tests.ViewModels;

/// <summary>
/// Groups surviving a save/restore cycle. Without this the sidebar comes back flat: a session's
/// GroupId is stored on the session and would survive, but with no groups to resolve against
/// every id dangles and every session renders ungrouped.
/// </summary>
public class MainViewModelGroupPersistenceTests
{
    // ── ToState ─────────────────────────────────────────────────────────

    [Fact]
    public void ToState_CapturesGroups()
    {
        var vm = new MainViewModel();
        vm.CreateGroupCommand.Execute(null);
        vm.CreateGroupCommand.Execute(null);

        var state = vm.ToState();

        Assert.Equal(2, state.Groups.Count);
        Assert.Equal(vm.Groups.Select(g => g.Id), state.Groups.Select(g => g.Id));
    }

    [Fact]
    public void ToState_WritesGroupOrderFromTheCollection()
    {
        var vm = new MainViewModel();
        vm.CreateGroupCommand.Execute(null);
        vm.CreateGroupCommand.Execute(null);
        vm.CreateGroupCommand.Execute(null);

        var state = vm.ToState();

        Assert.Equal(new[] { 0, 1, 2 }, state.Groups.Select(g => g.Order));
    }

    [Fact]
    public void ToState_KeepsTitleAndCollapsedState()
    {
        var vm = new MainViewModel();
        vm.CreateGroupCommand.Execute(null);
        vm.Groups[0].Title = "Deploys";
        vm.ToggleGroupCommand.Execute(vm.Groups[0]);

        var group = Assert.Single(vm.ToState().Groups);

        Assert.Equal("Deploys", group.Title);
        Assert.False(group.IsExpanded);
    }

    [Fact]
    public void ToState_KeepsSessionMembership()
    {
        var vm = new MainViewModel();
        vm.CreateGroupFromSessionCommand.Execute(vm.Sessions[0]);

        var state = vm.ToState();

        Assert.Equal(state.Groups[0].Id, state.Sessions[0].GroupId);
    }

    // ── LoadFrom ────────────────────────────────────────────────────────

    [Fact]
    public void LoadFrom_RestoresGroupsAndMembership()
    {
        var groupId = Guid.NewGuid();
        var vm = new MainViewModel();

        vm.LoadFrom(new WorkspaceState
        {
            Groups   = new List<SessionGroup> { new() { Id = groupId, Title = "Work" } },
            Sessions = new List<Session> { new() { Title = "inside", GroupId = groupId } },
        });

        var group = Assert.Single(vm.Groups);
        Assert.Equal("Work", group.Title);
        Assert.Equal(groupId, vm.Sessions[0].GroupId);
        Assert.True(vm.Sessions[0].IsGrouped);
    }

    [Fact]
    public void LoadFrom_RestoresGroupsInOrderField()
    {
        var vm = new MainViewModel();

        vm.LoadFrom(new WorkspaceState
        {
            // Deliberately out of sequence in the file.
            Groups = new List<SessionGroup>
            {
                new() { Title = "third",  Order = 2 },
                new() { Title = "first",  Order = 0 },
                new() { Title = "second", Order = 1 },
            },
            Sessions = new List<Session> { new() { Title = "s" } },
        });

        Assert.Equal(new[] { "first", "second", "third" }, vm.Groups.Select(g => g.Title));
    }

    [Fact]
    public void LoadFrom_RestoresCollapsedGroups()
    {
        var groupId = Guid.NewGuid();
        var vm = new MainViewModel();

        vm.LoadFrom(new WorkspaceState
        {
            Groups   = new List<SessionGroup> { new() { Id = groupId, Title = "Hidden", IsExpanded = false } },
            Sessions = new List<Session> { new() { Title = "inside", GroupId = groupId } },
        });

        Assert.False(vm.Groups[0].IsExpanded);
        Assert.Equal(new object[] { vm.Groups[0] }, vm.SidebarRows);   // member stays hidden
    }

    [Fact]
    public void LoadFrom_RebuildsTheSidebarRows()
    {
        var groupId = Guid.NewGuid();
        var vm = new MainViewModel();

        vm.LoadFrom(new WorkspaceState
        {
            Groups   = new List<SessionGroup> { new() { Id = groupId, Title = "Work" } },
            Sessions = new List<Session>
            {
                new() { Title = "inside", GroupId = groupId },
                new() { Title = "loose" },
            },
        });

        Assert.Equal(
            new object[] { vm.Groups[0], vm.Sessions[0], vm.Sessions[1] },
            vm.SidebarRows);
    }

    [Fact]
    public void LoadFrom_CountsMembersOfRestoredGroups()
    {
        var groupId = Guid.NewGuid();
        var vm = new MainViewModel();

        vm.LoadFrom(new WorkspaceState
        {
            Groups   = new List<SessionGroup> { new() { Id = groupId } },
            Sessions = new List<Session>
            {
                new() { Title = "a", GroupId = groupId },
                new() { Title = "b", GroupId = groupId },
            },
        });

        Assert.Equal(2, vm.Groups[0].SessionCount);
    }

    [Fact]
    public void LoadFrom_SessionPointingAtAMissingGroup_IsUngrouped()
    {
        // A hand-edited file, or a group removed by an older build.
        var vm = new MainViewModel();

        vm.LoadFrom(new WorkspaceState
        {
            Sessions = new List<Session> { new() { Title = "orphan", GroupId = Guid.NewGuid() } },
        });

        Assert.Empty(vm.Groups);
        Assert.False(vm.Sessions[0].IsGrouped);
        Assert.Contains(vm.Sessions[0], vm.SidebarRows);   // visible, not lost
    }

    [Fact]
    public void LoadFrom_ReplacesGroupsFromAPreviousLoad()
    {
        var vm = new MainViewModel();
        vm.CreateGroupCommand.Execute(null);
        vm.CreateGroupCommand.Execute(null);

        vm.LoadFrom(new WorkspaceState
        {
            Groups   = new List<SessionGroup> { new() { Title = "only" } },
            Sessions = new List<Session> { new() { Title = "s" } },
        });

        Assert.Equal("only", Assert.Single(vm.Groups).Title);
    }

    [Fact]
    public void LoadFrom_GroupsWithoutSessions_LeavesTheFirstRunAlone()
    {
        // IsEmpty keys off sessions: empty groups are not worth discarding the default session.
        var vm = new MainViewModel();
        var original = vm.Sessions[0];

        vm.LoadFrom(new WorkspaceState
        {
            Groups = new List<SessionGroup> { new() { Title = "Work" } },
        });

        Assert.Same(original, Assert.Single(vm.Sessions));
        Assert.Empty(vm.Groups);
    }

    // ── Full cycle ──────────────────────────────────────────────────────

    [Fact]
    public void GroupedSessionsSurviveAToStateLoadFromCycle()
    {
        var source = new MainViewModel();
        source.AddSessionCommand.Execute(null);
        source.CreateGroupCommand.Execute(null);
        source.Groups[0].Title = "Work";
        source.MoveSessionToGroup(source.Sessions[0], source.Groups[0]);
        source.ToggleGroupCommand.Execute(source.Groups[0]);   // collapse

        var restored = new MainViewModel();
        restored.LoadFrom(source.ToState());

        Assert.Equal("Work", Assert.Single(restored.Groups).Title);
        Assert.False(restored.Groups[0].IsExpanded);
        Assert.Equal(restored.Groups[0].Id, restored.Sessions[0].GroupId);
        Assert.Equal(1, restored.Groups[0].SessionCount);
        Assert.Equal(source.Sessions.Select(s => s.Title), restored.Sessions.Select(s => s.Title));
    }
}
