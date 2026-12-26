using System.Linq;
using Bitwarden.AutoType.Desktop.Windows.Native;

namespace Bitwarden.AutoType.Desktop.Windows;

/// <summary>The input that Windows gets for a key or a character. It sends nothing itself.</summary>
public static class KeyboardInput
{
    /// <summary>A key as a real keyboard sends it, with its scan code.</summary>
    public static INPUT ForKey(byte virtualKey, bool isUp)
    {
        // Two keys for which Windows names the scan code of another key.
        var scanCode = (VirtualKeys)virtualKey switch
        {
            VirtualKeys.Snapshot => 0xE037u,
            VirtualKeys.NumLock => 0xE045u,
            _ => WindowsDLLs.MapVirtualKey(virtualKey, WindowsConstants.MAPVK_VK_TO_VSC_EX),
        };

        // Without the mark, the arrows and the keys above them count as those of the number pad.
        var isExtended = scanCode > 0xFF
            || (VirtualKeys)virtualKey is (>= VirtualKeys.Prior and <= VirtualKeys.Down) or VirtualKeys.Insert or VirtualKeys.Delete;

        return Create(virtualKey, (byte)scanCode,
            (isExtended ? WindowsConstants.KEYEVENTF_EXTENDEDKEY : 0) | (isUp ? WindowsConstants.KEYEVENTF_KEYUP : 0));
    }

    /// <summary>Down and up of each UTF-16 unit. Together they are one call, so nothing can come between them.</summary>
    public static INPUT[] ForCharacter(string character)
    {
        return
        [
            .. character.SelectMany(unit => new[]
            {
                Create(0, unit, WindowsConstants.KEYEVENTF_UNICODE),
                Create(0, unit, WindowsConstants.KEYEVENTF_UNICODE | WindowsConstants.KEYEVENTF_KEYUP),
            }),
        ];
    }

    private static INPUT Create(ushort virtualKey, ushort scanCode, int flags)
    {
        return new INPUT
        {
            Type = WindowsConstants.INPUT_KEYBOARD,
            Data = new INPUTUNION { Keyboard = new KEYBDINPUT { VirtualKey = virtualKey, ScanCode = scanCode, Flags = (uint)flags } },
        };
    }
}
