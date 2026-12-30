using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Worklog.Desktop;

internal static class TrayBalloon
{
    // NotifyIcon.ShowBalloonTip does not expose NIIF_NOSOUND. Use the existing
    // WinForms icon and retain its click handler, without a second system chime.
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    static readonly FieldInfo? WindowField = typeof(NotifyIcon).GetField("_window", Private);
    static readonly FieldInfo? IdField = typeof(NotifyIcon).GetField("_id", Private);

    public static void ShowSilent(NotifyIcon tray, string title)
    {
        const uint NIM_MODIFY = 1, NIF_INFO = 0x10, NIIF_INFO = 1, NIIF_NOSOUND = 0x10;
        // If a different WinForms version changes its identifiers, the Worklog
        // reminder window still works and the user's mute preference is honored.
        if (WindowField?.GetValue(tray) is not NativeWindow window || window.Handle == IntPtr.Zero ||
            IdField?.GetValue(tray) is not uint id) return;
        var data = new NotifyIconData
        {
            Size = (uint)Marshal.SizeOf<NotifyIconData>(),
            Window = window.Handle, Id = id, Flags = NIF_INFO,
            Title = "Worklog · 提醒", Message = title.Length > 255 ? title[..254] + "…" : title,
            Timeout = 5000, InfoFlags = NIIF_INFO | NIIF_NOSOUND
        };
        Shell_NotifyIconW(NIM_MODIFY, ref data);
    }

    [DllImport("shell32.dll", ExactSpelling = true)]
    static extern bool Shell_NotifyIconW(uint message, ref NotifyIconData data);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct NotifyIconData
    {
        public uint Size;
        public IntPtr Window;
        public uint Id, Flags, Callback;
        public IntPtr Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string? Tip;
        public uint State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Message;
        public uint Timeout;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string Title;
        public uint InfoFlags;
        public Guid GuidItem;
        public IntPtr BalloonIcon;
    }
}
