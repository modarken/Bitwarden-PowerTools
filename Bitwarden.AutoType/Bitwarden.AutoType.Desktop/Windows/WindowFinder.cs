using System;
using Bitwarden.AutoType.Desktop.Windows.Native;

namespace Bitwarden.AutoType.Desktop.Windows;

/// <summary>What a rule can look at.</summary>
public sealed record PickedWindow(string Title, string Program, string Class);

/// <summary>Finds the window that the user drops the target on.</summary>
public static class WindowFinder
{
    /// <summary>Null over a window of this program or when Windows does not tell.</summary>
    public static PickedWindow? FindUnderPointer()
    {
        if (!WindowsDLLs.GetCursorPos(out var point))
        {
            return null;
        }

        var window = FindTop(WindowsDLLs.WindowFromPoint(point));
        return window.ProcessId == Environment.ProcessId ? null : Read(window);
    }

    /// <summary>The hotkey only ever sees the whole window, never a button or a field in it.</summary>
    public static TargetWindow FindTop(IntPtr handle)
    {
        var top = WindowsDLLs.GetAncestor(handle, WindowsConstants.GA_ROOT);
        var thread = WindowsDLLs.GetWindowThreadProcessId(top, out var process);
        return new TargetWindow(top, process, thread);
    }

    public static PickedWindow? Read(TargetWindow window)
    {
        return new WindowInspector().Describe(window) is { } facts
            ? new PickedWindow(WindowsAPI.GetWindowTitle(window.Handle), facts.Program, facts.Class) : null;
    }
}
