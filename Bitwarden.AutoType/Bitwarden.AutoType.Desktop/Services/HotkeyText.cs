using System.Collections.Generic;
using System.Linq;
using Bitwarden.AutoType.Desktop.Windows;
using Bitwarden.AutoType.Desktop.Windows.Native;

namespace Bitwarden.AutoType.Desktop.Services;

/// <summary>A hotkey as it stands on the keyboard.</summary>
public static class HotkeyText
{
    /// <summary>"Ctrl + Alt + A".</summary>
    public static string Say(WindowsHotKey? hotkey) => hotkey is null ? "" : string.Join(" + ", GetKeys(hotkey.Key, hotkey.KeyModifiers));

    public static IReadOnlyList<string> GetKeys(VirtualKeys key, RegisterHotKeyModifiers held) => [.. GetHeld(held), GetName(key)];

    public static IReadOnlyList<string> GetHeld(RegisterHotKeyModifiers held)
    {
        return [.. new[]
        {
            (RegisterHotKeyModifiers.Win, "Win"),
            (RegisterHotKeyModifiers.Ctrl, "Ctrl"),
            (RegisterHotKeyModifiers.Alt, "Alt"),
            (RegisterHotKeyModifiers.Shift, "Shift"),
        }.Where(pair => held.HasFlag(pair.Item1)).Select(pair => pair.Item2)];
    }

    private static string GetName(VirtualKeys key) => key switch
    {
        >= VirtualKeys.A and <= VirtualKeys.Z or >= VirtualKeys.N0 and <= VirtualKeys.N9 => ((char)key).ToString(),
        >= VirtualKeys.Numpad0 and <= VirtualKeys.Numpad9 => $"Num {key - VirtualKeys.Numpad0}",
        >= VirtualKeys.F1 and <= VirtualKeys.F24 => $"F{key - VirtualKeys.F1 + 1}",
        VirtualKeys.Multiply => "Num *",
        VirtualKeys.Add => "Num plus",
        VirtualKeys.Subtract => "Num -",
        VirtualKeys.Decimal => "Num .",
        VirtualKeys.Divide => "Num /",
        VirtualKeys.Pause => "Pause",
        VirtualKeys.Application => "Menu key",

        // The others stand somewhere else on each keyboard. The highest bit marks an accent.
        _ when (WindowsDLLs.MapVirtualKey((uint)key, WindowsConstants.MAPVK_VK_TO_CHAR) & 0xFFFF) is > ' ' and var character => char.ToUpperInvariant((char)character).ToString(),
        _ => SequenceSummary.Describe(key) is var name and not "a key" ? char.ToUpperInvariant(name[0]) + name[1..] : $"Key {(int)key}",
    };
}
