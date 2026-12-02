using System.IO;
using System.Text.Json;

namespace BetterTerminal.Persistence;

/// <summary>
/// Reads and writes <c>workspace.json</c>. All file concerns live here so the mapping between
/// view-models and <see cref="WorkspaceState"/> stays free of I/O.
///
/// Losing the layout is a nuisance; refusing to start is not acceptable — so every failure
/// path degrades to "no saved state" and the app opens as it did before persistence existed.
/// </summary>
public static class WorkspaceStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented        = true,   // the file is small and occasionally worth reading by hand
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    /// <summary><c>%APPDATA%\BetterTerminal\workspace.json</c>.</summary>
    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "BetterTerminal",
        "workspace.json");

    public static WorkspaceState Load() => Load(DefaultPath);

    /// <summary>
    /// Returns the saved state, or an empty one when the file is missing, unreadable or
    /// corrupt. A corrupt file is kept as <c>.bad</c> rather than silently overwritten, so a
    /// lost layout can still be recovered by hand.
    /// </summary>
    public static WorkspaceState Load(string path)
    {
        try
        {
            if (!File.Exists(path)) return new WorkspaceState();

            var json  = File.ReadAllText(path);
            var state = JsonSerializer.Deserialize<WorkspaceState>(json, Options);

            return state ?? new WorkspaceState();
        }
        catch (JsonException)
        {
            TryPreserveCorruptFile(path);
            return new WorkspaceState();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new WorkspaceState();
        }
    }

    public static void Save(WorkspaceState state) => Save(DefaultPath, state);

    /// <summary>
    /// Writes the state, discarding any failure. This is the form the shutdown paths use: a
    /// lost layout is not worth failing a close over, and there is nobody left to tell.
    /// </summary>
    public static void Save(string path, WorkspaceState state) => TrySave(path, state, out _);

    public static bool TrySave(WorkspaceState state, out Exception? error)
        => TrySave(DefaultPath, state, out error);

    /// <summary>
    /// Writes the state and says whether it worked, handing back the exception when it did
    /// not. The write goes to a temporary file that then replaces the target, so a crash
    /// mid-write cannot leave a truncated file where a good one used to be.
    ///
    /// This overload exists because the silent one hid a real fault: the crash handler's
    /// save appeared to do nothing, and the reason never reached <c>crash.log</c> because it
    /// was caught here and dropped. A caller that can report a failure should be able to get
    /// one; <see cref="Save(string, WorkspaceState)"/> stays for the callers that cannot.
    /// </summary>
    public static bool TrySave(string path, WorkspaceState state, out Exception? error)
    {
        try
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(state, Options));
            File.Move(temp, path, overwrite: true);

            error = null;
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            error = e;
            return false;
        }
    }

    private static void TryPreserveCorruptFile(string path)
    {
        try
        {
            File.Move(path, path + ".bad", overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Nothing more we can do; Load already falls back to an empty state.
        }
    }
}
