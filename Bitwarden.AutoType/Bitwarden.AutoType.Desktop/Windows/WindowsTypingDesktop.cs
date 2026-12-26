using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Bitwarden.AutoType.Desktop.Helpers;
using Bitwarden.AutoType.Desktop.Windows.Native;

namespace Bitwarden.AutoType.Desktop.Windows;

public sealed class WindowsTypingDesktop : ITypingDesktop
{
    public TargetWindow GetForeground() => Identify(WindowsDLLs.GetForegroundWindow());

    public string GetTitle(TargetWindow window) => WindowsAPI.GetWindowTitle(window.Handle);

    public bool Exists(TargetWindow window) => window.Handle != IntPtr.Zero && Identify(window.Handle) == window;

    public bool NeedsElevation(TargetWindow window) => ElevationHelper.DoesWindowRequireElevation(window.Handle);

    public bool BringToFront(TargetWindow window) => WindowsDLLs.SetForegroundWindow(window.Handle);

    public (bool IsDown, bool WasPressed) GetKey(byte virtualKey)
    {
        var state = WindowsDLLs.GetAsyncKeyState(virtualKey);
        return ((state & 0x8000) != 0, (state & 1) != 0);
    }

    public void KeyDown(byte virtualKey) => Send(KeyboardInput.ForKey(virtualKey, isUp: false));

    /// <summary>Never throws, so that the other keys are let go too.</summary>
    public void KeyUp(byte virtualKey) => _ = TrySend(KeyboardInput.ForKey(virtualKey, isUp: true));

    public void TypeCharacter(string character) => Send(KeyboardInput.ForCharacter(character));

    public bool IsCapsLockOn() => IsSwitchedOn(VirtualKeys.CapsLock);

    /// <summary>
    /// Windows tells each thread what that thread has seen of the keyboard, and a thread without windows sees nothing
    /// more after its first question. A new thread starts with the state of this moment.
    /// </summary>
    public static bool IsSwitchedOn(VirtualKeys key)
    {
        var isOn = false;
        var thread = new Thread(() => isOn = (WindowsDLLs.GetKeyState((int)key) & 1) != 0);
        thread.Start();
        thread.Join();
        return isOn;
    }

    public CharacterKey? FindKey(string character, TargetWindow window, bool isCapsLockOn)
    {
        return new WindowsKeyboardLayout(WindowsDLLs.GetKeyboardLayout(window.ThreadId)).FindCharacterKey(character, isCapsLockOn);
    }

    public Task Delay(TimeSpan time) => Task.Delay(time);

    private static void Send(params INPUT[] inputs)
    {
        if (!TrySend(inputs))
        {
            throw new Win32Exception();
        }
    }

    private static bool TrySend(params INPUT[] inputs)
    {
        return WindowsDLLs.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>()) == inputs.Length;
    }

    /// <summary>A window that is gone has no process and no thread.</summary>
    private static TargetWindow Identify(IntPtr handle)
    {
        var threadId = WindowsDLLs.GetWindowThreadProcessId(handle, out var processId);
        return new TargetWindow(handle, processId, threadId);
    }
}
