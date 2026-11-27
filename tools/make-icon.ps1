<#
.SYNOPSIS
    Regenerates Assets\betterterminal.ico.

.DESCRIPTION
    Draws the "›_" glyph from the title bar as vector geometry at every icon size and packs
    the results into a multi-size .ico. The committed icon is the output of this script; this
    file exists so the asset can be changed and reproduced rather than being an opaque binary.

    Vector, not text: at 16 px a rendered glyph collapses into a smear once hinting and
    antialiasing are applied, and it would also depend on whichever font happens to be
    installed. Each size is drawn from scratch rather than downscaled from a large one, which
    is why small sizes get their own proportions.

.EXAMPLE
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File tools\make-icon.ps1

.NOTES
    Must run under Windows PowerShell (powershell.exe), not pwsh: System.Drawing is no longer
    part of the shared framework in .NET 7+, so Add-Type -AssemblyName System.Drawing fails
    there. Windows PowerShell 5.1 ships with every Windows install.
#>
param(
    [string]   $OutDir  = (Join-Path $PSScriptRoot "..\Assets"),
    [ValidateSet('bare', 'tile', 'accent')]
    [string]   $Variant = 'bare',
    [switch]   $Preview
)

Add-Type -AssemblyName System.Drawing
$ErrorActionPreference = 'Stop'

$OutDir = (New-Item -ItemType Directory -Force $OutDir).FullName
$sizes  = 16, 20, 24, 32, 48, 64, 128, 256

function New-Glyph {
    param([int] $S, [string] $Kind)

    $bmp = New-Object Drawing.Bitmap($S, $S, [Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g   = [Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode     = 'AntiAlias'
    $g.InterpolationMode = 'HighQualityBicubic'
    $g.Clear([Drawing.Color]::Transparent)

    # App palette: AccentBrush and SidebarBrush from App.xaml.
    $accent  = [Drawing.Color]::FromArgb(255, 0x00, 0x7A, 0xCC)
    $sidebar = [Drawing.Color]::FromArgb(255, 0x14, 0x14, 0x14)
    $white   = [Drawing.Color]::FromArgb(255, 0xF2, 0xF2, 0xF2)

    switch ($Kind) {
        # Shipped: the glyph alone on transparency, like most terminal icons.
        'bare'   { $bg = $null;    $fg = $accent }
        # Same glyph on a dark tile — more weight on a busy taskbar, less like the title bar.
        'tile'   { $bg = $sidebar; $fg = $accent }
        # Blue tile with a white glyph reads as PowerShell's own icon; kept only for comparison.
        'accent' { $bg = $accent;  $fg = $white  }
    }

    if ($bg) {
        $d    = [Math]::Max(2, [int]($S * 0.18)) * 2
        $path = New-Object Drawing.Drawing2D.GraphicsPath
        $path.AddArc(0, 0, $d, $d, 180, 90)
        $path.AddArc($S - $d, 0, $d, $d, 270, 90)
        $path.AddArc($S - $d, $S - $d, $d, $d, 0, 90)
        $path.AddArc(0, $S - $d, $d, $d, 90, 90)
        $path.CloseFigure()

        $brush = New-Object Drawing.SolidBrush($bg)
        $g.FillPath($brush, $path)
        $brush.Dispose(); $path.Dispose()
    }

    # Small sizes need a tighter margin and a thicker stroke, or the underscore vanishes.
    if ($S -le 24) {
        $pad   = $S * 0.14
        $thick = [Math]::Max(2.0, $S * 0.135)
    }
    else {
        $pad   = $S * 0.22
        $thick = [Math]::Max(1.0, $S * 0.095)
    }

    $pen = New-Object Drawing.Pen($fg, $thick)
    $pen.StartCap = 'Round'; $pen.EndCap = 'Round'; $pen.LineJoin = 'Round'

    # Coordinates are computed into variables first: PowerShell mis-parses arithmetic written
    # inline in a New-Object argument list.
    $bottom  = $S - $pad
    $middle  = $S * 0.5
    $tip     = $pad + $S * 0.20
    $barLeft  = $pad + $S * 0.30
    $barRight = $S - $pad

    # Chevron: two strokes meeting at the vertical centre.
    $g.DrawLines($pen, @(
        (New-Object Drawing.PointF($pad, $pad)),
        (New-Object Drawing.PointF($tip, $middle)),
        (New-Object Drawing.PointF($pad, $bottom))
    ))

    # Underscore: sits on the chevron's baseline, to its right.
    $g.DrawLine($pen, [single]$barLeft, [single]$bottom, [single]$barRight, [single]$bottom)

    $pen.Dispose(); $g.Dispose()
    return $bmp
}

function Save-Ico {
    param([string] $Path, [hashtable] $Images)   # size -> PNG bytes

    $stream = [IO.File]::Create($Path)
    $writer = New-Object IO.BinaryWriter($stream)
    try {
        $keys = $Images.Keys | Sort-Object

        # ICONDIR: reserved, type 1 (icon), image count.
        $writer.Write([uint16] 0)
        $writer.Write([uint16] 1)
        $writer.Write([uint16] $keys.Count)

        $offset = 6 + 16 * $keys.Count
        foreach ($k in $keys) {
            # Width and height are single bytes, so 256 is stored as 0 by convention.
            $dim = [byte] $(if ($k -ge 256) { 0 } else { $k })
            $writer.Write($dim)                       # width
            $writer.Write($dim)                       # height
            $writer.Write([byte]   0)                 # palette entries (0 = truecolour)
            $writer.Write([byte]   0)                 # reserved
            $writer.Write([uint16] 1)                 # colour planes
            $writer.Write([uint16] 32)                # bits per pixel
            $writer.Write([uint32] $Images[$k].Length)
            $writer.Write([uint32] $offset)
            $offset += $Images[$k].Length
        }

        # PNG payloads are accepted for every size on Vista and later.
        foreach ($k in $keys) { $writer.Write($Images[$k]) }
    }
    finally {
        $writer.Dispose(); $stream.Dispose()
    }
}

$images = @{}
foreach ($size in $sizes) {
    $bmp = New-Glyph -S $size -Kind $Variant
    $ms  = New-Object IO.MemoryStream
    $bmp.Save($ms, [Drawing.Imaging.ImageFormat]::Png)
    $images[$size] = $ms.ToArray()

    if ($Preview -and $size -in 16, 32, 256) {
        $bmp.Save((Join-Path $OutDir "preview-$Variant-$size.png"), [Drawing.Imaging.ImageFormat]::Png)
    }

    $ms.Dispose(); $bmp.Dispose()
}

$target = Join-Path $OutDir "betterterminal.ico"
Save-Ico -Path $target -Images $images

"{0}  ({1} bytes, sizes {2}, variant '{3}')" -f $target, (Get-Item $target).Length, ($sizes -join '/'), $Variant
