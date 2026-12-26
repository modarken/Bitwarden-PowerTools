using System.Collections.Generic;
using Bitwarden.AutoType.Desktop.Windows.Native;

namespace Bitwarden.AutoType.Desktop.Windows;

/// <summary>Shift, Ctrl, Alt and the Windows key.</summary>
internal static class HeldKeys
{
    public static bool IsModifier(byte key)
    {
        return WithoutSide(key) is (byte)VirtualKeys.Shift or (byte)VirtualKeys.Control or (byte)VirtualKeys.Menu
            or (byte)VirtualKeys.LeftWindows or (byte)VirtualKeys.RightWindows;
    }

    /// <summary>Windows reports left and right Shift, Ctrl and Alt also as the key without a side.</summary>
    public static byte WithoutSide(byte key)
    {
        return key switch
        {
            0xA0 or 0xA1 => (byte)VirtualKeys.Shift,
            0xA2 or 0xA3 => (byte)VirtualKeys.Control,
            0xA4 or 0xA5 => (byte)VirtualKeys.Menu,
            _ => key,
        };
    }

    /// <summary>
    /// The keys, without a side, that count as pressed while this one is down. Where the right Alt is AltGr, Windows
    /// adds a Ctrl.
    /// </summary>
    public static IEnumerable<byte> PressedWith(byte key)
    {
        return key == (byte)VirtualKeys.RightMenu ? [(byte)VirtualKeys.Menu, (byte)VirtualKeys.Control] : [WithoutSide(key)];
    }
}
