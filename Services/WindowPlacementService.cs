namespace BetterTerminal.Services;

/// <summary>
/// Geometry for a borderless (<c>WindowStyle="None"</c>) window.
///
/// Such a window has no OS frame, so Windows maximizes it to the monitor's full
/// pixel rectangle — on top of the taskbar. The fix is to answer
/// <c>WM_GETMINMAXINFO</c> with the monitor's <i>work area</i> instead. This class
/// holds the pure arithmetic for that answer so it can be unit-tested without an HWND;
/// <c>MainWindow</c> supplies the rectangles from <c>GetMonitorInfo</c>.
/// </summary>
public static class WindowPlacementService
{
    /// <summary>A Win32-style rectangle in physical screen pixels (may be negative on secondary monitors).</summary>
    public readonly record struct Bounds(int Left, int Top, int Right, int Bottom)
    {
        public int Width  => Right - Left;
        public int Height => Bottom - Top;
        public bool IsEmpty => Width <= 0 || Height <= 0;
    }

    /// <summary>
    /// A maximized window rectangle. <see cref="X"/>/<see cref="Y"/> are relative to the
    /// monitor's top-left corner, because that is what <c>MINMAXINFO.ptMaxPosition</c> expects.
    /// </summary>
    public readonly record struct Placement(int X, int Y, int Width, int Height);

    /// <summary>A window's top-left corner in device-independent units, for <c>Window.Left</c>/<c>Top</c>.</summary>
    public readonly record struct Spot(double X, double Y);

    /// <summary>
    /// Where a transient notification window rests: against the bottom-right corner of
    /// <paramref name="anchor"/>, clamped so that it always stays within
    /// <paramref name="work"/>.
    ///
    /// Anchoring on the application window rather than the screen is what makes the notice
    /// look like it belongs to the app, and it follows the window between monitors for free.
    /// The clamp is what keeps that safe: a window may be dragged half off the screen, or
    /// down so its lower edge is behind the taskbar, and the notice still has to be readable.
    ///
    /// Unlike <see cref="MaximizedPlacement"/> this returns device-independent units, because
    /// it is applied to <c>Window.Left</c> / <c>Window.Top</c> rather than to a Win32
    /// structure. That conversion is the whole reason <paramref name="dpiScale"/> is a
    /// parameter: <c>GetMonitorInfo</c> reports physical pixels, WPF positions windows in DIPs,
    /// and at 125% or 150% scaling the difference is hundreds of pixels — worst exactly here,
    /// in the corner furthest from the origin where the error accumulates. Keeping the division
    /// here rather than in the code-behind is what makes it checkable at all, since none of
    /// this can be exercised through a real window.
    /// </summary>
    /// <param name="anchor">The rectangle to hang the notice off, in physical pixels — normally
    /// the application window, so the notice reads as part of it and follows it between
    /// monitors.</param>
    /// <param name="work">The monitor's work area in physical pixels; the result never leaves it.</param>
    /// <param name="width">Notification window width in DIPs.</param>
    /// <param name="height">Notification window height in DIPs.</param>
    /// <param name="margin">Gap in DIPs between the notice and the edges it sits against.</param>
    /// <param name="dpiScale">DIPs per pixel, e.g. 1.5 at 150%. Treated as 1 if not positive.</param>
    public static Spot ToastPlacement(Bounds anchor, Bounds work, double width, double height, double margin, double dpiScale)
    {
        var scale = dpiScale > 0 ? dpiScale : 1.0;

        var workLeft   = work.Left   / scale;
        var workTop    = work.Top    / scale;
        var workRight  = work.Right  / scale;
        var workBottom = work.Bottom / scale;

        var x = anchor.Right  / scale - width  - margin;
        var y = anchor.Bottom / scale - height - margin;

        // Two clamps, and the order matters. Min pulls the notice back inside the work area
        // when the window hangs off the screen edge — or off the bottom, which a window
        // dragged down by its title bar routinely does. Max then wins outright, so a work
        // area smaller than the notice puts it at the corner rather than at a negative
        // coordinate, i.e. cropped on the far side instead of invisible.
        return new Spot(
            X: Math.Max(workLeft, Math.Min(x, workRight  - width  - margin)),
            Y: Math.Max(workTop,  Math.Min(y, workBottom - height - margin)));
    }

    /// <summary>
    /// The work area's own bottom-right corner — "just above the clock". This is the fallback
    /// for when there is no sensible window to anchor to, which in practice means a minimized
    /// one: <c>GetWindowRect</c> then reports a rectangle far off-screen, and anchoring to it
    /// would throw the notice into a corner of its own.
    /// </summary>
    public static Spot ToastPlacement(Bounds work, double width, double height, double margin, double dpiScale)
        => ToastPlacement(work, work, width, height, margin, dpiScale);

    /// <summary>
    /// Returns where a maximized window should sit so that it fills <paramref name="work"/>
    /// (the monitor minus the taskbar and any other appbars) rather than <paramref name="monitor"/>.
    /// Falls back to <paramref name="monitor"/> if the work area is missing or degenerate,
    /// which keeps the window usable rather than zero-sized.
    /// </summary>
    public static Placement MaximizedPlacement(Bounds monitor, Bounds work)
    {
        var target = work.IsEmpty ? monitor : work;

        return new Placement(
            X:      target.Left - monitor.Left,
            Y:      target.Top  - monitor.Top,
            Width:  target.Width,
            Height: target.Height);
    }
}
