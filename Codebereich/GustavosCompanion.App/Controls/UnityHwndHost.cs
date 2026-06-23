using System;
using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace GustavosCompanion.App.Controls;

/// WPF-sanctioned Win32 child window host — used as Unity's parent HWND.
/// Works correctly even when the WPF window has AllowsTransparency=True.
public sealed class UnityHwndHost : HwndHost
{
    [DllImport("user32.dll", SetLastError = true)]
    static extern IntPtr CreateWindowEx(
        int    exStyle, string className, string? windowName, int style,
        int    x,       int    y,         int     w,          int h,
        IntPtr parent,  IntPtr menu,      IntPtr  instance,   IntPtr param);

    [DllImport("user32.dll")]
    static extern bool DestroyWindow(IntPtr hwnd);

    const int WS_CHILD       = 0x40000000;
    const int WS_VISIBLE      = 0x10000000;
    const int WS_CLIPCHILDREN = 0x02000000;
    const int WS_CLIPSIBLINGS = 0x04000000;

    public IntPtr ContainerHandle { get; private set; }

    protected override HandleRef BuildWindowCore(HandleRef hwndParent)
    {
        ContainerHandle = CreateWindowEx(
            0, "static", null,
            WS_CHILD | WS_VISIBLE | WS_CLIPCHILDREN | WS_CLIPSIBLINGS,
            0, 0, (int)ActualWidth, (int)ActualHeight,
            hwndParent.Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);

        return new HandleRef(this, ContainerHandle);
    }

    protected override void DestroyWindowCore(HandleRef hwnd) => DestroyWindow(hwnd.Handle);
}
