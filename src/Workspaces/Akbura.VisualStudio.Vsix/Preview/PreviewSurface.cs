using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;
using Akbura.Preview.Client;

namespace Akbura.VisualStudio.Vsix.Preview;

/// <summary>
/// Provides the parent HWND for the remote Avalonia child. Native size messages
/// report physical pixels even when the tool window moves between monitors.
/// </summary>
internal sealed class PreviewSurface : HwndHost
{
    private const int WsChild = 0x40000000;
    private const int WsVisible = 0x10000000;
    private const int WsClipChildren = 0x02000000;
    private const int WsClipSiblings = 0x04000000;
    private const int WmSize = 0x0005;
    private const int WmSetFocus = 0x0007;

    public PreviewClient? Client { get; set; }
    public int PixelWidth { get; private set; } = 1;
    public int PixelHeight { get; private set; } = 1;
    public event EventHandler? SurfaceDestroyed;
    public event EventHandler? SurfaceReady;

    protected override HandleRef BuildWindowCore(HandleRef parent)
    {
        var window = CreateWindowEx(0, "STATIC", string.Empty,
            WsChild | WsVisible | WsClipChildren | WsClipSiblings,
            0, 0, 1, 1, parent.Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        if (window == IntPtr.Zero)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        _ = Dispatcher.InvokeAsync(() =>
        {
            if (Handle == window)
                SurfaceReady?.Invoke(this, EventArgs.Empty);
        });
        return new HandleRef(this, window);
    }

    protected override void DestroyWindowCore(HandleRef window)
    {
        Client = null;
        PixelWidth = PixelHeight = 1;
        SurfaceDestroyed?.Invoke(this, EventArgs.Empty);
        DestroyWindow(window.Handle);
    }

    protected override IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmSize)
        {
            var size = lParam.ToInt64();
            PixelWidth = Math.Max(1, (int)(size & 0xffff));
            PixelHeight = Math.Max(1, (int)((size >> 16) & 0xffff));
            Client?.Resize(PixelWidth, PixelHeight);
        }
        else if (msg == WmSetFocus)
        {
            Client?.Focus();
        }

        return base.WndProc(hwnd, msg, wParam, lParam, ref handled);
    }

    protected override bool TabIntoCore(TraversalRequest request)
    {
        if (Client == null)
        {
            return false;
        }

        Client.Focus();
        return true;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(int extendedStyle, string className, string name, int style,
        int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr parameter);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(IntPtr window);
}
