using System;
using System.Threading.Tasks;

namespace Bitwarden.AutoType.Desktop.Windows;

/// <summary>A window together with its owner, because Windows gives the handle of a closed window to a new one.</summary>
public readonly record struct TargetWindow(IntPtr Handle, uint ProcessId, uint ThreadId);

/// <summary>What <see cref="AutoTyper"/> needs from Windows. Tests put a recorder in its place.</summary>
public interface ITypingDesktop
{
    TargetWindow GetForeground();

    string GetTitle(TargetWindow window);

    bool Exists(TargetWindow window);

    /// <summary>Whether the window belongs to a program with more rights than AutoType, which Windows protects from its keys.</summary>
    bool NeedsElevation(TargetWindow window);

    /// <summary>False when Windows refuses.</summary>
    bool BringToFront(TargetWindow window);

    /// <summary>Whether the key is down now, and whether it went down since the last call.</summary>
    (bool IsDown, bool WasPressed) GetKey(byte virtualKey);

    void KeyDown(byte virtualKey);

    void KeyUp(byte virtualKey);

    /// <summary>Types one character without a key, whatever the layout of the keyboard and Caps Lock are.</summary>
    void TypeCharacter(string character);

    bool IsCapsLockOn();

    /// <summary>The key of a character on the keyboard layout of the window, or null when no single key has it.</summary>
    CharacterKey? FindKey(string character, TargetWindow window, bool isCapsLockOn);

    Task Delay(TimeSpan time);
}
