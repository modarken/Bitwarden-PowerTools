using System;
using System.Threading.Tasks;
using Bitwarden.AutoType.Desktop.Windows.Native;

namespace Bitwarden.AutoType.Desktop.Windows;

public sealed class WindowsTypingDesktop : ITypingDesktop
{
    public TargetWindow GetForeground() => Identify(WindowsDLLs.GetForegroundWindow());

    public string GetTitle(TargetWindow window) => WindowsAPI.GetWindowTitle(window.Handle);

    public bool Exists(TargetWindow window) => window.Handle != IntPtr.Zero && Identify(window.Handle) == window;

    public bool BringToFront(TargetWindow window) => WindowsDLLs.SetForegroundWindow(window.Handle);

    public (bool IsDown, bool WasPressed) GetKey(byte virtualKey)
    {
        var state = WindowsDLLs.GetAsyncKeyState(virtualKey);
        return ((state & 0x8000) != 0, (state & 1) != 0);
    }

    public void KeyDown(byte virtualKey) => WindowsDLLs.keybd_event(virtualKey, 0, WindowsConstants.KEYEVENTF_KEYDOWN, 0);

    public void KeyUp(byte virtualKey) => WindowsDLLs.keybd_event(virtualKey, 0, WindowsConstants.KEYEVENTF_KEYUP, 0);

    public Task Delay(TimeSpan time) => Task.Delay(time);

    /// <summary>A window that is gone has no process and no thread.</summary>
    private static TargetWindow Identify(IntPtr handle)
    {
        var threadId = WindowsDLLs.GetWindowThreadProcessId(handle, out var processId);
        return new TargetWindow(handle, processId, threadId);
    }
}
