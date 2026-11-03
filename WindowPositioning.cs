using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Cloudless;

internal static class WindowPositioning
{
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpNoZOrder = 0x0004;
    private const uint MonitorDefaultToNearest = 2;

    internal static bool AlignToWindow(Window window, Window reference)
    {
        IntPtr windowHandle = new WindowInteropHelper(window).Handle;
        if (windowHandle == IntPtr.Zero || !TryGetBounds(reference, out Rect bounds))
            return false;

        SetPhysicalBounds(window, bounds.Left, bounds.Top, bounds.Width, bounds.Height);
        return true;
    }

    internal static bool TryGetBounds(Window window, out Rect bounds)
    {
        IntPtr handle = new WindowInteropHelper(window).Handle;
        if (handle != IntPtr.Zero && GetWindowRect(handle, out NativeRect rectangle))
        {
            bounds = new Rect(rectangle.Left, rectangle.Top, rectangle.Right - rectangle.Left, rectangle.Bottom - rectangle.Top);
            return !bounds.IsEmpty;
        }

        bounds = Rect.Empty;
        return false;
    }

    internal static double GetDpiScale(IntPtr handle)
    {
        uint dpi = GetDpiForWindow(handle);
        return dpi > 0 ? dpi / 96.0 : 1.0;
    }

    internal static void SetPhysicalBounds(Window window, double left, double top, double width, double height)
    {
        IntPtr handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero)
            return;

        SetBounds(window, handle, (int)Math.Round(left), (int)Math.Round(top),
            Math.Max(1, (int)Math.Round(width)), Math.Max(1, (int)Math.Round(height)));
    }

    internal static void PositionNearCursor(Window window)
    {
        IntPtr handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero || !GetCursorPos(out NativePoint cursor))
            return;

        IntPtr monitor = MonitorFromPoint(cursor, MonitorDefaultToNearest);
        MonitorInfo info = new() { Size = Marshal.SizeOf<MonitorInfo>() };
        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info))
            return;

        double scale = GetDpiScale(handle);
        int width = Math.Max(1, (int)Math.Ceiling(window.ActualWidth * scale));
        int height = Math.Max(1, (int)Math.Ceiling(window.ActualHeight * scale));
        int left = Math.Clamp(cursor.X - width / 2, info.Work.Left, Math.Max(info.Work.Left, info.Work.Right - width));
        int top = Math.Clamp(cursor.Y - height / 2, info.Work.Top, Math.Max(info.Work.Top, info.Work.Bottom - height));
        SetBounds(window, handle, left, top, width, height);
    }

    private static void SetBounds(Window window, IntPtr handle, int left, int top, int width, int height)
    {
        double scale = GetDpiScale(handle);
        window.Width = Math.Max(1, width / scale);
        window.Height = Math.Max(1, height / scale);
        SetWindowPos(handle, IntPtr.Zero, left, top, width, height, SwpNoActivate | SwpNoZOrder);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        internal int Left;
        internal int Top;
        internal int Right;
        internal int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        internal int X;
        internal int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        internal int Size;
        internal NativeRect Monitor;
        internal NativeRect Work;
        internal uint Flags;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr handle, out NativeRect rectangle);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr handle, IntPtr insertAfter, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr handle);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out NativePoint point);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(NativePoint point, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
}
