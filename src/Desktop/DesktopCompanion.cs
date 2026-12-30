using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace Worklog.Desktop;

// An owned, nonactivating HWND keeps the main window's bounds, taskbar button and hit testing intact.
internal sealed class DesktopCompanion
{
    public int Clearance => Selected.Size.Height - Selected.Size.Overlap;
    const int WS_POPUP = unchecked((int)0x80000000);
    const int WS_EX_NOACTIVATE = 0x08000000, WS_EX_TOOLWINDOW = 0x80, WS_EX_TRANSPARENT = 0x20;
    const int SWP_NOACTIVATE = 0x10, SWP_NOZORDER = 4, SWP_SHOWWINDOW = 0x40;

    readonly Window owner;
    readonly CompanionInput input;
    HwndSource? overlay;
    CompanionView? view;
    bool locked, closed;

    public CompanionSkin Selected { get; private set; }
    public bool Enabled { get; private set; }

    public DesktopCompanion(Window owner)
    {
        this.owner = owner;
        var (id, hidden) = CompanionSkin.ReadPreference();
        Selected = CompanionSkin.Resolve(id);
        Enabled = !hidden;
        input = new CompanionInput(owner, () => view?.Tap(Environment.TickCount64));
        owner.Loaded += (_, _) => Sync();
        owner.IsVisibleChanged += (_, _) => Sync();
        owner.StateChanged += (_, _) => Sync();
        owner.LocationChanged += (_, _) => Position();
        owner.DpiChanged += (_, _) => owner.Dispatcher.BeginInvoke(Position);
        SystemEvents.SessionSwitch += SessionChanged;
        owner.Closed += (_, _) =>
        {
            closed = true;
            SystemEvents.SessionSwitch -= SessionChanged;
            Stop();
            input.Dispose();
        };
    }

    public void Apply(CompanionSkin skin, bool enabled = true)
    {
        CompanionSkin.SavePreference(skin, !enabled);
        Selected = skin;
        Enabled = enabled;
        Stop();
        Sync();
        view?.Tap(Environment.TickCount64);
    }

    void SessionChanged(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason is not (SessionSwitchReason.SessionLock or SessionSwitchReason.SessionUnlock)) return;
        owner.Dispatcher.BeginInvoke(() =>
        {
            locked = e.Reason == SessionSwitchReason.SessionLock;
            Sync();
        });
    }

    void Sync()
    {
        if (closed || locked || !Enabled || !owner.IsLoaded || !owner.IsVisible ||
            owner.WindowState == WindowState.Minimized)
        {
            Stop();
            return;
        }
        if (overlay == null)
        {
            var options = new HwndSourceParameters("Worklog · 桌面伙伴", Selected.Size.Width, Selected.Size.Height)
            {
                ParentWindow = new WindowInteropHelper(owner).Handle,
                WindowStyle = WS_POPUP,
                ExtendedWindowStyle = WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT,
                UsesPerPixelOpacity = true
            };
            view = new CompanionView(Selected) { Opacity = owner.Opacity };
            overlay = new HwndSource(options) { SizeToContent = SizeToContent.Manual, RootVisual = view };
            view.Start();
            input.SetActive(true);
        }
        Position();
    }

    void Stop()
    {
        input.SetActive(false);
        view?.Stop();
        view = null;
        overlay?.Dispose();
        overlay = null;
    }

    void Position()
    {
        if (overlay == null || overlay.IsDisposed || !owner.IsVisible || owner.WindowState == WindowState.Minimized) return;
        // PointToScreen returns physical pixels, including on monitors with a negative origin.
        var dpi = VisualTreeHelper.GetDpi(owner);
        var anchor = owner.PointToScreen(new Point(owner.ActualWidth * .7, 0));
        int width = (int)Math.Round(Selected.Size.Width * dpi.DpiScaleX);
        int height = (int)Math.Round(Selected.Size.Height * dpi.DpiScaleY);
        SetWindowPos(overlay.Handle, 0, (int)Math.Round(anchor.X - width / 2.0),
            (int)Math.Round(anchor.Y - Clearance * dpi.DpiScaleY),
            width, height, SWP_NOACTIVATE | SWP_NOZORDER | SWP_SHOWWINDOW);
    }

    [DllImport("user32.dll")]
    static extern bool SetWindowPos(nint handle, nint after, int x, int y, int width, int height, int flags);
}
