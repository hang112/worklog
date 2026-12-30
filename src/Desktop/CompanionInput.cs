using System;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Worklog.Desktop;

/// <summary>Signals presses while the companion is visible. No key identity or text is exposed to the animation.</summary>
internal sealed class CompanionInput(Window owner, Action onTap) : IDisposable
{
    const int WM_INPUT = 0x00FF;
    const uint RID_INPUT = 0x10000003, RIDEV_INPUTSINK = 0x100, RIDEV_REMOVE = 1;
    const uint RIM_TYPEMOUSE = 0, RIM_TYPEKEYBOARD = 1;
    const ushort RI_KEY_BREAK = 1;
    const ushort MouseDownMask = 0x01 | 0x04 | 0x10 | 0x40 | 0x100; // Left, right, middle, X1, X2

    HwndSource? source;
    bool active, disposed;

    public void SetActive(bool enabled)
    {
        if (disposed || enabled == active) return;
        active = enabled;
        if (enabled)
        {
            if (PresentationSource.FromVisual(owner) is HwndSource { IsDisposed: false } hwnd &&
                Register(hwnd.Handle, RIDEV_INPUTSINK))
            {
                source = hwnd;
                source.AddHook(ReadInput);
            }
            else
            {
                // Keep local feedback in sessions where background registration is unavailable.
                owner.PreviewKeyDown += LocalPress;
                owner.PreviewMouseDown += LocalPress;
            }
        }
        else if (source != null)
        {
            Register(0, RIDEV_REMOVE);
            if (!source.IsDisposed) source.RemoveHook(ReadInput);
            source = null;
        }
        else
        {
            owner.PreviewKeyDown -= LocalPress;
            owner.PreviewMouseDown -= LocalPress;
        }
    }

    public void Dispose()
    {
        SetActive(false);
        disposed = true;
    }

    void LocalPress(object sender, RoutedEventArgs e) => onTap();

    static bool Register(nint target, uint flags) =>
        RegisterRawInputDevices([new Device(2, flags, target), new Device(6, flags, target)],
            2, (uint)Marshal.SizeOf<Device>());

    nint ReadInput(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        // Leave WM_INPUT unhandled for normal foreground input cleanup by DefWindowProc.
        if (message != WM_INPUT || !active) return 0;
        uint size = PacketSize;
        uint read = GetRawInputData(lParam, RID_INPUT, out var packet, ref size, HeaderSize);
        if (read == uint.MaxValue || read < HeaderSize + 6) return 0;
        int taps = CountTaps(packet.Type, packet.Data.KeyFlags, packet.Data.ButtonFlags);
        for (int i = 0; i < taps; i++) onTap();
        return 0;
    }

    internal static int CountTaps(uint deviceType, ushort keyFlags, ushort buttonFlags) => deviceType switch
    {
        RIM_TYPEKEYBOARD when (keyFlags & RI_KEY_BREAK) == 0 => 1,
        RIM_TYPEMOUSE => BitOperations.PopCount((uint)(buttonFlags & MouseDownMask)),
        _ => 0
    };

    [StructLayout(LayoutKind.Sequential)]
    readonly struct Device(ushort usage, uint flags, nint target)
    {
        readonly ushort usagePage = 1; // Generic Desktop Controls
        readonly ushort usageId = usage;
        readonly uint options = flags;
        readonly nint window = target;
    }

    // RAWINPUTHEADER is pointer-sized in part. The union holds RAWMOUSE (24 bytes)
    // or RAWKEYBOARD (16 bytes). Read only press flags, with no heap buffer per message.
    [StructLayout(LayoutKind.Sequential)]
    struct Packet
    {
        public uint Type, Size;
        public nint Device, Param;
        public Flags Data;
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    struct Flags
    {
        [FieldOffset(2)] public ushort KeyFlags;
        [FieldOffset(4)] public ushort ButtonFlags;
    }

    static readonly uint HeaderSize = (uint)Marshal.OffsetOf<Packet>(nameof(Packet.Data));
    static readonly uint PacketSize = (uint)Marshal.SizeOf<Packet>();

    [DllImport("user32.dll")]
    static extern bool RegisterRawInputDevices([In] Device[] devices, uint count, uint deviceSize);

    [DllImport("user32.dll")]
    static extern uint GetRawInputData(nint input, uint command, out Packet data, ref uint size, uint headerSize);
}
