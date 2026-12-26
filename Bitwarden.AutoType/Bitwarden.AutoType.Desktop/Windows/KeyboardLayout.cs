using System;
using Bitwarden.AutoType.Desktop.Windows.Native;

namespace Bitwarden.AutoType.Desktop.Windows;

/// <summary>The key of a character on a keyboard layout, alone or with Shift.</summary>
/// <param name="GivesCharacter">
/// Pressing it gives exactly this character. False for a dead key, which waits for the next one, and for a letter that
/// Caps Lock turns round.
/// </param>
public readonly record struct CharacterKey(byte VirtualKey, bool WithShift, bool GivesCharacter);

/// <summary>What Windows knows about one keyboard layout. Tests put a table in its place.</summary>
public interface IKeyboardLayout
{
    /// <summary>Low byte: the key, high byte: 1 for Shift, 2 for Ctrl, 4 for Alt. -1 when the layout does not have the character.</summary>
    short FindKey(char character);

    /// <summary>What the key would give. The length is negative for a dead key.</summary>
    (int Length, string Text) Press(byte virtualKey, bool withShift, bool isCapsLockOn);
}

public static class KeyboardLayoutExtensions
{
    /// <summary>Null when no single key has the character: it is not on the keyboard, or only with AltGr.</summary>
    public static CharacterKey? FindCharacterKey(this IKeyboardLayout layout, string character, bool isCapsLockOn)
    {
        var key = character.Length == 1 ? layout.FindKey(character[0]) : -1;
        if (key >> 8 is not (0 or 1))
        {
            return null;
        }

        var (virtualKey, withShift) = ((byte)key, key >> 8 == 1);
        return new CharacterKey(virtualKey, withShift, layout.Press(virtualKey, withShift, isCapsLockOn) == (1, character));
    }
}

/// <summary>A layout that is loaded in Windows. Asking it presses nothing and changes nothing.</summary>
/// <param name="handle">Zero when Windows does not name the layout of a window. A key is then only a guess.</param>
public sealed class WindowsKeyboardLayout(IntPtr handle) : IKeyboardLayout
{
    public short FindKey(char character) => WindowsDLLs.VkKeyScanEx(character, handle);

    public (int Length, string Text) Press(byte virtualKey, bool withShift, bool isCapsLockOn)
    {
        if (handle == IntPtr.Zero)
        {
            return (0, string.Empty);
        }

        var keyboard = new byte[256];
        keyboard[(int)VirtualKeys.Shift] = withShift ? (byte)0x80 : (byte)0;
        keyboard[(int)VirtualKeys.CapsLock] = isCapsLockOn ? (byte)1 : (byte)0;
        var text = new char[8];
        var length = WindowsDLLs.ToUnicodeEx(virtualKey, 0, keyboard, text, text.Length, WindowsConstants.TOUNICODE_KEEP_KEYBOARD_STATE, handle);
        return (length, new string(text, 0, Math.Max(length, 0)));
    }
}