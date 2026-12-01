using BetterTerminal.Services;
using Xunit;
using Bounds = BetterTerminal.Services.WindowPlacementService.Bounds;

namespace BetterTerminal.Tests.Services;

public class WindowPlacementServiceTests
{
    // 1920x1080 monitor at the origin, 40 px taskbar along the bottom.
    private static readonly Bounds PrimaryMonitor = new(0, 0, 1920, 1080);
    private static readonly Bounds PrimaryWork    = new(0, 0, 1920, 1040);

    [Fact]
    public void BottomTaskbar_ShrinksHeight()
    {
        var p = WindowPlacementService.MaximizedPlacement(PrimaryMonitor, PrimaryWork);

        Assert.Equal(1040, p.Height);
        Assert.Equal(1920, p.Width);
    }

    [Fact]
    public void BottomTaskbar_KeepsWindowAtMonitorOrigin()
    {
        var p = WindowPlacementService.MaximizedPlacement(PrimaryMonitor, PrimaryWork);

        Assert.Equal(0, p.X);
        Assert.Equal(0, p.Y);
    }

    [Fact]
    public void TopTaskbar_OffsetsWindowDown()
    {
        var work = new Bounds(0, 40, 1920, 1080);

        var p = WindowPlacementService.MaximizedPlacement(PrimaryMonitor, work);

        Assert.Equal(0, p.X);
        Assert.Equal(40, p.Y);
        Assert.Equal(1920, p.Width);
        Assert.Equal(1040, p.Height);
    }

    [Fact]
    public void LeftTaskbar_OffsetsWindowRightAndNarrows()
    {
        var work = new Bounds(60, 0, 1920, 1080);

        var p = WindowPlacementService.MaximizedPlacement(PrimaryMonitor, work);

        Assert.Equal(60, p.X);
        Assert.Equal(0, p.Y);
        Assert.Equal(1860, p.Width);
        Assert.Equal(1080, p.Height);
    }

    [Fact]
    public void RightTaskbar_NarrowsWithoutOffsettingPosition()
    {
        var work = new Bounds(0, 0, 1860, 1080);

        var p = WindowPlacementService.MaximizedPlacement(PrimaryMonitor, work);

        Assert.Equal(0, p.X);      // nothing reserved on the left edge
        Assert.Equal(0, p.Y);
        Assert.Equal(1860, p.Width);
        Assert.Equal(1080, p.Height);
    }

    [Fact]
    public void AutoHideTaskbar_FillsWholeMonitor()
    {
        // An auto-hiding taskbar reserves no space, so rcWork == rcMonitor and a
        // maximized window legitimately covers the screen — same as any native app.
        var p = WindowPlacementService.MaximizedPlacement(PrimaryMonitor, PrimaryMonitor);

        Assert.Equal(1080, p.Height);
    }

    [Fact]
    public void NoTaskbar_FillsWholeMonitor()
    {
        var p = WindowPlacementService.MaximizedPlacement(PrimaryMonitor, PrimaryMonitor);

        Assert.Equal(new WindowPlacementService.Placement(0, 0, 1920, 1080), p);
    }

    [Fact]
    public void SecondaryMonitorWithNegativeCoordinates_PositionIsMonitorRelative()
    {
        // Monitor to the left of (and above) the primary one — Win32 coords go negative.
        var monitor = new Bounds(-1920, -200, 0, 880);
        var work    = new Bounds(-1920, -200, 0, 840);

        var p = WindowPlacementService.MaximizedPlacement(monitor, work);

        // ptMaxPosition is relative to the monitor, so an unoccupied top-left stays 0,0.
        Assert.Equal(0, p.X);
        Assert.Equal(0, p.Y);
        Assert.Equal(1920, p.Width);
        Assert.Equal(1040, p.Height);
    }

    [Fact]
    public void SecondaryMonitorWithTaskbar_PositionExcludesMonitorOffset()
    {
        // Monitor to the right of the primary one, taskbar down its left edge.
        var monitor = new Bounds(1920, 0, 3840, 1080);
        var work    = new Bounds(1980, 0, 3840, 1040);

        var p = WindowPlacementService.MaximizedPlacement(monitor, work);

        Assert.Equal(60, p.X);     // not 1980 — the monitor origin is subtracted
        Assert.Equal(0, p.Y);
        Assert.Equal(1860, p.Width);
        Assert.Equal(1040, p.Height);
    }

    [Fact]
    public void EmptyWorkArea_FallsBackToMonitor()
    {
        var p = WindowPlacementService.MaximizedPlacement(PrimaryMonitor, new Bounds(0, 0, 0, 0));

        Assert.Equal(new WindowPlacementService.Placement(0, 0, 1920, 1080), p);
    }

    [Fact]
    public void InvertedWorkArea_FallsBackToMonitor()
    {
        var inverted = new Bounds(1920, 1080, 0, 0);

        var p = WindowPlacementService.MaximizedPlacement(PrimaryMonitor, inverted);

        Assert.Equal(new WindowPlacementService.Placement(0, 0, 1920, 1080), p);
    }

    [Fact]
    public void BoundsExposeWidthAndHeight()
    {
        var b = new Bounds(10, 20, 110, 220);

        Assert.Equal(100, b.Width);
        Assert.Equal(200, b.Height);
        Assert.False(b.IsEmpty);
    }

    // ── ToastPlacement ───────────────────────────────────────────────────
    //
    // A 324x56 notice with a 16 px gap, the sizes ToastWindow actually uses.

    private const double W = 324, H = 56, M = 16;

    [Fact]
    public void Toast_SitsAboveTheTaskbarInTheBottomRightCorner()
    {
        var spot = WindowPlacementService.ToastPlacement(PrimaryWork, W, H, M, 1.0);

        Assert.Equal(1920 - 324 - 16, spot.X);
        // 1040, not 1080: the work area already excludes the taskbar, so the notice clears it.
        Assert.Equal(1040 - 56 - 16, spot.Y);
    }

    [Fact]
    public void Toast_ConvertsPhysicalPixelsToDeviceIndependentUnits()
    {
        // 150% scaling: a 1920x1040 work area is 1280x693.33 DIPs, and placing the notice
        // with the raw pixel numbers would push it far off the bottom-right of the screen.
        var spot = WindowPlacementService.ToastPlacement(PrimaryWork, W, H, M, 1.5);

        Assert.Equal(1920 / 1.5 - 324 - 16, spot.X, precision: 6);
        Assert.Equal(1040 / 1.5 - 56 - 16,  spot.Y, precision: 6);
    }

    [Fact]
    public void Toast_TreatsAnUnknownScaleAsUnscaled()
    {
        var spot = WindowPlacementService.ToastPlacement(PrimaryWork, W, H, M, 0);

        Assert.Equal(1920 - 324 - 16, spot.X);
        Assert.Equal(1040 - 56 - 16,  spot.Y);
    }

    [Fact]
    public void Toast_FollowsASideTaskbarRatherThanTheMonitorEdge()
    {
        // Taskbar docked on the right: the work area ends early, and so must the notice.
        var work = new Bounds(0, 0, 1850, 1080);

        var spot = WindowPlacementService.ToastPlacement(work, W, H, M, 1.0);

        Assert.Equal(1850 - 324 - 16, spot.X);
        Assert.Equal(1080 - 56 - 16,  spot.Y);
    }

    [Fact]
    public void Toast_LandsOnASecondaryMonitorWithNegativeCoordinates()
    {
        // A monitor to the left of the primary one: the corner is still its own bottom-right,
        // which is what makes this arithmetic read from Right/Bottom rather than Left+Width.
        var work = new Bounds(-1920, 0, 0, 1040);

        var spot = WindowPlacementService.ToastPlacement(work, W, H, M, 1.0);

        Assert.Equal(0 - 324 - 16, spot.X);
        Assert.Equal(1040 - 56 - 16, spot.Y);
    }

    [Fact]
    public void Toast_StaysInsideTheWorkAreaWhenItWouldNotFit()
    {
        // Narrower than the notice: cropped on the far side beats placed off-screen.
        var work = new Bounds(0, 0, 200, 100);

        var spot = WindowPlacementService.ToastPlacement(work, W, H, M, 1.0);

        Assert.Equal(0, spot.X);
        Assert.Equal(100 - 56 - 16, spot.Y);
    }

    [Fact]
    public void Toast_ClampsToTheWorkAreaOriginOnBothAxes()
    {
        var work = new Bounds(0, 0, 100, 40);

        var spot = WindowPlacementService.ToastPlacement(work, W, H, M, 1.0);

        Assert.Equal(0, spot.X);
        Assert.Equal(0, spot.Y);
    }

    [Fact]
    public void Toast_IsUnaffectedByTheMaximizedPath()
    {
        // Guards the two from being refactored into one: ToastPlacement must not start
        // reporting monitor-relative coordinates the way ptMaxPosition requires.
        var work = new Bounds(1920, 0, 3840, 1040);

        var spot = WindowPlacementService.ToastPlacement(work, W, H, M, 1.0);

        Assert.Equal(3840 - 324 - 16, spot.X);
    }

    // ── ToastPlacement anchored on the window ────────────────────────────

    [Fact]
    public void Toast_HangsOffTheWindowCornerNotTheScreenCorner()
    {
        // A 900x600 window sitting well inside a 1920x1040 work area.
        var window = new Bounds(100, 80, 1000, 680);

        var spot = WindowPlacementService.ToastPlacement(window, PrimaryWork, W, H, M, 1.0);

        Assert.Equal(1000 - 324 - 16, spot.X);
        Assert.Equal(680  - 56  - 16, spot.Y);
    }

    [Fact]
    public void Toast_FollowsTheWindowToAnotherMonitor()
    {
        // Window on a monitor to the left of the primary one; the notice goes with it.
        var window = new Bounds(-1800, 100, -900, 700);
        var work   = new Bounds(-1920, 0, 0, 1040);

        var spot = WindowPlacementService.ToastPlacement(window, work, W, H, M, 1.0);

        Assert.Equal(-900 - 324 - 16, spot.X);
        Assert.Equal(700  - 56  - 16, spot.Y);
    }

    [Fact]
    public void Toast_StaysOnScreenWhenTheWindowHangsOffTheRightEdge()
    {
        // Dragged so that half of it is past the right edge: the notice must not follow.
        var window = new Bounds(1500, 200, 2400, 800);

        var spot = WindowPlacementService.ToastPlacement(window, PrimaryWork, W, H, M, 1.0);

        Assert.Equal(1920 - 324 - 16, spot.X);
        Assert.Equal(800  - 56  - 16, spot.Y);
    }

    [Fact]
    public void Toast_StaysAboveTheTaskbarWhenTheWindowIsDraggedDownBehindIt()
    {
        // Window bottom at 1070, below the 1040 work-area edge. This is the ordinary result
        // of dragging a window down by its title bar, so it must not hide the notice.
        var window = new Bounds(300, 600, 1200, 1070);

        var spot = WindowPlacementService.ToastPlacement(window, PrimaryWork, W, H, M, 1.0);

        Assert.Equal(1200 - 324 - 16, spot.X);
        Assert.Equal(1040 - 56  - 16, spot.Y);
    }

    [Fact]
    public void Toast_OnAMaximizedWindowMatchesTheWorkAreaCorner()
    {
        // A maximized window fills the work area, so both anchors agree — which is what makes
        // the minimized fallback indistinguishable in the common case.
        var spot    = WindowPlacementService.ToastPlacement(PrimaryWork, PrimaryWork, W, H, M, 1.0);
        var fallback = WindowPlacementService.ToastPlacement(PrimaryWork, W, H, M, 1.0);

        Assert.Equal(fallback, spot);
    }

    [Fact]
    public void Toast_ScalesTheWindowCornerToo()
    {
        // The anchor arrives in physical pixels like everything else from GetWindowRect.
        var window = new Bounds(100, 80, 1000, 680);

        var spot = WindowPlacementService.ToastPlacement(window, PrimaryWork, W, H, M, 1.5);

        Assert.Equal(1000 / 1.5 - 324 - 16, spot.X, precision: 6);
        Assert.Equal(680  / 1.5 - 56  - 16, spot.Y, precision: 6);
    }

    [Fact]
    public void Toast_ClampsAWindowThatIsEntirelyOffScreen()
    {
        // What a minimized window looks like to GetWindowRect, in case the explicit guard in
        // the code-behind is ever removed: clamped into the work area, never at -32000.
        var window = new Bounds(-32000, -32000, -31000, -31500);

        var spot = WindowPlacementService.ToastPlacement(window, PrimaryWork, W, H, M, 1.0);

        Assert.Equal(0, spot.X);
        Assert.Equal(0, spot.Y);
    }
}
