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
    /// Writes the state, creating the directory if needed. The write goes to a temporary file
    /// that then replaces the target, so a crash mid-write cannot leave a truncated file where
    /// a good one used to be. Failures are swallowed: this runs while the window is closing,
    /// and a dialog at that point would be worse than a lost layout.
    /// </summary>
    public static void Save(string path, WorkspaceState state)
    {
        try
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(state, Options));
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            // Layout is not worth failing a shutdown over.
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
