using System.IO;
using BetterTerminal.Models;
using BetterTerminal.Persistence;
using Xunit;

namespace BetterTerminal.Tests.Persistence;

/// <summary>
/// File-level behaviour. Every test works in its own temp directory, so nothing touches the
/// real %APPDATA% workspace.
/// </summary>
public class WorkspaceStoreTests : IDisposable
{
    private readonly string _dir;
    private readonly string _path;

    public WorkspaceStoreTests()
    {
        _dir  = Path.Combine(Path.GetTempPath(), "bt-store-" + Guid.NewGuid());
        _path = Path.Combine(_dir, "workspace.json");
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private static WorkspaceState StateWith(params Session[] sessions)
        => new() { Sessions = sessions.ToList() };

    // ── Round trip ──────────────────────────────────────────────────────

    [Fact]
    public void SaveThenLoad_RoundTripsEveryField()
    {
        var id = Guid.NewGuid();
        var state = new WorkspaceState
        {
            Sessions = new List<Session>
            {
                new() { Id = id, Title = "deploy", Shell = @"C:\pwsh.exe",
                        WorkingDirectory = @"C:\work", HasCustomTitle = true },
            },
            ActiveSessionId = id,
        };

        WorkspaceStore.Save(_path, state);
        var loaded = WorkspaceStore.Load(_path);

        var session = Assert.Single(loaded.Sessions);
        Assert.Equal(id, session.Id);
        Assert.Equal("deploy", session.Title);
        Assert.Equal(@"C:\pwsh.exe", session.Shell);
        Assert.Equal(@"C:\work", session.WorkingDirectory);
        Assert.True(session.HasCustomTitle);
        Assert.Equal(id, loaded.ActiveSessionId);
    }

    [Fact]
    public void SaveCreatesTheDirectory()
    {
        WorkspaceStore.Save(_path, new WorkspaceState());

        Assert.True(File.Exists(_path));
    }

    [Fact]
    public void SaveWritesTheCurrentVersion()
    {
        WorkspaceStore.Save(_path, new WorkspaceState());

        Assert.Contains("\"version\": 1", File.ReadAllText(_path));
    }

    [Fact]
    public void SaveWritesOnlyRealFields()
    {
        // IsEmpty is a computed helper; writing it would put a meaningless field in the file.
        WorkspaceStore.Save(_path, StateWith(new Session { Title = "t" }));

        Assert.DoesNotContain("isEmpty", File.ReadAllText(_path), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SaveLeavesNoTempFileBehind()
    {
        WorkspaceStore.Save(_path, new WorkspaceState());

        Assert.False(File.Exists(_path + ".tmp"));
    }

    [Fact]
    public void SaveOverwritesAnExistingFile()
    {
        WorkspaceStore.Save(_path, StateWith(new Session { Title = "first" }));
        WorkspaceStore.Save(_path, StateWith(new Session { Title = "second" }));

        var loaded = WorkspaceStore.Load(_path);

        Assert.Equal("second", Assert.Single(loaded.Sessions).Title);
    }

    [Fact]
    public void SessionOrderIsPreserved()
    {
        WorkspaceStore.Save(_path, StateWith(
            new Session { Title = "one" }, new Session { Title = "two" }, new Session { Title = "three" }));

        var loaded = WorkspaceStore.Load(_path);

        Assert.Equal(new[] { "one", "two", "three" }, loaded.Sessions.Select(s => s.Title));
    }

    // ── Degraded cases: never block startup ─────────────────────────────

    [Fact]
    public void MissingFile_LoadsEmptyState()
    {
        var loaded = WorkspaceStore.Load(_path);

        Assert.True(loaded.IsEmpty);
        Assert.Empty(loaded.Sessions);
    }

    [Fact]
    public void CorruptFile_LoadsEmptyStateInsteadOfThrowing()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(_path, "{ this is not json");

        var loaded = WorkspaceStore.Load(_path);

        Assert.True(loaded.IsEmpty);
    }

    [Fact]
    public void CorruptFile_IsKeptAsideForRecovery()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(_path, "{ broken");

        WorkspaceStore.Load(_path);

        Assert.True(File.Exists(_path + ".bad"));
        Assert.Contains("broken", File.ReadAllText(_path + ".bad"));
    }

    [Fact]
    public void EmptyJsonObject_LoadsEmptyState()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(_path, "{}");

        var loaded = WorkspaceStore.Load(_path);

        Assert.True(loaded.IsEmpty);
        Assert.NotNull(loaded.Sessions);
    }

    [Fact]
    public void JsonNullLiteral_LoadsEmptyState()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(_path, "null");

        Assert.True(WorkspaceStore.Load(_path).IsEmpty);
    }

    // ── Forward compatibility ───────────────────────────────────────────

    [Fact]
    public void UnknownMembersAreIgnored_SoNewerFilesStillLoad()
    {
        // Fields a later build might add, which this one knows nothing about.
        Directory.CreateDirectory(_dir);
        File.WriteAllText(_path, """
            {
              "version": 1,
              "theme": "solarized",
              "sessions": [ { "title": "t", "shell": "cmd.exe", "colour": "red", "fontSize": 14 } ]
            }
            """);

        var loaded = WorkspaceStore.Load(_path);

        Assert.Equal("t", Assert.Single(loaded.Sessions).Title);
    }

    [Fact]
    public void MalformedKnownField_DegradesToEmptyStateRatherThanThrowing()
    {
        // A known field with a value that cannot be parsed — e.g. a hand-edited groupId — makes
        // the whole document unreadable. That is the same degradation as any other corruption:
        // no saved state, file kept as .bad, app starts normally.
        Directory.CreateDirectory(_dir);
        File.WriteAllText(_path, """
            {
              "version": 1,
              "sessions": [ { "title": "t", "shell": "cmd.exe", "groupId": "not-a-guid" } ]
            }
            """);

        var loaded = WorkspaceStore.Load(_path);

        Assert.True(loaded.IsEmpty);
        Assert.True(File.Exists(_path + ".bad"));
    }

    [Fact]
    public void PropertyNamesAreCaseInsensitive()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(_path, """{ "Version": 1, "Sessions": [ { "Title": "T" } ] }""");

        Assert.Equal("T", Assert.Single(WorkspaceStore.Load(_path).Sessions).Title);
    }

    [Fact]
    public void DefaultPathSitsUnderAppData()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

        Assert.StartsWith(appData, WorkspaceStore.DefaultPath);
        Assert.EndsWith("workspace.json", WorkspaceStore.DefaultPath);
    }

    // ── Reporting a failed save ─────────────────────────────────────────
    //
    // The crash handler needs a save that can explain itself. Without it a failure reached
    // nobody: the handler reported "the workspace was not saved" and the reason was caught
    // inside the store and dropped.

    [Fact]
    public void TrySave_ReportsSuccessAndWritesTheFile()
    {
        var saved = WorkspaceStore.TrySave(_path, StateWith(new Session { Title = "a" }), out var error);

        Assert.True(saved);
        Assert.Null(error);
        Assert.True(File.Exists(_path));
    }

    /// <summary>
    /// A file where a directory has to be is the cheapest reproducible I/O failure: creating
    /// the directory fails, so nothing is written and there is a real exception to hand back.
    /// </summary>
    [Fact]
    public void TrySave_HandsBackTheReason_WhenTheDirectoryCannotBeCreated()
    {
        Directory.CreateDirectory(_dir);
        var blocked = Path.Combine(_dir, "blocked");
        File.WriteAllText(blocked, "not a directory");

        var saved = WorkspaceStore.TrySave(
            Path.Combine(blocked, "workspace.json"), StateWith(), out var error);

        Assert.False(saved);
        Assert.IsAssignableFrom<IOException>(error);
    }

    [Fact]
    public void Save_StillSwallowsTheFailure_SoShutdownPathsCannotThrow()
    {
        Directory.CreateDirectory(_dir);
        var blocked = Path.Combine(_dir, "blocked");
        File.WriteAllText(blocked, "not a directory");

        WorkspaceStore.Save(Path.Combine(blocked, "workspace.json"), StateWith());
    }
}
