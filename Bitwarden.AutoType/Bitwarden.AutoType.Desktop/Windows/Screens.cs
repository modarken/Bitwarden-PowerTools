using System;
using System.Runtime.InteropServices;
using System.Windows;
using Bitwarden.AutoType.Desktop.Windows.Native;

namespace Bitwarden.AutoType.Desktop.Windows;

/// <param name="Window">The window that a small window belongs to, or zero for the first screen.</param>
/// <param name="IsAtClock">In the corner above the clock instead of over the window.</param>
public readonly record struct ScreenPlace(IntPtr Window, bool IsAtClock = false);

/// <param name="WorkArea">The screen without the taskbar, in its pixels.</param>
/// <param name="Target">The window that was asked for, in the same pixels.</param>
/// <param name="Scale">1.5 for 150 %.</param>
public readonly record struct Screen(Int32Rect WorkArea, Int32Rect Target, double Scale);

public static class Screens
{
    private const int DistanceFromClock = 12;

    /// <summary>The screen on which most of a window lies. Without a window it is the first screen.</summary>
    public static Screen Find(IntPtr window)
    {
        var monitor = window == IntPtr.Zero
            ? WindowsDLLs.MonitorFromPoint(default, WindowsConstants.MONITOR_DEFAULTTOPRIMARY)
            : WindowsDLLs.MonitorFromWindow(window, WindowsConstants.MONITOR_DEFAULTTONEAREST);
        var info = new WindowsConstants.MONITORINFO { Size = Marshal.SizeOf<WindowsConstants.MONITORINFO>() };
        if (!WindowsDLLs.GetMonitorInfo(monitor, ref info))
        {
            var area = SystemParameters.WorkArea;
            var whole = new Int32Rect((int)area.X, (int)area.Y, (int)area.Width, (int)area.Height);
            return new Screen(whole, whole, 1);
        }

        var scale = WindowsDLLs.GetDpiForMonitor(monitor, 0, out var dpi, out _) == 0 ? dpi / 96d : 1;
        var workArea = info.WorkArea.ToInt32Rect();
        var target = window != IntPtr.Zero && WindowsDLLs.GetWindowRect(window, out var bounds) ? bounds.ToInt32Rect() : workArea;
        return new Screen(workArea, target, scale);
    }

    /// <summary>In the middle of the target, but never outside the working area. Size and result are in pixels.</summary>
    public static (int X, int Y) PlaceOver(Screen screen, int width, int height)
    {
        return (
            KeepInside(screen.Target.X + ((screen.Target.Width - width) / 2), width, screen.WorkArea.X, screen.WorkArea.Width),
            KeepInside(screen.Target.Y + ((screen.Target.Height - height) / 2), height, screen.WorkArea.Y, screen.WorkArea.Height));
    }

    public static (int X, int Y) PlaceAtClock(Screen screen, int width, int height)
    {
        var distance = (int)Math.Round(DistanceFromClock * screen.Scale);
        return (
            KeepInside(screen.WorkArea.X + screen.WorkArea.Width - width - distance, width, screen.WorkArea.X, screen.WorkArea.Width),
            KeepInside(screen.WorkArea.Y + screen.WorkArea.Height - height - distance, height, screen.WorkArea.Y, screen.WorkArea.Height));
    }

    public static (int X, int Y) KeepInside(Int32Rect workArea, Int32Rect window)
    {
        return (KeepInside(window.X, window.Width, workArea.X, workArea.Width), KeepInside(window.Y, window.Height, workArea.Y, workArea.Height));
    }

    /// <summary>What does not fit starts at the top or left, so that its beginning can be read.</summary>
    private static int KeepInside(int start, int length, int areaStart, int areaLength)
    {
        return Math.Max(areaStart, Math.Min(start, areaStart + areaLength - length));
    }
}
