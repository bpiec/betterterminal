using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Animation;

namespace BetterTerminal.Views;

/// <summary>
/// A notice that slides up in the bottom-right corner of the work area, holds, and fades out.
///
/// <para><b>One instance, reused.</b> <c>MainWindow</c> keeps a single window and calls
/// <see cref="Show(string, double, double)"/> again for each notice. Creating one per message
/// would stack windows on top of each other the moment something fails twice in a row —
/// which, for the clipboard, is exactly when it fails at all.</para>
///
/// <para><b>It must never take activation.</b> The terminal owns the keyboard through Win32
/// focus; anything that moves activation takes the keyboard away from the shell mid-command.
/// <c>ShowActivated="False"</c> covers being shown, and <c>WS_EX_NOACTIVATE</c> covers being
/// clicked, which <c>ShowActivated</c> does not. Nothing here calls <c>Activate</c>,
/// <c>Focus</c> or <c>ShowDialog</c>.</para>
///
/// <para><b>Window.Top is animated, not a transform.</b> A transform would move the content
/// inside a fixed window, so the travel would be clipped at the window edge — the notice would
/// appear with a flat-cut corner mid-slide. Animating the window itself keeps the rounded
/// border intact for a 48 px, 0.2 s move, which is well inside what SetWindowPos handles
/// smoothly.</para>
///
/// <para>The owner is set by the caller so this window closes with it; otherwise, with WPF's
/// default <c>ShutdownMode.OnLastWindowClose</c>, a visible notice would keep the whole
/// process alive after the main window is gone.</para>
/// </summary>
public partial class ToastWindow : Window
{
    /// <summary>Window size and the gap to the work-area edges, in DIPs. Shared with the caller so the placement maths and the XAML cannot drift apart.</summary>
    public const double ToastWidth  = 324;
    public const double ToastHeight = 56;
    public const double ToastMargin = 16;

    /// <summary>How far below its resting place the notice starts, in DIPs.</summary>
    private const double SlideDistance = 48;

    private static readonly Duration SlideIn  = TimeSpan.FromSeconds(0.20);
    private static readonly Duration FadeOut  = TimeSpan.FromSeconds(0.25);
    private static readonly TimeSpan Hold     = TimeSpan.FromSeconds(2.6);

    private const int GwlExStyle     = -20;
    private const int WsExNoActivate = 0x08000000;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    public ToastWindow()
    {
        InitializeComponent();

        // Has to wait for the HWND to exist, like the main window's rounded corners.
        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            SetWindowLong(hwnd, GwlExStyle, GetWindowLong(hwnd, GwlExStyle) | WsExNoActivate);
        };
    }

    /// <summary>
    /// Shows <paramref name="message"/> at the given resting position (DIPs, from
    /// <c>WindowPlacementService.ToastPlacement</c>), replacing whatever is on screen.
    /// </summary>
    public void Show(string message, double restX, double restY)
    {
        Message.Text = message;

        Left = restX;
        Top  = restY + SlideDistance;

        // Show() on an already-visible window is a no-op, so a repeat notice simply restarts
        // the animation below rather than flickering.
        if (!IsVisible) Show();

        var slide = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
        slide.KeyFrames.Add(new EasingDoubleKeyFrame(restY, KeyTime.FromTimeSpan(SlideIn.TimeSpan),
                                                     new CubicEase { EasingMode = EasingMode.EaseOut }));
        slide.KeyFrames.Add(new LinearDoubleKeyFrame(restY, KeyTime.FromTimeSpan(SlideIn.TimeSpan + Hold)));
        slide.KeyFrames.Add(new LinearDoubleKeyFrame(restY, KeyTime.FromTimeSpan(SlideIn.TimeSpan + Hold + FadeOut.TimeSpan)));

        var fade = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(SlideIn.TimeSpan)));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(SlideIn.TimeSpan + Hold)));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(SlideIn.TimeSpan + Hold + FadeOut.TimeSpan)));

        // Hide rather than Close: the instance is reused, and a hidden window costs nothing.
        // FillBehavior.Stop has already returned Opacity to its base 0 by this point, so a
        // later Show() cannot reveal a fully opaque notice before its animation starts.
        fade.Completed += (_, _) => Hide();

        // Restarts cleanly on each call: BeginAnimation replaces any animation in flight.
        BeginAnimation(TopProperty, slide);
        BeginAnimation(OpacityProperty, fade);
    }
}
