using BetterTerminal.Models;
using BetterTerminal.Persistence;
using BetterTerminal.ViewModels;
using Xunit;

namespace BetterTerminal.Tests.ViewModels;

/// <summary>Mapping between the view-model and the persisted state — no files involved.</summary>
public class MainViewModelPersistenceTests
{
    // ── ToState ─────────────────────────────────────────────────────────

    [Fact]
    public void ToState_CapturesEverySession()
    {
        var vm = new MainViewModel();
        vm.AddSessionCommand.Execute(null);

        var state = vm.ToState();

        Assert.Equal(2, state.Sessions.Count);
        Assert.Equal(vm.Sessions.Select(s => s.Id), state.Sessions.Select(s => s.Id));
    }

    [Fact]
    public void ToState_KeepsSessionOrder()
    {
        var vm = new MainViewModel();
        vm.AddSessionCommand.Execute(null);
        vm.Sessions.Move(0, 1);

        var state = vm.ToState();

        Assert.Equal(vm.Sessions.Select(s => s.Title), state.Sessions.Select(s => s.Title));
    }

    [Fact]
    public void ToState_RecordsTheActiveSession()
    {
        var vm = new MainViewModel();
        vm.AddSessionCommand.Execute(null);
        vm.ActiveSession = vm.Sessions[0];

        Assert.Equal(vm.Sessions[0].Id, vm.ToState().ActiveSessionId);
    }

    [Fact]
    public void ToState_CarriesWorkingDirectoryAndCustomTitleFlag()
    {
        var vm = new MainViewModel();
        vm.Sessions[0].WorkingDirectory = @"C:\work";
        vm.Sessions[0].HasCustomTitle   = true;

        var session = Assert.Single(vm.ToState().Sessions);

        Assert.Equal(@"C:\work", session.WorkingDirectory);
        Assert.True(session.HasCustomTitle);
    }

    [Fact]
    public void ToState_StampsTheCurrentVersion()
    {
        Assert.Equal(WorkspaceState.CurrentVersion, new MainViewModel().ToState().Version);
    }

    // ── LoadFrom ────────────────────────────────────────────────────────

    [Fact]
    public void LoadFrom_ReplacesTheDefaultSession()
    {
        var vm = new MainViewModel();
        var original = vm.Sessions[0];

        vm.LoadFrom(new WorkspaceState
        {
            Sessions = new List<Session> { new() { Title = "restored", Shell = "cmd.exe" } },
        });

        var session = Assert.Single(vm.Sessions);
        Assert.Equal("restored", session.Title);
        Assert.DoesNotContain(original, vm.Sessions);
    }

    [Fact]
    public void LoadFrom_RestoresOrder()
    {
        var vm = new MainViewModel();

        vm.LoadFrom(new WorkspaceState
        {
            Sessions = new List<Session>
            {
                new() { Title = "one" }, new() { Title = "two" }, new() { Title = "three" },
            },
        });

        Assert.Equal(new[] { "one", "two", "three" }, vm.Sessions.Select(s => s.Title));
    }

    [Fact]
    public void LoadFrom_SelectsTheSavedActiveSession()
    {
        var wanted = Guid.NewGuid();
        var vm = new MainViewModel();

        vm.LoadFrom(new WorkspaceState
        {
            Sessions = new List<Session>
            {
                new() { Title = "first" },
                new() { Id = wanted, Title = "second" },
            },
            ActiveSessionId = wanted,
        });

        Assert.Equal(wanted, vm.ActiveSession?.Id);
    }

    [Fact]
    public void LoadFrom_FallsBackToFirstSessionWhenActiveIdIsStale()
    {
        var vm = new MainViewModel();

        vm.LoadFrom(new WorkspaceState
        {
            Sessions = new List<Session> { new() { Title = "only" } },
            ActiveSessionId = Guid.NewGuid(),   // points at a session that is gone
        });

        Assert.Same(vm.Sessions[0], vm.ActiveSession);
    }

    [Fact]
    public void LoadFrom_RestoresWorkingDirectoryAndCustomTitleFlag()
    {
        var vm = new MainViewModel();

        vm.LoadFrom(new WorkspaceState
        {
            Sessions = new List<Session>
            {
                new() { Title = "deploy", WorkingDirectory = @"C:\work", HasCustomTitle = true },
            },
        });

        Assert.Equal(@"C:\work", vm.Sessions[0].WorkingDirectory);
        Assert.True(vm.Sessions[0].HasCustomTitle);
    }

    [Fact]
    public void LoadFrom_ReplacesAShellThatNoLongerExists()
    {
        var vm = new MainViewModel();

        vm.LoadFrom(new WorkspaceState
        {
            Sessions = new List<Session>
            {
                new() { Title = "stale", Shell = @"C:\gone-" + Guid.NewGuid() + @"\pwsh.exe" },
            },
        });

        // Otherwise the session comes back as a dead terminal with no process in it.
        Assert.Equal(BetterTerminal.Services.ShellLocator.Resolve(), vm.Sessions[0].Shell);
    }

    [Fact]
    public void LoadFrom_KeepsAShellThatStillExists()
    {
        var existing = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.System), "cmd.exe");
        var vm = new MainViewModel();

        vm.LoadFrom(new WorkspaceState
        {
            Sessions = new List<Session> { new() { Title = "cmd", Shell = existing } },
        });

        Assert.Equal(existing, vm.Sessions[0].Shell);
    }

    // ── First run / degraded state keeps the old behaviour ──────────────

    [Fact]
    public void LoadFrom_EmptyState_KeepsTheDefaultSession()
    {
        var vm = new MainViewModel();
        var original = vm.Sessions[0];

        vm.LoadFrom(new WorkspaceState());

        Assert.Same(original, Assert.Single(vm.Sessions));
    }

    [Fact]
    public void LoadFrom_Null_KeepsTheDefaultSession()
    {
        var vm = new MainViewModel();

        vm.LoadFrom(null);

        Assert.Single(vm.Sessions);
        Assert.NotNull(vm.ActiveSession);
    }

    // ── Full cycle ──────────────────────────────────────────────────────

    [Fact]
    public void StateSurvivesAToStateLoadFromCycle()
    {
        var source = new MainViewModel();
        source.AddSessionCommand.Execute(null);
        source.Sessions[0].WorkingDirectory = @"C:\one";
        source.Sessions[1].HasCustomTitle   = true;
        source.ActiveSession = source.Sessions[1];

        var restored = new MainViewModel();
        restored.LoadFrom(source.ToState());

        Assert.Equal(source.Sessions.Select(s => s.Id),    restored.Sessions.Select(s => s.Id));
        Assert.Equal(source.Sessions.Select(s => s.Title), restored.Sessions.Select(s => s.Title));
        Assert.Equal(@"C:\one", restored.Sessions[0].WorkingDirectory);
        Assert.True(restored.Sessions[1].HasCustomTitle);
        Assert.Equal(source.ActiveSession?.Id, restored.ActiveSession?.Id);
    }
}
