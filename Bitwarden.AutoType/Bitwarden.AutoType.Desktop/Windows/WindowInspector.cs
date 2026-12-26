using System;
using Bitwarden.AutoType.Desktop.Helpers;
using Bitwarden.AutoType.Desktop.Windows.Native;

namespace Bitwarden.AutoType.Desktop.Windows;

/// <param name="Program">The name of the program without its folder and without ".exe".</param>
/// <param name="Class">The class of the window.</param>
/// <param name="Path">The full path of the program, or null when Windows does not tell it.</param>
public sealed record WindowFacts(string Program, string Class, string? Path = null);

/// <summary>What a rule or a remembered place looks at. Tests put made-up windows in its place.</summary>
public interface IWindowInspector
{
    /// <summary>Null when the window has just closed.</summary>
    WindowFacts? Describe(TargetWindow window);

    ElevationNeed GetElevationNeed(TargetWindow window);
}

public sealed class WindowInspector : IWindowInspector
{
    public WindowFacts? Describe(TargetWindow window)
    {
        using var process = WindowsAPI.GetProcess(window);
        try
        {
            return process is null ? null : new WindowFacts(process.ProcessName, WindowsAPI.GetWindowClassName(window.Handle), WindowsAPI.GetProgramPath(window.ProcessId));
        }
        catch (InvalidOperationException)
        {
            // The process ended a moment ago.
            return null;
        }
    }

    public ElevationNeed GetElevationNeed(TargetWindow window) => ElevationHelper.CheckProcess(window.ProcessId);
}
