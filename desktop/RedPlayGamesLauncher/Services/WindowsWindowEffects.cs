using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;

namespace RedPlayGamesLauncher.Services;

internal static class WindowsWindowEffects
{
    private const int ExtendedStyleIndex = -20;
    private const long NoActivateStyle = 0x08000000L;
    private const long ToolWindowStyle = 0x00000080L;

    public static IntPtr GetForegroundWindowHandle() =>
        OperatingSystem.IsWindows() ? GetForegroundWindow() : IntPtr.Zero;

    public static void ApplyNoActivate(Window window)
        => AddExtendedStyles(window, NoActivateStyle);

    public static void ApplyNoActivateToolWindow(Window window)
        => AddExtendedStyles(window, NoActivateStyle | ToolWindowStyle);

    private static void AddExtendedStyles(Window window, long stylesToAdd)
    {
        if (!OperatingSystem.IsWindows())
            return;

        var handle = window.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        if (handle == IntPtr.Zero)
            return;

        var style = GetWindowLongPtrW(handle, ExtendedStyleIndex).ToInt64();
        _ = SetWindowLongPtrW(handle, ExtendedStyleIndex, new IntPtr(style | stylesToAdd));
    }

    public static void PositionLeftCenter(Window window, IntPtr referenceWindow)
    {
        if (!OperatingSystem.IsWindows() || referenceWindow == IntPtr.Zero)
            return;

        var monitor = MonitorFromWindow(referenceWindow, 2);
        if (monitor == IntPtr.Zero)
            return;

        var info = new MonitorInfo { Size = (uint)Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(monitor, ref info))
            return;

        var scale = Math.Max(1, window.RenderScaling);
        var width = (int)Math.Ceiling(window.Width * scale);
        var height = (int)Math.Ceiling(window.Height * scale);
        var margin = (int)Math.Ceiling(24 * scale);
        var x = info.Work.Left + margin;
        if (x + width > info.Work.Right)
            x = info.Work.Right - width - margin;
        var y = info.Work.Top + Math.Max(0, (info.Work.Bottom - info.Work.Top - height) / 2);
        window.Position = new PixelPoint(x, y);
    }

    public static int SetCursorVisible(bool visible) =>
        OperatingSystem.IsWindows() ? ShowCursor(visible) : 0;

    public static bool ReleaseCursorClip(out CursorClipRectangle rectangle)
    {
        rectangle = default;
        return OperatingSystem.IsWindows() &&
               GetClipCursor(out rectangle) &&
               ClipCursor(IntPtr.Zero);
    }

    public static void RestoreCursorClip(CursorClipRectangle rectangle)
    {
        if (OperatingSystem.IsWindows())
            _ = ClipCursor(ref rectangle);
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtrW(IntPtr window, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtrW(IntPtr window, int index, IntPtr value);

    [DllImport("user32.dll", EntryPoint = "GetForegroundWindow")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [DllImport("user32.dll", EntryPoint = "ShowCursor")]
    private static extern int ShowCursor([MarshalAs(UnmanagedType.Bool)] bool show);

    [DllImport("user32.dll", EntryPoint = "GetClipCursor")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetClipCursor(out CursorClipRectangle rectangle);

    [DllImport("user32.dll", EntryPoint = "ClipCursor")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ClipCursor(IntPtr rectangle);

    [DllImport("user32.dll", EntryPoint = "ClipCursor")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ClipCursor(ref CursorClipRectangle rectangle);
}

[StructLayout(LayoutKind.Sequential)]
internal struct MonitorInfo
{
    public uint Size;
    public NativeRectangle Monitor;
    public NativeRectangle Work;
    public uint Flags;
}

[StructLayout(LayoutKind.Sequential)]
internal struct NativeRectangle
{
    public int Left;
    public int Top;
    public int Right;
    public int Bottom;
}

[StructLayout(LayoutKind.Sequential)]
internal struct CursorClipRectangle
{
    public int Left;
    public int Top;
    public int Right;
    public int Bottom;
}
