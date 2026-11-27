# CLAUDE.md — BetterTerminal contributor guide

Authoritative reference for building, testing, and modifying BetterTerminal.

---

## Build & Run

```powershell
# Build
dotnet build

# Run
dotnet run --project BetterTerminal.csproj

# Build + run in one step
dotnet run
```

> **Important:** The build copies `OpenConsole.exe` and `conpty.dll` to the output directory. If the app is already running those files are locked — the build will fail. Always close the app before rebuilding.

---

## Tests

```powershell
dotnet test
```

Test project: `BetterTerminal.Tests/` (separate `.csproj`, excluded from the main project's SDK glob via `<Compile Remove="BetterTerminal.Tests\**\*"/>`).

267 tests total — all must pass before merging.

---

## Project Structure

```
BetterTerminal/
├── BetterTerminal.sln
├── BetterTerminal.csproj           — net8.0-windows; UseWPF; ConPTY workarounds (see below)
├── App.xaml                        — global brushes, styles (GhostBtn, AccentBtn, TitleBarBtn,
│                                     CloseTitleBarBtn, ContextMenu/MenuItem/Separator templates)
├── App.xaml.cs                     — OnStartup creates MainWindow; no StartupUri
├── MainWindow.xaml                 — layout: 2-row × 3-col Grid (title bar / content)
├── MainWindow.xaml.cs              — terminal lifecycle, drag-drop, Tab forwarding
├── Models/
│   └── Session.cs                  — plain record: Id (Guid), Title, Shell, WorkingDirectory
├── ViewModels/
│   ├── MainViewModel.cs            — Sessions, Groups, SidebarRows, SelectedRow/ActiveSession,
│   │                                 session + group commands, ApplyDrop
│   ├── MainViewModel.Persistence.cs — partial: ToState() / LoadFrom(state), sessions + groups
│   ├── SessionViewModel.cs         — Title ([ObservableProperty]), IsActive, GroupId,
│   │                                 WorkingDirectory, HasCustomTitle, ToModel()
│   ├── SessionGroupViewModel.cs    — Title, IsExpanded, SessionCount, HasActivity, ToModel(order)
│   ├── SidebarLayout.cs            — BuildRows(): groups + sessions → flat row list
│   └── SidebarDrop.cs              — Resolve(): drop row index → (group, Sessions index)
├── Views/
│   ├── RenameDialog.xaml/.cs       — SizeToContent=Height modal; IsDefault/IsCancel buttons
│   └── ConfirmDialog.xaml/.cs      — dark MessageBox stand-in; ConfirmDialog.Ask(...)
├── Services/
│   ├── OscTitleParser.cs           — ParseOscTitle(): extracts OSC 0/2 titles, handles fragmentation
│   ├── OscBuffering.cs             — EarliestPartial(): one buffer shared by both OSC parsers
│   ├── OscCwdParser.cs             — ParseOscCwd(): OSC 9;9 / OSC 7 directory reports
│   ├── ShellIntegration.cs         — per-shell hook injected to make sessions report their directory
│   ├── ShellProcessInspector.cs    — GetWorkingDirectory(): reads a shell process's cwd from its PEB
│   ├── ShellCommandLine.cs         — Build(): shell + working directory → command line
│   ├── ShellLocator.cs             — Resolve(): pwsh → powershell.exe → cmd.exe
│   └── TerminalThemeFactory.cs     — CreateDark(): Campbell colour scheme for EasyTerminalControl
├── Persistence/
│   ├── WorkspaceState.cs           — root DTO written to workspace.json
│   └── WorkspaceStore.cs           — Load/Save, %APPDATA% path, atomic write
├── Controls/                       — empty (future)
└── BetterTerminal.Tests/
    ├── ViewModels/MainViewModelTests.cs      — 15 tests
    ├── ViewModels/SessionViewModelTests.cs   — 9 tests
    ├── ViewModels/MainViewModelPersistenceTests.cs — 16 tests
    ├── ViewModels/MainViewModelGroupPersistenceTests.cs — 14 tests
    ├── Services/OscTitleParserTests.cs        — 17 tests
    ├── Services/ShellProcessInspectorTests.cs — 13 tests
    ├── Services/ShellIntegrationTests.cs     — 7 tests (spawn real shells)
    ├── Services/OscCwdParserTests.cs         — 25 tests
    ├── Services/OscBufferingTests.cs         — 7 tests
    ├── Services/ShellCommandLineTests.cs     — 18 tests
    ├── Services/ShellLocatorTests.cs         — 8 tests
    ├── Services/TerminalHistoryServiceTests.cs — 21 tests
    ├── Services/TerminalThemeFactoryTests.cs — 9 tests
    ├── Persistence/WorkspaceStoreTests.cs    — 16 tests
    ├── ViewModels/SidebarLayoutTests.cs      — 12 tests
    ├── ViewModels/SidebarDropTests.cs        — 14 tests
    └── ViewModels/MainViewModelGroupTests.cs — 48 tests
```

---

## Architecture

### Layers

```
View  ←→  ViewModel  ←→  Model / Services
```

- **Model** (`Models/Session.cs`) — pure data, no WPF dependencies
- **ViewModel** (`ViewModels/`) — `ObservableObject` + `[ObservableProperty]` / `[RelayCommand]`; no UI code
- **View** (`MainWindow`, `RenameDialog`) — XAML + code-behind for UI-only logic (terminal lifecycle, drag-drop, dialogs)
- **Services** — `ShellLocator` (static), `TerminalThemeFactory` (static)

### DataContext wiring

`MainWindow` constructor:
1. `InitializeComponent()`
2. Apply DWM rounded corners via `DwmSetWindowAttribute` (attr 33 = `DWMWCP_ROUND`, value 2)
3. `new MainViewModel()` → subscribe to `RenameRequested` + `PropertyChanged` + `Sessions.CollectionChanged`
4. Pre-create terminals for any sessions already in the VM
5. `DataContext = _vm` (set last so bindings fire after terminals are ready)

### Terminal lifecycle

- One `EasyTerminalControl` per `SessionViewModel`, stored in `Dictionary<Guid, EasyTerminalControl> _terminals`
- Added/removed in `OnSessionsChanged` (CollectionChanged handler)
- Inactive terminals use `Visibility.Hidden` (not `Collapsed`) so their HWNDs stay alive and shells keep running
- `pty.InterceptOutputToUITerminal` callback: called on terminal thread → synchronously calls `ParseOscTitle` (Span, can't be captured), then `Dispatcher.BeginInvoke` to update `session.IsActive` + restart idle timer + optionally update title

---

## Key Patterns

### CommunityToolkit.Mvvm

```csharp
// ViewModel property — generates backing field + INotifyPropertyChanged
[ObservableProperty]
private string _title = "";

// Command — generates IRelayCommand property
[RelayCommand]
private void AddSession() { ... }
```

Partial class required. `AllowUnsafeBlocks=true` in csproj for source generators.

### Session persistence

State lives in `%APPDATA%\BetterTerminal\workspace.json`, written on `Closing` and read in the
`MainWindow` constructor **before** anything subscribes or attaches a terminal — `LoadFrom`
replaces the view-model's default session, and doing it later would start a shell for a
session about to be discarded.

The mapping sits in `ViewModels/MainViewModel.Persistence.cs`, a separate partial file, so
persistence and the rest of the view-model never touch each other. `WorkspaceState` carries a
`Version` from day one and `System.Text.Json` ignores unknown members, so a build that adds a
field still reads older files and vice versa — no migration step. Any failure (missing,
unreadable, corrupt) degrades to "no saved state" and the app starts as it did before
persistence existed; a corrupt file is renamed `.bad` rather than overwritten.

Saving also hangs off `Application.SessionEnding`, not just `Closing`: logging off or shutting
down does not reliably reach `Closing`, and writing twice is harmless because the write is
small and atomic.

A restored `Shell` path is run through `ShellLocator.ResolveOrFallback`, because a stored path
can go stale — the file lives in roaming AppData and may arrive on a machine without that
shell. A missing path falls back to the normal resolution, so the session comes back alive
rather than as an empty terminal with no process; a bare name like `cmd.exe` is left for the OS
to resolve through PATH, since replacing it would turn a cmd session into a PowerShell one.

Three traps, each the reason for a piece of code that looks optional:

- **A computed property is serialized unless told otherwise.** `WorkspaceState.IsEmpty` needs
  `[JsonIgnore]`, or it lands in the file as a field that means nothing on the way back in.
- **The shell overwrites restored names.** It keeps emitting OSC titles, so a restored custom
  title survives about a second. `SessionViewModel.HasCustomTitle` is set by the rename dialog,
  persisted, and checked before any OSC title is applied.
- **Working directories must be learned, then re-applied, and both halves are shell-specific.**
  See the next two sections.

### Groups in the workspace file

Membership is stored on the session (`Session.GroupId`), so `WorkspaceState.Groups` only
carries each group's own state: title, collapsed or not, and `Order`.

Two rules that are easy to get wrong:

- **Groups are restored before sessions.** A `GroupId` only resolves against groups that
  already exist, and an unresolved one renders the session as ungrouped — so loading sessions
  first would quietly flatten the sidebar.
- **`IsEmpty` keys off sessions alone.** A file with groups but no sessions leaves the normal
  first-run behaviour untouched; restoring empty groups over a fresh session would be more
  surprising than useful.

Order comes from the position in `Groups` while running; `SessionGroup.Order` exists only so
that ordering survives the round trip, and `LoadFrom` sorts by it.

A hand-edited `groupId` that is not a valid GUID makes the whole document unreadable, which
degrades exactly like any other corruption: no saved state, file kept as `.bad`, app starts
normally.

### Learning a session's directory

A terminal cannot ask a shell where it is: the pseudoconsole carries characters, not state, and
there is no reverse channel. The shell has to announce it, and none does by default — a stock
`pwsh` prompt is literally `"PS $(path)> "`, plain text with no escape sequences.

Worse, "where the shell is" means two different things. `cmd.exe` uses the process's Win32
working directory, so its `cd` moves the process. PowerShell's `Set-Location` changes its own
provider location (`$PWD`), which is managed state inside the process and may not even be a
directory (`cd HKLM:\Software` is a valid location) — it deliberately leaves the process
directory alone. Reading the process therefore reports where a PowerShell session *started*,
never where the user went.

So there are two mechanisms, and both are needed:

**1. `ShellIntegration` — inject the reporting hook (primary).** Other terminals tell users to
edit their PowerShell profile; this app injects the hook through the command line it already
controls, so sessions report out of the box and nothing outside the app changes. Both hooks
emit OSC 9;9 (`ESC ] 9 ; 9 ; path ST`), which `OscCwdParser` reads back out of the output
stream, and both filter on the `FileSystem` provider so a registry location is never saved.

| Shell | Hook | Why |
|---|---|---|
| `pwsh` | `SessionState.InvokeCommand.LocationChangedAction` + one report at startup | fires on every location change and leaves the user's `prompt` untouched; the event does not fire for the initial directory, hence the extra report |
| `powershell.exe` 5.1 | wraps `prompt`, calling the original first | 5.1 has **no** `LocationChangedAction` — assigning it prints an error into the session |
| `cmd.exe`, unknown | none | cmd's `cd` moves the process, so mechanism 2 covers it; guessing syntax for an unknown shell would more likely break the command line |

The hooks are strings run by a real shell, so a typo cannot fail the build — it would surface
only as "directories stopped being restored". `ShellIntegrationTests` runs both hooks for real,
reads the sequences back, and asserts nothing lands on stderr and a custom `prompt` survives.

**2. `ShellProcessInspector` — read the process (fallback).** `NtQueryInformationProcess` → PEB
→ `RTL_USER_PROCESS_PARAMETERS.CurrentDirectory`, run once by
`MainWindow.CaptureWorkingDirectories` while closing. This is what makes `cmd.exe` and unknown
shells work with no hook at all.

It **skips any session that reported via OSC** (`SessionViewModel.ReportsWorkingDirectory`).
That is not an optimisation: for PowerShell the two sources disagree, and overwriting the
reported directory with the process's startup directory would throw away the right answer —
which is exactly the bug this arrangement replaced.

Reading the PEB rests on undocumented structures, so every failure path returns null and the
session persists without a directory. It cannot read an elevated shell (`OpenProcess` is
refused) or a 32-bit shell under this 64-bit app (different PEB layout). Two tests guard it:
one reads the current process's own directory as a canary, the other asserts the terminal
library still exposes the public `Pid` getter the process id comes from. Two more characterise
the split that makes the fallback necessary — PowerShell navigation invisible to the process,
`cmd.exe` navigation visible.

### Re-applying a directory on restore

`EasyTerminalControl` exposes no working-directory property — only `StartupCommandLine` — so
`ShellCommandLine.Build` encodes the directory as arguments:

| Shell | Arguments |
|---|---|
| `pwsh` (7+) | `-WorkingDirectory "<path>"` |
| `powershell.exe` (5.1) | `-NoExit -Command "Set-Location -LiteralPath '<path>'"` |
| `cmd.exe` | `/K cd /d "<path>"` |

Windows PowerShell 5.1 **accepts `-WorkingDirectory` and silently ignores it**, starting in the
parent's directory with no error — hence the different form. A directory that no longer exists
is dropped rather than passed on, because the shell would start anyway and print an error on
every launch. Unknown shells get no directory arguments. Two quoting rules matter: the shell
path needs quoting (the defaults live under "Program Files"), and a trailing backslash is
doubled or it escapes the closing quote (`"C:\"` parses as `C:"`).
### Session groups

The sidebar groups sessions, and the whole design is shaped by one rule: **`Sessions` stays
flat and complete**, because that collection is what `OnSessionsChanged` uses to create and
tear down ConPTY terminals. Group membership is therefore a single `Guid? GroupId` on the
session — moving a session between groups changes one property, so nothing is ever removed
from `Sessions` and no shell dies.

- `SidebarLayout.BuildRows()` flattens `Groups` + `Sessions` into `SidebarRows`: groups first
  (each header followed by its members), then ungrouped sessions. A collapsed group
  contributes its header only; a session with a stale `GroupId` renders as ungrouped so it
  can never become invisible.
- Rows are the **existing view-model instances**, not wrappers, and the ListBox picks a
  template per type (`DataTemplate DataType=...` in `ListBox.Resources`). That keeps
  `ListBox.SelectedItem` working, so a group header is selectable like any other row.
- `SelectedRow` is the selection authority; `ActiveSession` is it narrowed to a session.
  Selecting a group header therefore makes `ActiveSession` null, and the existing
  `UpdateVisibility()` hides every terminal while the shells keep running.
- Collapsing the group of the shown session moves the selection to its header
  (`RestoreSelection`). `ActiveSession` must be cleared explicitly there, because assigning
  an already-selected header is a no-op that would otherwise leave a hidden session's
  terminal on screen.
- A row index is **not** a session index once groups exist. `SidebarDrop.Resolve()` converts
  a drop position into `(group, Sessions index)`; `MainViewModel.ApplyDrop()` applies it with
  `Move` plus a `GroupId` change. `GetInsertIndex` in the code-behind returns an
  insert-before index (0…Count), unlike a `Move` target.
- Adding into a collapsed group (via `+` or a drop) expands it first, so the action always
  has a visible result.

### ContextMenu binding trick

The sidebar ContextMenu is defined on a `Border` inside a `DataTemplate`. To reach `MainViewModel` commands:

```xml
<!-- Border carries a reference to the window's DataContext (MainViewModel) -->
<Border Tag="{Binding DataContext, RelativeSource={RelativeSource AncestorType=Window}}">
    <Border.ContextMenu>
        <ContextMenu>
            <!-- Commands come from Tag (MainViewModel) -->
            <MenuItem Command="{Binding PlacementTarget.Tag.CloseSessionCommand,
                                        RelativeSource={RelativeSource AncestorType=ContextMenu}}"
                      CommandParameter="{Binding PlacementTarget.DataContext,
                                                  RelativeSource={RelativeSource AncestorType=ContextMenu}}"/>
        </ContextMenu>
    </Border.ContextMenu>
</Border>
```

### Tab key forwarding

WPF's HwndHost intercepts Tab at Win32 level before `PreviewKeyDown`. Fix:

```csharp
ComponentDispatcher.ThreadPreprocessMessage += OnThreadPreprocessMessage;

void OnThreadPreprocessMessage(ref MSG msg, ref bool handled)
{
    if (handled || !_anyTerminalHasFocus || !IsActive) return;
    if (msg.message == WM_KEYDOWN && (int)msg.wParam == VK_TAB)
    {
        term.ConPTYTerm?.WriteToTerm("\t");
        handled = true;
    }
}
```

### OSC title parsing

`ParseOscTitle(ReadOnlySpan<char> output)` — scans raw terminal output for `ESC ] 0 ;` or `ESC ] 2 ;` sequences, terminated by BEL (`\x07`) or ST (`ESC \`). Must be called synchronously before the Span is captured in a delegate.

### ConPTY session font

Font **must** be set before `Theme` on `EasyTerminalControl`:

```csharp
var term = new EasyTerminalControl
{
    FontFamilyWhenSettingTheme = new FontFamily("Cascadia Mono"),
    FontSizeWhenSettingTheme   = 12,
    Theme                      = TerminalThemeFactory.CreateDark(),
    ...
};
```

---

## Colour Palette

Defined as `SolidColorBrush` resources in `App.xaml`:

| Resource key | Hex | Usage |
|---|---|---|
| `BgBrush` | `#1E1E1E` | Main content area background |
| `SidebarBrush` | `#252526` | Sidebar + title bar left panel |
| `AccentBrush` | `#007ACC` | Active session indicator, selection highlight |
| `TextBrush` | `#CCCCCC` | Primary text |
| `DimBrush` | `#858585` | Secondary / inactive text |
| `HoverBrush` | `#2A2D2E` | Session row hover state |
| `ActiveBrush` | `#37373D` | Selected session row background |
| `SepBrush` | `#3C3C3C` | Sidebar / content divider (1 px) |
| `InputBgBrush` | `#2D2D30` | Dialog input fields |

Title bar close button hover: `#C42B1C` (Win11 red). Min/Max hover: `#3E3E42`.

---

## Known Gotchas

### WPF XAML compiler implicit usings

The XAML compiler generates a temp project that doesn't inherit `ImplicitUsings`. Always add explicit `using` statements at the top of `.xaml.cs` files:

```csharp
using System.IO;
using System.Windows.Controls;
// etc.
```

### SDK glob picks up subdirectories

Without the explicit exclusion, the main csproj would compile test files:

```xml
<Compile Remove="BetterTerminal.Tests\**\*" />
```

### `Background=null` is not hit-testable

A `Border` or `Panel` with `Background=null` does not receive mouse events. Always use `Background="Transparent"` on clickable rows/cells.

### WPF Button ignores inline Background/Foreground

`Button` renders through its `ControlTemplate` which uses `SystemColors`. Setting `Background`/`Foreground` inline is ignored. Use a custom `ControlTemplate` (see `GhostBtn`, `AccentBtn`, `TitleBarBtn`, `CloseTitleBarBtn` in `App.xaml`).

### Menu separators ignore the implicit `Separator` style

A `Separator` inside a `Menu` or `ContextMenu` does **not** pick up a
`<Style TargetType="Separator">`. WPF applies the theme style keyed by
`MenuItem.SeparatorStyleKey`, which wins, and whose template indents the rule to clear the
icon gutter — so the line stops short of the left edge and keeps the theme colour. Style it
with that key and replace the whole `Template`; setters alone do nothing:

```xml
<Style x:Key="{x:Static MenuItem.SeparatorStyleKey}" TargetType="Separator">
    <Setter Property="Template">
        <Setter.Value>
            <ControlTemplate TargetType="Separator">
                <Border Height="1" Margin="0,2" Background="{StaticResource SepBrush}"/>
            </ControlTemplate>
        </Setter.Value>
    </Setter>
</Style>
```

`SepBrush` (`#3C3C3C`) is deliberately subtle on the `#2D2D30` menu background — that is what
the implicit style asks for, so the keyed style repeats it rather than inventing a colour.

### ContextMenu Background setter is ignored

The OS wraps `ContextMenu` in its own chrome, so `Background` property setters have no effect. The full `ControlTemplate` must be replaced (see `App.xaml` ContextMenu style).

### RenameDialog height

Use `SizeToContent="Height"` on the dialog window. A fixed pixel height leaves no content area after the `ToolWindow` chrome is applied.

### ConPTY — MSBuild targets not auto-imported

`CI.Microsoft.Windows.Console.ConPTY` ships its targets as `Microsoft.Windows.Console.ConPTY.targets` (name doesn't match the package ID), so NuGet never auto-imports it. The csproj imports it explicitly:

```xml
<ConptyRequiresx64Host>true</ConptyRequiresx64Host>

<Import Project="$(NuGetPackageRoot)ci.microsoft.windows.console.conpty\...\build\Microsoft.Windows.Console.ConPTY.targets"
        Condition="Exists(...)" />
```

### ConPTY — `conpty.dll` RID mismatch

`conpty.dll` is packaged as `runtimes/win10-x64/native/` but .NET 8 only probes `runtimes/win-x64/native/` (NETSDK1206). Fix: `<None>/<Link>` item in csproj copies the DLL to the output root:

```xml
<None Include="$(NuGetPackageRoot)ci.microsoft.windows.console.conpty\...\runtimes\win10-x64\native\conpty.dll">
  <Link>conpty.dll</Link>
  <CopyToOutputDirectory>PreserveNewest</CopyToOutputDirectory>
</None>
```

### DWM rounded corners

Must be applied after the HWND is created (`SourceInitialized` event), not in the constructor:

```csharp
SourceInitialized += (_, _) =>
{
    var hwnd = new WindowInteropHelper(this).Handle;
    int preference = 2; // DWMWCP_ROUND
    DwmSetWindowAttribute(hwnd, 33, ref preference, sizeof(int));
};
```

---

## Milestones

| # | Status | Description |
|---|---|---|
| M1 | Done | Custom chrome title bar, sidebar, session list, new/close/rename, placeholder main area |
| M2 | Done | Real ConPTY sessions via EasyWindowsTerminalControl |
| M3 | Done | JSON persistence — sessions, order, active session, working directory |
| M4 | Done | Sidebar drag-to-reorder (native WPF DragDrop + `ObservableCollection.Move`) |

---

## Dependencies

| Package | Version | Purpose |
|---|---|---|
| `CommunityToolkit.Mvvm` | 8.3.2 | MVVM source generators (`[ObservableProperty]`, `[RelayCommand]`) |
| `EasyWindowsTerminalControl` | 1.0.36 | ConPTY WPF control (`EasyTerminalControl`, `HwndHost`) |
| `CI.Microsoft.Windows.Console.ConPTY` | 1.22.250314001 | Native ConPTY runtime (transitive; requires explicit MSBuild import + DLL copy) |
| `xunit` | 2.6.4 | Test framework (test project only) |
| `Microsoft.NET.Test.Sdk` | — | Test runner (test project only) |
