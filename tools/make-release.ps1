<#
.SYNOPSIS
    Builds a redistributable BetterTerminal package: a publish folder plus a zip of it.

.DESCRIPTION
    Wraps `dotnet publish` with the settings a release actually needs, and then verifies the
    two native pieces the terminal cannot run without. Both are easy to lose: they are not
    ordinary project references but files copied in by csproj plumbing (see CLAUDE.md), and
    their absence does not fail the build -- the app starts and every session dies instantly.

    By default the package is self-contained, so it runs on a machine with no .NET installed.
    -FrameworkDependent trades that for roughly 2 MB instead of ~150 MB.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File tools\make-release.ps1
.EXAMPLE
    pwsh tools\make-release.ps1 -FrameworkDependent -NoZip
#>
[CmdletBinding()]
param(
    [string]$Configuration = 'Release',
    [string]$Runtime       = 'win-x64',

    # Needs .NET 8 Desktop Runtime on the target machine, but ~2 MB instead of ~150 MB.
    [switch]$FrameworkDependent,

    # Defaults to <repo>\publish, which .gitignore already excludes.
    [string]$OutDir,

    [switch]$NoZip
)

$ErrorActionPreference = 'Stop'

$repo = Split-Path -Parent $PSScriptRoot
if (-not $OutDir) { $OutDir = Join-Path $repo 'publish' }

# --- version stamp -----------------------------------------------------------------
# The commit is part of the name and of the exe's InformationalVersion, so a copy handed
# to someone months later can still be traced back to a tree. A dirty tree is marked,
# because then the commit alone does not describe what was built.
$sha    = (& git -C $repo rev-parse --short HEAD).Trim()
$branch = (& git -C $repo rev-parse --abbrev-ref HEAD).Trim()
$dirty  = [bool](& git -C $repo status --porcelain)

$version = '1.0.0'
$stamp   = "$version-$branch-g$sha"
if ($dirty) { $stamp += '-dirty' }
$stamp   = $stamp -replace '[\\/]', '-'      # branch names contain slashes

$name = "BetterTerminal-$stamp-$Runtime"
$dest = Join-Path $OutDir $name

if (Test-Path $dest) { Remove-Item $dest -Recurse -Force }

# --- publish -----------------------------------------------------------------------
$selfContained = if ($FrameworkDependent) { 'false' } else { 'true' }

$publishArgs = @(
    'publish', (Join-Path $repo 'BetterTerminal.csproj')
    '-c', $Configuration
    '-r', $Runtime
    '--self-contained', $selfContained
    '-o', $dest
    # Everything below is weight with no purpose in a release:
    '-p:SatelliteResourceLanguages=en'               # 16 MB of localized WPF/WinForms resources
    '-p:DebugType=none'                              # our own .pdb
    '-p:DebugSymbols=false'
    '-p:AllowedReferenceRelatedFileExtensions=none'  # .pdb/.xml beside referenced assemblies
    "-p:InformationalVersion=$stamp"
)

Write-Host "Publishing $name ..." -ForegroundColor Cyan
& dotnet @publishArgs
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }

# A NuGet package's own symbols travel as plain content, which no publish property filters:
# EasyWindowsTerminalControl ships an 85 MB Microsoft.Terminal.Control.pdb, a third of the
# package for something nothing loads at runtime. Our own symbols are already off above.
Get-ChildItem $dest -Recurse -Filter *.pdb | Remove-Item -Force

# --- verify ------------------------------------------------------------------------
# No trimming or single-file here on purpose: ShellProcessInspector reaches the terminal
# library's Pid getter by reflection, and OpenConsole.exe is located next to the exe.
$required = @('BetterTerminal.exe', 'conpty.dll', 'x64\OpenConsole.exe')
if (-not $FrameworkDependent) { $required += 'coreclr.dll' }

$missing = $required | Where-Object { -not (Test-Path (Join-Path $dest $_)) }
if ($missing) { throw "Package is incomplete, missing: $($missing -join ', ')" }

# --- notes shipped alongside -------------------------------------------------------
$runtimeNote = if ($FrameworkDependent) {
    'Requires the .NET 8 Desktop Runtime (x64): https://dotnet.microsoft.com/download/dotnet/8.0'
} else {
    'Self-contained: no .NET installation needed.'
}

@"
BetterTerminal $stamp
built $(Get-Date -Format 'yyyy-MM-dd HH:mm') from commit $sha on branch $branch

$runtimeNote

Run BetterTerminal.exe. Nothing is installed and nothing is written to the registry;
delete the folder to remove it.

Sessions, groups and working directories are saved to
  %APPDATA%\BetterTerminal\workspace.json
which is outside this folder and survives replacing it. Delete that file to start clean.

conpty.dll and x64\OpenConsole.exe are the pseudoconsole host. Keep them where they are --
without them the app still starts, but every session dies immediately.
"@ | Set-Content (Join-Path $dest 'RELEASE.txt') -Encoding UTF8

# --- zip ---------------------------------------------------------------------------
$size = '{0:N0} MB' -f ((Get-ChildItem $dest -Recurse -File | Measure-Object Length -Sum).Sum / 1MB)
Write-Host "Folder: $dest ($size)" -ForegroundColor Green

if (-not $NoZip) {
    $zip = "$dest.zip"
    if (Test-Path $zip) { Remove-Item $zip -Force }
    Compress-Archive -Path (Join-Path $dest '*') -DestinationPath $zip -CompressionLevel Optimal
    $zipSize = '{0:N0} MB' -f ((Get-Item $zip).Length / 1MB)
    Write-Host "Zip:    $zip ($zipSize)" -ForegroundColor Green
}
